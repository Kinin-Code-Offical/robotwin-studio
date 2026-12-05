using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// A world body's mass with its infill: infill is a print's, so a steel or wooden body weighs its whole volume
    /// whatever its infill says, and a printed one weighs its solid walls and skins plus its infill, the same as the
    /// part editor weighs the part.
    /// </summary>
    public class WorldInfillMassTests
    {
        private static double MassOf(string material, double infill, bool mesh)
        {
            var w = new WorldDocument();
            var o = mesh
                ? w.AddModel(PrimitiveBuilder.Box(20, 20, 20).ToMeshModel(), "kup.stl", new WorldPose())
                : w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose());
            o.Material = material;
            o.Infill = infill;
            return new ApproximateGeometry(w, PartLibrary.Default).GeometryOf(o).MassKg;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASolidMaterialIgnoresInfill(bool mesh)
        {
            double steel = 8e-6 * MaterialDensity.Steel;   // a 20 mm cube
            Assert.Equal(steel, MassOf("ÇELİK", 0.3, mesh), 6);
            Assert.Equal(steel, MassOf("ÇELİK", 1, mesh), 6);
            Assert.Equal(8e-6 * MaterialDensity.Wood, MassOf("AHŞAP", 0.2, mesh), 6);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APrintWeighsAsThePartEditorWeighsIt(bool mesh)
        {
            double partEditor = 8e-6 * ModelMaterials.Get("PLA").EffectiveDensity(0.3);
            Assert.Equal(partEditor, MassOf("PLA", 0.3, mesh), 6);
            Assert.Equal(8e-6 * MaterialDensity.Pla, MassOf("PLA", 1, mesh), 6);
            Assert.True(MassOf("PLA", 0, mesh) > 0.3 * 8e-6 * MaterialDensity.Pla);   // an empty print still has its walls
        }
    }
}
