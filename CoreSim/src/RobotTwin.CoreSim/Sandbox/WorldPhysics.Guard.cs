using System;
using System.Globalization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [dr-gecersiz-durum] The run stops at the first invalid state instead of carrying it on: when a step leaves a body with
    /// a position, turn or speed that is not a number (NaN) or infinite, every body is put back where the last good step
    /// left it, the run stops and says which body it was, what of it went wrong, and the deepest contact and the most open
    /// joint of that moment (a NaN spreads through contacts and joints within a step or two, and a chain pulled over a
    /// pulley went invalid in 30–40 ms with nothing said). The event is <see cref="EventCodes.InvalidState"/>; the API's
    /// step answers `invalid_state` and an experiment's run fails, so `experiment.regression` makes a test of it.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>What stopped the run: where and when.</summary>
        public sealed class InvalidState
        {
            public double Time { get; init; }
            public double LastValidTime { get; init; }
            public string Body { get; init; } = "";

            /// <summary>"position", "orientation", "velocity" or "angular velocity".</summary>
            public string Quantity { get; init; } = "";

            public string Contact { get; init; } = "";
            public string Joint { get; init; } = "";

            public string English =>
                $"Invalid state at {Time.ToString("0.#####", CultureInfo.InvariantCulture)} s: {Body}'s {Quantity} is not a finite number; " +
                $"every body is back where the step at {LastValidTime.ToString("0.#####", CultureInfo.InvariantCulture)} s left it and the run stopped" +
                (Contact.Length > 0 ? $"; deepest contact then: {Contact}" : "") + (Joint.Length > 0 ? $"; most open joint: {Joint}" : "");

            public string Turkish =>
                $"Geçersiz durum, {Time.ToString("0.#####", CultureInfo.InvariantCulture)} s: {Body} cisminin {TurkishQuantity} sonlu bir sayı değil; " +
                $"bütün cisimler {LastValidTime.ToString("0.#####", CultureInfo.InvariantCulture)} s'deki adımın bıraktığı yere kondu ve koşu durdu" +
                (Contact.Length > 0 ? $"; o an en derin temas: {Contact}" : "") + (Joint.Length > 0 ? $"; en açık eklem: {Joint}" : "");

            private string TurkishQuantity => Quantity switch
            {
                "position" => "konumu",
                "orientation" => "yönelimi",
                "velocity" => "hızı",
                _ => "açısal hızı"
            };
        }

        /// <summary>Thrown by <see cref="Advance"/> at an invalid state, and at every call after it (the run stays stopped).</summary>
        public sealed class InvalidStateException : Exception
        {
            public InvalidStateException(InvalidState state) : base(state.English) => State = state;

            public InvalidState State { get; }
        }

        /// <summary>The invalid state that stopped this run; null while it is valid.</summary>
        public InvalidState? Halted { get; private set; }

        private Vec3[] _goodPosition = Array.Empty<Vec3>(), _goodVelocity = Array.Empty<Vec3>(), _goodSpin = Array.Empty<Vec3>();
        private Quat[] _goodTurn = Array.Empty<Quat>();
        private int _goodCount;
        private double _goodTime;
        private long _guardSteps;

        /// <summary>Above this many bodies the good state is kept every 16th step (still a valid one), not every step.</summary>
        private const int GuardEveryStepUpTo = 4000;

        private static bool FiniteVec(Vec3 v) => double.IsFinite(v.X + v.Y + v.Z);

        private static bool FiniteQuat(Quat q) => double.IsFinite(q.W + q.X + q.Y + q.Z);

        /// <summary>
        /// Before a step: the state the last one left. Valid: kept as the good state. Not: the good state back, the run
        /// stopped, <see cref="InvalidStateException"/>.
        /// </summary>
        private void GuardState()
        {
            if (Halted != null) throw new InvalidStateException(Halted);
            var bodies = Scene.Bodies;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.IsStatic) continue;
                var p = b.Position;
                var q = b.Orientation;
                var v = b.Velocity;
                var w = b.AngularVelocity;
                if (double.IsFinite(p.X + p.Y + p.Z + q.W + q.X + q.Y + q.Z + v.X + v.Y + v.Z + w.X + w.Y + w.Z)) continue;
                string quantity = !FiniteVec(p) ? "position" : !FiniteQuat(q) ? "orientation" : !FiniteVec(v) ? "velocity" : "angular velocity";
                Halt(b, quantity);
                throw new InvalidStateException(Halted!);
            }

            if (bodies.Count > GuardEveryStepUpTo && _guardSteps++ % 16 != 0) return;
            if (_goodPosition.Length < bodies.Count)
            {
                int n = Math.Max(bodies.Count, 2 * _goodPosition.Length);
                Array.Resize(ref _goodPosition, n);
                Array.Resize(ref _goodTurn, n);
                Array.Resize(ref _goodVelocity, n);
                Array.Resize(ref _goodSpin, n);
            }

            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                _goodPosition[i] = b.Position;
                _goodTurn[i] = b.Orientation;
                _goodVelocity[i] = b.Velocity;
                _goodSpin[i] = b.AngularVelocity;
            }

            _goodCount = bodies.Count;
            _goodTime = Scene.Time;
        }

        private void Halt(SceneBody culprit, string quantity)
        {
            var bodies = Scene.Bodies;
            int n = Math.Min(_goodCount, bodies.Count);
            for (int i = 0; i < n; i++)
            {
                var b = bodies[i];
                if (b.IsStatic) continue;
                b.Position = _goodPosition[i];
                b.Orientation = _goodTurn[i];
                b.Velocity = _goodVelocity[i];
                b.AngularVelocity = _goodSpin[i];
            }

            for (int i = n; i < bodies.Count; i++)   // bodies made after the good state (a break, a cut): at rest where they are, if they can be
            {
                var b = bodies[i];
                if (b.IsStatic) continue;
                b.Velocity = Vec3.Zero;
                b.AngularVelocity = Vec3.Zero;
            }

            string name = culprit.Tag is WorldObject o && o.Name.Length > 0 ? o.Name : culprit.Id;
            Halted = new InvalidState
            {
                Time = Scene.Time, LastValidTime = _goodCount > 0 ? _goodTime : 0, Body = name, Quantity = quantity,
                Contact = Scene.CurrentPenetration > 0 ? Scene.CurrentPenetrationBodies : "",
                Joint = Scene.CurrentJointDrift > 0 ? Scene.CurrentJointDriftJoint : ""
            };
            Scene.Report(new PhysicsEvent(Scene.Time, name, PhysicsEventKind.Information, EventCodes.InvalidState, Halted.Turkish, Halted.English, Scene.Time, true));
        }
    }
}
