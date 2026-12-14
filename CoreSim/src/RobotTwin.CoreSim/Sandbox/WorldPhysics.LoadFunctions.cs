using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yuk-formul] The timed loads that follow functions (Sandbox/TimedLoad.Formulas.cs). A step gives the functions' mean over it, with
    /// the part a little into it (<see cref="ReadAhead"/>). A speed whose parts are functions is held in each of those parts; one whose size alone is a
    /// function is held along its vector, as a plain one is.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// How far into the step (s) a load reads the place of its part, going as it goes now. The force it finds there acts over the whole
        /// step, in n substeps: (n − 1)/2n of the step is where a spring written as −k·x neither gives energy nor takes any. Read where
        /// the step begins, it gave the part a little in every step, and a stiff one more and more.
        /// </summary>
        private double ReadAhead(SceneBody body)
        {
            double h = Math.Min(Scene.MaxSubstep, Math.Min(body.SubstepLimit, body.TurnLimit)), n = Math.Max(1, Math.Ceiling(Step / h - 1e-9));
            return Step * (n - 1) / (2 * n);
        }

        private void Follow(RunningLoad r, Quat turn, double from, double to)
        {
            var l = r.Load;
            var body = r.Piece ?? r.Item!.Body;
            var speed = body.Velocity + body.AngularVelocity.Cross(r.Point - body.Position);
            var now = new LoadState(Scene.Time, r.Point + speed * ReadAhead(body), speed);
            Vec3 World(Vec3 v) => l.Local ? turn.Rotate(v) : v;
            var sum = l.VectorSum(from, to, now);
            r.Way = l.Turning || sum.Dot(l.Vector) >= 0 ? 1 : -1;
            double most = l.Peak().Most;
            r.Level = most > 0 ? sum.Length / Step / most : 0;
            if (!l.IsSpeed)
            {
                Apply(r, World(sum / Step));
                return;
            }

            double a = Math.Max(0, from), b = Math.Min(l.Duration, to), eps = Math.Min(1e-7, (b - a) / 4);
            if (!(b > a)) return;
            Vec3 mean = sum / (b - a), first = l.VectorAt(a + eps, now), last = l.VectorAt(b - eps, now);
            r.Value = World(mean);
            var held = new List<Vec3>(3);   // the ways it is held, in the load's own axes
            if (l.Turning)
            {
                var (x, y, z) = l.Parts();
                if (x) held.Add(Vec3.UnitX);
                if (y) held.Add(Vec3.UnitY);
                if (z) held.Add(Vec3.UnitZ);
            }
            else held.Add(l.Vector.LengthSquared > 0 ? l.Vector.Normalized() : Vec3.UnitX);

            if (body is { IsStatic: true, IsKinematic: true } moved)
            {
                // a kinematic part goes as it is told, whatever it meets
                var v = l.Kind == TimedLoadKind.Spin ? moved.AngularVelocity : moved.Velocity;
                foreach (var way in held)
                {
                    var along = World(way);
                    v += along * (mean.Dot(way) - v.Dot(along));
                }

                if (l.Kind == TimedLoadKind.Spin) moved.AngularVelocity = v;
                else moved.Velocity = v;
                return;
            }

            if (r.Holds.Count == 0)
            {
                MakeHolds(r, held.Select(World).ToArray());
                Array.Clear(r.Ways, 0, 3);
            }

            for (int i = 0; i < r.Holds.Count; i++)
            {
                // as a plain held speed (GiveSpeed): straight over the step, the rest of the way gone in it, and what the steps before left of it
                var h = r.Holds[i];
                int k = r.HoldPart[i];
                var way = held[k];
                h.Direction = World(way);
                if (h.Saturated && r.HoldPart.IndexOf(k) == i) r.Ways[k] = h.Travel;
                double s0 = first.Dot(way), s1 = last.Dot(way), more = mean.Dot(way) - (s0 + s1) / 2 + (h.Saturated ? 0 : (r.Ways[k] - h.Travel) * 0.2 / Step);
                h.SpeedFrom = s0 + more;
                h.SpeedTo = s1 + more;
            }

            for (int k = 0; k < held.Count; k++) r.Ways[k] += mean.Dot(held[k]) * Step;
        }
    }
}
