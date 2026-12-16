using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lab-mekanizma] Overshot water wheels of random sizes: a tap over a wheel of buckets on a braked shaft, the water falling off it
    /// into the open. Nothing is told of buckets or of how they fill; whatever the wheel does, what the wheel and all the water turn
    /// about the shaft (Σ r × m·v) is what the water brought, what its weight turned and what the brake took, and the brake and the wheel
    /// have less than the water gave.
    /// </summary>
    public class RandomLabWaterWheelTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabWaterWheelTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        public void AWaterWheelTurnsByWhatItsWaterLoses(int seed)
        {
            var rng = new Random(seed * 7919 + 17);
            double In(double a, double b) => a + (b - a) * rng.NextDouble();
            double radius = In(0.06, 0.1), width = In(0.03, 0.05), hubR = radius * In(0.35, 0.5), flow = In(6, 15), drop = In(0.03, 0.12), off = radius * In(0.1, 0.5);
            int buckets = rng.Next(8, 13);
            const double Wall = 0.003, Height = 10;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hub = w.AddBody("cylinder", 2 * hubR, 2 * hubR, width, new WorldPose { Y = width / 2, Z = Height, Roll = 90 }, "PLA");
            var parts = new List<WorldObject>();
            foreach (double y in new[] { width / 2 + Wall, -width / 2 }) parts.Add(w.AddBody("cylinder", 2 * radius, 2 * radius, Wall, new WorldPose { Y = y, Z = Height, Roll = 90 }, "PLA"));
            double pitch = 2 * Math.PI / buckets, lip = 0.6 * pitch * radius;
            for (int k = 0; k < buckets; k++)
            {
                // a bucket: a board out from the hub and a lip at its end, turned back against the way the wheel goes
                double a = k * pitch, b = a - lip / 2 / radius;
                parts.Add(w.AddBody("box", Wall, width, radius - hubR, new WorldPose { X = hubR * Math.Sin(a), Z = Height + hubR * Math.Cos(a), Pitch = a * 180 / Math.PI }, "PLA"));
                parts.Add(w.AddBody("box", lip, width, Wall, new WorldPose { X = (radius - Wall) * Math.Sin(b), Z = Height + (radius - Wall) * Math.Cos(b), Pitch = b * 180 / Math.PI }, "PLA"));
            }

            foreach (var o in parts) w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = o.Id, ObjectB = hub.Id });
            var tap = w.AddBody("box", 0.016, width * 0.6, 0.016, new WorldPose { X = off, Z = Height + radius + drop }, "PLA");
            tap.IsStatic = true;
            tap.Parameters["liquid"] = "water";
            tap.Parameters["liquid.spacing"] = "0.004";
            tap.Parameters["liquid.flow"] = flow.ToString(CultureInfo.InvariantCulture);
            tap.Parameters["liquid.flow.dir"] = "-z";
            tap.Parameters["liquid.empty"] = "true";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var water = p.Liquids.Single().Body;
            water.AirDrag = false;
            var wheel = p.Scene.Bodies.Where(b => !b.IsStatic).ToList();
            foreach (var b in wheel)
            {
                b.LinearDrag = b.AngularDrag = 0;
                b.DragArea = Vec3.Zero;
            }

            var axis = new Vec3(0, 0, Height);
            var shaft = p.Scene.AddJoint(JointKind.Hinge, wheel.First(b => ReferenceEquals(b.Tag, hub)), null, axis, Vec3.UnitY, "shaft");
            // a brake at which it would turn at some two fifths of the stream's speed
            double stream = Math.Sqrt(2 * 9.80665 * (drop + radius / 2));
            shaft.SpringDamping = 0.5 * flow / 60 * 9.80665 * radius / (0.4 * stream / radius);

            (double Turning, double Energy, double Arm) Water(int from = 0)
            {
                double l = 0, e = 0, x = 0;
                for (int i = from; i < water.Count; i++)
                {
                    var q = water.Position(i) - axis;
                    var v = water.Velocity(i);
                    l += q.Z * v.X - q.X * v.Z;
                    e += 0.5 * v.LengthSquared + 9.80665 * q.Z;
                    x += q.X;
                }

                return (l * water.Mass, e * water.Mass, x * water.Mass);
            }

            double came = 0, weight = 0, brake = 0, broughtEnergy = 0, braked = 0;
            int had = 0;
            var before = Water();
            for (int i = 0; i < 1000; i++)
            {
                p.Advance(1e-3, null);
                var fresh = Water(had);
                // as it leaves the tap, straight down: what a new layer is pushed aside by in its first step, the stream under it is pushed the other
                // way by. Counted as brought, it opened the book by up to 1.8 % (thirty-two runs a tenth of a micrometre apart; 0.7 % so)
                for (int k = had; k < water.Count; k++) came -= (water.Position(k) - axis).X * water.Velocity(k).Z * water.Mass;
                broughtEnergy += fresh.Energy;
                had = water.Count;
                var now = Water();
                weight += 9.80665 * (before.Arm + now.Arm - fresh.Arm) / 2 * 1e-3;
                brake += shaft.SpringDamping * shaft.Speed * 1e-3;
                braked += shaft.SpringDamping * shaft.Speed * shaft.Speed * 1e-3;
                before = now;
            }

            double own = wheel.Sum(b => (b.Position - axis).Cross(b.Velocity * b.Mass).Y + b.SpinMomentum.Y), kept = wheel.Sum(b => b.KineticEnergy);
            double total = own + before.Turning, due = came + weight - brake, off2 = (total - due) / (Math.Abs(weight) + Math.Abs(brake)), gave = broughtEnergy - before.Energy;
            _out.WriteLine($"a wheel of {buckets} buckets, Ø{radius * 2000:F0} mm, under {flow:F1} L/min from {drop * 1000:F0} mm: {shaft.Speed:F2} rad/s after a second; turning {total * 1000:F3} mN·m·s for {due * 1000:F3} due ({off2:P2}); the water gave {gave * 1000:F1} mJ, the brake took {braked * 1000:F1}, the wheel has {kept * 1000:F1}");
            Assert.InRange(water.Count * water.Mass, 0.98 * p.LiquidSourceEmitted(tap.Id) * water.RestDensity, 1.001 * p.LiquidSourceEmitted(tap.Id) * water.RestDensity);
            Assert.True(shaft.Speed > 0.5, "the water turns it, the way its buckets hold it");
            Assert.InRange(Math.Abs(off2), 0, 0.015);
            Assert.True(braked + kept < gave, "no more than the water gave");
        }
    }
}
