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
    }
}
