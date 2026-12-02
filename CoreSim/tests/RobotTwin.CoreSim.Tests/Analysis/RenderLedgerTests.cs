using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [cf-enerji-defteri] A render keeps its run's energy books (each account and each coupling's joules) for its Energy
    /// tab, and a saved render opens with them.
    /// </summary>
    public class RenderLedgerTests
    {
        [Fact]
        public void ARenderKeepsItsEnergyBooksThroughASave()
        {
            var w = new WorldDocument();
            var lib = PartLibrary.Default;
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose());
            var res = w.AddComponent(lib, "res-10R-2W", new WorldPose { X = 0.1 });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = res.Id, Pin = "B" }, 22);
            var r = AnalysisRun.Run(w, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 2, OutputRate = 50, Accuracy = AccuracyPreset.Fast, Firmware = false });
            var loss = r.EnergySites.Single(s => s.Site == "parça kaybı");
            Assert.Equal(("Electrical", "Thermal"), (loss.From, loss.To));
            Assert.True(loss.Joules > 5, "a 10 Ω resistor on 6 V for 2 s takes ~7 J: " + loss.Joules);
            Assert.All(r.EnergyAccounts.Where(a => a.Account is "Electrical" or "Thermal"), a => Assert.True(System.Math.Abs(a.Unaccounted) < 0.01 * loss.Joules, a.Account + " short " + a.Unaccounted));

            string path = Path.Combine(Path.GetTempPath(), "rw-ledger-" + System.Guid.NewGuid().ToString("N") + AnalysisResult.Extension);
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path);
                Assert.Equal(r.EnergySites.Count, back.EnergySites.Count);
                Assert.Equal(loss.Joules, back.EnergySites.Single(s => s.Site == "parça kaybı").Joules, 9);
                Assert.Equal(r.EnergyAccounts.Count, back.EnergyAccounts.Count);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
