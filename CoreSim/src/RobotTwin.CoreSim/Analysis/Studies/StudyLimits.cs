using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>[fem-yukler] How far one of a study's loads can go, the others as they are, before the part yields somewhere.</summary>
    public sealed class StudyLimit
    {
        /// <summary>The load's place in the study.</summary>
        public int Load { get; set; }

        public string Kind { get; set; } = string.Empty;

        /// <summary>The load times this brings the lowest safety factor to 1; 0: the other loads yield the part by themselves; ∞: it does not strain it.</summary>
        public double Factor { get; set; } = double.PositiveInfinity;

        /// <summary>The load's size there, in its own unit (<see cref="StudyLoad.Magnitude"/>; a spin's stress grows with its speed's square).</summary>
        public double Magnitude { get; set; } = double.PositiveInfinity;
    }

    public static partial class PartStudyRunner
    {
        /// <summary>
        /// The smallest factor λ ≥ 0 at which the stress <paramref name="held"/> + λ·<paramref name="grown"/> (6 a node) reaches
        /// a node's yield: von Mises' square is a quadratic in λ at each node, A + 2Bλ + Cλ², its root solved for, no search.
        /// </summary>
        private static double YieldFactor(double[]? held, double[] grown, double[] yield)
        {
            double best = double.PositiveInfinity;
            var h = new double[6];
            for (int n = 0; n < yield.Length; n++)
            {
                double y = yield[n];
                if (!(y > 0) || double.IsInfinity(y)) continue;
                if (held != null) Array.Copy(held, 6 * n, h, 0, 6);
                double a = Product(h, 0, h, 0), b = Product(h, 0, grown, 6 * n), c = Product(grown, 6 * n, grown, 6 * n), room = a - y * y;
                if (room >= 0) return 0;
                if (!(c > 1e-24 * y * y)) continue;
                best = Math.Min(best, (-b + Math.Sqrt(Math.Max(0, b * b - c * room))) / c);
            }

            return best;
        }

        /// <summary>[katman-calisma] The same at which the part's layers or its grain come apart.</summary>
        private static double SplitFactor(double[]? held, double[] grown, double[] strength, WeakPlanes? weak)
        {
            double best = double.PositiveInfinity;
            for (int n = 0; weak != null && n < strength.Length; n++)
                if (!double.IsInfinity(strength[n])) best = Math.Min(best, weak.Factor(held, grown, 6 * n, strength[n]));
            return best;
        }

        /// <summary>[gevrek-olcut] The same at which a material that does not flow breaks.</summary>
        private static double BreakFactor(double[]? held, double[] grown, double[] pulled, double[] pressed)
        {
            double best = double.PositiveInfinity;
            for (int n = 0; n < pulled.Length; n++)
                if (!double.IsInfinity(pulled[n])) best = new BrittleStrength(pulled[n], pressed[n]).Factor(held, grown, 6 * n, best);
            return best;
        }

        /// <summary>Von Mises' bilinear form: of a stress with itself, its von Mises stress squared.</summary>
        private static double Product(double[] s, int i, double[] t, int j)
        {
            double sx = s[i] - s[i + 1], sy = s[i + 1] - s[i + 2], sz = s[i + 2] - s[i], tx = t[j] - t[j + 1], ty = t[j + 1] - t[j + 2], tz = t[j + 2] - t[j];
            return 0.5 * (sx * tx + sy * ty + sz * tz) + 3 * (s[i + 3] * t[j + 3] + s[i + 4] * t[j + 4] + s[i + 5] * t[j + 5]);
        }

        /// <summary>
        /// [fem-yukler] The factor on every load together and on each alone that brings the lowest safety factor to 1. The part is
        /// linear, so each load's stress is solved once and the factor follows; what the part strains itself with (its
        /// temperatures) is not factored.
        /// </summary>
        private static void Limits(PartStudy study, ElasticModel model, FemLoadCase loads, StudyCombination? combination, FemSolution solution, PartStudyResult result, CancellationToken cancel)
        {
            var parts = Enumerable.Range(0, study.Loads.Count).Select(k => (Load: k, Factor: combination?.Of(study.Loads[k].Case) ?? 1)).Where(x => x.Factor != 0).ToList();
            if (parts.Count > 2) model.PrepareDirect(study.Free, cancel);
            double[]? own = study.Temperatures.Count > 0 ? model.Solve(new FemLoadCase { InertiaRelief = study.Free }, cancel).Stress : null;   // its own strain's, no load on
            double[] Less(double[] s, double[]? t) => t == null ? s : s.Select((v, i) => v - t[i]).ToArray();
            result.LimitFactor = GivesAt(own, Less(solution.Stress, own));
            double GivesAt(double[]? held, double[] grown) => Math.Min(Math.Min(YieldFactor(held, grown, solution.YieldAt), SplitFactor(held, grown, solution.PartsAt, study.Weak)),
                BreakFactor(held, grown, solution.BreaksAt, solution.CrushesAt));
            foreach (var (k, factor) in parts)
            {
                cancel.ThrowIfCancellationRequested();
                double[] mine;
                if (parts.Count == 1 && !study.Gravity) mine = Less(solution.Stress, own);
                else
                {
                    var lc = new FemLoadCase { InertiaRelief = study.Free };
                    lc.Include(loads.Parts[k], factor);
                    mine = Less(model.Solve(lc, cancel).Stress, own);
                }

                double most = GivesAt(Less(solution.Stress, mine), mine);
                var l = study.Loads[k];
                result.Limits.Add(new StudyLimit { Load = k, Kind = l.Kind, Factor = most, Magnitude = l.Magnitude * (l.Kind == StudyLoad.Spin ? Math.Sqrt(most) : most) });
            }
        }

        /// <summary>
        /// [fem-yukler] How the part can still move as a whole where it is held: its six rigid motions against the places its
        /// faces are held at (the faces' corners, along the axes held). null when it cannot; else the axis it turns about
        /// ("X", "Y", "Z", or "" for one askew). A shift left free is told apart by <see cref="Check"/>.
        /// </summary>
        private static string? Turns(PolyMesh part, PartStudy study)
        {
            var b = part.Bounds;
            var middle = (b.Min + b.Max) / 2;
            double size = Math.Max(1e-9, (b.Max - b.Min).Length / 2);
            var gram = new double[6, 6];
            void Hold(IEnumerable<int> faces, bool x, bool y, bool z)
            {
                foreach (int f in faces.Distinct().Where(f => f >= 0 && f < part.Faces.Count))
                    foreach (var v in part.FacePoints(f))
                    {
                        var p = (v - middle) / size;
                        foreach (var (on, axis) in new[] { (x, Vec3.UnitX), (y, Vec3.UnitY), (z, Vec3.UnitZ) })
                        {
                            if (!on) continue;
                            var r = p.Cross(axis);   // a turn θ shifts the place by θ × p: along the axis, θ · (p × axis)
                            var row = new[] { axis.X, axis.Y, axis.Z, r.X, r.Y, r.Z };
                            for (int i = 0; i < 6; i++)
                                for (int j = 0; j < 6; j++) gram[i, j] += row[i] * row[j];
                        }
                    }
            }

            foreach (var f in study.Fixtures) Hold(f.Faces, f.X, f.Y, f.Z);
            foreach (var u in study.Supports.Where(u => u.Stiffness > 0)) Hold(u.Faces, u.Axis is "" or "x", u.Axis is "" or "y", u.Axis is "" or "z");
            var (values, vectors) = NaturalModes.Jacobi(gram);
            double top = values.Max();
            if (!(top > 0)) return null;
            int low = Array.IndexOf(values, values.Min());
            if (values[low] > 1e-6 * top) return null;
            var turn = new Vec3(vectors[3, low], vectors[4, low], vectors[5, low]);
            if (turn.Length < 1e-3) return null;
            turn = turn.Normalized();
            return Math.Abs(turn.X) > 0.999 ? "X" : Math.Abs(turn.Y) > 0.999 ? "Y" : Math.Abs(turn.Z) > 0.999 ? "Z" : string.Empty;
        }

        /// <summary>[fem-yukler] Conditions on one face that do not go together: what is wrong with them, and what has no effect.</summary>
        private static void Contradictions(PolyMesh part, PartStudy study, StudyCheck c)
        {
            // which axes each face is held along
            var held = new Dictionary<int, (bool X, bool Y, bool Z)>();
            foreach (var f in study.Fixtures)
                foreach (int face in f.Faces.Distinct())
                {
                    var now = held.TryGetValue(face, out var h) ? h : (false, false, false);
                    held[face] = (now.Item1 || f.X, now.Item2 || f.Y, now.Item3 || f.Z);
                }

            // a load along axes its face is held along goes straight into the hold
            bool Straight(StudyLoad l, int face)
            {
                if (l.Kind == StudyLoad.Bolt || !held.TryGetValue(face, out var h)) return false;
                if (l.Kind == StudyLoad.Torque) return h.X && h.Y && h.Z;
                var d = l.Kind == StudyLoad.Pressure && face >= 0 && face < part.Faces.Count ? part.FaceNormal(face) : l.Direction;
                return (Math.Abs(d.X) < 1e-6 || h.X) && (Math.Abs(d.Y) < 1e-6 || h.Y) && (Math.Abs(d.Z) < 1e-6 || h.Z);
            }

            var loaded = study.Loads.Where(l => l.Faces.Count > 0).Select(l => (All: l.Faces.All(f => Straight(l, f)), Some: l.Faces.Any(f => Straight(l, f)))).ToList();
            if (loaded.Any(l => l.All)) c.Warnings.Add("Bir yük yalnız sabit yüzeylerde: doğrudan mesnede gider, gerilme oluşturmaz.");
            if (loaded.Any(l => l.Some && !l.All)) c.Warnings.Add("Bir yükün bazı yüzeyleri sabit: onlara düşen payı doğrudan mesnede gider.");
            if (study.Supports.Any(u => u.Faces.Count > 0 && u.Faces.All(f => held.TryGetValue(f, out var h) && (u.Axis is not ("" or "x") || h.X) && (u.Axis is not ("" or "y") || h.Y) && (u.Axis is not ("" or "z") || h.Z))))
                c.Warnings.Add("Bir esnek mesnet sabit yüzeylerde: etkisi yok.");
            var temperatures = study.Temperatures.SelectMany(t => t.Faces.Distinct().Select(f => (Face: f, t.Celsius))).GroupBy(t => t.Face);
            if (temperatures.Any(g => g.Select(t => t.Celsius).Distinct().Count() > 1)) c.Errors.Add("Bir yüze iki ayrı sıcaklık verilmiş.");
            var pressures = study.Loads.Where(l => l.Kind == StudyLoad.Pressure).SelectMany(l => l.Faces.Distinct().Select(f => (f, study.LoadCases ? l.Case : string.Empty))).GroupBy(x => x);
            if (pressures.Any(g => g.Count() > 1)) c.Warnings.Add("Bir yüzde iki basınç var: toplanırlar.");
        }
    }
}
