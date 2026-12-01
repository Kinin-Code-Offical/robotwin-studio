using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[u8] The run's one fault model: where a failure came from, as the API says it.</summary>
    public class FaultModelTests
    {
        [Fact]
        public void EachFailureHasItsArea()
        {
            Assert.Equal(FaultArea.Cable, FaultAreas.OfDevice("cable:C3"));
            Assert.Equal(FaultArea.Circuit, FaultAreas.OfDevice("O4/R1"));
            Assert.Equal(FaultArea.Cable, FaultAreas.OfPhysics("cable:C3"));
            Assert.Equal(FaultArea.Mechanics, FaultAreas.OfPhysics("O7"));
            foreach (FaultArea a in System.Enum.GetValues(typeof(FaultArea)))
            {
                Assert.False(string.IsNullOrEmpty(FaultAreas.Key(a)));
                Assert.False(string.IsNullOrEmpty(FaultAreas.Name(a)));
            }
        }

        [Fact]
        public void OnlyAFailureSaysItsArea()
        {
            var failure = new RunnerEvent(1.5, "O7", RunnerEventKind.Failure, "Eklem koptu") { Area = FaultArea.Mechanics };
            Assert.Equal("mechanics", (string?)failure.ToJson()["area"]);
            var knock = new RunnerEvent(1.5, "O7", RunnerEventKind.Impact, "Çarpma", 3);
            Assert.False(knock.ToJson().ContainsKey("area"));
        }
    }
}
