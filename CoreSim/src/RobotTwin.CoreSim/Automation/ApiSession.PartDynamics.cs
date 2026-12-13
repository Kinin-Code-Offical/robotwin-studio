using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d5-6] A part's dynamic analysis through the API, on the part draft (model.new / model.open): part.frequency_response
    /// gives its steady swing under a load that goes back and forth at each frequency of a sweep (a motor's vibration, a
    /// resonance), part.transient its motion from rest under a load that changes in time (a knock, a load put on suddenly).
    /// Both set the part up as the Part page's study does: the material, the faces held, the loaded faces and the load, the
    /// mesh; faces by their index or by a side of the part ("-z": the faces looking down at its bottom). The read point is
    /// the mesh node nearest <c>probe</c> (mm), by default the loaded faces' middle.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartDynamicsMethods()
        {
            Add("part.frequency_response", "{object?, fixed, load?, force?[x,y,z] N, loads?: [as part.stress], material?, damping?=0.02, from?, to?, points?=120, log?=true, modes?=8, probe?[x,y,z] mm, element_size?} → {natural_frequencies, frequencies, amplitude{x,y,z} mm, magnitude mm, phase °, static mm, peak{frequency, amplitude}}", p =>
            {
                var (dyn, node, axis) = PartSetup(p);
                var f = dyn.Modes.Frequencies.Where(x => x > 1e-6).ToList();
                double f1 = f.Count > 0 ? f[0] : 100;
                double from = J.Num(p, "from") ?? f1 / 10, to = J.Num(p, "to") ?? (f.Count > 0 ? f[f.Count - 1] * 1.5 : f1 * 10);
                if (!(from > 0) || !(to > from)) throw ApiException.BadParam("to", "the sweep's ends: 0 < from < to (Hz)");
                int n = Math.Max(2, Math.Min(2000, J.Int(p, "points") ?? 120));
                bool log = J.Bool(p, "log", true);
                var freqs = Enumerable.Range(0, n).Select(i => log ? from * Math.Pow(to / from, (double)i / (n - 1)) : from + (to - from) * i / (n - 1)).ToArray();
                double zeta = Damping(p);
                var dofs = new[] { 3 * node, 3 * node + 1, 3 * node + 2 };
                var r = dyn.Model.FrequencyResponse(dyn.Modes, dyn.Force, freqs, zeta, dofs, dyn.Static);
                var amp = new double[3][];
                for (int a = 0; a < 3; a++) amp[a] = Enumerable.Range(0, n).Select(i => r.Amplitude(i, a) * 1000).ToArray();
                var mag = Enumerable.Range(0, n).Select(i => Math.Sqrt(amp[0][i] * amp[0][i] + amp[1][i] * amp[1][i] + amp[2][i] * amp[2][i])).ToArray();
                var phase = Enumerable.Range(0, n).Select(i => r.Response[i, axis].Phase * 180 / Math.PI).ToArray();
                int peak = Array.IndexOf(mag, mag.Max());
                return new JsonObject
                {
                    ["natural_frequencies"] = J.Arr(f), ["frequencies"] = J.Arr(freqs),
                    ["amplitude"] = new JsonObject { ["x"] = J.Arr(amp[0]), ["y"] = J.Arr(amp[1]), ["z"] = J.Arr(amp[2]) },
                    ["magnitude"] = J.Arr(mag), ["phase"] = J.Arr(phase), ["phase_axis"] = "xyz"[axis].ToString(),
                    ["static"] = StaticAt(dyn, node), ["damping"] = zeta,
                    ["peak"] = new JsonObject { ["frequency"] = freqs[peak], ["amplitude"] = mag[peak] },
                    ["probe"] = J.Arr(new[] { dyn.Mesh.Nodes[node].X * 1000, dyn.Mesh.Nodes[node].Y * 1000, dyn.Mesh.Nodes[node].Z * 1000 })
                };
            });
            Add("part.transient", "{object?, fixed, load?, force?[x,y,z] N, loads?: [as part.stress, each with history?], history?=step|impulse:s|sine:Hz|ramp:s|[[t, s]…], duration? s, step? s, damping?=0.02, modes?=8, probe?[x,y,z] mm, element_size?} → {natural_frequencies, time, displacement{x,y,z} mm, magnitude mm, static mm, peak{value, time}, dynamic_factor}", p =>
            {
                var (dyn, node, _) = PartSetup(p);
                var f = dyn.Modes.Frequencies.Where(x => x > 1e-6).ToList();
                double f1 = f.Count > 0 ? f[0] : 100, fMax = f.Count > 0 ? f[f.Count - 1] : f1;
                double duration = J.Num(p, "duration") ?? 5 / f1;
                double step = J.Num(p, "step") ?? 1 / (20 * fMax);
                if (!(duration > 0) || !(step > 0) || duration / step > 200000) throw ApiException.BadParam("step", "0 < step, duration / step ≤ 200 000");
                var history = History(J.Get(p, "history"));
                double zeta = Damping(p);
                var dofs = new[] { 3 * node, 3 * node + 1, 3 * node + 2 };
                // [fem-yukler] a load with a history of its own follows it, the others the call's
                var own = Items(p, "loads").Select(x => J.Get(x.Item, "history") is { } h ? History(h) : history).ToList();
                int before = (J.Get(p, "load") != null || J.Get(p, "force") != null) && own.Count > 0 ? 1 : 0;   // the single load goes first
                var r = own.All(h => ReferenceEquals(h, history)) ? dyn.Model.Transient(dyn.Modes, dyn.Force, history, duration, step, zeta, dofs, dyn.Static)
                    : dyn.Transient(k => k - before >= 0 && k - before < own.Count ? own[k - before] : history, duration, step, zeta, dofs);
                int steps = r.Steps;
                var d = new double[3][];
                for (int a = 0; a < 3; a++) d[a] = Enumerable.Range(0, steps).Select(i => r.Displacement[i, a] * 1000).ToArray();
                var mag = Enumerable.Range(0, steps).Select(i => Math.Sqrt(d[0][i] * d[0][i] + d[1][i] * d[1][i] + d[2][i] * d[2][i])).ToArray();
                int at = Array.IndexOf(mag, mag.Max());
                double stat = Math.Sqrt(Enumerable.Range(0, 3).Sum(a => dyn.Static[3 * node + a] * dyn.Static[3 * node + a])) * 1000;
                return new JsonObject
                {
                    ["natural_frequencies"] = J.Arr(f), ["time"] = J.Arr(Enumerable.Range(0, steps).Select(i => i * r.TimeStep)),
                    ["displacement"] = new JsonObject { ["x"] = J.Arr(d[0]), ["y"] = J.Arr(d[1]), ["z"] = J.Arr(d[2]) },
                    ["magnitude"] = J.Arr(mag), ["static"] = StaticAt(dyn, node), ["damping"] = zeta,
                    ["peak"] = new JsonObject { ["value"] = mag[at], ["time"] = at * r.TimeStep },
                    ["dynamic_factor"] = stat > 0 ? mag[at] / stat : double.NaN,
                    ["probe"] = J.Arr(new[] { dyn.Mesh.Nodes[node].X * 1000, dyn.Mesh.Nodes[node].Y * 1000, dyn.Mesh.Nodes[node].Z * 1000 })
                };
            });
        }

        private static double Damping(JsonObject? p)
        {
            double z = J.Num(p, "damping") ?? 0.02;
            if (!(z >= 0) || z >= 1) throw ApiException.BadParam("damping", "a damping ratio ζ: 0 ≤ ζ < 1 (0.02 for a printed or metal part)");
            return z;
        }

        private static JsonArray StaticAt(PartDynamics dyn, int node) =>
            J.Arr(new[] { dyn.Static[3 * node] * 1000, dyn.Static[3 * node + 1] * 1000, dyn.Static[3 * node + 2] * 1000 });

        /// <summary>The load's course in time (its scale, 1 the full load): step, impulse:s, sine:Hz, ramp:s, or [[t, s]…] (straight between).</summary>
        private static Func<double, double> History(JsonNode? h)
        {
            if (h == null) return _ => 1;
            if (h is JsonArray table)
            {
                var pts = table.Select((row, i) => row is JsonArray { Count: 2 } r2 ? ((double)r2[0]!, (double)r2[1]!) : throw ApiException.BadParam("history", $"row {i}: expected [t, scale]"))
                    .OrderBy(x => x.Item1).ToArray();
                if (pts.Length == 0) throw ApiException.BadParam("history", "an empty table");
                return t =>
                {
                    if (t <= pts[0].Item1) return pts[0].Item2;
                    for (int i = 1; i < pts.Length; i++)
                        if (t <= pts[i].Item1) return pts[i - 1].Item2 + (pts[i].Item2 - pts[i - 1].Item2) * (t - pts[i - 1].Item1) / Math.Max(1e-15, pts[i].Item1 - pts[i - 1].Item1);
                    return pts[pts.Length - 1].Item2;
                };
            }

            string s = h.GetValue<string>().Trim().ToLowerInvariant();
            string[] parts = s.Split(':');
            double Arg(double fallback) => parts.Length > 1 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 ? v : fallback;
            switch (parts[0])
            {
                case "step": return _ => 1;
                case "impulse":
                {
                    double w = Arg(0.001);
                    return t => t <= w ? 1 : 0;
                }

                case "sine":
                {
                    double f = Arg(10);
                    return t => Math.Sin(2 * Math.PI * f * t);
                }

                case "ramp":
                {
                    double r = Arg(0.01);
                    return t => Math.Min(1, t / r);
                }

                default: throw ApiException.BadParam("history", "step, impulse:<s>, sine:<Hz>, ramp:<s> or a table [[t, scale]…]");
            }
        }

        /// <summary>The study the parameters describe, made ready (PartStudyRunner.Dynamics), and the read node and the load's main axis.</summary>
        private (PartDynamics Dyn, int Node, int Axis) PartSetup(JsonObject? p)
        {
            var doc = ModelDraft;
            var o = J.Str(p, "object") is { } key ? FindModelObject(doc, key)
                : doc.Objects.FirstOrDefault(x => !x.IsReference) ?? throw ApiException.BadParam("object", "the draft has no part");
            var mesh = doc.WorldMesh(o);
            if (mesh.IsEmpty) throw ApiException.BadParam("object", "the part has no solid");
            var fixedFaces = Faces(mesh, J.Get(p, "fixed"), "fixed");
            var study = new PartStudy
            {
                Material = MaterialOf(p) ?? (string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material),
                ElementSize = J.Num(p, "element_size") ?? 0
            };
            study.Fixtures.Add(new StudyFixture { Faces = fixedFaces });
            study.Loads.AddRange(LoadsOf(p, mesh, "history"));   // [fem-yukler] any kinds, as part.stress takes them
            if (study.Loads.Count == 0 || J.Get(p, "load") != null || J.Get(p, "force") != null)
            {
                var loadFaces = Faces(mesh, J.Get(p, "load"), "load");
                var force = Point(p!, "force") ?? throw ApiException.BadParam("force", "the load: [x, y, z] N");
                if (force.Length <= 0) throw ApiException.BadParam("force", "a load that is not zero");
                var dir = force.Normalized();
                study.Loads.Insert(0, new StudyLoad { Faces = loadFaces, Kind = StudyLoad.Force, Magnitude = force.Length, X = dir.X, Y = dir.Y, Z = dir.Z });
            }

            PartDynamics dyn;
            try
            {
                dyn = PartStudyRunner.Dynamics(mesh, study, Math.Max(1, Math.Min(40, J.Int(p, "modes") ?? 8)));
            }
            catch (InvalidOperationException ex)
            {
                throw ApiException.BadParam("fixed", ex.Message);
            }

            // the read point: the one given, the loaded faces' middle, or (loads through the whole part) where it gives most
            var faces = study.Loads.SelectMany(l => l.Faces).ToList();
            int node;
            if (Point(p!, "probe") is { } probe) node = dyn.NearestNode(probe * 0.001);
            else if (faces.Count > 0) node = dyn.NearestNode(faces.Select(mesh.FaceCenter).Aggregate(Vec3.Zero, (a, b) => a + b) * (0.001 / faces.Count));
            else node = Enumerable.Range(0, dyn.Mesh.Nodes.Count).OrderByDescending(i => StaticSize(dyn, i)).First();
            // a force's own axis; for the others the one the part gives most along there
            var along = study.Loads.All(l => l.Kind == StudyLoad.Force) ? study.Loads.Aggregate(Vec3.Zero, (s, l) => s + new Vec3(l.X, l.Y, l.Z) * l.Magnitude)
                : new Vec3(dyn.Static[3 * node], dyn.Static[3 * node + 1], dyn.Static[3 * node + 2]);
            double ax = Math.Abs(along.X), ay = Math.Abs(along.Y), az = Math.Abs(along.Z);
            return (dyn, node, ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2);
        }

        private static double StaticSize(PartDynamics dyn, int node) => Math.Sqrt(Enumerable.Range(0, 3).Sum(a => dyn.Static[3 * node + a] * dyn.Static[3 * node + a]));

        /// <summary>Faces by index ([3, 4]) or by a side of the part ("-z": the faces looking down at the bottom, "+x" …).</summary>
        private static List<int> Faces(PolyMesh mesh, JsonNode? node, string name)
        {
            if (node is JsonArray list)
            {
                var faces = list.Select(x => (int)x!).ToList();
                if (faces.Count == 0 || faces.Any(f => f < 0 || f >= mesh.Faces.Count)) throw ApiException.BadParam(name, $"face indices 0 … {mesh.Faces.Count - 1}");
                return faces;
            }

            string side = node?.GetValue<string>()?.Trim().ToLowerInvariant() ?? throw ApiException.BadParam(name, "faces: [indices] or a side (\"-x\", \"+x\", \"-y\", \"+y\", \"-z\", \"+z\")");
            if (side.Length != 2 || (side[0] != '-' && side[0] != '+') || "xyz".IndexOf(side[1]) < 0) throw ApiException.BadParam(name, "a side: -x, +x, -y, +y, -z or +z");
            int axis = "xyz".IndexOf(side[1]);
            double sign = side[0] == '-' ? -1 : 1;
            double Along(Vec3 v) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
            var b = mesh.Bounds;
            double edge = sign < 0 ? Along(b.Min) : Along(b.Max), size = Math.Max(1e-9, Along(b.Max) - Along(b.Min));
            var found = Enumerable.Range(0, mesh.Faces.Count)
                .Where(f => Along(mesh.FaceNormal(f)) * sign > 0.95 && Math.Abs(Along(mesh.FaceCenter(f)) - edge) <= 0.01 * size).ToList();
            if (found.Count == 0) throw ApiException.BadParam(name, $"no face of the part looks {side} at its edge");
            return found;
        }
    }
}
