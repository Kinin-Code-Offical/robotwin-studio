using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneBody
    {
        /// <summary>[kirbac-geri] A chain it is in did not settle in the step.</summary>
        internal bool ArcsLate;

        /// <summary>In how many substeps it lived the step (0: it stood still), noted where every step is lived twice (<see cref="PhysicsScene.LivesTwice"/>).</summary>
        internal int LivedIn;

        /// <summary>[darbe-devami] When the last substep in which it met something ended (s), and the one before that.</summary>
        internal double StruckUntil = double.NaN, StruckBefore = double.NaN;

        /// <summary>[kirbac-geri] The work of the air, the propellers, the wheel model and its damping on it in the step (J), for a step that is taken back.</summary>
        internal (double Air, double Prop, double Wheel, double Damping, double Surface) StepWork;

        /// <summary>[kirbac-geri] And the momentum they gave it (N·s, N·m·s about the origin), in the order of <see cref="Givers"/>, each linear and angular.</summary>
        internal readonly Vec3[] StepGiven = new Vec3[2 * 6];

        internal static readonly MomentumSource[] Givers = { MomentumSource.Air, MomentumSource.Propellers, MomentumSource.Wheels, MomentumSource.Damping, MomentumSource.Gravity, MomentumSource.Outside };

        private (double Load, double Leans, double Struck, double StruckBefore, bool Broken, bool Restless, long With) _begun;

        /// <summary>[kirbac-geri] What the step before left it that this one goes by.</summary>
        internal void KeepBegun() => _begun = (LastLoad, LeansUntil, StruckUntil, StruckBefore, Broken, Restless, QuietWith);

        internal void TakeBackBegun() => (LastLoad, LeansUntil, StruckUntil, StruckBefore, Broken, Restless, QuietWith) = _begun;
    }

    public sealed partial class SceneJoint
    {
        private readonly double[] _begunRows = new double[26];
        private (Vec3 Point, Vec3 Coupled, double Step, double Wrapped, double Angle, double Speed, double At, double Force, double Torque, double Set, int Flows, bool Broken, double Bearing, double Mesh) _begun;

        internal bool BrokeNow => Broken && !_begun.Broken;

        /// <summary>The one of its two parts that can move, its own first (none: neither).</summary>
        internal SceneBody? Mover => !ChildBody.IsStatic ? ChildBody : ParentBody is { IsStatic: false } p ? p : null;

        /// <summary>[kirbac-geri] What it pushed and how it stood as the step begins.</summary>
        internal void KeepPushes()
        {
            Array.Copy(Impulse, _begunRows, Impulse.Length);
            _begun = (PointImpulse, PointCoupled, WarmStep, PrevWrapped, Angle, Speed, AngleAt, ForceFilter, TorqueFilter, SetAngle, Flows, Broken, BearingFriction, MeshFriction);
        }

        internal void TakeBackPushes()
        {
            Array.Copy(_begunRows, Impulse, Impulse.Length);
            (PointImpulse, PointCoupled, WarmStep, PrevWrapped, Angle, Speed, AngleAt, ForceFilter, TorqueFilter, SetAngle, Flows, Broken, BearingFriction, MeshFriction) = _begun;
        }
    }

    public sealed partial class SceneCoupling
    {
        private (double Push, double High, double Step) _begun;

        internal void KeepPushes() => _begun = (Impulse, ImpulseHi, WarmStep);

        internal void TakeBackPushes() => (Impulse, ImpulseHi, WarmStep) = _begun;
    }

    public sealed partial class SceneTether
    {
        private (double Push, double Step, double Path, double Tension) _begun;
        private double[] _begunRope = Array.Empty<double>();

        /// <summary>[kirbac-geri] What it pulled and how it lay as the step begins.</summary>
        internal void KeepPushes()
        {
            _begun = (Impulse, WarmStep, Path, Tension);
            if (_begunRope.Length != RopeImpulse.Length) _begunRope = new double[RopeImpulse.Length];
            Array.Copy(RopeImpulse, _begunRope, _begunRope.Length);
            foreach (var w in Wraps) w.KeepLay();
        }

        internal void TakeBackPushes()
        {
            (Impulse, WarmStep, Path, Tension) = _begun;
            if (RopeImpulse.Length != _begunRope.Length) RopeImpulse = new double[_begunRope.Length];
            Array.Copy(_begunRope, RopeImpulse, _begunRope.Length);
            foreach (var w in Wraps) w.TakeBackLay();
        }
    }

    public sealed partial class TetherWrap
    {
        private (int Turns, double Angle, bool Laid, bool Off, bool Back, bool Past, double A, double B) _begun;

        internal void KeepLay() => _begun = (Turns, Angle, Laid, Off, Back, Past, TensionA, TensionB);

        internal void TakeBackLay() => (Turns, Angle, Laid, Off, Back, Past, TensionA, TensionB) = _begun;
    }

    /// <summary>
    /// [kirbac-geri] A joint is asked where its anchors will be at the substep's end, on the arcs their bodies go on, and what keeps it closed bends those arcs in turn
    /// (Mechanics/PhysicsScene.ChainAims.cs): each pass of a substep leaves a fifth of what the one before it left of that. Two weights that fly apart snap the light links between them
    /// straight; they come round at 370 rad/s from 170 half a millisecond before, and in the next one each pass was further off than the last: a joint stood open by 8 mm and the machine had
    /// two fifths more energy than there was. More passes only went further, and the arcs that do answer each other in so long a substep are not the motion's either. How fast a body turns
    /// as the step begins does not tell of it (<see cref="LimitOpenTurns"/>); that the passes do not settle does. The step is then taken back for what hangs together there
    /// (<see cref="TakeBack"/>) and lived again in substeps of half the length, and of half that, until they do. What it needed, it keeps for a while.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>What a pass may leave of the change the one before it made to where the anchors will be: the third pass's last change is then most of what was still to come.</summary>
        private const double SlowestSettling = 0.25;

        /// <summary>A change that is no matter (m/s): some micrometres in a substep.</summary>
        private const double SettledArc = 0.01;

        /// <summary>
        /// The shortest substep it asks for (s), a quarter of what a body's speed alone may (<see cref="MinSubstep"/>): strings of milligram parts turning at 10 000 to 35 000 rad/s went
        /// round by a radian in one of 31 µs, and one in fifteen hundred gained up to a seventh of its energy in a step. That fine it stays for the step that asked and no longer: a heap
        /// of jointed parts, kept so for half a second after a blow, cost four times as much.
        /// </summary>
        private const double LeastSettling = 5e-6;

        /// <summary>How often one step is taken back at most: each time it is half as long.</summary>
        private const int MostFiner = 10;

        private volatile bool _arcsLate;

        /// <summary>[kirbac-geri] How many steps were taken back for a finer one (for tests and the profiler).</summary>
        internal int StepsTakenBack { get; private set; }

        /// <summary>After a pass over a chain, <paramref name="moved"/> the change its aim took in the one before: one that does not settle asks for a finer substep. Its bodies are its own (chains go side by side).</summary>
        private void SeeArcsSettle(JointChain ch, double moved)
        {
            if (!(ch.AimMoved > SettledArc && ch.AimMoved > SlowestSettling * moved)) return;
            if (_crowded[Math.Max(0, ch.Island)] && ch.Aimed < 2 * Iterations) return;   // [birlikte-temas] (it is what touches that has not come to rest yet)
            double limit = _pass.H / 2;
            if (limit < LeastSettling) return;
            var own = new HashSet<int>();
            for (int i = 0; i < ch.Count; i++)
            {
                own.Add(ch.Jac[i].C);
                own.Add(ch.Jac[i].P);
            }

            double fastest = 0;
            foreach (int slot in own)
                if (Moves(slot)) fastest = Math.Max(fastest, _state[slot].W.Length);
            bool alone = !Touched(own);
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || !own.Contains(SolverIndex(i))) continue;
                b.ArcsLate = true;
                AskTurn(b, limit, Math.Max(1e-9, fastest), comesRound: false);
                if (alone) StaysFine(b, fastest);
            }

            _arcsLate = true;
        }

        /// <summary>How the wheels and propellers stand as the step begins, for a step that is taken back.</summary>
        private void KeepTurns()
        {
            if (_stepContacts == null) return;
            foreach (var w in Wheels)
                if (w.Body != null && !Aside(w.Body)) w.KeepTurn();
            foreach (var p in Propellers)
                if (p.Body != null && !Aside(p.Body)) p.KeepTurn();
        }

        /// <summary>For the tests: every step is taken back and lived the same way once more, which may change nothing.</summary>
        internal bool LivesTwice { get; set; }

        /// <summary>The step's substeps are done: what did not settle in them lives them again, finer.</summary>
        private void StepLateArcs()
        {
            bool finer = _arcsLate;
            if (finer) LiveFiner();
            if (LivesTwice && _again == null) RepeatAsLived();
            if (!finer) return;
            foreach (var b in Bodies)
                while (b.TurnLimit < MinSubstep) b.TurnLimit *= 2;
        }

        /// <summary>Those of each rate once more in as many substeps as they took (<see cref="SceneBody.LivedIn"/>), the slowest first, as they went.</summary>
        private void RepeatAsLived()
        {
            var rates = new SortedDictionary<int, List<SceneBody>>();
            foreach (var b in Bodies)
            {
                if (!rates.TryGetValue(b.LivedIn, out var some)) rates[b.LivedIn] = some = new List<SceneBody>();
                some.Add(b);
            }

            foreach (var (count, some) in rates)
            {
                _sameCount = count;
                if (count > 0) RepeatStep(some);
            }

            _sameCount = 0;
        }

        private int _sameCount;   // how many substeps those that live a step again take (0: what their limits ask for)

        /// <summary>Whoever goes in the substeps to come takes this many of them for the step.</summary>
        private void NoteLived(int count)
        {
            for (int i = 0; i < Bodies.Count; i++)
                if (!Asleep(i) && !Bodies[i].IsStatic) Bodies[i].LivedIn = count;
        }

        private void LiveFiner()
        {
            for (int k = 0; _arcsLate && k < MostFiner; k++)
            {
                _arcsLate = false;
                var late = new List<SceneBody>();
                foreach (var b in Bodies)
                {
                    if (b.ArcsLate && !b.IsStatic) late.Add(b);
                    b.ArcsLate = false;
                }

                if (_stepContacts == null || late.Count == 0) break;
                RepeatStep(late);
            }
        }

        /// <summary>
        /// The step's substeps once more for these and all that hangs together with them, from what it began with: every push, load, angle and lay that a step hands to the next, and not only where
        /// things stood. Lived the same way it comes out the same to the last bit (JointedTumbleTests): what is left out here shows there.
        /// </summary>
        internal void RepeatStep(IEnumerable<SceneBody> these)
        {
            if (_stepContacts == null) return;
            var contacts = new List<ContactSample>();
            CopyStepContacts(contacts);
            var again = TakeBack(these, contacts, true);
            TakeBackBegun(again);
            StepsTakenBack++;
            LiveAgain(again, true);
        }

        /// <summary>What the contacts pushed with as the step began (by rate, where the islands go at rates of their own): the tables themselves, new ones taken in their place.</summary>
        private readonly List<Dictionary<long, WarmImpulse>> _warmFrom = new List<Dictionary<long, WarmImpulse>>();

        private readonly Stack<Dictionary<long, WarmImpulse>> _warmSpare = new Stack<Dictionary<long, WarmImpulse>>();
        private bool _keepsWarm;   // until the step's first substep, or its rate's, is over

        private void KeepWarm()
        {
            if (!_keepsWarm) return;
            _keepsWarm = false;
            _warmFrom.Add(_warmNext);
            _warmNext = _warmSpare.Count > 0 ? _warmSpare.Pop() : new Dictionary<long, WarmImpulse>();
        }

        private void TakeBackWarm(Func<int, bool> lives)
        {
            foreach (var (key, w) in new List<KeyValuePair<long, WarmImpulse>>(_warm))
                if (lives(w.A) || lives(w.B)) _warm.Remove(key);
            foreach (var set in _warmFrom)
                foreach (var (key, w) in set)
                    if (lives(w.A) || lives(w.B)) _warm.TryAdd(key, w);
        }

        /// <summary>What a step hands to the next, as it was when this one began.</summary>
        private void TakeBackBegun(HashSet<SceneBody> again)
        {
            bool Reached(SceneBody? b) => b != null && again.Contains(b);
            bool Slot(int s) => s >= 0 && s < Bodies.Count && again.Contains(Bodies[s]);
            foreach (var b in again) b.TakeBackBegun();
            foreach (var j in Joints)
                if (Reached(j.ChildBody) || Reached(j.ParentBody)) j.TakeBackPushes();
            foreach (var c in Couplings)
                if (Reached(c.A.ChildBody) || Reached(c.A.ParentBody) || Reached(c.B.ChildBody) || Reached(c.B.ParentBody)) c.TakeBackPushes();
            foreach (var t in Tethers)
                if (Reached(t.A) || Reached(t.B)) t.TakeBackPushes();
            foreach (var o in Holds)
                if (Reached(o.Body)) o.TakeBackPushes();
            foreach (var g in _weldGroups)
                if (Slot(g.Rep)) TakeBackGroup(g);
            foreach (var p in _pairPushes)
                if (Reached(p.Body)) p.Given = false;
            foreach (var m in _chainMemories.Values)
                if (Reached(m.Body)) m.TakeBack();
            foreach (int slot in new List<int>(_soilLoad.Keys))
                if (Slot(slot)) _soilLoad.Remove(slot);

            // how long and how hard what touches had touched
            foreach (long key in new List<long>(_began.Keys))
            {
                var (a, b) = PairKeys.Of(key);
                if (!Slot(a) && !Slot(b)) continue;
                if (_beganFrom.TryGetValue(key, out var was)) _began[key] = was;
                else if (_began[key].Until > _stepFrom + 1e-9) _began.Remove(key);
            }

            // and what was told of it did not happen
            var ids = new HashSet<string>();
            foreach (var b in again) ids.Add(b.Id);
            foreach (var j in Joints)
                if (Reached(j.ChildBody) || Reached(j.ParentBody)) ids.Add(j.Id);
            for (int i = _events.Count - 1; i >= _eventsFrom; i--)
                if (ids.Contains(_events[i].Source)) _events.RemoveAt(i);
            _heard.RemoveAll(x => x.Time >= _stepFrom && Reached(x.Body));
            foreach (var b in again)
                if (_lastImpactReport.TryGetValue(b, out double last) && last >= _stepFrom) _lastImpactReport.Remove(b);
        }
    }
}
