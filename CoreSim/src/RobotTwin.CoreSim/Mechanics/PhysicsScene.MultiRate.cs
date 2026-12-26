using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneBody
    {
        /// <summary>
        /// [cok-oranli] The longest substep this body can take (s): a flexible body's pieces need a fine one; infinite for
        /// the scene's own (<see cref="PhysicsScene.MaxSubstep"/>).
        /// </summary>
        public double SubstepLimit { get; set; } = double.PositiveInfinity;

        internal int LastRate;   // [hiz-degisimi] how many substeps it took in each of the scene's when it last went at its own rate (0: it slept)
    }

    /// <summary>
    /// [cok-oranli] Multi-rate steps. The bodies are grouped into islands that cannot meet within the step: joined by a
    /// joint, a weld, a tether or a coupling, or by bounds that could touch (each body's grown by how far it can go in the
    /// step). Each island takes the substep its most demanding body needs (a flexible body's pieces a fine one), m of them
    /// in each of the scene's. The islands of one rate step together, the others held still as a sleeping body is (they
    /// share nothing to push), each rate with its own contacts' warm start, the slowest rate first: the order is fixed,
    /// so the same world gives the same result on every run and every machine. Off (<see cref="MultiRate"/>), or when a
    /// kinematic body moves (it would move in every pass), every body takes the finest substep as before.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>[cok-oranli] Whether islands may take their own substeps.</summary>
        public bool MultiRate { get; set; }

        /// <summary>[cok-oranli] The last step's groups: bodies on the fine substep, and its fine substeps per coarse one (1: one rate).</summary>
        public int MultiRateFineBodies { get; private set; }

        public int MultiRateFactor { get; private set; } = 1;

        /// <summary>[cok-oranli] The last step's rates: each rate's moving bodies (an empty map: one rate).</summary>
        public IReadOnlyDictionary<int, int> MultiRateGroups => _groups;

        private readonly SortedDictionary<int, int> _groups = new SortedDictionary<int, int>();

        private readonly Dictionary<int, (Dictionary<long, WarmImpulse> Cur, Dictionary<long, WarmImpulse> Next)> _warmByRate = new Dictionary<int, (Dictionary<long, WarmImpulse>, Dictionary<long, WarmImpulse>)>();
        private int[] _rateOf = Array.Empty<int>();
        private bool[] _asleepSaved = Array.Empty<bool>();
        private int[] _rateParent = Array.Empty<int>();
        private int _passRate;   // the rate whose islands take their substeps now (0: all go at one)
        private bool _firstPass;

        /// <summary>
        /// [kenarda-duran] It stands aside while others take their substeps, those at another rate or those that live a step again: what turns with it or pushes it waits for its own.
        /// What has no rate (what stands still or sleeps) goes with the first.
        /// </summary>
        private bool Aside(RigidBody? b)
        {
            if (_again != null) return !(b is SceneBody one && _again.Contains(one));
            if (_passRate == 0) return false;
            int rate = b != null && b.Slot >= 0 && b.Slot < Bodies.Count ? _rateOf[b.Slot] : 0;
            return rate > 0 ? rate != _passRate : !_firstPass;
        }

        private bool Aside(SceneJoint j)
        {
            if (_passRate == 0 && _again == null) return false;
            return Aside(j.ParentBody is { } p && (j.ChildBody.IsStatic || _again == null && _rateOf[j.ChildSlot] == 0 || _again != null && !_again.Contains(j.ChildBody)) ? p : j.ChildBody);
        }

        /// <summary>The substep count the whole scene would take (every body's limit in it): what a one-rate step does.</summary>
        private int FinestSubsteps(double dt, int n)
        {
            double h = dt / n, least = h;
            foreach (var b in Bodies)
                if (!b.IsStatic && !SitsOut(b) && LimitOf(b) < least) least = LimitOf(b);   // [adaptif-adim] its error's limit too
            return least < h ? n * (int)Math.Ceiling(h / Math.Max(1e-9, least) - 1e-9) : n;
        }

        /// <summary>Steps in two rates when it can (true); false to step as one.</summary>
        private bool TryMultiRateStep(double dt, int n, int count)
        {
            MultiRateFactor = 1;
            MultiRateFineBodies = 0;
            _groups.Clear();
            if (count > 2000) return MergeWarm();   // its pair test would cost more than the rates save
            int finest = FinestSubsteps(dt, n);
            if (finest == n) return MergeWarm();
            for (int i = 0; i < count; i++)
                if (Bodies[i].IsKinematic && (Bodies[i].Velocity.LengthSquared > 0 || Bodies[i].AngularVelocity.LengthSquared > 0)) return MergeWarm();

            // the islands that cannot meet within the step
            if (_rateParent.Length < count) _rateParent = new int[Math.Max(count, 2 * _rateParent.Length)];
            for (int i = 0; i < count; i++) _rateParent[i] = i;
            bool Moving(int s) => s >= 0 && s < count && !Bodies[s].IsStatic && !Asleep(s);
            int Root(int x)
            {
                while (_rateParent[x] != x)
                {
                    _rateParent[x] = _rateParent[_rateParent[x]];
                    x = _rateParent[x];
                }

                return x;
            }

            void Join(int a, int b)
            {
                if (!Moving(a) || !Moving(b)) return;
                a = Root(a);
                b = Root(b);
                if (a != b) _rateParent[Math.Max(a, b)] = Math.Min(a, b);
            }

            foreach (var j in Joints)
                if (j.Enabled && !j.Broken && j.ParentBody != null) Join(j.ChildBody.Slot, j.ParentBody.Slot);
            foreach (var t in Tethers)
            {
                if (t.A != null && t.B != null) Join(t.A.Slot, t.B.Slot);
                SceneBody? before = t.A ?? t.B;
                foreach (var w in t.Wraps)   // [tel-halka] and what it runs round or through
                {
                    if (w.Body == null) continue;
                    if (before != null) Join(before.Slot, w.Body.Slot);
                    before = w.Body;
                }
            }
            foreach (var c in Couplings)
            {
                if (c.A.Mover is { } a && c.B.Mover is { } b) Join(a.Slot, b.Slot);
                if (c.A.ParentBody != null) Join(c.A.ChildBody.Slot, c.A.ParentBody.Slot);
                if (c.B.ParentBody != null) Join(c.B.ChildBody.Slot, c.B.ParentBody.Slot);
            }

            foreach (var f in _pairFields) Join(f.A.Slot, f.B.Slot);   // [miknatis-carpisma] each feels where the other is

            foreach (var g in _weldGroups)
                for (int k = 1; k < g.Members.Count; k++) Join(g.Members[0], g.Members[k]);
            // bounds grown by the step's travel (its speed and the fall it can gather) and a margin
            double fall = 0.5 * Gravity.Length * dt * dt;
            var lo = new Vec3[count];
            var hi = new Vec3[count];
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                double r = (b.EffectiveShape?.BoundingRadius ?? 0.05) + (b.Velocity.Length + b.AngularVelocity.Length * (b.EffectiveShape?.BoundingRadius ?? 0.05)) * dt + fall + 0.005;
                lo[i] = b.Position - new Vec3(r, r, r);
                hi[i] = b.Position + new Vec3(r, r, r);
            }

            for (int a = 0; a < count; a++)
            {
                if (!Moving(a)) continue;
                for (int b = a + 1; b < count; b++)
                {
                    if (!Moving(b)) continue;
                    if (lo[a].X > hi[b].X || lo[b].X > hi[a].X || lo[a].Y > hi[b].Y || lo[b].Y > hi[a].Y || lo[a].Z > hi[b].Z || lo[b].Z > hi[a].Z) continue;
                    Join(a, b);
                }
            }

            // each island at the substep its most demanding body needs: m of them in each of the scene's
            double coarse = dt / n;
            var islandRate = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                if (!Moving(i)) continue;
                double limit = LimitOf(Bodies[i]);   // [adaptif-adim]
                int need = limit < coarse ? (int)Math.Ceiling(coarse / Math.Max(1e-9, limit) - 1e-9) : 1;
                int root = Root(i);
                islandRate[root] = islandRate.TryGetValue(root, out var had) ? Math.Max(had, need) : need;
            }

            var rates = new SortedSet<int>(islandRate.Values);
            if (rates.Count < 2) return MergeWarm();   // one rate for every island

            if (_rateOf.Length < count) _rateOf = new int[Math.Max(count, 2 * _rateOf.Length)];
            int fineCount = 0, most = 1;
            bool regroup = _warmByRate.Count != rates.Count;
            _groups.Clear();
            for (int i = 0; i < count; i++)
            {
                _rateOf[i] = Moving(i) ? islandRate[Root(i)] : 0;
                if (_rateOf[i] > 0) _groups[_rateOf[i]] = (_groups.TryGetValue(_rateOf[i], out var c) ? c : 0) + 1;
                if (_rateOf[i] > 1) fineCount++;
                most = Math.Max(most, _rateOf[i]);
                regroup |= _rateOf[i] > 0 && _rateOf[i] != Bodies[i].LastRate;
                Bodies[i].LastRate = _rateOf[i];
            }

            if (regroup) ShareWarm(rates);

            // one pass a rate, slowest first, each with the others held still and its own warm start
            if (_asleepSaved.Length < _asleep.Length) _asleepSaved = new bool[_asleep.Length];
            Array.Copy(_asleep, _asleepSaved, _asleep.Length);
            double start = Time;
            int substeps = 0;
            _firstPass = true;
            foreach (int m in rates)
            {
                _passRate = m;
                var pair = _warmByRate[m];
                for (int i = 0; i < count; i++) _asleep[i] = _asleepSaved[i] || (!Bodies[i].IsStatic && _rateOf[i] != m);
                var (sceneWarm, sceneNext) = (_warm, _warmNext);
                (_warm, _warmNext) = pair;
                _keepsWarm = _stepContacts != null;
                double h = dt / (n * m);   // (as a step at one rate has it: what goes at others changes nothing here)
                _h = h;
                Time = start;
                if (LivesTwice) NoteLived(n * m);
                substeps += Substeps(h, n * m);
                _warmByRate[m] = (_warm, _warmNext);
                (_warm, _warmNext) = (sceneWarm, sceneNext);
                _firstPass = false;
            }

            _passRate = 0;
            Array.Copy(_asleepSaved, _asleep, _asleep.Length);
            Time = start + dt;
            MultiRateFactor = most;
            MultiRateFineBodies = fineCount;
            PhaseTimes.Substeps += substeps;
            return true;
        }

        /// <summary>
        /// [hiz-degisimi] An island goes on from what its contacts pushed last, at whatever rate that was. One that came to a rate no other had was given the scene's, kept since all had
        /// gone at one: a string of milligram parts was pushed anew with 44 N·s that had long died away, and came to no number.
        /// </summary>
        private void ShareWarm(SortedSet<int> rates)
        {
            GatherWarm();
            foreach (int m in new List<int>(_warmByRate.Keys))
                if (!rates.Contains(m)) _warmByRate.Remove(m);
            foreach (int m in rates)
            {
                if (!_warmByRate.TryGetValue(m, out var pair)) _warmByRate[m] = pair = (new Dictionary<long, WarmImpulse>(), new Dictionary<long, WarmImpulse>());
                pair.Cur.Clear();
                foreach (var kv in _warm) pair.Cur[kv.Key] = kv.Value;
            }
        }

        /// <summary>What each rate's last substep ended with is the scene's, and nothing older.</summary>
        private void GatherWarm()
        {
            if (_warmByRate.Count == 0) return;
            _warm.Clear();
            foreach (var pair in _warmByRate.Values)
                foreach (var kv in pair.Cur) _warm[kv.Key] = kv.Value;
        }

        /// <summary>Back to one rate: the rates' warm starts are the scene's again.</summary>
        private bool MergeWarm()
        {
            GatherWarm();
            _warmByRate.Clear();
            return false;
        }
    }
}
