using System;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d4-10] The refractive indices the view bends light with: the liquids' and the clear materials'.</summary>
    public class RefractiveIndexTests
    {
        [Fact]
        public void LiquidsHaveTheirMeasuredIndex()
        {
            Assert.Equal(1.333, LiquidKind.Water.RefractiveIndex, 3);
            Assert.Equal(1.361, LiquidKind.Ethanol.RefractiveIndex, 3);
            Assert.Equal(1.474, LiquidKind.Oil.RefractiveIndex, 3);
            foreach (var kind in LiquidKind.All)
                Assert.InRange(kind.RefractiveIndex, 1.33, 1.5);

            // Seen from under water, the surface mirrors everything beyond the critical angle, asin(1 / 1.333) = 48.6°.
            double critical = Math.Asin(1 / LiquidKind.Water.RefractiveIndex) * 180 / Math.PI;
            Assert.InRange(critical, 48.5, 48.7);
        }

        [Fact]
        public void OnlyClearMaterialsLetLightThrough()
        {
            Assert.Equal(1.52, StructuralMaterial.RefractiveIndexOf("CAM"), 3);
            Assert.Equal(1.52, StructuralMaterial.RefractiveIndexOf("glass"), 3);
            Assert.Equal(1.49, StructuralMaterial.RefractiveIndexOf("PMMA"), 3);
            Assert.Equal(1.575, StructuralMaterial.RefractiveIndexOf("PET"), 3);
            Assert.Equal(0, StructuralMaterial.RefractiveIndexOf("PETG"));
            Assert.Equal(0, StructuralMaterial.RefractiveIndexOf("ÇELİK"));
            Assert.Equal(0, StructuralMaterial.RefractiveIndexOf(null));
        }
    }
}
