using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d6-8] Each solver's own error in a live run (sim.accuracy), against what it should be: the circuit's step error is
    /// held by its step control and follows the tolerance; a contact presses in by its load; a pendulum's hinge holds.
    /// </summary>
    public class ApiAccuracyTests
    {
        private readonly ITestOutputHelper _out;

        public ApiAccuracyTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>An RC charging from 5 V (τ = 1 ms) over 5 τ: the step error reported, and the real one against 5(1 − e^(−t/τ)).</summary>
        private static (double Ratio, double Local, double Real, int Steps) Rc(double relTol, double absTol)
        {
            var c = new AnalogCircuit();
            int input = c.Node("in"), output = c.Node("out");
            c.Add(new VoltageSource("VIN", input, AnalogCircuit.Ground, 5.0));
            c.Add(new Resistor("R1", input, output, 1000));
            c.Add(new Capacitor("C1", output, AnalogCircuit.Ground, 1e-6));
            var sim = new AnalogSimulator(c, new AnalogOptions { ErrorRelTol = relTol, ErrorAbsTol = absTol, MaxStep = 1e-3 });
            sim.Initialize(InitialState.Zero);
            double ratio = 0, local = 0, real = 0;
            int steps = 0;
            for (int i = 0; i < 25; i++)
            {
                sim.Step(2e-4);   // longer than its steps: the error control, not the call, sets them
                steps += sim.Statistics.Substeps;
                if (sim.Statistics.MaxErrorRatio > ratio)
                {
                    ratio = sim.Statistics.MaxErrorRatio;
                    local = sim.Statistics.MaxLocalError;
                }

                real = Math.Max(real, Math.Abs(sim.NodeVoltage(output) - 5 * (1 - Math.Exp(-sim.Time / 1e-3))));
            }

            return (ratio, local, real, steps);
        }

        [Fact]
        public void TheCircuitsStepErrorIsHeldByItsStepControlAndFollowsTheTolerance()
        {
            var loose = Rc(5e-3, 1e-4);
            var tight = Rc(5e-5, 1e-6);
            _out.WriteLine($"loose: ratio {loose.Ratio:0.000}, local {loose.Local * 1e3:0.0000} mV, real {loose.Real * 1e3:0.0000} mV, {loose.Steps} steps");
            _out.WriteLine($"tight: ratio {tight.Ratio:0.000}, local {tight.Local * 1e3:0.0000} mV, real {tight.Real * 1e3:0.0000} mV, {tight.Steps} steps");
            Assert.InRange(loose.Ratio, 0.01, 1.0);   // checked, and inside its tolerance
            Assert.InRange(tight.Ratio, 0.01, 1.0);
            Assert.True(tight.Local < loose.Local / 10, "a hundred times tighter: the step error falls");
            Assert.True(tight.Real < loose.Real / 5, "and so does the real error (its rest is the switch-on, where no step is checked)");
            Assert.True(tight.Steps > loose.Steps, "by more steps");
        }

        [Fact]
        public void AHeavyBodyOnALightOneRestsOnItAndAPendulumsHingeHolds()
        {
            JsonNode Run(string ops)
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"empty\"}");
                Ok(s, "world.edit", "{\"ops\":[" + ops + "]}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":100}");
                return Ok(s, "sim.accuracy");
            }

            string Box(double z, double grams, string? name = null) => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,{0}],\"mass_g\":{1}{2}}}", z, grams, name != null ? ",\"name\":\"" + name + "\"" : "");

            // a kilogram dropped from 30 cm: the contacts are solved ahead of the touch, so the blow drives nothing in, and it goes in as it rests alone:
            // [degen-yay] by g/(2π·480 Hz)², its contacts' own spring
            var drop = Run(Box(0.3, 1000));
            _out.WriteLine("dropped: " + drop["rigid_bodies"]!.ToJsonString());
            double rests = 9.80665 / Math.Pow(2 * Math.PI * 480, 2);
            Assert.InRange((double)drop["rigid_bodies"]!["deepest_penetration_m"]!, 0.99 * rests, 1.01 * rests);

            // a kilogram resting on a gram (1000 : 1): [dr-kutle-orani] the contacts round the light body solved as one carry the
            // load through it (one after the other it sank millimetres into the floor); the report names the deepest pair
            var ratio = Run(Box(0.025, 1, "light") + "," + Box(0.075, 1000, "heavy"));
            _out.WriteLine("1000 : 1: " + ratio.ToJsonString());
            Assert.InRange((double)ratio["rigid_bodies"]!["deepest_penetration_m"]!, 0, 0.01e-3);
            Assert.False(string.IsNullOrEmpty((string?)ratio["rigid_bodies"]!["between"]));

            using var p = new ApiSession();
            Ok(p, "world.load", "{\"example\":\"sarkac\"}");
            Ok(p, "sim.step", "{\"dt\":0.01,\"steps\":200}");
            var acc = Ok(p, "sim.accuracy");
            _out.WriteLine("pendulum: " + acc.ToJsonString());
            Assert.InRange((double)acc["rigid_bodies"]!["worst_joint_drift_m"]!, 0, 1e-4);   // the hinge's two anchors stay within 0.1 mm
            Assert.InRange((double)acc["energy"]!["unaccounted_share"]!, 0, 0.02);
            Assert.Equal(0, (int)acc["cables"]!["count"]!);
            Assert.Empty(acc["cables"]!["stepped"]!.AsArray());   // [tel-neden] no wires: none stepped

            Ok(p, "sim.accuracy", "{\"reset\":true}");
            Assert.Equal(0.0, (double)Ok(p, "sim.accuracy")["circuit"]!["max_error_ratio"]!);
        }

        [Fact]
        public void ALiquidSaysHowMuchItIsSqueezed()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"su-bardagi\",\"firmware\":false}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            var acc = Ok(s, "sim.accuracy");
            _out.WriteLine(acc.ToJsonString());
            var liquids = (JsonArray)acc["liquids"]!;
            Assert.NotEmpty(liquids);
            foreach (var l in liquids) Assert.InRange((double)l!["max_compression"]!, 0, 0.2);
        }
    }
}
