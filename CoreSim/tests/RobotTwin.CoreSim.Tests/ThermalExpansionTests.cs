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
