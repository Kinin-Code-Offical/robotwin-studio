using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Jobs
{
    public static partial class StressJob
    {
        /// <summary>
        /// [montaj-kipleri] A run's blows on parts joined together, worked out once each for all the parts they reach
        /// (<see cref="PartAssembly"/>): the parts' own modes and what they give at their joints are found once a part, joined as the parts
        /// stood when they were struck, and the push is stepped against the contact's spring with the whole of them behind it.
        /// </summary>
        internal sealed class JoinedParts
        {
            private readonly IReadOnlyDictionary<string, PartGeometry> _parts;
            private readonly Func<PartGeometry, BlowResponse?> _response;
            private readonly Dictionary<string, (BlowResponse Response, ModalResult? Modes)?> _made = new Dictionary<string, (BlowResponse, ModalResult?)?>(StringComparer.Ordinal);
            private readonly CancellationToken _cancel;
            private readonly double _shortest;   // the run's shortest push that counts: every part has its modes up to it, the same for every blow

            /// <summary>A push under this share of the run's hardest does not say how short a blow the parts are asked about.</summary>
            private const double Counts = 0.2;

            // [render-bellek] what is worked out stays with the blows until the last part is solved, and each part's own fields until it is
            private readonly List<JoinedBlow> _worked = new List<JoinedBlow>();
            private readonly HashSet<string> _done = new HashSet<string>(StringComparer.Ordinal);

            private readonly Func<PartGeometry, PartGeometry> _kind;

            public JoinedParts(IReadOnlyDictionary<string, PartGeometry> parts, IEnumerable<JoinedBlow> blows, Func<PartGeometry, BlowResponse?> response, Func<PartGeometry, PartGeometry> kind, CancellationToken cancel)
            {
                (_parts, _response, _kind, _cancel) = (parts, response, kind, cancel);
                var hits = blows.Distinct().SelectMany(b => b.Hits).Where(h => h.Force > 0 && h.Time > 0).ToArray();
                double most = hits.Select(h => h.Force).DefaultIfEmpty(0).Max();
                _shortest = hits.Where(h => h.Force >= Counts * most).Select(h => h.Time).DefaultIfEmpty(1e-3).Min();
            }

            private (BlowResponse Response, ModalResult? Modes)? PartOf(string id)
            {
                lock (_made)
                    if (_made.TryGetValue(id, out var made)) return made;
                var response = _parts.TryGetValue(id, out var part) ? _response(part) : null;
                var its = response == null ? ((BlowResponse, ModalResult?)?)null : (response, response.ModesFor(_shortest));
                lock (_made) return _made[id] = its;
            }

            /// <summary>[kip-hiz] The parts of a blow meshed, factored and their modes found, a few at once (each holds two factors meanwhile); equal ones once.</summary>
            private void Ready(IEnumerable<string> ids)
            {
                var kinds = ids.Distinct().Where(id => _parts.ContainsKey(id)).GroupBy(id => _kind(_parts[id])).Select(g => g.First()).ToArray();
                try
                {
                    System.Threading.Tasks.Parallel.ForEach(kinds, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = _cancel }, id => PartOf(id));
                }
                catch (AggregateException ae) when (ae.InnerExceptions.Count >= 1)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ae.InnerExceptions[0]).Throw();
                }
            }

            /// <summary>What a blow's hits do to each joined part; worked out the first time it is asked for, from one thread at a time.</summary>
            public JoinedSolution Solve(JoinedBlow blow)
            {
                if (blow.Solved is JoinedSolution done) return done;
                var solution = new JoinedSolution();
                blow.Solved = solution;
                _worked.Add(blow);
                var hits = blow.Hits.Where(h => h.Force > 0 && h.Mass > 0 && h.Speed > 0).ToArray();
                if (hits.Length == 0) return solution;
                double top = 2 * Math.PI * BlowResponse.Slow / _shortest;
                var index = solution.Index;
                for (int i = 0; i < blow.Bodies.Count; i++) index[blow.Bodies[i].Id] = i;
                var ties = blow.Ties.Select(t => new PartAssembly.Tie(t.A != null && index.TryGetValue(t.A, out int a) ? a : -1, index[t.B], t.At, t.Kind, t.Axis)).ToArray();
                var members = new PartAssembly.Member[blow.Bodies.Count];
                var shares = new PartShare[members.Length];
                Ready(blow.Bodies.Select(b => b.Id));
                for (int m = 0; m < members.Length; m++)
                {
                    _cancel.ThrowIfCancellationRequested();
                    (members[m], shares[m]) = MemberOf(blow.Bodies[m], m, ties);
                }

                var all = new PartAssembly(members, ties, top);
                solution.Shares = shares;
                solution.Ties = ties;
                solution.Borne = Enumerable.Range(0, ties.Length).Select(all.Borne).ToArray();
                solution.Swung = Enumerable.Range(0, members.Length).Select(all.Swung).ToArray();
                foreach (var hit in hits)
                {
                    _cancel.ThrowIfCancellationRequested();
                    var pressed = Press(hit, index[hit.Body], blow.Bodies[index[hit.Body]], shares[index[hit.Body]], all, ties.Length, members.Length);
                    // the part it struck asks what its modes take of it and how it is strained, no other part does, and no one how it moves
                    if (pressed.Held is { } held) pressed.Held = _done.Contains(hit.Body) ? null : new HeldLoad { Taken = held.Taken, Stress = held.Stress };
                    solution.Pressed.Add(pressed);
                }

                return solution;
            }

            /// <summary>[render-bellek] The part's stress is worked out: what the blows on it gave for itself alone is let go.</summary>
            public void Done(string id)
            {
                _done.Add(id);
                foreach (var blow in _worked)
                    foreach (var pressed in ((JoinedSolution)blow.Solved!).Pressed)
                        if (pressed.Hit.Body == id) pressed.Held = null;
            }

            /// <summary>
            /// [render-bellek] Every part is solved: the blows, which the run's loads keep, hold what was worked out from them no longer (with it the
            /// parts' meshes, stiffnesses and factors: 1.2 GB for a drone's thirteen parts, kept as long as its render was shown).
            /// </summary>
            public void LetGo()
            {
                foreach (var blow in _worked) blow.Solved = null;
                _worked.Clear();
                _made.Clear();
            }

            private (PartAssembly.Member, PartShare) MemberOf(JoinedBlow.Body b, int m, PartAssembly.Tie[] ties)
            {
                var axes = (b.Orientation * b.Axes).Normalized();
                var member = new PartAssembly.Member
                {
                    Mass = b.Mass, Centre = b.Position, Axes = new[] { axes.Rotate(Vec3.UnitX), axes.Rotate(Vec3.UnitY), axes.Rotate(Vec3.UnitZ) }, Inertia = b.Inertia
                };
                var own = Enumerable.Range(0, ties.Length).Where(t => ties[t].A == m || ties[t].B == m).ToArray();
                var share = new PartShare { Ties = own, Places = own.Select(t => b.Orientation.InverseRotate(ties[t].At - b.Position)).ToArray() };
                if (PartOf(b.Id) is not { } part) return (member, share);
                var anchored = share.Anchored = part.Response.Anchored(share.Places, part.Modes);
                share.Off = share.Places.Select((p, t) => p - anchored.Places[t].Place).ToArray();
                share.Places = anchored.Places.Select(p => p.Place).ToArray();
                if (part.Modes == null) return (member, share);
                member.Own = anchored.Own;
                var turns = share.Off.Select(d => Turn(b.Orientation, d)).ToArray();
                for (int t = 0; t < own.Length; t++)
                {
                    var r = turns[t];
                    var taken = new double[6][];
                    for (int c = 0; c < 6; c++)
                    {
                        taken[c] = new double[anchored.Own.Length];
                        for (int k = 0; k < 6; k++)
                            for (int i = 0; i < taken[c].Length && r[c, k] != 0; i++) taken[c][i] += r[c, k] * anchored.Places[t].Taken[k][i];
                    }

                    member.Taken[own[t]] = taken;
                    for (int u = 0; u < own.Length; u++)
                    {
                        var rest = new double[6, 6];
                        for (int k = 0; k < 6; k++)
                            for (int l = 0; l < 6; l++) rest[k, l] = anchored.Places[t].Give(anchored.Places[u], k, l, anchored.Own);
                        var give = new double[6, 6];
                        for (int i = 0; i < 6; i++)
                            for (int j = 0; j < 6; j++)
                                for (int k = 0; k < 6; k++)
                                    for (int l = 0; l < 6; l++) give[i, j] += r[i, k] * rest[k, l] * turns[u][j, l];
                        member.Give[(own[t], own[u])] = give;
                    }
                }

                return (member, share);
            }

            private static Pressed Press(JoinedBlow.Hit hit, int m, JoinedBlow.Body b, PartShare share, PartAssembly all, int ties, int members)
            {
                Vec3 sum = Vec3.Zero, at = Vec3.Zero, turn = Vec3.Zero;
                double weight = 0;
                foreach (var (p, f) in hit.Places)
                {
                    sum += f;
                    at += p * f.Length;
                    weight += f.Length;
                }

                at /= weight;
                var touch = new TouchLoad(b.Orientation.InverseRotate(hit.Normal));
                foreach (var (p, f) in hit.Places)
                {
                    turn += (p - at).Cross(f);
                    touch.Places.Add((b.Orientation.InverseRotate(p - b.Position), b.Orientation.InverseRotate(f), Vec3.Zero));
                }

                var struck = new PartAssembly.Struck { Member = m, At = at, Push = sum / hit.Force, Turn = turn / hit.Force };
                var pressed = new Pressed { Hit = hit, Member = m, Touch = touch };
                if (share.Anchored is { } anchored)
                {
                    var held = pressed.Held = anchored.Response.HeldBy(touch, hit.Force, anchored.Modes);
                    struck.Taken = held.Taken[0];
                    if (anchored.Modes != null) struck.Own = held.Give(held, 0, 0, anchored.Own);
                    for (int t = 0; t < share.Ties.Length && anchored.Modes != null; t++)
                    {
                        var r = Turn(b.Orientation, share.Off[t]);
                        var there = new double[6];
                        for (int k = 0; k < 6; k++)
                        {
                            double g = anchored.Places[t].Give(held, k, 0, anchored.Own);
                            for (int c = 0; c < 6; c++) there[c] += r[c, k] * g;
                        }

                        struck.AtTie[share.Ties[t]] = there;
                    }
                }

                var its = all.Strike(struck);
                double spring = hit.Force * hit.Force / (hit.Mass * hit.Speed * hit.Speed), back = hit.Time * 2 / Math.PI * hit.Force / (hit.Mass * hit.Speed) - 1;
                var still = new double[all.Own.Length];
                for (int w = 0; w < still.Length; w++) still[w] = its.Taken[w] * hit.Force / (all.Own[w] * all.Own[w]);
                pressed.Course = new Course(hit.From, hit.Time, all.Own, still, hit.Speed, hit.Mass, hit.Force, its.Give, spring, back);
                pressed.Borne = Enumerable.Range(0, ties).Select(its.Borne).ToArray();
                pressed.Swung = Enumerable.Range(0, members).Select(its.Swung).ToArray();
                return pressed;
            }

            /// <summary>World from the part's frame, for a force and a moment; the part's are at a place, the world's <paramref name="off"/> from it.</summary>
            private static double[,] Turn(Quat q, Vec3 off)
            {
                var r = new double[6, 6];
                for (int k = 0; k < 3; k++)
                {
                    var v = q.Rotate(k == 0 ? Vec3.UnitX : k == 1 ? Vec3.UnitY : Vec3.UnitZ);
                    (r[0, k], r[1, k], r[2, k]) = (v.X, v.Y, v.Z);
                    (r[3, 3 + k], r[4, 3 + k], r[5, 3 + k]) = (v.X, v.Y, v.Z);
                }

                for (int c = 0; c < 3; c++)
                {
                    // a newton there along c is one here and the moment it has about here
                    var n = off.Cross(new Vec3(r[c, 0], r[c, 1], r[c, 2]));
                    (r[c, 3], r[c, 4], r[c, 5]) = (n.X, n.Y, n.Z);
                }

                return r;
            }
        }

        /// <summary>A joined part's joints, and what it gives at them (null: its shape is not known).</summary>
        internal sealed class PartShare
        {
            public int[] Ties = Array.Empty<int>();
            public Vec3[] Places = Array.Empty<Vec3>();   // in its frame, where its loads there were solved
            public Vec3[] Off = Array.Empty<Vec3>();      // [render-bellek] how far from there the joint stood
            public Anchored? Anchored;
        }

        /// <summary>One face's push on a joined part, stepped with the whole assembly behind it.</summary>
        internal sealed class Pressed
        {
            public JoinedBlow.Hit Hit = null!;
            public int Member;
            public TouchLoad Touch = null!;
            public HeldLoad? Held;
            public Course Course = null!;
            public double[][] Borne = Array.Empty<double[]>(), Swung = Array.Empty<double[]>();   // for a newton of it, by joint and by part
        }

        internal sealed class JoinedSolution
        {
            public Dictionary<string, int> Index { get; } = new Dictionary<string, int>(StringComparer.Ordinal);
            public PartAssembly.Tie[] Ties = Array.Empty<PartAssembly.Tie>();
            public PartShare[] Shares = Array.Empty<PartShare>();
            public double[][][] Borne = Array.Empty<double[][]>(), Swung = Array.Empty<double[][]>();   // by joint or part, then by the assembly's mode
            public List<Pressed> Pressed { get; } = new List<Pressed>();

            /// <summary>
            /// What part <paramref name="m"/> bears <paramref name="since"/> the blows' start, in its own frame: at each of its joints (force, then
            /// moment), the share of each face's push (N), and how far its modes are ahead of those held.
            /// </summary>
            public (double[][] Joints, double[] Faces, double[] Ahead) At(double since, int m, Quat orientation, Anchored anchored)
            {
                var share = Shares[m];
                var joints = new double[share.Ties.Length][];
                for (int t = 0; t < joints.Length; t++) joints[t] = new double[6];
                var faces = new double[Pressed.Count];
                var own = new double[anchored.Own.Length];
                for (int h = 0; h < Pressed.Count; h++)
                {
                    var pressed = Pressed[h];
                    if (!pressed.Course.Raw(since, out double part, out var ways)) continue;
                    double force = part * pressed.Hit.Force;
                    if (pressed.Member == m) faces[h] = force;
                    for (int t = 0; t < joints.Length; t++)
                    {
                        int tie = share.Ties[t];
                        double sign = Ties[tie].B == m ? 1 : -1;
                        for (int c = 0; c < 6; c++)
                        {
                            double v = pressed.Borne[tie][c] * force;
                            for (int w = 0; w < ways.Length; w++) v += Borne[tie][w][c] * ways[w];
                            joints[t][c] += sign * v;
                        }
                    }

                    for (int i = 0; i < own.Length; i++)
                    {
                        own[i] += pressed.Swung[m][i] * force;
                        for (int w = 0; w < ways.Length; w++) own[i] += Swung[m][w][i] * ways[w];
                        if (pressed.Member == m) own[i] -= pressed.Held!.Taken[0][i] * force / (anchored.Own[i] * anchored.Own[i]);
                    }
                }

                for (int t = 0; t < joints.Length; t++)
                {
                    var f = orientation.InverseRotate(new Vec3(joints[t][0], joints[t][1], joints[t][2]));
                    var n = orientation.InverseRotate(new Vec3(joints[t][3], joints[t][4], joints[t][5]));
                    n += share.Off[t].Cross(f);
                    joints[t] = new[] { f.X, f.Y, f.Z, n.X, n.Y, n.Z };
                    for (int c = 0; c < 6; c++)
                        for (int i = 0; i < own.Length; i++) own[i] -= anchored.Places[t].Taken[c][i] * joints[t][c] / (anchored.Own[i] * anchored.Own[i]);
                }

                return (joints, faces, own);
            }
        }

        /// <summary>Loads of a newton (or a newton metre) each on a part, held still: what its modes take of them, how it moves, how it is strained.</summary>
        internal sealed class HeldLoad
        {
            public Vec3 Place;   // a joint's, in the part's frame
            public double[][] Force = Array.Empty<double[]>(), Moved = Array.Empty<double[]>(), Taken = Array.Empty<double[]>(), Stress = Array.Empty<double[]>();

            /// <summary>How far load <paramref name="a"/>'s place goes, besides the modes, under load <paramref name="b"/> of <paramref name="other"/>.</summary>
            public double Give(HeldLoad other, int a, int b, double[] own)
            {
                double g = Product(Force[a], other.Moved[b]);
                for (int i = 0; i < own.Length; i++) g -= Taken[a][i] * other.Taken[b][i] / (own[i] * own[i]);
                return g;
            }
        }

        /// <summary>A part with its modes (rad/s) and its loads at its joints.</summary>
        internal sealed class Anchored
        {
            public Anchored(BlowResponse response, ModalResult? modes, double[] own, HeldLoad[] places) => (Response, Modes, Own, Places) = (response, modes, own, places);

            public BlowResponse Response { get; }
            public ModalResult? Modes { get; }
            public double[] Own { get; }
            public HeldLoad[] Places { get; }
        }

        /// <summary>[montaj-kipleri] A part's loads and swing at its hardest moment, where the blows on it and on what it is joined to are worked out together.</summary>
        private static (LoadSample Loads, SwingLoad? Swing, FemLoadCase? More, BlowTold? Told)? WorstJoined(BlowResponse response, ElasticModel em, LoadSample ls, string id, JoinedParts joined,
            CancellationToken cancel)
        {
            var blows = ls.Joined.Select(j => (j.From, j.Blow, Solution: joined.Solve(j.Blow))).Where(j => j.Solution.Pressed.Count > 0 && j.Solution.Index.ContainsKey(id)).ToArray();
            if (blows.Length == 0) return null;
            var calm = ls.After(0, _ => 0);
            var before = response.StressOf(em, calm);

            // what strains the part: a newton and a newton metre at each joint, its own faces' pushes, and its modes
            var basis = new List<double[]>();
            var places = new List<(Vec3 At, int First)>();
            var faces = new List<(Pressed Face, int At)>();
            var part = new (int Member, Quat Orientation, Anchored Anchored, int[] Places, int[] Faces)[blows.Length];
            for (int k = 0; k < blows.Length; k++)
            {
                var solution = blows[k].Solution;
                int m = solution.Index[id];
                var share = solution.Shares[m];
                if (share.Anchored is not { } anchored) return null;
                var own = new int[share.Places.Length];
                for (int t = 0; t < own.Length; t++)
                {
                    int there = places.FindIndex(p => (p.At - share.Places[t]).Length < BlowResponse.SamePlace);
                    if (there < 0)
                    {
                        there = places.Count;
                        places.Add((share.Places[t], basis.Count));
                        basis.AddRange(anchored.Places[t].Stress);
                    }

                    own[t] = places[there].First;
                }

                var pushed = new int[solution.Pressed.Count];
                for (int h = 0; h < pushed.Length; h++)
                {
                    var pressed = solution.Pressed[h];
                    if (pressed.Member != m) continue;
                    pushed[h] = basis.Count;
                    faces.Add((pressed, basis.Count));
                    basis.Add(pressed.Held!.Stress[0]);
                }

                part[k] = (m, blows[k].Blow.Bodies[m].Orientation, anchored, own, pushed);
            }

            int modes = basis.Count;
            var own0 = part[0].Anchored.Modes;   // the same for every blow of the run
            basis.AddRange(response.ModeStress(own0));
            var all = basis.ToArray();

            double[] Shares(double at)
            {
                var into = new double[all.Length];
                for (int k = 0; k < blows.Length; k++)
                {
                    var p = part[k];
                    var (joints, pushes, ahead) = blows[k].Solution.At(at - blows[k].From, p.Member, p.Orientation, p.Anchored);
                    for (int t = 0; t < joints.Length; t++)
                        for (int c = 0; c < 6; c++) into[p.Places[t] + c] += joints[t][c];
                    for (int h = 0; h < pushes.Length; h++)
                        if (blows[k].Solution.Pressed[h].Member == p.Member) into[p.Faces[h]] += pushes[h];
                    for (int i = 0; i < ahead.Length; i++) into[modes + i] += ahead[i];
                }

                return into;
            }

            double shortest = blows.Min(b => b.Solution.Pressed.Min(p => p.Hit.Time));
            double first = blows.Min(b => b.From + b.Solution.Pressed.Min(p => p.Hit.From)), last = blows.Max(b => b.From + b.Solution.Pressed.Max(p => p.Course.Until));
            int even = Math.Max(24, Math.Min(BlowResponse.MostMoments / 2, (int)Math.Ceiling((last - first) / (shortest / 24))));
            var moments = Enumerable.Range(1, even).Select(k => first + (last - first) * k / even)
                .Concat(blows.SelectMany(b => b.Solution.Pressed.SelectMany(p => p.Course.Tops().Select(t => b.From + t)))).ToArray();
            double most = -1, moment = first;
            double[] best = Array.Empty<double>();
            var seen = new (double Stress, double[] Shares)[moments.Length];
            System.Threading.Tasks.Parallel.For(0, moments.Length, new System.Threading.Tasks.ParallelOptions { CancellationToken = cancel }, k =>
            {
                var shares = Shares(moments[k]);
                seen[k] = (BlowResponse.Largest(before, all, shares), shares);
            });
            for (int k = 0; k < seen.Length; k++)
                if (seen[k].Stress > most) (most, moment, best) = (seen[k].Stress, moments[k], seen[k].Shares);

            // that moment as a static problem: the joints' and the faces' pushes then, and how the part swings
            var more = new FemLoadCase { InertiaRelief = true };
            foreach (var (at, from) in places)
                more.Joints.Add(new JointLoad(at, new Vec3(best[from], best[from + 1], best[from + 2]), new Vec3(best[from + 3], best[from + 4], best[from + 5])));
            foreach (var (pressed, at) in faces)
                if (best[at] > 0) more.Touches.Add(pressed.Touch.Times(best[at] / pressed.Hit.Force));
            var swing = own0 != null ? response.Swing(own0, best, modes) : null;

            var hardest = blows.SelectMany(b => b.Solution.Pressed).OrderByDescending(p => p.Course.Peak * p.Hit.Force).First();
            static string N(double v) => SiValue.Format(v, "N");
            static string S(double v) => SiValue.Format(v, "s");
            string words = hardest.Course.Peak > BlowResponse.Stiff
                ? $"Darbe: {N(hardest.Hit.Force * hardest.Course.Peak)}, {S(hardest.Course.Pressed)}; parça en çok {S(moment - first)} sonra zorlanıyor."
                : $"Darbe: {N(hardest.Hit.Force * hardest.Course.Peak)}, {S(hardest.Course.Pressed)} (esnemese {N(hardest.Hit.Force)}, {S(hardest.Hit.Time)}); parça en çok {S(moment - first)} sonra zorlanıyor.";
            return (calm, swing, more, new BlowTold(words));
        }
    }
}
