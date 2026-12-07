using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sunme] A part's creep through the API (docs/gelistirici/tasarim/sunme-calismasi.md): part.creep holds the load on the
    /// part draft for a number of hours under a Norton–Bailey law given in the call (A for MPa and hours by default, or SI),
    /// set up as part.transient's (the material, the faces held, the loaded faces, the mesh), and gives the read point's
    /// displacement, stress and creep strain at each moment, the part's largest of each, and if asked one moment's field.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartCreepMethods()
        {
            Add("part.creep", "{object?, fixed, load, force[x,y,z] N, material?, element_size?, A, n, m?=0, units?=MPa-h|SI, q? kJ/mol, reference_c?, celsius?=20, hours, frames?=20, load_history?: [[h, factor]…], temperatures?: [{faces, celsius}], creep_fatigue?: {lmp: [[stress_mpa, lmp]…], lmp_c?=20, cycles, at?[x,y,z] mm (else the worst point)}, probe?[x,y,z] mm, field?=displacement|stress|creep_strain, at? h} → {times h, probe mm, displacement mm, stress MPa, creep_strain, max{displacement, stress, creep_strain}, notes, field?{name, at, nodes mm, values}}", p =>
            {
                var doc = ModelDraft;
                var o = J.Str(p, "object") is { } key ? FindModelObject(doc, key)
                    : doc.Objects.FirstOrDefault(x => !x.IsReference) ?? throw ApiException.BadParam("object", "the draft has no part");
                var mesh = doc.WorldMesh(o);
                if (mesh.IsEmpty) throw ApiException.BadParam("object", "the part has no solid");
                var fixedFaces = Faces(mesh, J.Get(p, "fixed"), "fixed");
                var loadFaces = Faces(mesh, J.Get(p, "load"), "load");
                var force = Point(p!, "force") ?? throw ApiException.BadParam("force", "the load: [x, y, z] N");
                if (force.Length <= 0) throw ApiException.BadParam("force", "a load that is not zero");

                var law = CreepLawOf(p);
                var study = new PartStudy
                {
                    Kind = PartStudy.Creep,
                    Material = MaterialOf(p) ?? (string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material),
                    ElementSize = J.Num(p, "element_size") ?? 0,
                    CreepLaw = law
                };
                study.Fixtures.Add(new StudyFixture { Faces = fixedFaces });
                var dir = force.Normalized();
                study.Loads.Add(new StudyLoad { Faces = loadFaces, Kind = StudyLoad.Force, Magnitude = force.Length, X = dir.X, Y = dir.Y, Z = dir.Z });
                // [sunme] the load over time, and a temperature field from faces held at temperatures
                if (J.Get(p, "load_history") is { } hist)
                {
                    if (!(hist is JsonArray rows)) throw ApiException.BadParam("load_history", "[[hours, factor]…]");
                    law.LoadHistory = new System.Collections.Generic.List<StudyLoadStep>();
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (!(rows[i] is JsonArray row) || row.Count != 2 || !(row[0] is JsonValue hv && hv.TryGetValue(out double h)) || !(row[1] is JsonValue kv && kv.TryGetValue(out double k)) || !(h >= 0) || !double.IsFinite(k))
                            throw ApiException.BadParam("load_history[" + i + "]", "[hours ≥ 0, factor]");
                        law.LoadHistory.Add(new StudyLoadStep(h, k));
                    }
                }

                if (J.Get(p, "temperatures") is { } temps)
                {
                    if (!(temps is JsonArray list)) throw ApiException.BadParam("temperatures", "[{faces, celsius}]");
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (!(list[i] is JsonObject t)) throw ApiException.BadParam("temperatures[" + i + "]", "{faces, celsius}");
                        study.Temperatures.Add(new StudyTemperature
                        {
                            Faces = Faces(mesh, J.Get(t, "faces"), "temperatures[" + i + "].faces"),
                            Celsius = J.Num(t, "celsius", -StudyCreep.ZeroCelsius + 1e-6, 5000) ?? throw ApiException.BadParam("temperatures[" + i + "].celsius", "°C")
                        });
                    }

                    study.StressFreeTemperature = law.Celsius;
                }

                var check = PartStudyRunner.Check(mesh, study);
                if (!check.Ready) throw ApiException.BadParam("fixed", check.Errors[0]);
                var r = PartStudyRunner.Run(mesh, study);

                // the read point: the one given, or the loaded faces' middle
                var probe = (Point(p!, "probe") ?? loadFaces.Select(mesh.FaceCenter).Aggregate(Vec3.Zero, (a, b) => a + b) * (1.0 / loadFaces.Count)) * 0.001;
                int node = Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - probe).Length).First();
                int frames = r.CreepTimes.Length;
                var result = new JsonObject
                {
                    ["times"] = J.Arr(r.CreepTimes.Select(t => t / 3600)),
                    ["probe"] = J.Arr(new[] { r.Nodes[node].X * 1000, r.Nodes[node].Y * 1000, r.Nodes[node].Z * 1000 }),
                    ["displacement"] = J.Arr(r.DisplacementHistory(node).Select(u => u * 1000)),
                    ["stress"] = J.Arr(r.StressHistory(node).Select(s => s / 1e6)),
                    ["creep_strain"] = J.Arr(r.CreepStrainHistory(node)),
                    ["max"] = new JsonObject
                    {
                        ["displacement"] = J.Arr(Enumerable.Range(0, frames).Select(k => Enumerable.Range(0, r.Nodes.Length).Max(i => r.CreepDisplacementAt(k, i)) * 1000)),
                        ["stress"] = J.Arr(r.CreepVonMises.Select(v => v.Max() / 1e6)),
                        ["creep_strain"] = J.Arr(r.CreepStrain.Select(v => v.Max()))
                    },
                    ["material"] = r.Material,
                    ["notes"] = new JsonArray(r.Notes.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray())
                };
                if (J.Get(p, "creep_fatigue") is { } cf) result["creep_fatigue"] = CreepFatigue(cf, r, law, study.Material);

                if (J.Str(p, "field") is { } field)
                {
                    double at = J.Num(p, "at") ?? law.Hours;
                    int k = Enumerable.Range(0, frames).OrderBy(i => Math.Abs(r.CreepTimes[i] / 3600 - at)).First();
                    double[] values = field switch
                    {
                        "displacement" => Enumerable.Range(0, r.Nodes.Length).Select(i => r.CreepDisplacementAt(k, i) * 1000).ToArray(),
                        "stress" => r.CreepVonMises[k].Select(s => s / 1e6).ToArray(),
                        "creep_strain" => (double[])r.CreepStrain[k].Clone(),
                        _ => throw ApiException.BadParam("field", "displacement, stress or creep_strain")
                    };
                    result["field"] = new JsonObject
                    {
                        ["name"] = field,
                        ["at"] = r.CreepTimes[k] / 3600,
                        ["nodes"] = new JsonArray(r.Nodes.Select(n => (JsonNode?)J.Arr(new[] { n.X * 1000, n.Y * 1000, n.Z * 1000 })).ToArray()),
                        ["values"] = J.Arr(values)
                    };
                }

                return result;
            });
        }

        /// <summary>
        /// [sunme] Creep–fatigue damage by the linear sum (ASME III-NH): at every node the creep share Σ Δt/t_r over the
        /// study's moments, t_r from a Larson–Miller rupture curve given in the call (LMP = T·(C + log₁₀ t_r), T in K, t_r in
        /// hours; LMP against log σ between its points), and the fatigue share n/N_f for load cycles from nothing to the
        /// study's load (amplitude and mean σ/2, Goodman's line, the material's S-N line); the node where their sum is largest.
        /// </summary>
        private static JsonNode CreepFatigue(JsonNode node, PartStudyResult r, StudyCreep law, string material)
        {
            if (!(node is JsonObject cf)) throw ApiException.BadParam("creep_fatigue", "{lmp: [[stress_mpa, lmp]…], lmp_c?, cycles}");
            if (!(J.Get(cf, "lmp") is JsonArray rows) || rows.Count < 2) throw ApiException.BadParam("creep_fatigue.lmp", "at least two points [stress_mpa, lmp]");
            var curve = new System.Collections.Generic.List<(double LogS, double Lmp)>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (!(rows[i] is JsonArray row) || row.Count != 2 || !(row[0] is JsonValue sv && sv.TryGetValue(out double s)) || !(row[1] is JsonValue lv && lv.TryGetValue(out double lmp)) || !(s > 0) || !(lmp > 0))
                    throw ApiException.BadParam("creep_fatigue.lmp[" + i + "]", "[stress_mpa > 0, lmp > 0]");
                curve.Add((Math.Log10(s), lmp));
            }

            curve.Sort((a, b) => a.LogS.CompareTo(b.LogS));
            double c = J.Num(cf, "lmp_c", 1, 100) ?? 20;
            double cycles = J.Num(cf, "cycles", 0, 1e15) ?? throw ApiException.BadParam("creep_fatigue.cycles", "the load cycles in the time");
            double kelvin = law.Celsius + StudyCreep.ZeroCelsius;
            double Lmp(double mpa)
            {
                double x = Math.Log10(mpa);
                if (x <= curve[0].LogS) return curve[0].Lmp + (x - curve[0].LogS) * (curve[1].Lmp - curve[0].Lmp) / (curve[1].LogS - curve[0].LogS);
                for (int i = 1; i < curve.Count; i++)
                    if (x <= curve[i].LogS) return curve[i - 1].Lmp + (x - curve[i - 1].LogS) * (curve[i].Lmp - curve[i - 1].Lmp) / (curve[i].LogS - curve[i - 1].LogS);
                int n = curve.Count;
                return curve[n - 1].Lmp + (x - curve[n - 1].LogS) * (curve[n - 1].Lmp - curve[n - 2].Lmp) / (curve[n - 1].LogS - curve[n - 2].LogS);
            }

            double Rupture(double mpa) => mpa <= 0 ? double.PositiveInfinity : Math.Pow(10, Lmp(mpa) / kelvin - c);   // hours
            var mat = StructuralMaterial.For(material);
            int best = 0;
            double bestTotal = -1, bestCreep = 0, bestFatigue = 0;
            var times = r.CreepTimes;
            int only = Point(cf, "at") is { } at ? Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - at * 0.001).Length).First() : -1;
            for (int nd = 0; nd < r.Nodes.Length; nd++)
            {
                if (only >= 0 && nd != only) continue;
                double dc = 0, peak = 0;
                for (int k = 1; k < times.Length; k++)
                {
                    double s = 0.5 * (r.CreepVonMises[k - 1][nd] + r.CreepVonMises[k][nd]) / 1e6;
                    dc += (times[k] - times[k - 1]) / 3600 / Rupture(s);
                    peak = Math.Max(peak, Math.Max(r.CreepVonMises[k - 1][nd], r.CreepVonMises[k][nd]));
                }

                double amp = peak / 2, reversed = amp / Math.Max(1e-9, 1 - amp / mat.Ultimate);
                double nf = Fatigue.CyclesToFailure(mat, reversed);
                double df = double.IsInfinity(nf) ? 0 : cycles / nf;
                if (dc + df > bestTotal)
                {
                    bestTotal = dc + df;
                    best = nd;
                    bestCreep = dc;
                    bestFatigue = df;
                }
            }

            return new JsonObject
            {
                ["creep"] = J.N(bestCreep), ["fatigue"] = J.N(bestFatigue), ["total"] = J.N(bestTotal), ["holds"] = bestTotal <= 1,
                ["point"] = J.Arr(new[] { r.Nodes[best].X * 1000, r.Nodes[best].Y * 1000, r.Nodes[best].Z * 1000 })
            };
        }

        /// <summary>The call's creep law and time, each value checked with what it should be.</summary>
        private static StudyCreep CreepLawOf(JsonObject? p)
        {
            double a = J.Num(p, "A") ?? throw ApiException.BadParam("A", "the creep law's coefficient A (> 0)");
            double n = J.Num(p, "n") ?? throw ApiException.BadParam("n", "the creep law's stress exponent n (≥ 1)");
            double m = J.Num(p, "m") ?? 0;
            string units = J.Str(p, "units") ?? "MPa-h";
            if (!(a > 0) || !double.IsFinite(a)) throw ApiException.BadParam("A", "a coefficient above 0");
            if (!(n >= 1) || !double.IsFinite(n)) throw ApiException.BadParam("n", "a stress exponent of 1 or more");
            if (!(m > -1 && m <= 0)) throw ApiException.BadParam("m", "a time exponent with −1 < m ≤ 0");
            if (units != "MPa-h" && units != "SI") throw ApiException.BadParam("units", "MPa-h (A for MPa and hours) or SI (A for Pa and seconds)");
            double q = J.Num(p, "q") ?? 0;
            double? reference = J.Num(p, "reference_c");
            if (!(q >= 0) || !double.IsFinite(q)) throw ApiException.BadParam("q", "an activation energy of 0 or more (kJ/mol)");
            if (q > 0 && reference == null) throw ApiException.BadParam("reference_c", "the temperature A was measured at (°C), needed with q");
            double celsius = J.Num(p, "celsius") ?? 20;
            if (!(celsius > -StudyCreep.ZeroCelsius) || !double.IsFinite(celsius)) throw ApiException.BadParam("celsius", "a temperature above −273.15 °C");
            double hours = J.Num(p, "hours") ?? throw ApiException.BadParam("hours", "how long the load is held (h)");
            if (!(hours > 0) || !double.IsFinite(hours)) throw ApiException.BadParam("hours", "a duration above 0 (h)");
            int frames = J.Int(p, "frames") ?? 20;
            if (frames < 1 || frames > 200) throw ApiException.BadParam("frames", "1 … 200 moments");
            return new StudyCreep
            {
                A = units == "SI" ? a : StudyCreep.FromMegapascalHours(a, n, m), N = n, M = m,
                ActivationEnergy = q * 1000, ReferenceCelsius = reference, Celsius = celsius, Hours = hours, Frames = frames
            };
        }
    }
}
