using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-parca-boyutu] A part with a known package stands in the world on that package's body and mass: a 2 W resistor
    /// was a 30 × 20 × 12 mm, 10 g box, so it warmed with a ~400 s time constant where a real one takes about a minute.
    /// </summary>
    public class PackageBodyTests
    {
        private static (double X, double Y, double Z, double Grams) Size(string footprint, string? part = null)
        {
            var g = ApproximateGeometry.PackageBody(footprint, part)!;
            return (g.Max.X - g.Min.X, g.Max.Y - g.Min.Y, g.Max.Z - g.Min.Z, g.MassKg * 1000);
        }

        [Fact]
        public void EachPackageHasItsDrawingsBodyAndAUsualMass()
        {
            Assert.Equal((0.015, 0.005, 0.005, 1.1), Size("AXIAL-800"));
            Assert.Equal((0.0101, 0.0045, 0.0155, 2.0), Size("TO220"));
            Assert.Equal(0.002, Size("R0805").X, 9);
            Assert.Equal(0.0019, Size("DO35").Y, 9);
            var dip8 = Size("DIP-8");
            Assert.InRange(dip8.X, 0.0095, 0.0106);   // JEDEC MS-001: 9.0 … 10.7 mm
            Assert.Equal(0.6, dip8.Grams, 6);
            var can = Size("CP-10-5.0");   // a 1000 µF 16 V can: Ø10 × 16 mm, about 1.7 g
            Assert.Equal((0.01, 0.01, 0.016), (can.X, can.Y, can.Z));
            Assert.InRange(can.Grams, 1.4, 2.2);
            var drum = Size("IND-8.7-5.0");   // [makara-govde] a Bourns RLB0914: Ø8.7 × 12 mm
            Assert.Equal((0.0087, 0.0087, 0.012), (drum.X, drum.Y, drum.Z));
            Assert.InRange(drum.Grams, 2.5, 3.5);
            Assert.NotNull(ApproximateGeometry.PackageBody("radial-2.5", "capacitor"));   // case aside
            Assert.Null(ApproximateGeometry.PackageBody("RADIAL-2.5", "electrolytic"));   // a radial of another kind: its can is not known by this
            Assert.Null(ApproximateGeometry.PackageBody("UNLISTED-PKG"));
            // what each body is made of, for its heat capacity: ceramic under epoxy, a moulded package, an aluminium can
            Assert.Equal(850, ApproximateGeometry.PackageBody("AXIAL-400")!.SpecificHeat);
            Assert.Equal(900, ApproximateGeometry.PackageBody("DIP-8")!.SpecificHeat);
            Assert.Equal(1300, ApproximateGeometry.PackageBody("CP-10-5.0")!.SpecificHeat);
            Assert.True(double.IsNaN(new RobotTwin.CoreSim.Sandbox.WorldBodyGeometry().SpecificHeat));   // others: their material's
            Assert.Null(ApproximateGeometry.PackageBody(""));
        }
    }
}
