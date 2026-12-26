using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Jobs
{
    /// <summary>
    /// [yorulma-cevrim] A part's fatigue from every moment of the run, not from the few its stress is drawn at: thirty moments of two
    /// seconds do not see a shaft's fifty turns a second. The stress is linear in the loads and the loads of a whole run are made of
    /// a few, so those few are solved and every moment is put together from them at every node.
    /// </summary>
    public static partial class StressJob
    {
        /// <summary>A blow whose hardest moment is solved: the loads it found the part with, and what it adds then.</summary>
        private sealed class HardBlow
        {
            public HardBlow(LoadSample calm, LoadSample loads, FemLoadCase? more, SwingLoad? swing, double size)
            {
                Calm = calm;
                Loads = loads;
                More = more;
                Swing = swing;
                Size = size;
            }

            public readonly LoadSample Calm, Loads;
            public readonly FemLoadCase? More;
            public readonly SwingLoad? Swing;
            public readonly double Size;   // its rigid pushes (N): what another like it is measured by
        }

        private static double BlowSize(LoadSample ls)
        {
            double size = 0;
            foreach (var b in ls.Blows) size += b.Force.Length;
            return size;
        }

        /// <summary>A moment of the run: its loads, and where something struck the part, what that adds as a share of a blow that is solved.</summary>
        private readonly struct Moment
        {
            public Moment(LoadSample loads, bool between = false, HardBlow? blow = null, double share = 0)
            {
                Loads = loads;
                Between = between;
                Blow = blow;
                Share = share;
            }

            public readonly LoadSample Loads;
            public readonly bool Between;   // put in between two samples: a turn seen at more of its places
            public readonly HardBlow? Blow;
            public readonly double Share;

            public double[] VectorOn(ElasticModel em, bool relief, double[]? into)
            {
                var f = em.LoadVector(CaseOf(Loads, relief, joints: true), out _, out _, into);
                if (Blow == null) return f;
                var lc = CaseOf(Blow.Loads, relief, joints: true);
                if (Blow.More != null) lc.Include(Blow.More);
                lc.Swing = Blow.Swing;
                double[] hard = em.LoadVector(lc, out _, out _), calm = em.LoadVector(CaseOf(Blow.Calm, relief, joints: true), out _, out _);
                for (int d = 0; d < f.Length; d++) f[d] += Share * (hard[d] - calm[d]);
                return f;
            }
        }

        /// <summary>Moments a turn of a part that spins, and the most put between the samples (past it every few samples' turns stand for all).</summary>
        private const int MomentsATurn = 16, MostBetween = 8000, MostBetweenInABeam = 60000;

        /// <summary>How near a moment's loads are put together from the few solved (a share of their size), and the most that are.</summary>
        private const double NearLoads = 3e-3;

        private const int MostSolved = 100, MostSolvedSlowly = 40;

        /// <summary>A run that would wear a part by less than this, were every moment a full reversal of twice its largest stress, does not wear it: what its drawn moments say is enough.</summary>
        private const double Idle = 1e-8;

        /// <summary>
        /// The run's moments: each sample (from the first step on: before it nothing has pushed yet), and between two of a part that spins,
        /// what the world pushes it with turning round it. Its bearing's push at 50 turns a second, read 200 times a second, is four points
        /// of a circle. Where those would be more than <paramref name="most"/>, they are put between every <c>Every</c>-th two only.
        /// </summary>
        private static (List<Moment> Moments, int Every) MomentsOf(IReadOnlyList<LoadSample> loads, IReadOnlyDictionary<int, HardBlow> struck, int most)
        {
            int first = Math.Min(1, loads.Count - 1);
            int Between(int i)
            {
                if (i + 1 >= loads.Count) return 0;
                double dt = loads[i + 1].Time - loads[i].Time, spin = (loads[i].Omega.Length + loads[i + 1].Omega.Length) / 2;
                return dt > 0 ? Math.Max(0, (int)Math.Ceiling(spin * dt / (2 * Math.PI) * MomentsATurn) - 1) : 0;
            }

            long all = 0;
            var way = Vec3.Zero;
            for (int i = first; i < loads.Count; i++)
            {
                all += Between(i);
                if (i + 1 < loads.Count) way += loads[i].Omega * (loads[i + 1].Time - loads[i].Time);
            }

            int every = (int)Math.Min(int.MaxValue, (all + most - 1) / most);
            if (every < 1) every = 1;
            // a part that goes round and round (a wheel, a shaft) is looked at where it stands a sixteenth of a turn on: a tyre's contact is
            // then in as many places, and a run's loads are made of few
            var axis = way.Length > 2 * Math.PI ? way.Normalized() : Vec3.Zero;
            LoadSample Seen(LoadSample ls) => axis.LengthSquared > 0 && ls.Omega.Length > 1 && Math.Abs(ls.Omega.Normalized().Dot(axis)) > 0.99 ? OnTheSixteenth(ls, axis) : ls;
            var moments = new List<Moment>();
            for (int i = first; i < loads.Count; i++)
            {
                var ls = loads[i];
                if (ls.Struck)
                {
                    var calm = new Moment(Seen(ls.After(0, _ => 0)));
                    moments.Add(calm);
                    // one that is not solved, as much of the one nearest to it in size as it is: a part that gives way gives way to both
                    double size = BlowSize(ls);
                    if (!struck.TryGetValue(i, out var hard))
                        foreach (var its in struck.Values)
                            if (its.Size > 0 && (hard == null || Math.Abs(Math.Log(its.Size / size)) < Math.Abs(Math.Log(hard.Size / size)))) hard = its;
                    moments.Add(hard != null && size > 0 ? new Moment(calm.Loads, false, hard, size / hard.Size) : new Moment(ls));
                    moments.Add(calm);
                }
                else moments.Add(new Moment(Seen(ls)));

                int between = (i - first) % every == 0 ? Between(i) : 0;
                if (between == 0) continue;
                var next = loads[i + 1];
                var from = ls.Struck ? ls.After(0, _ => 0) : ls;
                var to = next.Struck ? next.After(0, _ => 0) : next;
                for (int s = 1; s <= between; s++) moments.Add(new Moment(Seen(StressJob.Between(from, to, s / (between + 1.0), next.Time - ls.Time)), true));
            }

            return (moments, every);
        }

        /// <summary>These loads a moment earlier or later, when what presses on the turning part (or its weight) is at the nearest sixteenth of a turn.</summary>
        private static LoadSample OnTheSixteenth(LoadSample ls, Vec3 axis)
        {
            Vec3 mark = Vec3.Zero;
            double most = 0;
            for (int k = 0; k < ls.Loads.Count; k++)
            {
                var (p, f, kind) = ls.Loads[k];
                if (kind != LoadSample.KindContact || k < ls.TouchOf.Count && ls.TouchOf[k] < 0 || !(f.Length > most)) continue;
                (most, mark) = (f.Length, p);
            }

            if (most == 0)
                foreach (var (_, f, kind) in ls.Loads)
                    if (kind == LoadSample.KindJoint && f.Length > most) (most, mark) = (f.Length, f);
            mark -= axis * mark.Dot(axis);
            if (!(mark.Length > 1e-9)) return ls;
            var x = axis.AnyPerpendicular().Normalized();
            var y = axis.Cross(x);
            double angle = Math.Atan2(mark.Dot(y), mark.Dot(x)), step = 2 * Math.PI / MomentsATurn, off = Math.Round(angle / step) * step - angle;
            double c = Math.Cos(off), s = Math.Sin(off);
            Vec3 Turned(Vec3 v) => v * c + axis.Cross(v) * s + axis * (axis.Dot(v) * (1 - c));
            var at = new LoadSample
            {
                Time = ls.Time, Mass = ls.Mass, Fixed = ls.Fixed, Gravity = Turned(ls.Gravity), Omega = ls.Omega, Acceleration = Turned(ls.Acceleration), AngularAcceleration = ls.AngularAcceleration
            };
            foreach (var (p, f, kind) in ls.Loads) at.Loads.Add((kind == LoadSample.KindJoint || kind == LoadSample.KindJointTorque ? p : Turned(p), Turned(f), kind));
            at.TouchOf.AddRange(ls.TouchOf);
            foreach (var into in ls.Touches) at.Touches.Add(Turned(into));
            return at;
        }

        /// <summary>
        /// The loads a share <paramref name="u"/> of the way from one sample to the next, in a part that turns: what stands in the world goes
        /// round it the other way; a joint's place stays where it is on the part, a contact's goes round with the force.
        /// </summary>
        internal static LoadSample Between(LoadSample a, LoadSample b, double u, double dt)
        {
            Vec3 Turned(Vec3 v, Vec3 omega, double t)
            {
                double w = omega.Length, angle = -w * t;
                if (!(w > 0)) return v;
                var n = omega / w;
                return v * Math.Cos(angle) + n.Cross(v) * Math.Sin(angle) + n * (n.Dot(v) * (1 - Math.Cos(angle)));
            }

            Vec3 Mixed(Vec3 from, Vec3 to) => Turned(from, a.Omega, u * dt) * (1 - u) + Turned(to, b.Omega, -(1 - u) * dt) * u;
            var ls = new LoadSample
            {
                Time = a.Time + u * dt, Mass = a.Mass, Fixed = a.Fixed, Gravity = Mixed(a.Gravity, b.Gravity), Omega = a.Omega * (1 - u) + b.Omega * u,
                Acceleration = Mixed(a.Acceleration, b.Acceleration), AngularAcceleration = a.AngularAcceleration * (1 - u) + b.AngularAcceleration * u
            };
            bool same = a.Loads.Count == b.Loads.Count && a.TouchOf.SequenceEqual(b.TouchOf);
            for (int k = 0; same && k < a.Loads.Count; k++) same = a.Loads[k].Kind == b.Loads[k].Kind;
            var near = u < 0.5 ? a : b;
            double since = u < 0.5 ? u * dt : -(1 - u) * dt;
            for (int k = 0; k < near.Loads.Count; k++)
            {
                var (p, f, kind) = near.Loads[k];
                bool held = kind == LoadSample.KindJoint || kind == LoadSample.KindJointTorque;
                if (same)
                {
                    f = Mixed(a.Loads[k].Force, b.Loads[k].Force);
                    p = held ? a.Loads[k].Point * (1 - u) + b.Loads[k].Point * u : Mixed(a.Loads[k].Point, b.Loads[k].Point);
                }
                else
                {
                    f = Turned(f, near.Omega, since);
                    if (!held) p = Turned(p, near.Omega, since);
                }

                ls.Loads.Add((p, f, kind));
            }

            ls.TouchOf.AddRange(near.TouchOf);
            foreach (var into in near.Touches) ls.Touches.Add(Turned(into, near.Omega, since));
            return ls;
        }

        /// <summary>
        /// The fatigue of a part solved on its mesh, node by node. [yorulma-isi] Each moment's stress is weighed against the strength the part has as warm
        /// as it then is, as the running world does. It was taken from the model the frames were solved with, as the last of them had left it: which one
        /// that was hung on the cores, and a print's or a glass part's wear differed in its last digits from one render to the next.
        /// </summary>
        private static void Wear(ElasticModel model, StructuralMaterial mat, bool relief, bool[] fixedDof, bool direct, Func<(List<Moment> Moments, int Every)> made, Func<ElasticModel, LoadSample, double> at, StressResult result,
            AnalysisSettings s, CancellationToken cancel)
        {
            if (result.Frames.Count < 2) return;
            double worst = Fatigue.CyclesToFailure(mat, Math.Min(mat.Ultimate, 2 * result.Frames.Max(x => Math.Max(x.MaxVonMises / Strong(mat, x.Temperature), x.Split * mat.Ultimate))));
            if (MostBetween / worst < Idle)
            {
                result.Fatigue = Fatigue.Evaluate(mat, result);
                result.Notes.Add(Fatigue.Describe(mat, result.Fatigue));
                return;
            }

            var run = made();
            var moments = run.Moments;
            int count = moments.Count, nodes = model.Mesh.Nodes.Count;
            int most = direct ? MostSolved : MostSolvedSlowly;
            if (count < 2) return;
            var samples = Samples(run);
            var few = new List<double[]>();
            var share = new double[count][];
            var warm = new double[count];   // what the part's warmth takes off each normal stress (a held part's thermal stress)
            var strong = new double[count];   // and what it leaves of its strength
            const int block = 64;
            var f = new double[block][];   // [render-bellek] a block's own, written over by the next
            double left = 0;
            for (int from = 0; from < count; from += block)
            {
                int size = Math.Min(block, count - from), start = from;
                Shared(size, s, cancel, i =>
                {
                    var em = model.Beside();
                    var moment = moments[start + i];
                    strong[start + i] = Strong(mat, at(em, moment.Loads));
                    f[i] = moment.VectorOn(em, relief, f[i]);
                    warm[start + i] = (3 * mat.Lame + 2 * mat.ShearModulus) * em.ThermalStrain;
                });
                for (int i = 0; i < size; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var r = f[i];
                    double whole = Math.Sqrt(Product(r, r));
                    var c = new List<double>(few.Count + 1);
                    foreach (var q in few)
                    {
                        double part = Product(q, r);
                        for (int d = 0; d < r.Length; d++) r[d] -= part * q[d];
                        c.Add(part);
                    }

                    double rest = Math.Sqrt(Product(r, r));
                    if (rest > NearLoads * whole)
                    {
                        if (few.Count < most)
                        {
                            var q = (double[])r.Clone();
                            for (int d = 0; d < q.Length; d++) q[d] /= rest;
                            few.Add(q);
                            c.Add(rest);
                        }
                        else left = Math.Max(left, rest / whole);
                    }

                    share[start + i] = c.ToArray();
                }
            }

            var strained = new double[few.Count][];
            void Solve(ElasticModel em, int q)
            {
                em.ColdStart();
                em.ThermalStrain = 0;
                strained[q] = em.StressOf(em.Moved(few[q], fixedDof, cancel, out _)).Stress;
            }

            if (direct) Shared(few.Count, s, cancel, q => Solve(model.Beside(), q));
            else
                for (int q = 0; q < few.Count; q++) Solve(model.Beside(), q);

            var worn = new StressCycles.Worn[nodes];
            var planes = model.Weak?.Counted() ?? Array.Empty<Vec3>();
            Shared((nodes + 63) / 64, s, cancel, b =>
            {
                var stress = new double[6 * count];
                var room = new StressCycles.Room();
                for (int n = 64 * b; n < Math.Min(nodes, 64 * b + 64); n++)
                {
                    for (int k = 0; k < count; k++)
                    {
                        var c = share[k];
                        for (int a = 0; a < 6; a++)
                        {
                            double v = a < 3 ? -warm[k] : 0;
                            for (int q = 0; q < c.Length; q++) v += c[q] * strained[q][6 * n + a];
                            stress[6 * k + a] = v / strong[k];
                        }
                    }

                    worn[n] = Worn(mat, model.Weak, planes, stress, count, samples, run.Every, room);
                }
            });
            Tell(mat, worn, moments, result, left);
        }

        /// <summary>[yorulma-isi] The share of its cold strength a material has at a temperature (<c>WorldPhysics.Warmed</c>).</summary>
        private static double Strong(StructuralMaterial mat, double tempC) => Math.Max(0.01, Math.Min(1, mat.UltimateFactor(tempC)));

        /// <summary>And of a slender one solved as a beam: sixteen fibres round each section, or a box's corners and the middles of its sides.</summary>
        private static void WearBeam(Func<BeamModel> made, (List<Moment> Moments, int Every) run, StructuralMaterial mat, StressResult result, AnalysisSettings s, CancellationToken cancel)
        {
            var moments = run.Moments;
            int count = moments.Count;
            if (count < 2) return;
            var samples = Samples(run);
            var inside = new double[count][];
            Shared(count, s, cancel, k => inside[k] = made().Solve(CaseOf(moments[k].Loads, true)).InternalForces);
            var beam = made();
            var fibres = beam.Fibres();
            var weak = beam.Weak?.In(beam.Axis, beam.LocalY, beam.LocalZ);
            var planes = weak?.Counted() ?? Array.Empty<Vec3>();
            var worn = new StressCycles.Worn[inside[0].Length / 6];
            Shared(worn.Length, s, cancel, n =>
            {
                var stress = new double[6 * count];
                var room = new StressCycles.Room();
                foreach (var fibre in fibres)
                {
                    for (int k = 0; k < count; k++) beam.StressIn(inside[k], 6 * n, fibre, stress, 6 * k);
                    var w = Worn(mat, weak, planes, stress, count, samples, run.Every, room);
                    if (w.Damage > worn[n].Damage || worn[n].Damage == w.Damage && w.Amplitude > worn[n].Amplitude) worn[n] = w;
                }
            });
            Tell(mat, worn, moments, result, 0);
        }

        /// <summary>The samples among the moments, where the turns were looked at between some of them only; else none.</summary>
        private static int[] Samples((List<Moment> Moments, int Every) run) =>
            run.Every == 1 ? Array.Empty<int>() : Enumerable.Range(0, run.Moments.Count).Where(k => !run.Moments[k].Between).ToArray();

        /// <summary>[katman-dayanimi] A point's wear: the material's own, or that of the plane between its layers or along its grain that wears most.</summary>
        private static StressCycles.Worn Worn(StructuralMaterial mat, WeakPlanes? weak, Vec3[] planes, double[] stress, int count, int[] samples, int every, StressCycles.Room room)
        {
            var most = Worn(mat, stress, count, samples, every, room);
            if (weak == null) return most;
            var felt = room.Felt(6 * count);
            foreach (var plane in planes)
            {
                for (int k = 0; k < count; k++) weak.Felt(stress, 6 * k, plane, felt, 6 * k);
                var w = Worn(mat, felt, count, samples, every, room, felt: true);
                if (w.Damage > most.Damage || w.Damage == most.Damage && w.Amplitude > most.Amplitude) most = w;
            }

            return most;
        }

        /// <summary>A point's wear over the run: what the turns looked at add to the samples' own, as many times as there are turns like them.</summary>
        private static StressCycles.Worn Worn(StructuralMaterial mat, double[] stress, int count, int[] samples, int every, StressCycles.Room room, bool felt = false)
        {
            var all = StressCycles.Of(mat, stress, count, room, felt);
            if (samples.Length == 0) return all;
            var own = room.Own(6 * samples.Length);
            for (int k = 0; k < samples.Length; k++) Array.Copy(stress, 6 * samples[k], own, 6 * k, 6);
            var slow = StressCycles.Of(mat, own, samples.Length, room, felt);
            return new StressCycles.Worn(slow.Damage + every * Math.Max(0, all.Damage - slow.Damage), all.Amplitude, slow.Cycles + every * Math.Max(0, all.Cycles - slow.Cycles));
        }

        private static void Tell(StructuralMaterial mat, StressCycles.Worn[] worn, List<Moment> moments, StressResult result, double left)
        {
            int worst = 0;
            for (int n = 1; n < worn.Length; n++)
                if (worn[n].Damage > worn[worst].Damage || worn[n].Damage == worn[worst].Damage && worn[n].Amplitude > worn[worst].Amplitude) worst = n;
            double span = moments[moments.Count - 1].Loads.Time - moments[0].Loads.Time;
            result.Damage = worn.Select(w => (float)w.Damage).ToArray();
            result.Fatigue = new FatigueResult
            {
                Damage = worn[worst].Damage, WorstNode = worst, PeakAmplitude = worn[worst].Amplitude, Cycles = worn[worst].Cycles,
                LifeSeconds = worn[worst].Damage > 0 && span > 0 ? span / worn[worst].Damage : double.PositiveInfinity
            };
            result.Notes.Add(Fatigue.Describe(mat, result.Fatigue));
            if (left > 0.05) result.Notes.Add($"Yorulma: yükün yeri sürekli değiştiği için bazı anların yükü %{left * 100:0} eksik kuruldu.");
        }
    }
}
