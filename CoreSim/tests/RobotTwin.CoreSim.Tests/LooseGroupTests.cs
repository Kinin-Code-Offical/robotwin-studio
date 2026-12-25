using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kacak-siga] [newton-sonum] [ampermetre-uc] Circuits of a few library parts at which the solver stopped, or gave a step it had
    /// not solved: a supply held to the rest only by a blocked junction, a lamp whose wire has just melted, an ammeter whose
    /// leads touch. Each is what was left of one drawn at random once every part the fault did not need was taken out.
    /// </summary>
    public sealed class LooseGroupTests
    {
        private readonly ITestOutputHelper _out;

        public LooseGroupTests(ITestOutputHelper output) => _out = output;

        /// <summary>The parts, each as "preset pin=net pin=net", on a supply between VCC and GND.</summary>
        private static CircuitRunner Wire(string volts, params string[] parts)
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            var ground = sch.AddPart(lib, "gnd", new GridPoint(-60, 0));
            foreach (var pin in lib.Find("ground")!.Pins) VehicleTemplates.Tie(sch, lib, ground, pin.Name, "GND");
            var supply = sch.AddPart(lib, "psu-5v", new GridPoint(-30, 0));
            supply.Parameters["voltage"] = volts;
            VehicleTemplates.Tie(sch, lib, supply, "+", "VCC");
            VehicleTemplates.Tie(sch, lib, supply, "-", "GND");
            for (int i = 0; i < parts.Length; i++)
            {
                var words = parts[i].Split(' ');
                var part = sch.AddPart(lib, words[0], new GridPoint(40 * i, 60 * (i % 3) + 60));
                foreach (string word in words.Skip(1))
                {
                    int at = word.LastIndexOf('=');
                    VehicleTemplates.Tie(sch, lib, part, word.Substring(0, at), word.Substring(at + 1));
                }
            }

            return new CircuitRunner(sch, null, new RunnerOptions { Firmware = false });
        }

        /// <summary>Runs it for 20 ms and hands back how many steps that took and what the solver had to say.</summary>
        private (int Steps, List<string> Told) Run(CircuitRunner runner)
        {
            int steps = 0;
            var told = new List<string>();
            for (int ms = 0; ms < 20; ms++)
            {
                runner.Step(1e-3);
                steps += runner.Simulator!.Statistics.Substeps;
                told.AddRange(runner.DrainEvents().Where(e => e.Code is EventCodes.SolverNotConverged or EventCodes.SolverStopped).Select(e => e.Code));
            }

            _out.WriteLine($"{steps} steps; {string.Join(" ", told)}");
            return (steps, told);
        }

        [Theory]
        [InlineData("12", "led-1w-white A=A K=VCC", "bench-psu-5v-100ma -=A")]                                                     // it stopped
        [InlineData("3.3", "lm741 IN-=VCC IN+=B V+=E", "ecap-2200u +=E -=B")]                                                      // it stopped
        [InlineData("12", "motor-jga25-12v A=B B=D", "bench-psu +=B", "1n4732a A=VCC K=D")]                                        // it stopped
        [InlineData("5", "siggen-sine -=D", "1n4735a A=E K=GND", "bench-psu +=D -=A", "ecap-4.7u +=A -=E")]                        // it stopped
        [InlineData("12", "bzx55c5v1 A=A K=VCC", "led-3w-red A=A K=GND")]                                                          // a step unsolved as the LED burnt out
        [InlineData("9", "dmm-ampere mA=C COM=VCC", "led-3w-white A=C K=GND")]                                                     // the same as the meter's fuse blew
        [InlineData("5", "esc-20a B+=E B-=A 5V=B M+=VCC M-=GND", "motor-25ga370 A=B B=A", "lm7809 IN=B GND=A OUT=A", "1n4744a A=E K=A")]   // 39 000 steps unsolved
        public void TheSolverGoesOn(string volts, params string[] parts)
        {
            using var runner = Wire(volts, parts);
            var (steps, told) = Run(runner);
            Assert.Empty(told);
            Assert.InRange(steps, 20, 2000);
        }

        /// <summary>What a blocked junction holds is where it was and not at whatever round-off makes of it: a 5 V supply behind a reversed LED.</summary>
        [Fact]
        public void ASupplyBehindABlockedDiodeKeepsItsLevel()
        {
            using var runner = Wire("12", "led-1w-white A=A K=VCC", "bench-psu-5v-100ma +=P -=A", "res-1000 A=P B=A");
            var (_, told) = Run(runner);
            Assert.Empty(told);
            double low = runner.Simulator!.Signals["NET:A"], high = runner.Simulator.Signals["NET:P"];
            _out.WriteLine($"{low:G5} V, {high:G5} V");
            Assert.InRange(high - low, 4.9, 5.01);
            Assert.InRange(low, -13, 13);
        }

        [Fact]
        public void AnAmmeterReadsWithItsLeadsTogetherAndBesideAnother()
        {
            using (var runner = Wire("5", "ammeter +=A -=A"))
            {
                Assert.Empty(Run(runner).Told);
                Assert.Equal(0, runner.Simulator!.Signals["AM1:I"], 9);
            }

            using (var runner = Wire("5", "ammeter +=VCC -=A", "ammeter +=VCC -=A", "res-220 A=A B=GND"))
            {
                Assert.Empty(Run(runner).Told);
                double through = runner.Simulator!.Signals["R1:I"];
                Assert.InRange(through, 0.0225, 0.0228);
                Assert.Equal(through / 2, runner.Simulator.Signals["AM1:I"], 6);
                Assert.Equal(through / 2, runner.Simulator.Signals["AM2:I"], 6);
            }
        }
    }
}
