using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[r-eksikler] What a recording does not hold is said before it runs.</summary>
    public class RecordingCoverageTests
    {
        [Fact]
        public void ACameraIsSaidNotToBeRecorded()
        {
            var w = new WorldDocument();
            Assert.Empty(RecordingCoverage.NotRecorded(w));
            w.AddComponent(PartLibrary.Default, SensingParts.CameraId, new WorldPose());
            Assert.Contains(RecordingCoverage.NotRecorded(w), s => s.Contains("Kamera"));
        }

        /// <summary>[e-render-fizik] A flexible plate is recorded cell by cell: nothing of it is said to be left out.</summary>
        [Fact]
        public void AFlexiblePlateIsRecordedCellByCell()
        {
            var w = new WorldDocument();
            var plate = w.AddBody("box", 0.2, 0.2, 0.002, new WorldPose { Z = 0.5 }, "steel");
            plate.Parameters[WorldPhysics.FlexKey] = "true";
            Assert.NotNull(WorldPhysics.FlexPlateFor(plate, WorldPhysics.FlexSize(plate)));
            Assert.Empty(RecordingCoverage.NotRecorded(w));
        }
    }
}
