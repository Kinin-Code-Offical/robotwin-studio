using System;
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
    /// [d5-5] [d20-17] Parts grow with their temperature (Sandbox/WorldPhysics.Expansion.cs): a hot steel cube stands taller
    /// by α·ΔT over its half height, and a steel shaft in a bronze bush seizes once it has grown past the bush's running
    /// clearance (0.25 % of the bore: about 208 K hotter than the room for steel in a cold housing).
    /// </summary>
    public class ThermalExpansionTests
    {
        private readonly ITestOutputHelper _out;

        public ThermalExpansionTests(ITestOutputHelper output) => _out = output;

        private static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

        private static double Top(double tempC)
        {
            var w = new WorldDocument();
            var cube = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), "steel");
            cube.IsStatic = true;
            cube.Parameters["temperature"] = F(tempC);
            w.Environment.AmbientC = 20;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 60; i++) p.Advance(1e-3, null);   // past the first thermal step (50 ms)
            Assert.True(p.Scene.Raycast(new Vec3(0, 0, 1), new Vec3(0, 0, -1), 2, out var hit, ground: false));
            return 1 - hit.Distance;
        }

        [Fact]
        public void AHotSteelCubeStandsTallerByItsExpansion()
        {
            double cold = Top(20), hot = Top(520);
            double alpha = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel").Alpha;
            double theory = alpha * 500 * 0.05;   // it grows about its middle: its top rises by half its height's growth
            _out.WriteLine($"top at 20 °C {cold * 1000:F4} mm, at 520 °C {hot * 1000:F4} mm: {(hot - cold) * 1e6:F1} µm (α·ΔT·h/2 = {theory * 1e6:F1} µm)");
            ValidationRecord.Gather("heat.expansion", 0, 2, (hot - cold, theory), Expansion);   // [d21-1b]
            Assert.InRange(hot - cold, 0.97 * theory, 1.03 * theory);
        }

        /// <summary>
        /// [isi-uyku] A 10 mm part that warms from 20 to 60 °C on a table over eight seconds, as an LED does: it wakes each time its surface
        /// has grown by 5 µm, not at every step of its size (a fifth of a micrometre), and its shape follows the heat awake or asleep.
        /// </summary>
        [Fact]
        public void ASmallPartThatWarmsUpStaysAtRest()
        {
            var w = new WorldDocument();
            var part = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose(), "pla");
            w.Environment.AmbientC = 20;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.Single(b => !b.IsStatic);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            Assert.True(p.Scene.IsSleeping(body), "it rests before it warms");
            double drawn = body.Shape!.Volume, alpha = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("pla").Alpha;
            int woken = 0, awake = 0;
            bool was = true;
            for (int i = 0; i < 8000; i++)
            {
                p.SetTemperature(part.Id, 20 + 40 * i / 8000.0);
                p.Advance(1e-3, null);
                bool asleep = p.Scene.IsSleeping(body);
                if (was && !asleep) woken++;
                if (!asleep) awake++;
                was = asleep;
            }

            double grown = alpha * 40 * body.Shape!.BoundingRadius, k = 1 + alpha * (p.TemperatureOf(part.Id) - 20);
            _out.WriteLine($"its surface grew {grown * 1e6:F1} µm: woken {woken} times, awake {awake / 80.0:F0} % of the time");
            Assert.InRange(woken, (int)(grown / 5e-6) - 1, (int)(grown / 5e-6) + 1);
            Assert.True(awake < 3000, $"awake for {awake} of 8000 ms");
            Assert.InRange(body.Shape.Volume / drawn, k * k * k - 7e-5, k * k * k + 7e-5);   // (its size goes by steps of 2e-5)
        }

        /// <summary>
        /// [isi-genlesme] A wheel of 96 corners a side stays one as it warms: seen from the side, all round, its rim stands where the drawn
        /// one's does times 1 + α·ΔT. Built again from the 64 corners it touches things with, it was 0.1 % smaller at 50 °C instead of 0.6 % larger.
        /// </summary>
        [Fact]
        public void AWarmWheelKeepsItsCorners()
        {
            const double r = 0.05;
            var points = new System.Collections.Generic.List<Vec3>();
            for (int i = 0; i < 96; i++)
                for (int side = -1; side <= 1; side += 2)
                    points.Add(new Vec3(r * Math.Cos(2 * Math.PI * i / 96), r * Math.Sin(2 * Math.PI * i / 96), side * 0.01));
            var drawn = CollisionShape.ConvexHull(points);
            var w = new WorldDocument();
            var wheel = w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose(), "pla");
            wheel.IsStatic = true;
            w.Environment.AmbientC = 20;
            var p = WorldPhysics.Build(w, _ => new WorldBodyGeometry { Min = new Vec3(-r, -r, -0.01), Max = new Vec3(r, r, 0.01), MassKg = 0.19, Shape = "hull", Hull = points }, null);
            var body = p.Scene.Bodies.Single();
            Assert.Equal(192, body.Shape!.AllCorners.Count);
            p.SetTemperature(wheel.Id, 50);
            for (int i = 0; i < 60; i++) p.Advance(1e-3, null);
            double k = 1 + RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("pla").Alpha * (p.TemperatureOf(wheel.Id) - 20);
            Assert.NotSame(drawn, body.Shape);
            Assert.Equal(k * k * k, body.Shape!.Volume / drawn.Volume, 6);
            double worst = 0;
            for (int i = 0; i < 360; i++)
            {
                var from = new Vec3(0.2 * Math.Cos(i * Math.PI / 180 + 0.003), 0.2 * Math.Sin(i * Math.PI / 180 + 0.003), 0.004);
                var inward = new Vec3(-from.X, -from.Y, 0).Normalized();
                Assert.True(drawn.RaycastLocal(from, inward, 1, out double was, out _));
                Assert.True(p.Scene.Raycast(from, inward, 1, out var hit, ground: false));
                worst = Math.Max(worst, Math.Abs((0.2 - hit.Distance) - k * (0.2 - was)));
            }

            _out.WriteLine($"grown {(k - 1) * 1e3:F3} ‰: the rim within {worst * 1e6:F3} µm of the drawn one's times that, {body.Shape.Vertices.Count} corners to touch with");
            Assert.InRange(worst, 0, 1e-6);
        }

        /// <summary>[isi-genlesme] A grown hull answers as the drawn one does at the place grown back: how far a point is, its core and its skin.</summary>
        [Fact]
        public void AGrownHullIsTheDrawnOneTimesItsGrowth()
        {
            var dice = new Random(5);
            for (int trial = 0; trial < 30; trial++)
            {
                var points = new System.Collections.Generic.List<Vec3>();
                for (int i = 0; i < 12 + 10 * trial; i++)
                    points.Add(new Vec3(dice.NextDouble() - 0.4, 0.5 * dice.NextDouble(), 0.3 * dice.NextDouble()) * 0.1);
                var drawn = CollisionShape.ConvexHull(points);
                double k = 0.98 + 0.04 * dice.NextDouble();
                var grown = drawn.Grown(k)!;
                Assert.Equal(drawn.Planes.Length, grown.Planes.Length);
                Assert.Equal(drawn.AllCorners.Count, grown.AllCorners.Count);
                Assert.Equal(drawn.Skin * k, grown.Skin, 12);
                for (int i = 0; i < 50; i++)
                {
                    var q = new Vec3(dice.NextDouble() - 0.5, dice.NextDouble() - 0.3, dice.NextDouble() - 0.4) * 0.15;
                    bool a = drawn.SignedDistance(q, 0.03, out double was, out _), b = grown.SignedDistance(q * k, 0.03 * k, out double now, out _);
                    Assert.Equal(a, b);
                    if (a) Assert.Equal(was * k, now, 10);
                }
            }
        }

        /// <summary>[d21-1b] The validation page's row: the cube's growth, then the shaft turned cold and seized.</summary>
        private static void Expansion((double A, double B)[] r)
        {
            double grew = r[0].A, theory = r[0].B;
            ValidationRecord.Cells("heat.expansion", ValidationRecord.Text("{0} µm; döner / sıkışır", "{0} µm; turns / seized", ValidationRecord.Num(theory * 1e6, "0.0")),
                ValidationRecord.Text("{0} µm; {1} rad / {2} rad", "{0} µm; {1} rad / {2} rad", ValidationRecord.Num(grew * 1e6, "0.0"), ValidationRecord.Num(r[1].A, "0"), ValidationRecord.Num(r[1].B, "0.0000")),
                new ValidationRecord.Cell((grew - theory) * 1e6, "+0.0", "µm"), new ValidationRecord.Cell((grew / theory - 1) * 100, "+0.0", "", percentFirst: true));
        }

        /// <summary>How far a 0.5 N·m motor turns a steel shaft in a bronze bush in 0.2 s, the shaft at a temperature.</summary>
        private static double Turned(double shaftC)
        {
            var w = new WorldDocument();
            var housing = w.AddBody("box", 0.04, 0.04, 0.02, new WorldPose(), "steel");
            housing.IsStatic = true;
            var shaft = w.AddBody("cylinder", 0.008, 0.008, 0.04, new WorldPose { Z = 0.03 }, "steel");
            shaft.Parameters["temperature"] = F(shaftC);
            w.Environment.AmbientC = 20;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = housing.Id, ObjectB = shaft.Id, AnchorZ = 0.03, AxisZ = 1, Bearing = "bronze", BearingBore = 8 });
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var joint = p.Scene.Joints.Single();
            joint.MotorTorque = 0.5;
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            return Math.Abs(joint.Angle);
        }

        [Fact]
        public void AHotShaftSeizesInItsBushOnceItOutgrowsTheClearance()
        {
            double alpha = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel").Alpha;
            double closes = 20 + WorldPhysics.BushClearance / alpha;
            double cold = Turned(20), under = Turned(closes - 15), over = Turned(closes + 35);
            _out.WriteLine($"the clearance closes at {closes:F0} °C; turned in 0.2 s: at 20 °C {cold:F2} rad, at {closes - 15:F0} °C {under:F2} rad, at {closes + 35:F0} °C {over:F4} rad");
            Assert.True(cold > 1, "cold, the motor turns it");
            Assert.True(under > 0.9 * cold, "under the clearance it turns as freely");
            ValidationRecord.Gather("heat.expansion", 1, 2, (cold, over), Expansion);   // [d21-1b]
            Assert.True(over < 0.01, "past it the fit's friction holds it");
        }
    }
}
