using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[uzak-tahmin] A guess of the iteration that is far off shortens the step; it does not stop the circuit.</summary>
    public class FarGuessTests
    {
        private readonly ITestOutputHelper _out;

        public FarGuessTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("1n4728a")]
        [InlineData("1n4735a")]
        public void AZenerDiodeOnACurrentLimitedAlternatingSupplyRunsWhateverItsPhase(string zener)
        {
            // A supply at its current limit holds no voltage: its node has the diode alone. The step that crosses into the breakdown begins where the
            // diode carries nothing, and a guess there may put its current past any conductance beside it. The matrix is singular then, the circuit is not.
            const int many = 180;
            var stopped = new ConcurrentBag<string>();
            var lib = PartLibrary.Default;
            Parallel.For(0, many, i =>
            {
                var sch = new Schematic();
                void Wire(string preset, int at, params (string Pin, string Net)[] pins)
                {
                    var p = sch.AddPart(lib, preset, new GridPoint(40 * at, 0));
                    if (preset == "psu-5v") p.Parameters["voltage"] = "5";
                    if (preset == "ac-12v-50hz") p.Parameters["phase"] = (2 * i).ToString(CultureInfo.InvariantCulture);
                    foreach (var (pin, net) in pins) VehicleTemplates.Tie(sch, lib, p, pin, net);
                }

                Wire("gnd", 0, (lib.Find("ground")!.Pins[0].Name, "GND"));
                Wire("psu-5v", 1, ("+", "VCC"), ("-", "GND"));
                Wire(zener, 2, ("A", "A"), ("K", "GND"));
                Wire("bat-18650-usbc", 3, ("+", "VCC"), ("-", "GND"));
                Wire("ac-12v-50hz", 4, ("+", "A"), ("-", "VCC"));
                using var runner = new CircuitRunner(sch, null, new RunnerOptions { Firmware = false });
                for (int k = 0; k < 40; k++)
                {
                    runner.Step(1e-3);
                    var e = runner.DrainEvents().FirstOrDefault(e => e.Code is EventCodes.SolverNotConverged or EventCodes.SolverStopped);
                    if (e == null) continue;
                    stopped.Add($"phase {2 * i:000}°, {k + 1} ms: {e.Message}");
                    break;
                }
            });
            foreach (var s in stopped.OrderBy(s => s, StringComparer.Ordinal).Take(5)) _out.WriteLine(s);
            _out.WriteLine($"{zener}: {stopped.Count} of {many} stopped");
            Assert.Empty(stopped);
        }
    }
}
