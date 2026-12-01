using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[k30-k31] The world's PLC programs and its operator panel checked before anything runs.</summary>
    public class HmiCheckTests
    {
        [Fact]
        public void APanelVariableTheProgramDoesNotHaveIsFoundWithTheNearestName()
        {
            var w = new WorldDocument();
            var plc = w.AddComponent(PartLibrary.Default, "plc-st-8di8do", new WorldPose());
            w.Hmi = new List<HmiWidget>
            {
                new HmiWidget { Kind = HmiWidget.Number, Label = "Adım", Plc = plc.Id, Variable = "Adim" },
                new HmiWidget { Kind = HmiWidget.Number, Label = "Yazım hatası", Plc = plc.Id, Variable = "Adm" },
                new HmiWidget { Kind = HmiWidget.Lamp, Label = "Çıkış", Plc = plc.Id, Variable = "%QX0.2" },
                new HmiWidget { Kind = HmiWidget.Lamp, Label = "Taşan adres", Plc = plc.Id, Variable = "%QX9.0" },
                new HmiWidget { Kind = HmiWidget.Text, Label = "Yazı" }
            };
            var found = HmiCheck.Panel(w);
            Assert.Equal(2, found.Count);
            var typo = found.Single(f => f.Variable == "Adm");
            Assert.Contains("adim mı?", typo.Message.ToLowerInvariant());
            Assert.Contains(found, f => f.Variable == "%QX9.0");
            Assert.True(HmiCheck.IsAddress("%MW255"));
            Assert.False(HmiCheck.IsAddress("%MW256"));
        }

        [Fact]
        public void AProgramThatDoesNotBuildIsFound()
        {
            var w = new WorldDocument();
            var plc = w.AddComponent(PartLibrary.Default, "plc-st-8di8do", new WorldPose());
            Assert.Empty(HmiCheck.Programs(w));
            plc.Parameters["program"] = "PROGRAM Bozuk\nVAR a : INT; END_VAR\na := ;\nEND_PROGRAM\n";
            var bad = Assert.Single(HmiCheck.Programs(w));
            Assert.Equal(plc.Id, bad.Plc.Id);
            Assert.NotEmpty(bad.Errors);
        }

        [Fact]
        public void APanelBoundToAMissingPlcIsFound()
        {
            var w = new WorldDocument { Hmi = new List<HmiWidget> { new HmiWidget { Kind = HmiWidget.Lamp, Plc = "yok", Variable = "Lamba" } } };
            Assert.Single(HmiCheck.Panel(w));
        }
    }
}
