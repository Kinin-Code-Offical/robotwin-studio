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
    }
}
