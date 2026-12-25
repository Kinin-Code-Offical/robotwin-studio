using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [elle-cekme] A part of the running world taken hold of at a point and pulled after a place that moves: the hand of whoever
    /// watches. The point goes to the place as fast as it is far (it closes most of the way in a tenth of a second), by whatever force that
    /// takes up to the grip's. It is a held speed as the timeline's are (<see cref="SceneHold"/>): solved with the joints and the contacts, so
    /// a machine's link is pulled through its joints and a part against a wall presses on it; its work is in the energy books.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>A pull as it is now.</summary>
        public sealed class HandPull
        {
            public string ObjectId { get; internal set; } = string.Empty;

            /// <summary>The held point now, where it is pulled to (world, m), and the force on it over the last step (N).</summary>
            public Vec3 Point { get; internal set; }

            public Vec3 Target { get; internal set; }
            public Vec3 Force { get; internal set; }

            /// <summary>The most it pulls along each axis (N).</summary>
            public double Limit { get; internal set; }

            /// <summary>When it took hold (s).</summary>
            public double Since { get; internal set; }

            internal SceneBody Body = null!;
            internal Vec3 Local, At;
            internal Vec3 Led;   // where it is drawn to in this step: after the target, without its jumps (a mouse moves sixty times a second)
            internal readonly List<SceneHold> Holds = new List<SceneHold>();
            internal readonly List<Vec3> Given = new List<Vec3>();   // N·s in each hundredth of a second, for the clip it may become
        }

        /// <summary>The grip: so many times the weight of what moves with the part, and a newton at the least.</summary>
        private const double GripWeights = 12;

        /// <summary>How long the held point takes to close all but e⁻¹ of its way (s), the same for what it is drawn after, and the fastest it is drawn (m/s).</summary>
        private const double PullTime = 0.04, PullEase = 0.03, PullSpeed = 15;

        /// <summary>A recorded pull's samples (s), and how long one is recorded at most.</summary>
        private const double PullSample = 0.01, PullRecord = 120;

        /// <summary>The pull that holds a part now; null when none does.</summary>
        public HandPull? Pull { get; private set; }

        /// <summary>Takes hold of an object at a point of the world; false when it cannot move. One pull at a time: the one before is let go.</summary>
        public bool BeginPull(string objectId, Vec3 point, double? limit = null)
        {
            EndPull();
            if (!_items.TryGetValue(objectId, out var it) || PoseOf(objectId) is not { } pose) return false;
            var moving = SolidsOf(it).Where(b => !b.IsStatic).ToList();
            if (moving.Count == 0 || Nearest(moving, point) is not { } body) return false;
            double mass = LoadedBodies(it, true).SelectMany(g => g).Sum(b => Math.Max(0, b.Mass));
            Pull = new HandPull
            {
                ObjectId = it.Object.Id, Body = body, Local = body.Orientation.InverseRotate(point - body.Position), At = pose.Orientation.InverseRotate(point - pose.Position),
                Point = point, Target = point, Led = point, Since = Scene.Time, Limit = limit ?? Math.Max(1, GripWeights * 9.81 * mass)
            };
            TakeHold(Pull);
            return true;
        }

        /// <summary>Where the held point is pulled to from now on (world).</summary>
        public void MovePull(Vec3 target)
        {
            if (Pull != null && double.IsFinite(target.X + target.Y + target.Z)) Pull.Target = target;
        }

        /// <summary>Lets go. The pull as a timed load, its force as it was (<see cref="TimedLoad.Track"/>); null when none held or nothing was pulled.</summary>
        public TimedLoad? EndPull()
        {
            if (Pull is not { } pull) return null;
            foreach (var h in pull.Holds) Scene.Holds.Remove(h);
            Pull = null;
            while (pull.Given.Count > 0 && pull.Given[^1].LengthSquared == 0) pull.Given.RemoveAt(pull.Given.Count - 1);
            if (pull.Given.Count == 0) return null;
            var load = new TimedLoad
            {
                Target = pull.ObjectId, Kind = TimedLoadKind.Force, Start = pull.Since, Duration = pull.Given.Count * PullSample, Point = pull.At,
                TrackEvery = PullSample, Track = pull.Given.SelectMany(g => new[] { g.X / PullSample, g.Y / PullSample, g.Z / PullSample }).ToArray()
            };
            load.Vector = load.TrackPeak();
            return load.Vector.LengthSquared > 0 ? load : null;
        }

        /// <summary>An object's centre of mass now (world), all its solids together; null for one with none.</summary>
        public Vec3? CentreOf(string objectId) => _items.TryGetValue(objectId, out var it) && SolidsOf(it).ToList() is { Count: > 0 } solids ? MiddleOf(solids) : (Vec3?)null;

        private void TakeHold(HandPull pull)
        {
            if (pull.Holds.Count > 0) BookPull();   // [kirik-firlatma] (what it did on the part that has just broken)
            var asked = pull.Holds.Aggregate(Vec3.Zero, (sum, h) => sum + h.Direction * h.SpeedTo);
            foreach (var h in pull.Holds) Scene.Holds.Remove(h);
            pull.Holds.Clear();
            foreach (var axis in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
            {
                var h = new SceneHold(pull.Body, axis, false) { Local = pull.Local, Limit = pull.Limit, SpeedFrom = asked.Dot(axis), SpeedTo = asked.Dot(axis) };
                pull.Holds.Add(h);
                Scene.Holds.Add(h);
            }
        }

        private void StepPull()
        {
            if (Pull is not { } pull) return;
            pull.Point = pull.Body.ToWorld(pull.Local);
            pull.Led += (pull.Target - pull.Led) * (1 - Math.Exp(-Step / PullEase));
            var way = (pull.Led - pull.Point) / PullTime;
            if (way.Length > PullSpeed) way *= PullSpeed / way.Length;
            foreach (var h in pull.Holds) h.SpeedFrom = h.SpeedTo = way.Dot(h.Direction);
            Scene.Wake(pull.Body);
        }

        private void BookPull()
        {
            if (Pull is not { } pull) return;
            Vec3 force = Vec3.Zero, twist = Vec3.Zero;
            foreach (var h in pull.Holds)
            {
                force += h.Direction * h.Force;
                twist += h.StepTwist;
                Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, h.TakeWork(), PullSite);
            }

            _momentumSites.TryGetValue(PullSite, out var s);
            _momentumSites[PullSite] = (s.Linear + force * Step, s.Angular + twist);
            pull.Force = force;
            pull.Point = pull.Body.ToWorld(pull.Local);
            int bin = (int)Math.Floor((Scene.Time - Step / 2 - pull.Since) / PullSample);
            if (bin < 0 || bin * PullSample > PullRecord) return;
            while (pull.Given.Count <= bin) pull.Given.Add(Vec3.Zero);
            pull.Given[bin] += force * Step;
        }

        private const string PullSite = "elle çekme";
    }
}
