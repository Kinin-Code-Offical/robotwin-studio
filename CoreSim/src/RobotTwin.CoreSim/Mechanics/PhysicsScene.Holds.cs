using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yuk-cizelgesi] A body kept at a speed along one direction from outside, or turned at one about it, by whatever force
    /// or torque that takes (up to <see cref="Limit"/>): a hand, a test rig, a launcher. Solved with the joints and contacts,
    /// so it holds a part of a machine as exactly as a loose one, and its force is the one a load cell in it would read.
    /// </summary>
    public sealed partial class SceneHold
    {
        public SceneHold(SceneBody body, Vec3 direction, bool angular)
        {
            Body = body;
            Direction = direction.Normalized();
            Angular = angular;
        }

        public SceneBody Body { get; }

        /// <summary>Along it, or about it (unit, world axes); set again before a step when it turns with the body.</summary>
        public Vec3 Direction { get; set; }

        /// <summary>It turns the body about <see cref="Direction"/> instead of moving it along.</summary>
        public bool Angular { get; }

        /// <summary>The place it holds (the body's own frame, m from its centre of mass).</summary>
        public Vec3 Local { get; set; }

        /// <summary>The speed asked at the start and the end of the next step (m/s, rad/s), straight between them.</summary>
        public double SpeedFrom { get; set; }

        public double SpeedTo { get; set; }

        /// <summary>The most it pushes (N) or turns with (N·m); null: what it takes.</summary>
        public double? Limit { get; set; }

        /// <summary>
        /// [kirik-itis] It pushes with its <see cref="Limit"/>, along its direction only, and with less where that would take the body past the speed
        /// asked. The solver starts it from the limit: one that starts from nothing is worked up against what stops the body a pass at a time, and
        /// a 4 g piece the floor had stopped went on into it, 15 mm deep, under 240 of its 700 N.
        /// </summary>
        public bool Pushes { get; set; }

        /// <summary>Waiting when false: it does nothing.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>What it pushed (N) or turned with (N·m) along its direction, averaged over the last step.</summary>
        public double Force { get; internal set; }

        /// <summary>How far it has moved or turned the body along its direction (m, rad) since it was made.</summary>
        public double Travel { get; internal set; }

        /// <summary>It was at its <see cref="Limit"/> in the last step.</summary>
        public bool Saturated { get; internal set; }

        public Vec3 WorldPoint => Body.ToWorld(Local);

        /// <summary>The speed asked in the last substep, in the middle of it.</summary>
        internal double Asked { get; set; }

        internal double Impulse, StepImpulse, WorkSince, Elapsed;
        internal Vec3 StepTwist;   // what it gave over the step about the world's origin (N·m·s)

        private double _workFrom, _travelFrom;

        /// <summary>[kirik-firlatma] What it has booked as the step begins, for a step that is taken back.</summary>
        internal void KeepBooks() => (_workFrom, _travelFrom, _begun) = (WorkSince, Travel, (Impulse, WarmStep, Saturated));

        private (double Push, double Step, bool Saturated) _begun;

        internal void TakeBackPushes() => (Impulse, WarmStep, Saturated) = _begun;   // [kirbac-geri]

        internal void TakeBackBooks()
        {
            (WorkSince, Travel) = (_workFrom, _travelFrom);
            (StepImpulse, StepTwist, Force) = (0, Vec3.Zero, 0);
        }

        internal double TakeWork()
        {
            double w = WorkSince;
            WorkSince = 0;
            return w;
        }
    }

    /// <summary>[yuk-cizelgesi] A force at a place and a torque on a body, put there from outside for the next step (world axes).</summary>
    public readonly struct AppliedLoad
    {
        public AppliedLoad(SceneBody body, Vec3 point, Vec3 force, Vec3 torque, bool spread)
        {
            Body = body;
            Point = point;
            Force = force;
            Torque = torque;
            Spread = spread;
        }

        public SceneBody Body { get; }
        public Vec3 Point { get; }
        public Vec3 Force { get; }
        public Vec3 Torque { get; }

        /// <summary>It acts all through the body, as its weight does, not at a place on it.</summary>
        public bool Spread { get; }
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>[yuk-cizelgesi] What holds bodies at a speed (see <see cref="SceneHold"/>).</summary>
        public List<SceneHold> Holds { get; } = new List<SceneHold>();

        /// <summary>[yuk-cizelgesi] The forces and torques a timed load puts on the bodies in this step, for the reports and the pictures; the world writes it before each step.</summary>
        public List<AppliedLoad> Applied { get; } = new List<AppliedLoad>();

        /// <summary>What a hold may push at most where it names no limit (m/s² of what it feels): far past any machine, and finite where it is asked to move what is bolted down.</summary>
        private const double HoldGrip = 1e5;

        private bool IsHold(in Row r) => r.Joint < 0 && ~r.Joint >= Tethers.Count;

        private SceneHold HoldOf(in Row r) => Holds[~r.Joint - Tethers.Count];

        private void BeginHolds()
        {
            foreach (var o in Holds)
            {
                if (SitsOut(o.Body)) continue;
                o.StepImpulse = 0;
                o.StepTwist = Vec3.Zero;
                o.Elapsed = 0;
                o.Saturated = false;
                if (_stepContacts != null) o.KeepBooks();   // [kirik-firlatma]
            }
        }

        /// <summary>[kirik-firlatma] The step's push of what holds a body that is taken back: it came from outside, and comes again.</summary>
        private void TakeBackHolds(HashSet<SceneBody> reached)
        {
            foreach (var o in Holds)
            {
                if (!reached.Contains(o.Body)) continue;
                var push = o.Angular ? Vec3.Zero : o.Direction * o.StepImpulse;
                _momLinear[(int)MomentumSource.Outside] -= push;
                _momAngular[(int)MomentumSource.Outside] -= o.StepTwist;
                _momLinear[(int)MomentumSource.Ground] += push;
                _momAngular[(int)MomentumSource.Ground] += o.StepTwist;
                o.TakeBackBooks();
            }
        }

        /// <summary>[kirik-firlatma] Between two steps: a body thrown from outside, at this speed and turning so from now on. What that gave it (N·s, N·m·s about the world's origin).</summary>
        internal (Vec3 Linear, Vec3 Angular) Throw(SceneBody body, Vec3 velocity, Vec3 spin)
        {
            var (p0, l0) = Own(body, body.Mass, body.Inertia);
            (body.Velocity, body.AngularVelocity) = (velocity, spin);
            var (p1, l1) = Own(body, body.Mass, body.Inertia);
            _momLinear[(int)MomentumSource.Outside] += p1 - p0;
            _momAngular[(int)MomentumSource.Outside] += l1 - l0;
            Wake(body);
            return (p1 - p0, l1 - l0);
        }

        /// <summary>The holds' rows: one each, a motor's of the speed asked in the middle of the substep.</summary>
        private void PrepareHolds(double h)
        {
            for (int k = 0; k < Holds.Count; k++)
            {
                var o = Holds[k];
                int c = TetherSlot(o.Body);
                if (!o.Enabled || c < 0 || Bodies[c].IsStatic || Asleep(c))
                {
                    o.Impulse = 0;
                    continue;
                }

                double at = _pairStep > 0 ? Math.Min(1, (o.Elapsed + 0.5 * h) / _pairStep) : 0.5;
                o.Elapsed += h;
                var d = o.Direction;
                Vec3 arm = Vec3.Zero;
                int slot = c;
                if (InWeldGroup(c)) slot = SolverIndex(c);
                if (!o.Angular) arm = o.WorldPoint - _state[slot].X;
                Vec3 lc = o.Angular ? Vec3.Zero : d, ac = o.Angular ? d : arm.Cross(d);
                double mass = RowMass(-1, slot, Vec3.Zero, Vec3.Zero, lc, ac), target = o.SpeedFrom + (o.SpeedTo - o.SpeedFrom) * at;
                ref var s = ref _state[slot];
                double most = o.Limit is { } limit ? Math.Max(0, limit) * h : mass * (HoldGrip * h + 2 * Math.Abs(target - lc.Dot(s.V) - ac.Dot(s.W)));
                if (o.Pushes) o.Impulse = most;
                o.Asked = target;
                AddRow(new Row
                {
                    P = -1, C = slot, Joint = ~(Tethers.Count + k), Slot = 0, LC = lc, AC = ac, Mass = mass,
                    Target = target, Lo = o.Pushes ? 0 : -most, Hi = most, Type = RowType.Motor, Angular = o.Angular
                });
            }
        }

        /// <summary>A hold's push over the substep: its force, its work, how far it went, and its momentum from outside the scene rather than from the ground.</summary>
        private void FinishHold(ref Row r, int i)
        {
            var o = HoldOf(r);
            double imp = o.Impulse, travel = RowTravel(ref r);
            o.StepImpulse += imp;
            o.StepTwist += _state[r.C].X.Cross(r.LC * imp) + r.AC * imp;
            o.WorkSince += PushWork(i, ref r, imp);
            o.Travel += travel;
            if (o.Limit != null && Math.Abs(imp) >= r.Hi * (1 - 1e-9)) o.Saturated = true;
            var linear = r.LC * imp;
            var angular = _state[r.C].X.Cross(linear) + r.AC * imp;
            _momLinear[(int)MomentumSource.Ground] -= linear;
            _momAngular[(int)MomentumSource.Ground] -= angular;
            _momLinear[(int)MomentumSource.Outside] += linear;
            _momAngular[(int)MomentumSource.Outside] += angular;
        }

        private void EndHolds(double dt)
        {
            foreach (var o in Holds) o.Force = o.StepImpulse / dt;
        }
    }
}
