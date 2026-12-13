using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d10-2] The unit of a mesh file that carries none.</summary>
    public class MeshUnitGuessTests
    {
        [Theory]
        [InlineData(120, MeshUnits.Millimeter, MeshUnits.Millimeter)]   // an STL part of 120 mm
        [InlineData(0.12, MeshUnits.Meter, MeshUnits.Meter)]            // an OBJ part of 12 cm in metres
        [InlineData(120, MeshUnits.Meter, MeshUnits.Millimeter)]        // an OBJ exported in millimetres: 120 m is not a part
        [InlineData(0.5, MeshUnits.Millimeter, MeshUnits.Meter)]        // an STL in metres: half a millimetre is not a part
        public void APlausibleSizeIsSuggested(double largest, MeshUnits formatDefault, MeshUnits expected) =>
            Assert.Equal(expected, MeshUnitGuess.Suggest(largest, formatDefault));

        [Fact]
        public void UnusualSizesAreSaid()
        {
            Assert.True(MeshUnitGuess.Unusual(0.0005));
            Assert.True(MeshUnitGuess.Unusual(50));
            Assert.False(MeshUnitGuess.Unusual(0.12));
        }

        /// <summary>[ag-birim] A part saved as OBJ or PLY in millimetres comes back its own size: the file names its unit.</summary>
        [Theory]
        [InlineData(".obj", MeshUnits.Millimeter)]
        [InlineData(".ply", MeshUnits.Millimeter)]
        [InlineData(".obj", MeshUnits.Inch)]
        [InlineData(".ply", null)]
        public void AMeshFileNamesItsUnit(string extension, MeshUnits? unit)
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-unit-" + System.Guid.NewGuid().ToString("N").Substring(0, 8) + extension);
            try
            {
                var part = new MeshModel();
                part.Vertices.AddRange(new[] { new Vec3(0, 0, 0), new Vec3(0.06, 0, 0), new Vec3(0, 0.02, 0.01) });
                part.Indices.AddRange(new[] { 0, 1, 2 });
                part.Save(path, new MeshSaveOptions { Units = unit });
                Assert.Equal(unit ?? MeshUnits.Meter, MeshModel.UnitNamedBy(path));
                Assert.Equal(0.06, MeshModel.Load(path).Bounds.Size.X, 6);
                double asked = MeshModel.Load(path, new MeshLoadOptions { Units = MeshUnits.Meter }).Bounds.Size.X;
                Assert.Equal(0.06 / (unit ?? MeshUnits.Meter).ToMetres(), asked, 4);   // the caller's unit goes before the file's
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }
    }
}
