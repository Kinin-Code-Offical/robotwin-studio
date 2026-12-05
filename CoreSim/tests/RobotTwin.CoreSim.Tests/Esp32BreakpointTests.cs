using System;
using System.IO;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d8-7] A breakpoint stops a sketch of the fast mode at its line, and the circuit at that very instant: the pin the
    /// line drives has not changed yet, the time stands still while it waits, and continuing or stepping takes it on.
    /// </summary>
    [Trait("Category", "Firmware")]
    public class Esp32BreakpointTests
    {
        private const string Sketch =
"int counter = 0;\n" +            // 1
"void setup() {\n" +              // 2
"  pinMode(2, OUTPUT);\n" +       // 3
"}\n" +                           // 4
"void loop() {\n" +               // 5
"  counter++;\n" +                // 6
"  digitalWrite(2, counter & 1);\n" + // 7
"  delay(10);\n" +                // 8
"}\n";

        private readonly ITestOutputHelper _out;

        public Esp32BreakpointTests(ITestOutputHelper output) => _out = output;

        [Esp32Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheSketchAndTheCircuitStopAtTheLine(bool isolate)
        {
            var lib = PartLibrary.Default;
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-brk-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var build = new Esp32SketchCompiler().Compile(Sketch, dir);
            Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
            Assert.Matches(@"RW_LINE_C\(7, \d+\); digitalWrite", build.GeneratedSource);

            var w = new WorldDocument();
            w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            var wc = WorldCompiler.Compile(w, lib);
            var sim = new AnalogSimulator(wc.Compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            using var esp = new Esp32CoSimulation(build.DllPath!, wc.Compiled, wc.Programmables[0].RefDes, null,
                new Esp32Options { BootDelay = 0.05, Isolate = isolate, Sandbox = isolate });
            esp.SetBreakpoints(new[] { Esp32CoSimulation.BreakCode(0, 7) });

            // As the runner and the app's sessions do: the circuit steps only to the instant the sketch stopped at.
            double Run(double seconds)
            {
                double until = sim.Time + seconds;
                while (sim.Time < until - 1e-12)
                {
                    double dt = Math.Min(100e-6, until - sim.Time);
                    esp.Advance(dt, sim.Time);
                    if (esp.BreakHalted) dt = Math.Max(0, Math.Min(dt, esp.BreakTime - sim.Time));
                    if (dt > 0) sim.Step(dt);
                    if (esp.BreakHalted) return sim.Time;
                }

                return double.NaN;
            }

            double first = Run(0.5);
            _out.WriteLine($"isolation {esp.Isolation}; first stop {first:F6} s at {esp.BreakPlace}");
            Assert.True(esp.BreaksSupported);
            Assert.True(esp.BreakHalted);
            Assert.Equal((0, 7), esp.BreakPlace);
            Assert.InRange(first, 0.05, 0.06);   // the first loop(), right after the boot
            Assert.Equal(first, esp.BreakTime, 9);
            Assert.False(esp.GetPin(2).OutputLevel);   // line 7 has not run yet

            // Waiting: time stands still, nothing moves.
            esp.Advance(1e-3, sim.Time);
            Assert.True(esp.BreakHalted);
            Assert.Equal(first, esp.SimulatedTime, 9);

            // A step: the next line, the pin now driven high.
            Assert.True(esp.StepLine());
            double stepped = Run(0.1);
            Assert.Equal((0, 8), esp.BreakPlace);
            Assert.True(esp.GetPin(2).OutputLevel);
            Assert.InRange(stepped - first, 0, 1e-3);

            // Continue: the next pass of loop() stops at line 7 again, a delay(10) later.
            esp.Continue();
            double second = Run(0.1);
            _out.WriteLine($"second stop {second:F6} s");
            Assert.Equal((0, 7), esp.BreakPlace);
            Assert.InRange(second - first, 0.0099, 0.0115);
            Assert.True(esp.GetPin(2).OutputLevel);   // still high: the second pass has not written it yet

            // No breakpoints: it runs on.
            esp.SetBreakpoints(Array.Empty<int>());
            esp.Continue();
            Assert.True(double.IsNaN(Run(0.1)));
            Assert.False(esp.BreakHalted);
        }

        /// <summary>Through the API: sim.step ends at the breakpoint, debug.step and debug.continue take the whole run on.</summary>
        [Esp32Fact]
        public void TheApiStopsTheWholeRunAtTheLine()
        {
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-brkapi-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            using var s = new RobotTwin.CoreSim.Automation.ApiSession(new RobotTwin.CoreSim.Automation.ApiHostOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            });
            Call(s, "world.load", "{\"example\":\"esp32-neopixel\"}");
            var set = Call(s, "debug.breakpoints", "{\"lines\":[20]}");   // ton += 384;
            Assert.Equal(20, (int)set["breakpoints"]![0]!["line"]!);

            var step = Call(s, "sim.step", "{\"dt\":0.05,\"steps\":40}");
            _out.WriteLine(step.ToJsonString());
            Assert.Equal(20, (int)step["break"]!["line"]!);
            double at = (double)step["time"]!;
            Assert.True((int)step["steps"]! < 40);

            var state = Call(s, "debug.state");
            Assert.True((bool)state["halted"]!);
            Assert.Equal(at, (double)state["time"]!, 9);
            Assert.True((bool)state["supported"]!);

            // Stopped: stepping the run does not move it.
            var still = Call(s, "sim.step", "{\"dt\":0.01}");
            Assert.Equal(at, (double)still["time"]!, 12);

            var next = Call(s, "debug.step");
            Assert.Equal(21, (int)next["line"]!);   // delay(20);

            var again = Call(s, "debug.continue", "{\"run_s\":1}");
            Assert.True((bool)again["halted"]!);
            Assert.Equal(20, (int)again["line"]!);
            Assert.InRange((double)again["time"]! - at, 0.019, 0.03);   // one pass of loop(): a delay(20) and the strip's frame

            Call(s, "debug.breakpoints", "{\"lines\":[]}");
            var free = Call(s, "debug.continue", "{\"run_s\":0.2}");
            Assert.False((bool)free["halted"]!);
        }

        private static System.Text.Json.Nodes.JsonNode Call(RobotTwin.CoreSim.Automation.ApiSession s, string method, string paramsJson = "{}")
        {
            var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}"))!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }
    }
}
