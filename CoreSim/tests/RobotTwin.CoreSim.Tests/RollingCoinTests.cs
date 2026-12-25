using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>A disc on its rim: rolling, it loses what rolling resistance takes and no more; tipping over its corner, not even that.</summary>
    public class RollingCoinTests
    {
        private readonly ITestOutputHelper _out;

        public RollingCoinTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// [egik-tekerlek] [yuvarlanan-para] A coin rolled 5° or 15° off upright, in a curve. On the ground it was rubbed as if its whole width lay flat, and at 15° its rim's fixed
        /// points struck the floor one after the other and it hopped: it lost 1.5 to 10 times what rolling takes, fell the other way at 5°, and on a slab went another way than on the ground.
        /// </summary>
        [Theory]
        [InlineData("steel", 5, 0.5)]
        [InlineData("steel", 5, 1)]
        [InlineData("steel", 15, 0.5)]
        [InlineData("steel", 15, 1)]
        [InlineData("PLA", 15, 1)]
        public void ACoinRolledAtATiltLosesWhatRollingTakes(string material, double tilt, double speed)
        {
            var (slab, onSlab) = Rolled(material, tilt, speed, false);
            var (ground, onGround) = Rolled(material, tilt, speed, true);
            _out.WriteLine($"lost, of what rolling takes: {slab:F3} on a slab, {ground:F3} on the ground; its tilt after 0.17 s {onSlab:F2}° and {onGround:F2}°");
            Assert.InRange(slab, 0.98, 1.05);
            Assert.InRange(ground, 0.98, 1.05);
            Assert.InRange(onSlab - onGround, -0.3, 0.3);
        }

        private static (double Lost, double Tilt) Rolled(string material, double tilt, double speed, bool ground)
        {
            const double R = 0.0125, H = 0.002, M = 0.0075;
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false, GroundEnabled = ground, GroundMaterial = material, MaxSubstep = 1.25e-4 };
            if (!ground) s.AddBody(SceneBody.StaticBox("slab", new Vec3(4, 4, 0.02), new Vec3(0, 0, -0.01), Quat.Identity, material));
            var g = s.AddBody(SceneBody.Cylinder("coin", R, H, M, Vec3.Zero, material));
            g.Orientation = Quat.FromAxisAngle(Vec3.UnitX, tilt * Math.PI / 180 - Math.PI / 2);
            var low = Lowest();
            g.Position = new Vec3(0, 0, -low.Z);
            g.AngularVelocity = Axle() * (speed / R);
            g.Velocity = low.Cross(g.AngularVelocity);
            double crr = Materials.Pair(material, material).RollingResistance, takes = 0;
            for (int i = 0; i < 20; i++) s.Step(1e-3);
            double had = Energy(), up = g.Velocity.Z;
            for (int i = 0; i < 150; i++)
            {
                s.Step(1e-3);
                double load = M * (9.80665 + (g.Velocity.Z - up) / 1e-3);
                up = g.Velocity.Z;
                var level = Axle() - Vec3.UnitZ * Axle().Z;
                takes += crr * load * R * Math.Abs(g.AngularVelocity.Dot(level.Normalized())) * 1e-3;
            }

            return ((had - Energy()) / takes, Math.Asin(Axle().Z) * 180 / Math.PI);

            Vec3 Axle() => g.Orientation.Rotate(Vec3.UnitZ);

            Vec3 Lowest()
            {
                var a = Axle();
                return (a * a.Z - Vec3.UnitZ).Normalized() * R + a * (a.Z > 0 ? -H / 2 : H / 2);
            }

            double Energy()
            {
                double spin = g.AngularVelocity.Dot(Axle()), across = g.AngularVelocity.LengthSquared - spin * spin;
                return 0.5 * M * (g.Velocity.LengthSquared + R * R / 2 * spin * spin + (R * R / 4 + H * H / 12) * across) + M * 9.80665 * g.Position.Z;
            }
        }

        /// <summary>
        /// [yuvarlanan-para] A steel disc wobbling round on its rim, its middle at rest (Ω² = 4g / (R·sin α)), in substeps of 0.5 ms: 0.2 to 0.6 s on it loses what rolling takes, and leans round
        /// as fast as its tilt says. Its rim's lowest place runs 0.4 mm on in a substep; held where the substep began, it lost thirty times as much at 30° and hopped 0.7 mm.
        /// </summary>
        [Theory]
        [InlineData(60)]
        [InlineData(30)]
        [InlineData(15)]
        public void ADiscWobblingOnItsRimLosesWhatRollingTakes(double from)
        {
            const double R = 0.0125, H = 0.0002, M = 0.0075, G = 9.80665;
            double tilt = from * Math.PI / 180, round = Math.Sqrt(4 * G / (R * Math.Sin(tilt)));
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false, GroundEnabled = false, MaxSubstep = 5e-4 };
            s.AddBody(SceneBody.StaticBox("slab", new Vec3(4, 4, 0.02), new Vec3(0, 0, -0.01), Quat.Identity, "steel"));
            var g = s.AddBody(SceneBody.Cylinder("disc", R, H, M, new Vec3(0, 0, R * Math.Sin(tilt) + H / 2 * Math.Cos(tilt)), "steel"));
            g.Orientation = Quat.FromAxisAngle(Vec3.UnitX, tilt);
            var down = (Axle() * Axle().Z - Vec3.UnitZ).Normalized();
            g.AngularVelocity = down * (-round * Math.Sin(tilt));
            double crr = Materials.Pair("steel", "steel").RollingResistance, takes = 0, had = 0, up = 0, highest = 0, went = 0, wanted = 0;
            var was = Axle();
            for (int i = 0; i < 600; i++)
            {
                s.Step(1e-3);
                var axle = Axle();
                double level = Math.Sqrt(1 - axle.Z * axle.Z);
                if (i == 199) (had, was) = (Energy(), axle);
                if (i >= 200)
                {
                    double load = M * (G + (g.Velocity.Z - up) / 1e-3);
                    takes += crr * load * R * Math.Abs(g.AngularVelocity.Dot(new Vec3(axle.X, axle.Y, 0)) / level) * 1e-3;
                    went += Math.Asin((was.X * axle.Y - was.Y * axle.X) / (level * Math.Sqrt(1 - was.Z * was.Z)));
                    wanted += Math.Sqrt(4 * G / (R * level)) * 1e-3;
                    highest = Math.Max(highest, g.Position.Z - R * level - H / 2 * axle.Z);
                    was = axle;
                }

                up = g.Velocity.Z;
            }

            double lost = (had - Energy()) / takes, turned = Math.Abs(went) / wanted;
            _out.WriteLine($"{from}°: lost {lost:F3} of what rolling takes ({takes * 1e6:F2} µJ), went round at {turned:F3} of what its tilt says, at most {highest * 1e6:F2} µm off the slab");
            Assert.InRange(lost, 0.95, 1.05);
            Assert.InRange(turned, 0.93, 1.07);
            Assert.True(highest < 1e-6, $"it hopped {highest * 1e6:F1} µm");

            Vec3 Axle() => g.Orientation.Rotate(Vec3.UnitZ);

            double Energy()
            {
                double spin = g.AngularVelocity.Dot(Axle()), across = g.AngularVelocity.LengthSquared - spin * spin;
                return 0.5 * M * (g.Velocity.LengthSquared + R * R / 2 * spin * spin + (R * R / 4 + H * H / 12) * across) + M * G * g.Position.Z;
            }
        }

        /// <summary>
        /// [devrilme-direnci] A steel cylinder let go on its corner falls as the closed form says, ω² = 2mg(h₀ − h)/(I + mr²): what it falls behind by is half a substep, and halves with it.
        /// Its rolling resistance held it back too, though it rolls nowhere: 0.33 % behind at 62.5 µs and 0.44 % at 125 µs, 40 ms on, and never under 0.2 %.
        /// </summary>
        [Fact]
        public void TippingOverACornerIsNoRolling()
        {
            double coarse = Behind(1.25e-4), fine = Behind(6.25e-5);
            _out.WriteLine($"behind the closed form 40 ms on: {100 * coarse:F3} % at 125 µs, {100 * fine:F3} % at 62.5 µs");
            Assert.InRange(coarse, 0, 0.0025);
            Assert.InRange(fine, 0, 0.6 * coarse);

            static double Behind(double substep)
            {
                const double R = 0.0065, H = 0.0125, M = 0.005, From = 40 * Math.PI / 180;
                var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false, MaxSubstep = substep };
                s.AddBody(SceneBody.StaticBox("slab", new Vec3(0.4, 0.4, 0.02), new Vec3(0, 0, -0.01), Quat.Identity, "steel"));
                var g = s.AddBody(SceneBody.Cylinder("rod", R, H, M, new Vec3(0, 0, Height(From)), "steel"));
                g.Orientation = Quat.FromAxisAngle(Vec3.UnitY, From);
                for (int i = 0; i < 40; i++) s.Step(1e-3);
                double lean = Math.Acos(Math.Abs(g.Orientation.Rotate(Vec3.UnitZ).Z)), inertia = M * (3 * R * R + H * H) / 12 + M * (R * R + H * H / 4);
                return 1 - g.AngularVelocity.Length / Math.Sqrt(2 * M * 9.80665 * (Height(From) - Height(lean)) / inertia);

                static double Height(double lean) => R * Math.Sin(lean) + H / 2 * Math.Cos(lean);
            }
        }

        /// <summary>[kucuk-donus] A ball rolls down a slope at 5/7·g·sin θ whatever its size (less what rolling takes, the same share of every size).</summary>
        [Fact]
        public void ABallOfAFifthOfAMillimetreRollsAsAnyOther()
        {
            var speeds = new List<double>();
            foreach (double radius in new[] { 0.01, 0.0005, 0.00025, 0.0001 })
            {
                double mass = 7850 * 4 / 3.0 * Math.PI * radius * radius * radius, slope = 5 * Math.PI / 180;
                var scene = new PhysicsScene { AirDensity = 0, Gravity = new Vec3(9.81 * Math.Sin(slope), 0, -9.81 * Math.Cos(slope)) };
                var ball = SceneBody.Sphere("ball", radius, mass, new Vec3(0, 0, radius), "steel");
                ball.LinearDrag = ball.AngularDrag = 0;
                scene.AddBody(ball);
                scene.Step(0.05);
                double from = ball.Velocity.X, began = scene.Time;
                while (scene.Time < 0.25 - 1e-9) scene.Step(1e-3);
                speeds.Add((ball.Velocity.X - from) / (scene.Time - began) / (5 / 7.0 * 9.81 * Math.Sin(slope)));
                _out.WriteLine($"{radius * 2000:0.0#} mm: {speeds[^1]:F4} of 5/7·g·sin θ");
            }

            Assert.All(speeds, x => Assert.InRange(x, 0.95, 1));
            Assert.All(speeds, x => Assert.InRange(x / speeds[0], 0.999, 1.001));
        }
    }
}
