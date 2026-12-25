using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ip-darbe] A rope over a pulley holds in a blow as a straight one does, one anywhere in a world leaves another part's blow as it is, and one drawn out
    /// of its pulley's plane pulls that way too.
    /// </summary>
    public class RopeInABlowTests
    {
        private const double R = 0.02;

        private readonly ITestOutputHelper _out;

        public RopeInABlowTests(ITestOutputHelper output) => _out = output;

        /// <summary>A weight hung on 0.5 m of rope, straight from the ceiling or over a peg without friction with as much again behind it, struck from above by a ball.</summary>
        [Theory]
        [InlineData(1, 0.2)]
        [InlineData(3, 0.2)]
        [InlineData(3, 2)]
        [InlineData(8, 0.5)]
        public void AStruckWeightHangsOnAWrappedRopeAsOnAStraightOne(double speed, double ballMass)
        {
            (Vec3[] V, double Pull) Strike(bool wrapped)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var weight = s.AddBody(SceneBody.Box("weight", new Vec3(0.06, 0.06, 0.02), 1, new Vec3(R, 0, 0), "steel"));
                var rope = wrapped
                    ? new SceneTether(null, new Vec3(-R, 0, 0.31), weight, new Vec3(0, 0, 0.01)) { Stiffness = 1e6, Damping = 200 }
                    : new SceneTether(null, new Vec3(R, 0, 0.51), weight, new Vec3(0, 0, 0.01)) { Stiffness = 1e6, Damping = 200 };
                if (wrapped) rope.Wraps.Add(new TetherWrap(null, new Vec3(0, 0, 0.51), Vec3.UnitY, R, 1, 0));
                rope.Length = wrapped ? 0.2 + Math.PI * R + 0.5 : 0.5;
                s.Tethers.Add(rope);
                for (int i = 0; i < 500; i++) s.Step(1e-3);   // hangs still
                var ball = s.AddBody(SceneBody.Sphere("ball", 0.01, ballMass, new Vec3(R + 0.02, 0, weight.Position.Z + 0.01 + 0.01 + 0.004), "steel"));
                ball.Velocity = new Vec3(0, 0, -speed);
                double pull = 0;
                var v = new Vec3[60];
                for (int i = 0; i < 60; i++)
                {
                    s.Step(0.25e-3);
                    pull = Math.Max(pull, rope.Tension);
                    v[i] = weight.Velocity;
                }

                return (v, pull);
            }

            var (straight, pullS) = Strike(false);
            var (over, pullW) = Strike(true);
            double off = straight.Zip(over, (p, q) => (p - q).Length).Max(), most = straight.Max(p => p.Length);
            _out.WriteLine($"{ballMass} kg at {speed} m/s: the weight goes up to {most:F3} m/s, {off:F4} otherwise on the wrapped rope; the most either pulls {pullS:F0} N, {pullW:F0} N");
            Assert.InRange(off / most, 0, 0.02);
            Assert.InRange(pullW / pullS, 0.98, 1.02);
        }

        /// <summary>A bar on a hinge falls on a block; a weight hanging over a peg three metres away has nothing to do with it.</summary>
        [Fact]
        public void ARopeElsewhereLeavesABlowAsItIs()
        {
            (double Speed, double Load)[] Run(bool rope)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var block = s.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(0.18, 0, -0.03), "steel"));
                block.IsStatic = true;
                var bar = s.AddBody(SceneBody.Box("bar", new Vec3(0.2, 0.02, 0.01), 0.3, new Vec3(0.1, 0, 0.05), "steel"));
                var hinge = s.AddJoint(JointKind.Hinge, bar, null, new Vec3(0, 0, 0.05), Vec3.UnitY, "hinge");
                bar.AngularVelocity = Vec3.UnitY * 12;
                bar.Velocity = bar.AngularVelocity.Cross(new Vec3(0.1, 0, 0));
                if (rope)
                {
                    var weight = s.AddBody(SceneBody.Box("weight", new Vec3(0.04, 0.04, 0.04), 1, new Vec3(3 + R, 0, 0), "steel"));
                    var t = new SceneTether(null, new Vec3(3 - R, 0, 0.3), weight, new Vec3(0, 0, 0.02)) { Stiffness = 1e6, Damping = 200, Length = 0.2 + Math.PI * R + 0.48 };
                    t.Wraps.Add(new TetherWrap(null, new Vec3(3, 0, 0.5), Vec3.UnitY, R, 1, 0));
                    s.Tethers.Add(t);
                }

                return Enumerable.Range(0, 60).Select(_ =>
                {
                    s.Step(0.5e-3);
                    return (hinge.Speed, hinge.ReactionForce.Length);
                }).ToArray();
            }

            var alone = Run(false);
            var beside = Run(true);
            double off = alone.Zip(beside, (p, q) => Math.Abs(p.Speed - q.Speed)).Max(), load = alone.Max(q => q.Load), other = beside.Max(q => q.Load);
            _out.WriteLine($"the bar strikes at 12 rad/s and goes back at {alone.Max(q => -q.Speed):F3}; with a rope elsewhere {off:E1} otherwise; its hinge holds {load:F0} N, {other:F0} N");
            Assert.InRange(off, 0, 1e-3);
            Assert.InRange(other / load, 0.999, 1.001);
        }

        /// <summary>A weight hung over a peg and drawn aside along the peg's own line swings back like the pendulum it is, and as far on the other side.</summary>
        [Fact]
        public void AWeightDrawnAlongThePegSwingsAsAPendulum()
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            const double hang = 0.5, aside = 0.05;
            var weight = s.AddBody(SceneBody.Sphere("weight", 0.01, 1, new Vec3(R, aside, -Math.Sqrt(hang * hang - aside * aside)), "steel"));
            var rope = new SceneTether(null, new Vec3(-R, 0, -0.1), weight, Vec3.Zero) { Stiffness = 1e6, Damping = 200, Length = 0.1 + Math.PI * R + hang };
            rope.Wraps.Add(new TetherWrap(null, Vec3.Zero, Vec3.UnitY, R, 1, 0));
            s.Tethers.Add(rope);
            double least = aside, first = double.NaN, period = 2 * Math.PI * Math.Sqrt(hang / s.Gravity.Length) * (1 + aside * aside / (16 * hang * hang));
            double was = aside;
            for (int i = 1; i <= 1500; i++)
            {
                s.Step(1e-3);
                double y = weight.Position.Y;
                if (double.IsNaN(first) && y <= 0) first = (i - y / (y - was)) * 1e-3;
                least = Math.Min(least, y);
                was = y;
            }

            _out.WriteLine($"across the middle after {first:F4} s, a quarter of a pendulum's {period / 4:F4}; {-least * 1e3:F2} mm on the other side of {aside * 1e3:F0}");
            Assert.InRange(first / (period / 4), 0.99, 1.01);
            Assert.InRange(-least / aside, 0.99, 1.001);
        }

        private static Vec3 Any(Random r, double size) => new Vec3(2 * r.NextDouble() - 1, 2 * r.NextDouble() - 1, 2 * r.NextDouble() - 1) * size;

        /// <summary>A rope round pulleys anyhow askew, each about its own axis: how fast it is said to grow as they move and turn is how fast it does.</summary>
        [Fact]
        public void ARopesLengthGrowsAsItsRunsSay()
        {
            var r = new Random(4);
            int laid = 0;
            double worst = 0;
            for (int t = 0; t < 4000; t++)
            {
                int n = r.Next(0, 3) + 2;
                var at = Enumerable.Range(0, n).Select(i => new Vec3(0.3 * i, 0, 0) + Any(r, 0.08)).ToArray();
                var q = Enumerable.Range(0, n).Select(_ => Quat.FromAxisAngle(Any(r, 1).Normalized(), 6 * r.NextDouble())).ToArray();
                Vec3[] v = at.Select(_ => Any(r, 1)).ToArray(), w = at.Select(_ => Any(r, 5)).ToArray(), own = at.Select(_ => Any(r, 0.02)).ToArray();
                var axis = at.Select(_ => t % 3 == 0 ? Vec3.UnitZ : (Vec3.UnitZ + Any(r, 0.7)).Normalized()).ToArray();
                if (t % 3 == 0) q = at.Select(_ => Quat.FromAxisAngle(Vec3.UnitZ, 6 * r.NextDouble())).ToArray();
                double[] radius = at.Select(_ => r.NextDouble() < 0.1 ? 0 : 0.01 + 0.05 * r.NextDouble()).ToArray();
                int[] side = at.Select(_ => r.Next(2) * 2 - 1).ToArray();

                bool Lay(double dt, out RopeRun[] runs, out double length)
                {
                    var turned = q.Select((o, i) => (Quat.FromAxisAngle(w[i].Normalized(), w[i].Length * dt) * o).Normalized()).ToArray();
                    var wraps = Enumerable.Range(0, n).Select(i => new TetherWrap(null, at[i] + v[i] * dt + turned[i].Rotate(own[i]), turned[i].Rotate(q[i].InverseRotate(axis[i])), radius[i], side[i])).ToArray();
                    runs = new RopeRun[n - 1];
                    length = 0;
                    for (int s = 0; s < n - 1; s++)
                    {
                        // (the ends are points, what lies between them circles)
                        RopeCircle Of(int i) => i == 0 || i == n - 1 ? RopeCircle.At(wraps[i].LocalCentre) : new RopeCircle(wraps[i]);
                        if (!RopeRun.Lay(Of(s), Of(s + 1), out runs[s])) return false;
                        length += (runs[s].To - runs[s].From).Length;
                        if (s == 0) continue;
                        var on = wraps[s];
                        double arc = Math.Atan2(on.Side * on.LocalAxis.Dot(runs[s - 1].OutTo.Cross(runs[s].OutFrom)), runs[s - 1].OutTo.Dot(runs[s].OutFrom));
                        length += on.Radius * (arc < 0 ? arc + 2 * Math.PI : arc);
                    }

                    return true;
                }

                const double dt = 1e-6;
                if (!Lay(0, out var now, out double here) || !Lay(dt, out _, out double after) || !Lay(-dt, out _, out double before)) continue;
                if (Math.Abs(after - before) > 1e-3) continue;   // (an arc closing on itself)
                double said = 0;
                Vec3 push = Vec3.Zero, turn = Vec3.Zero;
                for (int s = 0; s < n - 1; s++)
                {
                    Vec3 Speed(int i, Vec3 p) => v[i] + w[i].Cross(p - at[i]);
                    ref var run = ref now[s];
                    said += run.Along.Dot(Speed(s + 1, run.To) - Speed(s, run.From)) + run.TurnFrom.Dot(w[s]) + run.TurnTo.Dot(w[s + 1]);
                    turn += (run.To - run.From).Cross(run.Along) + run.TurnFrom + run.TurnTo;
                }

                laid++;
                worst = Math.Max(worst, Math.Abs((after - before) / (2 * dt) - said));
                Assert.InRange(turn.Length, 0, 1e-12);   // (and what it gives them all adds up to no turning)
            }

            _out.WriteLine($"{laid} ropes laid; the growth off by {worst:E1} m/s at the most, of up to some m/s");
            Assert.InRange(laid, 2000, 4000);
            Assert.InRange(worst, 0, 1e-6);
        }

        private static Vec3 Spin(SceneBody o)
        {
            var w = o.Orientation.InverseRotate(o.AngularVelocity);
            return o.Orientation.Rotate(new Vec3(w.X * o.Inertia.X, w.Y * o.Inertia.Y, w.Z * o.Inertia.Z));
        }

        /// <summary>
        /// Two weights and pulleys between them afloat, a stretched rope round them all, each pulley about an axis of its own: what they are given adds up to
        /// nothing, and what they gain is what the rope's stretch loses, however fine the substeps.
        /// </summary>
        [Fact]
        public void ARopeRoundAskewPulleysGivesNoMomentumAndNoEnergy()
        {
            double gained = 0, lost = 0, drift = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                (double Energy, double Momentum) Run(double h)
                {
                    var r = new Random(seed);
                    var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
                    var a = s.AddBody(SceneBody.Box("a", new Vec3(0.05, 0.04, 0.03), 0.4, Vec3.Zero, "steel"));
                    int n = 1 + r.Next(3);
                    var b = s.AddBody(SceneBody.Box("b", new Vec3(0.03, 0.04, 0.05), 0.6, new Vec3(0.25 * (n + 1), 0, 0), "steel"));
                    var rope = new SceneTether(a, new Vec3(0.025, 0.02, 0.01), b, new Vec3(-0.015, 0.02, -0.02)) { Stiffness = 2000 };
                    for (int i = 1; i <= n; i++)
                    {
                        var p = SceneBody.Cylinder("p" + i, 0.03, 0.02, 0.3, new Vec3(0.25 * i, i % 2 == 0 ? 0.06 : -0.06, 0) + Any(r, 0.03), "steel");
                        p.Orientation = Quat.FromAxisAngle(Any(r, 1).Normalized(), 0.8 * r.NextDouble());
                        s.AddBody(p);
                        rope.Wraps.Add(new TetherWrap(p, Any(r, 0.01), (Vec3.UnitZ + Any(r, 0.3)).Normalized() * (r.Next(2) * 2 - 1), 0.03, 1, r.Next(2) == 0 ? 0 : double.PositiveInfinity));
                        // (its side seen from the world: above the low ones, under the high ones, whichever way its own axis points)
                        var on = rope.Wraps[i - 1];
                        on.Side = p.Orientation.Rotate(on.LocalAxis).Z > 0 == (i % 2 == 0) ? -1 : 1;
                    }

                    rope.Length = s.MeasureWrapped(rope) - 0.01;
                    s.Tethers.Add(rope);
                    double Energy() => s.Bodies.Sum(o => o.KineticEnergy) + 0.5 * rope.Stiffness * Math.Pow(Math.Max(0, s.MeasureWrapped(rope) - rope.Length), 2);
                    double at = Energy();
                    s.MaxSubstep = h;
                    for (int i = 0; i < 30; i++) s.Step(1e-3);
                    Vec3 linear = Vec3.Zero, angular = Vec3.Zero;
                    double all = 0;
                    foreach (var o in s.Bodies)
                    {
                        linear += o.Velocity * o.Mass;
                        angular += o.Position.Cross(o.Velocity * o.Mass) + Spin(o);
                        all += o.Velocity.Length * o.Mass;
                    }

                    return (Energy() / at - 1, (linear.Length + angular.Length) / all);
                }

                var fine = Run(2.5e-5);
                (gained, lost, drift) = (Math.Max(gained, fine.Energy), Math.Max(lost, -fine.Energy), Math.Max(drift, fine.Momentum));
            }

            _out.WriteLine($"energy gained {gained:P2} at the most, lost {lost:P2}; momentum {drift:E1} of what moves");
            Assert.InRange(gained, 0, 0.002);
            Assert.InRange(lost, 0, 0.05);
            Assert.InRange(drift, 0, 1e-6);
        }

        /// <summary>A rope over a peg at a boom's tip bears on the boom there: held at its foot, the boom turns by both sides' pull.</summary>
        [Fact]
        public void ARopeOverABoomsTipTurnsTheBoom()
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            const double reach = 0.4, load = 2;
            var boom = s.AddBody(SceneBody.Box("boom", new Vec3(reach, 0.02, 0.02), 1, new Vec3(reach / 2, 0, 0), "steel"));
            var foot = s.AddJoint(JointKind.Fixed, boom, null, Vec3.Zero, Vec3.UnitY, "foot");
            var weight = s.AddBody(SceneBody.Box("weight", new Vec3(0.03, 0.03, 0.03), load, new Vec3(reach + R, 0, -0.3), "steel"));
            // down from the tip to the ground straight under it, and the weight on the other side
            var rope = new SceneTether(null, new Vec3(reach - R, 0, -0.5), weight, Vec3.Zero) { Stiffness = 1e5, Damping = 200, Length = 0.5 + Math.PI * R + 0.3 };
            rope.Wraps.Add(new TetherWrap(boom, new Vec3(reach / 2, 0, 0), Vec3.UnitY, R, 1, 0));
            s.Tethers.Add(rope);
            for (int i = 0; i < 1500; i++) s.Step(1e-3);
            double g = s.Gravity.Length, moment = foot.ReactionTorque.Length, exact = 2 * load * g * reach + 1 * g * reach / 2;
            _out.WriteLine($"the foot holds {moment:F3} N·m, {exact:F3} by the pull of both sides and the boom's own weight");
            Assert.InRange(moment / exact, 0.999, 1.001);
        }

        /// <summary>A second pulley put in the other way round, its axis pointing back, carries the rope as the first does.</summary>
        [Fact]
        public void APulleyPutInTheOtherWayRoundIsTheSamePulley()
        {
            double Falls(bool back)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var left = s.AddBody(SceneBody.Box("left", new Vec3(0.04, 0.04, 0.04), 1, new Vec3(-R, 0, -0.3), "steel"));
                var right = s.AddBody(SceneBody.Box("right", new Vec3(0.04, 0.04, 0.04), 1.5, new Vec3(0.3 + R, 0, -0.3), "steel"));
                var rope = new SceneTether(left, Vec3.Zero, right, Vec3.Zero) { Stiffness = 1e6, Damping = 1e3, Length = 0.6 + 0.3 + Math.PI * R };
                rope.Wraps.Add(new TetherWrap(null, Vec3.Zero, Vec3.UnitY, R, 1, 0));
                rope.Wraps.Add(new TetherWrap(null, new Vec3(0.3, 0, 0), back ? -Vec3.UnitY : Vec3.UnitY, R, back ? -1 : 1, 0));
                s.Tethers.Add(rope);
                for (int i = 0; i < 200; i++) s.Step(1e-3);
                return -0.3 - right.Position.Z;
            }

            double one = Falls(false), other = Falls(true);
            _out.WriteLine($"the heavier falls {one * 1e3:F3} mm in 0.2 s, {other * 1e3:F3} with the second pulley turned about");
            Assert.InRange(other - one, -1e-9, 1e-9);
        }
    }
}
