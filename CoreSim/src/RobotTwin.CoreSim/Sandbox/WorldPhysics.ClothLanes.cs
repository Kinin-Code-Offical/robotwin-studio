using System;
using System.Collections.Generic;
using System.Diagnostics;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kumas-yan-yana] A world's sheets stepped at once. The bodies stand while the sheets are stepped, and a sheet only pushes them (its push acts in the next step), so
    /// two sheets know of each other through a body both may push and nothing else: those that have such a body in common keep to one thread, in their order, and the run
    /// is the same to the bit wherever each was stepped.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private static readonly int ClothThreads = StepLane.Most;   // the caller's and lanes: the bodies' and the ropes' have ended by then

        /// <summary>A step's sheets and which goes to which thread, worked out again at each.</summary>
        private sealed class ClothTurns
        {
            public readonly List<(ClothSheet Sheet, int Torn)> Sheets = new List<(ClothSheet, int)>();   // with how much of each was torn before
            public readonly HashSet<SceneBody> Moves = new HashSet<SceneBody>();
            public readonly Dictionary<SceneBody, int> On = new Dictionary<SceneBody, int>();   // the first sheet found to move each body
            public readonly List<(int First, double Work)> Sets = new List<(int, double)>();
            public readonly double[] Load = new double[ClothThreads];
            public readonly StepLane?[] Lanes = new StepLane?[ClothThreads];
            public int[] Set = Array.Empty<int>(), Thread = Array.Empty<int>();   // the sheet each is tied to (itself: none before it); the thread of each set, at its first
            public bool Apart;
            public long StepsApart;

            /// <summary>The first sheet of the set one is in.</summary>
            public int First(int i)
            {
                while (Set[i] != i) i = Set[i];
                return i;
            }

            public void Tie(int a, int b)
            {
                int i = First(a), k = First(b);
                Set[Math.Max(i, k)] = Math.Min(i, k);
            }
        }

        private readonly ClothTurns _clothTurns = new ClothTurns();

        /// <summary>For tests: the steps in which some sheet was left to a thread of its own.</summary>
        internal long ClothStepsApart => _clothTurns.StepsApart;

        private void StepApart(double dt)
        {
            var c = _clothTurns;
            int n = c.Sheets.Count;
            if (c.Set.Length < n) (c.Set, c.Thread) = (new int[n], new int[n]);
            c.On.Clear();
            for (int i = 0; i < n; i++)
            {
                c.Set[i] = i;
                c.Moves.Clear();
                c.Sheets[i].Sheet.LookAbout(Scene, c.Moves);
                foreach (var b in c.Moves)
                    if (c.On.TryGetValue(b, out int other)) c.Tie(i, other);
                    else c.On[b] = i;
            }

            // the dearest first, each to whoever has least to do
            c.Sets.Clear();
            for (int i = 0; i < n; i++)
            {
                if (c.First(i) != i) continue;
                double work = 0;
                for (int k = i; k < n; k++)
                    if (c.First(k) == i) work += c.Sheets[k].Sheet.StepTicks;
                c.Sets.Add((i, work));
            }

            c.Sets.Sort((a, b) => a.Work != b.Work ? b.Work.CompareTo(a.Work) : a.First.CompareTo(b.First));
            Array.Clear(c.Load, 0, ClothThreads);
            double all = 0, most = 0;
            foreach (var (first, work) in c.Sets)
            {
                int to = 0;
                for (int t = 1; t < ClothThreads; t++)
                    if (c.Load[t] < c.Load[to]) to = t;
                c.Thread[first] = to;
                c.Load[to] += work;
                all += work;
                most = Math.Max(most, c.Load[to]);
            }

            if (c.Sets.Count < 2 || !Worth(ref c.Apart, all - most))
            {
                for (int i = 0; i < n; i++) StepSheet(i, dt);
                return;
            }

            c.StepsApart++;
            for (int t = 1; t < ClothThreads; t++)
            {
                if (!(c.Load[t] > 0) || t > 1 && ForceLanes == null && !StepLane.Free) continue;
                int own = t;
                c.Lanes[t] = Apart(LaneCores, () => StepShare(own, dt));
            }

            Exception? threw = null;
            for (int t = 0; t < ClothThreads; t++)
            {
                if (c.Lanes[t] != null) continue;
                try
                {
                    StepShare(t, dt);
                }
                catch (Exception e)
                {
                    threw ??= e;
                }
            }

            for (int t = 1; t < ClothThreads; t++)
            {
                var lane = c.Lanes[t];
                c.Lanes[t] = null;
                try
                {
                    lane?.Wait();
                }
                catch (Exception e)
                {
                    threw ??= e;
                }
            }

            if (threw != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(threw).Throw();
        }

        private void StepShare(int thread, double dt)
        {
            var c = _clothTurns;
            for (int i = 0; i < c.Sheets.Count; i++)
                if (c.Thread[c.First(i)] == thread) StepSheet(i, dt);
        }

        private void StepSheet(int i, double dt)
        {
            var sheet = _clothTurns.Sheets[i].Sheet;
            long since = Stopwatch.GetTimestamp();
            sheet.StepOn(Scene, dt);
            sheet.StepTicks += (Stopwatch.GetTimestamp() - since - sheet.StepTicks) / 16;
        }
    }
}
