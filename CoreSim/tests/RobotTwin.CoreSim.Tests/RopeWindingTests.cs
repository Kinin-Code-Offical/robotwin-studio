using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ip-sarim] A rope comes off a part it went round and lies on it again, winds on a drum turn after turn, and holds on the drum its end is tied to.</summary>
    public class RopeWindingTests
    {
        private const double R = 0.03;

        private readonly ITestOutputHelper _out;

        public RopeWindingTests(ITestOutputHelper output) => _out = output;

        /// <summary>A bar thrown up from under a rope stretched between two posts: thrown back down by it, it falls free of it from there on.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(4)]
        public void ABarThrownAgainstARopeLeavesItAgain(double speed)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var bar = SceneBody.Cylinder("bar", R, 0.05, 0.5, new Vec3(0, 0, 1e-5), "steel");
            bar.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            s.AddBody(bar);
            bar.Velocity = new Vec3(0, 0, speed);
            var rope = new SceneTether(null, new Vec3(-0.3, 0, R), null, new Vec3(0.3, 0, R)) { Stiffness = 2e4, Length = 0.6 };
            rope.Wraps.Add(new TetherWrap(bar, Vec3.Zero, bar.Orientation.InverseRotate(Vec3.UnitY), R, 1, 0));   // it goes over the bar
            s.Tethers.Add(rope);
            double g = s.Gravity.Length, pull = 0, met = double.NaN, left = double.NaN;
            for (int i = 1; i <= 400; i++)
            {
                s.Step(0.25e-3);
                pull = Math.Max(pull, rope.Tension);
                if (rope.Tension > 0 && double.IsNaN(met)) met = i;
                if (rope.Tension == 0 && !double.IsNaN(met) && double.IsNaN(left)) left = i;
            }

            double e = 0.5 * 0.5 * speed * speed, now = 0.5 * 0.5 * bar.Velocity.LengthSquared + 0.5 * g * bar.Position.Z;
            _out.WriteLine($"thrown up at {speed} m/s: met the rope after {met * 0.25:F2} ms, left it after {left * 0.25:F2}, {pull:F0} N at the most; goes at {bar.Velocity.Z:F3} m/s with {now / e:P2} of its energy");
            Assert.True(bar.Velocity.Z < 0 && left > met);
            Assert.InRange(now / e, 0.9, 1.001);
            Assert.InRange(bar.AngularVelocity.Length, 0, 1e-6);
        }

        /// <summary>
        /// [ip-kesik] Two balls on a rope that goes over one wheel or two, thrown anyhow: they come round the wheels, past them, over their sides, and the rope comes off and on. It holds
        /// all the way, and nothing comes from nothing. Whenever an end stood within a wheel's circle, half a metre to the side of it even, the rope held nothing, and it was back,
        /// too long, as the end came out: of 2000 such pairs 174 had a tenth more energy than they began with, one 2400 times as much. By its stiffness and the substep a rope with no wheels
        /// has 6 % too much at some time as well.
        /// </summary>
        [Fact]
        public void NothingIsGainedByARopeWhoseEndsPassItsWheels()
        {
            const int scenes = 160;
            var over = new double[scenes];
            var lost = new int[scenes];
            System.Threading.Tasks.Parallel.For(0, scenes, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, n =>
            {
                var random = new Random(n);
                double Between(double a, double b) => a + (b - a) * random.NextDouble();
                var s = new PhysicsScene { Gravity = Vec3.Zero, AirDensity = 0, GroundEnabled = false };
                int wheels = 1 + random.Next(2);
                double radius = Between(0.02, 0.06), beyond = 0.25 * (wheels - 1);
                SceneBody Ball(string id, double x) => s.AddBody(SceneBody.Sphere(id, 0.005, Between(0.05, 0.2), new Vec3(x, Between(-0.1, 0.1), Between(-0.2, 0.2)), "steel"));
                SceneBody a = Ball("a", -Between(0.1, 0.3)), b = Ball("b", beyond + Between(0.1, 0.3));
                s.NoCollide.Add((a, b));
                Vec3 Thrown() => new Vec3(Between(-4, 4), Between(-2.4, 2.4), Between(-4, 4));
                (a.Velocity, b.Velocity) = (Thrown(), Thrown());
                var rope = new SceneTether(a, Vec3.Zero, b, Vec3.Zero) { Stiffness = Between(2000, 20000), Damping = Between(0, 2) };
                for (int i = 0; i < wheels; i++)
                    rope.Wraps.Add(new TetherWrap(null, new Vec3(0.25 * i, 0, 0), new Vec3(i * Between(-0.3, 0.3), 1, i * Between(-0.3, 0.3)).Normalized(), radius, random.Next(2) == 0 ? 1 : -1, Between(0, 0.5)));
                double laid = s.MeasureWrapped(rope);
                if (!(laid > 0)) return;   // (an end within a wheel to begin with)
                rope.Length = laid + Between(0, 0.05);
                s.Tethers.Add(rope);
                double began = 0;
                for (int i = 0; i <= 300; i++)
                {
                    if (i > 0) s.Step(1e-3);
                    double path = s.MeasureWrapped(rope), stretch = Math.Max(0, path - rope.Length), e = 0.5 * rope.Stiffness * stretch * stretch;
                    foreach (var ball in s.Bodies) e += 0.5 * ball.Mass * ball.Velocity.LengthSquared + 0.5 * ball.AngularVelocity.Dot(ball.InverseInertiaWorld().Inverse() * ball.AngularVelocity);
                    if (i == 0) began = e;
                    over[n] = Math.Max(over[n], e / began - 1);
                    if (!(path > 0)) lost[n]++;
                }
            });

            int most = Array.IndexOf(over, System.Linq.Enumerable.Max(over)), gone = System.Linq.Enumerable.Sum(lost);
            _out.WriteLine($"{over[most]:P2} more energy than there was at the most (pair {most}); the rope was nowhere in {gone} steps");
            Assert.InRange(over[most], 0, 0.1);
            Assert.Equal(0, gone);
        }

        /// <summary>A motor turns a drum five times round: the load on its rope, tied to the drum's rim or to a peg beside it, comes up by five turns of it.</summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(0.6)]
        [InlineData(1.4)]
        public void AWinchLiftsItsLoadTurnAfterTurn(double tied)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var drum = SceneBody.Cylinder("drum", R, 0.05, 2, Vec3.Zero, "steel");
            drum.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            drum.Collides = false;
            s.AddBody(drum);
            var shaft = s.AddJoint(JointKind.Hinge, drum, null, Vec3.Zero, Vec3.UnitY, "shaft");
            var load = s.AddBody(SceneBody.Box("load", new Vec3(0.04, 0.04, 0.04), 1, new Vec3(R, 0, -1.2), "steel"));
            var rope = new SceneTether(drum, drum.Orientation.InverseRotate(new Vec3(0, 0, R * tied)), load, new Vec3(0, 0, 0.02)) { Stiffness = 1e5, Damping = 200 };
            rope.Wraps.Add(new TetherWrap(drum, Vec3.Zero, drum.Orientation.InverseRotate(Vec3.UnitY), R, 1));
            rope.Length = s.MeasureWrapped(rope);
            s.Tethers.Add(rope);
            (shaft.Drive, shaft.TargetSpeed, shaft.MaxTorque) = (JointDrive.Velocity, 0, 100);
            for (int i = 0; i < 300; i++) s.Step(1e-3);
            double from = shaft.Angle, z = load.Position.Z, speed = 10;
            shaft.TargetSpeed = -speed;
            for (int i = 0; i < (int)Math.Round(5 * 2 * Math.PI / speed * 1000); i++) s.Step(1e-3);
            double turned = from - shaft.Angle, up = load.Position.Z - z;
            _out.WriteLine($"{turned / (2 * Math.PI):F3} turns lift the load by {up * 1e3:F2} mm, {turned * R * 1e3:F2} of rope wound; it lies {rope.Wraps[0].Angle / (2 * Math.PI):F2} turns round; the shaft holds {Math.Abs(shaft.DriveTorque):F3} N·m, {s.Gravity.Length * R:F3} of the load");
            Assert.InRange(up - turned * R, -2e-4, 2e-4);
            var loads = new List<BodyLoad>();
            BodyLoads.OfRope(rope, drum, loads);
            Vec3 force = Vec3.Zero, moment = Vec3.Zero;
            foreach (var l in loads) (force, moment) = (force + l.Force, moment + l.Torque + l.Point.Cross(l.Force));
            Assert.InRange((force + new Vec3(0, 0, rope.Tension)).Length / rope.Tension, 0, 1e-3);   // (the drum bears the load, at its rim)
            Assert.InRange((moment - new Vec3(0, rope.Tension * R, 0)).Length / (rope.Tension * R), 0, 1e-3);
            Assert.InRange(Math.Abs(shaft.DriveTorque) / (s.Gravity.Length * R), 0.98, 1.02);
        }

        /// <summary>A drum let go unwinds to the rope's end tied on its rim, goes on turning and winds it on the other way round: the load comes up again.</summary>
        [Fact]
        public void ADrumRunsPastItsRopesEndAndWindsItOnTheOtherWay()
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var drum = SceneBody.Cylinder("drum", R, 0.05, 2, Vec3.Zero, "steel");
            drum.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            drum.Collides = false;
            s.AddBody(drum);
            s.AddJoint(JointKind.Hinge, drum, null, Vec3.Zero, Vec3.UnitY, "shaft");
            const double m = 0.2, under = 0.4;
            var load = s.AddBody(SceneBody.Box("load", new Vec3(0.02, 0.02, 0.02), m, new Vec3(R, 0, -under), "steel"));
            load.Collides = false;
            var rope = new SceneTether(drum, drum.Orientation.InverseRotate(new Vec3(0, 0, R)), load, Vec3.Zero) { Stiffness = 1e5, Damping = 20 };
            rope.Wraps.Add(new TetherWrap(drum, Vec3.Zero, drum.Orientation.InverseRotate(Vec3.UnitY), R, 1));
            rope.Length = s.MeasureWrapped(rope);
            s.Tethers.Add(rope);
            double g = s.Gravity.Length, inertia = 0.5 * 2 * R * R, a = m * g / (m + inertia / (R * R)), lowest = 0, high = double.NegativeInfinity;
            double z0 = load.Position.Z;
            for (int i = 0; i < 1200; i++)
            {
                s.Step(0.5e-3);
                if (i == 200) Assert.InRange((z0 - load.Position.Z) / (0.5 * a * Math.Pow(0.1005, 2)), 0.98, 1.02);
                if (load.Position.Z < lowest) (lowest, high) = (load.Position.Z, double.NegativeInfinity);
                else high = Math.Max(high, load.Position.Z);
            }

            _out.WriteLine($"the load goes down {(z0 - lowest) * 1e3:F1} mm, unwinding {Math.PI / 2 * R * 1e3:F1} and a radius, and up again by {(high - lowest) * 1e3:F1}; it lies {rope.Wraps[0].Angle:F2} rad round, {(rope.Wraps[0].Back ? "the other way" : "as it did")}");
            Assert.True(rope.Wraps[0].Back);
            Assert.InRange(z0 - lowest, Math.PI / 2 * R, Math.PI / 2 * R + 1.2 * R);
            Assert.InRange(high - lowest, 0.02, z0 - lowest);
        }

        /// <summary>A rope that wound on turn after turn is one that goes on from a copy as from the first.</summary>
        [Fact]
        public void AWoundRopeGoesOnFromACopy()
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var drum = SceneBody.Cylinder("drum", R, 0.05, 2, Vec3.Zero, "steel");
            drum.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            drum.Collides = false;
            s.AddBody(drum);
            var shaft = s.AddJoint(JointKind.Hinge, drum, null, Vec3.Zero, Vec3.UnitY, "shaft");
            (shaft.Drive, shaft.TargetSpeed, shaft.MaxTorque) = (JointDrive.Velocity, -20, 100);
            var load = s.AddBody(SceneBody.Box("load", new Vec3(0.04, 0.04, 0.04), 1, new Vec3(R, 0.01, -1.2), "steel"));
            var rope = new SceneTether(drum, drum.Orientation.InverseRotate(new Vec3(0, 0, R)), load, Vec3.Zero) { Stiffness = 1e5, Damping = 200 };
            rope.Wraps.Add(new TetherWrap(drum, Vec3.Zero, drum.Orientation.InverseRotate(Vec3.UnitY), R, 1));
            rope.Length = s.MeasureWrapped(rope);
            s.Tethers.Add(rope);
            for (int i = 0; i < 700; i++) s.Step(1e-3);
            var copy = RobotTwin.CoreSim.Automation.StateCopy.Copy(s, Array.Empty<object>(), out _);
            for (int i = 0; i < 300; i++)
            {
                s.Step(1e-3);
                copy.Step(1e-3);
            }

            Assert.True(rope.Wraps[0].Angle > 2 * Math.PI);
            Assert.Equal(load.Position.Z, copy.Bodies[1].Position.Z);
            Assert.Equal(rope.Wraps[0].Angle, copy.Tethers[0].Wraps[0].Angle);
        }

        /// <summary>A rope laid round a fixed bollard with whole turns besides holds on it by all of them: e^(μθ) of what the light side pulls, no more.</summary>
        [Theory]
        [InlineData(1, 0.95, false)]
        [InlineData(1, 1.05, true)]
        [InlineData(2, 0.95, false)]
        [InlineData(2, 1.05, true)]
        public void ABollardHoldsByEveryTurn(int turns, double ofIt, bool slips)
        {
            const double mu = 0.15, light = 0.5;
            double most = Math.Exp(mu * (Math.PI + 2 * Math.PI * turns));
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var left = s.AddBody(SceneBody.Box("left", new Vec3(0.04, 0.04, 0.04), light, new Vec3(-R, 0, -0.5), "steel"));
            var right = s.AddBody(SceneBody.Box("right", new Vec3(0.04, 0.04, 0.04), light * most * ofIt, new Vec3(R, 0, -0.5), "steel"));
            var rope = new SceneTether(left, Vec3.Zero, right, Vec3.Zero) { Stiffness = 1e5, Damping = 200 };
            rope.Wraps.Add(new TetherWrap(null, Vec3.Zero, Vec3.UnitY, R, 1, mu) { Turns = turns });
            rope.Length = s.MeasureWrapped(rope);
            s.Tethers.Add(rope);
            for (int i = 0; i < 200; i++) s.Step(1e-3);   // (the rope stretches first)
            double before = right.Velocity.Z;
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            double speed = before - right.Velocity.Z, g = s.Gravity.Length, exact = 0.2 * g * (ofIt - 1) / (ofIt + 1);
            _out.WriteLine($"{turns} turns and a half hold {most:F2} times the light side: at {ofIt:P0} of it {speed * 1e3:F2} mm/s more in 0.2 s, {(slips ? exact * 1e3 : 0):F2} by the capstan");
            if (slips) Assert.InRange(speed / exact, 0.99, 1.01);
            else Assert.InRange(Math.Abs(speed), 0, 1e-3);
        }
    }
}
