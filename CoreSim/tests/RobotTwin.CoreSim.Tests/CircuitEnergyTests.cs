using System;
using System.Collections.Generic;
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
    /// [devre-enerjisi] circuit.energy: where a circuit's energy goes, part by part, judged by closed forms and by the books
    /// closing in a circuit, a vehicle and a world.
    /// </summary>
    public class CircuitEnergyTests
    {
        private readonly ITestOutputHelper _out;

        public CircuitEnergyTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string p = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p.Replace('\'', '"') + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Part(JsonNode energy, string of) => energy["parts"]!.AsArray().Single(x => (string)x!["ref"]! == of)!;

        private static double N(JsonNode? n) => (double)n!;

        private static ApiSession Circuit(string ops)
        {
            var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[" + ops + "]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            return s;
        }

        private const string Ground = "{'op':'add_part','part':'ground','ref':'G1'},";

        [Fact]
        public void ACellsEnergyIsSharedByItsOwnResistanceAndTheLoad()
        {
            using var s = Circuit(Ground + "{'op':'add_part','part':'bat-9v','ref':'BT1'},{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':100,'power':5}},"
                + "{'op':'connect','a':'BT1.+','b':'R1.A'},{'op':'connect','a':'R1.B','b':'G1.GND'},{'op':'connect','a':'BT1.-','b':'G1.GND'}");
            for (int i = 0; i < 20; i++) Ok(s, "sim.step", "{'dt':0.1,'steps':1}");
            var e = Ok(s, "circuit.energy");
            var cell = (Battery)s.Runner!.Compiled!.DevicesOf("BT1").Single(d => d is Battery);
            var load = Part(e, "R1");
            double volts = cell.Voltage, seconds = N(e["seconds"]);
            _out.WriteLine(e.ToJsonString());
            Assert.Equal(2, seconds, 6);
            Assert.InRange(N(load["heat_j"]) / (volts * volts / 100 * seconds), 0.99, 1.01);   // V²/R over the two seconds
            Assert.InRange(N(load["average_w"]) * seconds / N(load["heat_j"]), 0.9999, 1.0001);
            double given = N(Part(e, "BT1")["given_j"]), own = N(Part(e, "BT1")["heat_j"]);
            Assert.InRange(own / given / (1 - volts / cell.OpenCircuitVoltage), 0.9, 1.1);
            Assert.InRange(Math.Abs(N(e["unaccounted_j"])) / given, 0, 1e-4);
            Assert.InRange(N(load["share"]) + own / given, 0.999, 1.001);

            // what is left at that pace: the charge's energy over the mean power it gave
            double hours = N(Part(e, "BT1")["left_hours"]);
            Assert.InRange(hours * 3600 * given / seconds / cell.EnergyLeft, 0.999, 1.001);
            Assert.Null(load["left_hours"]);
            Assert.True(cell.EnergyLeft > 1e4 && cell.EnergyLeft < 3e4, cell.EnergyLeft + " J in a 9 V block");   // half an ampere hour
        }

        /// <summary>Half of what fills a capacitor through a resistor heats it, however large it is: C·V² given, half of it held.</summary>
        [Theory]
        [InlineData(100)]
        [InlineData(2000)]
        public void HalfOfWhatFillsACapacitorIsHeat(double ohms)
        {
            double tau = ohms * 1e-4;
            var c = new AnalogCircuit();
            int top = c.Node("t"), mid = c.Node("m");
            var source = c.Add(new VoltageSource("V", top, AnalogCircuit.Ground, new DcWaveform(12)));
            var load = c.Add(new Resistor("R", top, mid, ohms) { PowerRating = 100 });
            var cap = c.Add(new Capacitor("C", mid, AnalogCircuit.Ground, 1e-4));
            var sim = new AnalogSimulator(c);
            sim.Initialize(InitialState.Zero);
            var books = new CircuitBooks();
            books.Follow(sim);
            sim.Step(20 * tau);
            var all = books.All().ToDictionary(x => x.Device.Id);
            double whole = 1e-4 * 144;
            _out.WriteLine(string.Join("\n", all.Values.Select(x => $"{x.Device.Id} {x.Given / whole:F4} {x.Heat / whole:F4} {x.Held / whole:F4}")));
            Assert.InRange(all["V"].Given / whole, 0.98, 1.02);
            Assert.InRange(all["R"].Heat / whole, 0.49, 0.51);
            Assert.InRange(all["C"].Held / whole, 0.499, 0.501);
            Assert.Equal(12, cap.Voltage, 3);
            Assert.True(source.Current < 1e-6 && load.Resistance > 0);
        }

        /// <summary>
        /// [darbe-isi] A resistor that fills a capacitor from a square wave: its heat in the periodic state is
        /// V²·R·C/(1 + e^(−T/2τ))²·(1 − e^(−T/τ))/R per half period. Counted by the steps' ends it was a sixth short.
        /// </summary>
        [Fact]
        public void ThePulsesOfASquareWaveHeatAsMuchAsTheyShould()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'rc-filter','world':false}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':1}");
            Assert.True(N(Ok(s, "circuit.energy", "{'reset':true}")["seconds"]) > 0.049);
            Ok(s, "sim.step", "{'dt':0.05,'steps':4}");
            var e = Ok(s, "circuit.energy");
            double r = 1000, all = 1050, tau = all * 1e-6, period = 1 / 200.0;   // the generator has 50 Ω of its own
            double first = 5 / (1 + Math.Exp(-period / 2 / tau)) / all;
            double power = 2 * first * first * r * tau / 2 * (1 - Math.Exp(-period / tau)) / period;
            _out.WriteLine(N(Part(e, "R1")["average_w"]) + " of " + power);
            Assert.Equal(0.2, N(e["seconds"]), 6);
            Assert.InRange(N(Part(e, "R1")["average_w"]) / power, 0.98, 1.02);
            Assert.InRange(Math.Abs(N(e["unaccounted_j"])) / N(e["given_j"]), 0, 0.015);
        }

        /// <summary>A motor's work is what its load took at the shaft: torque × angle. Running free it does none; locked it turns all it takes into heat.</summary>
        [Theory]
        [InlineData(0.0, false)]
        [InlineData(0.02, false)]
        [InlineData(0.05, false)]
        [InlineData(0.0, true)]
        public void AMotorsWorkIsItsLoadsTorqueTimesItsTurn(double torque, bool locked)
        {
            var c = new AnalogCircuit();
            int top = c.Node("t");
            c.Add(new VoltageSource("V", top, AnalogCircuit.Ground, new DcWaveform(6)));
            var m = c.Add(new DcMotor("M", top, AnalogCircuit.Ground) { GearEfficiency = 0.7 });
            m.SetFromDatasheet(6, 200, 0.15, 1.2, 48);
            (m.LoadTorque, m.Jammed) = (torque, locked);
            var sim = new AnalogSimulator(c);
            sim.Initialize(InitialState.Zero);
            var books = new CircuitBooks();
            books.Follow(sim);
            sim.Step(1.0);
            books.Restart();
            double from = m.OutputAngle, held = m.Stored;
            sim.Step(2.0);
            var motor = books.All().Single(x => x.Device == m);
            double given = books.All().Single(x => x.Device.Id == "V").Given, work = torque * (m.OutputAngle - from);
            _out.WriteLine($"given {given:F4} J, heat {motor.Heat:F4}, work {motor.Work:F4} of {work:F4}, held {motor.Held:F5}, {m.OutputRpm:F1} rpm");
            Assert.InRange(Math.Abs(motor.Work - work), 0, 2e-3 * given);
            Assert.InRange(Math.Abs(motor.Held - (m.Stored - held)), 0, 1e-9);
            if (torque > 0) Assert.True(motor.Work > 0.1 * given);
        }

        /// <summary>The books close in a circuit, a vehicle and a world: all that was given is heat, work or held.</summary>
        [Theory]
        [InlineData("relay-lamp", false)]
        [InlineData("motor-driver", false)]
        [InlineData("arduino-blink", false)]
        [InlineData("line-follower", false)]
        [InlineData("obstacle-avoider", false)]
        [InlineData("line-follower", true)]
        [InlineData("servo-arm", true)]
        [InlineData("car", true)]
        [InlineData("z-axis", true)]
        public void WhatIsGivenIsHeatWorkOrHeld(string example, bool world)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':" + (world ? "true" : "false") + "}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':6}");
            var e = Ok(s, "circuit.energy");
            double given = N(e["given_j"]);
            _out.WriteLine(e.ToJsonString());
            Assert.True(given > 0);
            Assert.InRange(Math.Abs(N(e["unaccounted_j"])) / given, 0, 0.01);
            var parts = e["parts"]!.AsArray();
            foreach (var x in parts) Assert.True(N(x!["heat_j"]) >= -1e-9 * given, x.ToJsonString());
            Assert.InRange(parts.Sum(x => N(x!["heat_j"])) / N(e["heat_j"]), 0.9999, 1.0001);
            Assert.InRange(parts.Sum(x => N(x!["share"])) - (N(e["heat_j"]) + N(e["work_j"])) / given, -1e-6, 1e-6);
            Assert.Equal(parts.Select(x => Math.Abs(N(x!["heat_j"]) + N(x["work_j"]))).OrderByDescending(x => x), parts.Select(x => Math.Abs(N(x!["heat_j"]) + N(x["work_j"]))));

            // one part alone, and a count begun anew
            string first = (string)parts[0]!["ref"]!;
            var alone = Ok(s, "circuit.energy", "{'ref':'" + first + "','reset':true}");
            Assert.Equal(parts[0]!.ToJsonString(), alone["parts"]!.AsArray().Single()!.ToJsonString());
            Assert.Equal(given, N(alone["given_j"]), 12);
            var fresh = Ok(s, "circuit.energy");
            Assert.Equal(0, N(fresh["seconds"]), 12);
            Assert.InRange(Math.Abs(N(fresh["heat_j"])) + Math.Abs(N(fresh["given_j"])) + Math.Abs(N(fresh["work_j"])), 0, 1e-12);
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            var later = Ok(s, "circuit.energy");
            Assert.Equal(0.1, N(later["seconds"]), 6);
            Assert.InRange(Math.Abs(N(later["unaccounted_j"])) / N(later["given_j"]), 0, 0.01);
        }

        /// <summary>A motor's gears and bearings are its heat wherever it turns: a driving car's motors give a few hundredths of what they take on as work on a vehicle, and in a world, whose bodies solve that friction themselves.</summary>
        [Fact]
        public void AVehiclesMotorsAndAWorldsLoseAlike()
        {
            double Share(bool world)
            {
                using var s = new ApiSession();
                Ok(s, "world.load", world ? "{'example':'car','world':true}" : "{'example':'line-follower','world':false}");
                Ok(s, "sim.step", "{'dt':0.1,'steps':10}");
                Ok(s, "circuit.energy", "{'reset':true}");
                Ok(s, "sim.step", "{'dt':0.1,'steps':10}");
                var motors = Ok(s, "circuit.energy")["parts"]!.AsArray().Where(x => Math.Abs(N(x!["work_j"])) > 0).ToList();
                Assert.True(motors.Count == 2, string.Join(" ", motors.Select(x => x!.ToJsonString())));
                double heat = motors.Sum(x => N(x!["heat_j"])), work = motors.Sum(x => N(x!["work_j"]));
                _out.WriteLine($"{(world ? "world" : "vehicle")}: heat {heat:F3} J, work {work:F3} J");
                return work / (heat + work);
            }

            Assert.InRange(Share(false), 0.02, 0.2);
            Assert.InRange(Share(true), 0.002, 0.1);
        }

        /// <summary>
        /// What a motor's or a servo's row says it gave on is what the bodies got: the drive's work the mechanics' own books count, less
        /// the friction in its shaft.
        /// </summary>
        [Theory]
        [InlineData("car")]
        [InlineData("servo-arm")]
        [InlineData("sensor-rover")]
        [InlineData("mecanum")]
        [InlineData("z-axis")]
        public void TheWorkGivenOnIsWhatTheBodiesGot(string example)
        {
            var host = new ApiHostOptions();
            host.FirmwareSearchPath.Add(AvrHeadlessBuildTests.FirmwareFolder());
            using var s = new ApiSession(host);
            bool arm = example == "servo-arm";
            Ok(s, "world.load", "{'example':'" + example + "','world':true" + (arm ? ",'firmware':false}" : "}"));
            if (arm)
                foreach (var (pin, angle) in new[] { ("D9", 40), ("D10", 140) })
                    Ok(s, "pin.write", "{'pin':'" + pin + "','mode':'servo','angle':" + angle + "}");
            Ok(s, "sim.step", "{'dt':0.1,'steps':10}");
            var runner = (WorldRunner)s.Runner!;
            var parts = runner.CircuitEnergy().ToDictionary(x => x.Part);
            double given = parts.Values.Sum(x => x.Given);
            int shafts = 0;
            foreach (var part in runner.Physics!.Shafts().GroupBy(x => runner.Compiled!.PartOf(x.Device)!))
            {
                shafts++;
                double got = part.Sum(x => x.Shaft.DriveWork - x.Shaft.FrictionHeat);
                var told = parts[part.Key];
                _out.WriteLine($"{part.Key}: told {told.Work:F6} J, bodies got {got:F6} (drive {part.Sum(x => x.Shaft.DriveWork):F6}, friction {part.Sum(x => x.Shaft.FrictionHeat):F6}), heat {told.Heat:F6}, held {told.Held:F6}; {(told.Work - got) / given:P3} of all given");
                Assert.InRange(Math.Abs(told.Work - got) / given, 0, 0.01);
                Assert.True(told.Heat > 0 && Math.Abs(got) > 1e-4, "it turned nothing");
            }

            Assert.True(shafts > 0);
        }

        /// <summary>
        /// [surulen-motor] An actuator driven through actuator.set is on a supply of its own: it takes nothing from the world's circuit, and
        /// the energy it gives the bodies is told as coming from outside. It had stayed in its circuit as well, turned against what
        /// that gave it: the ready car driven at 6 V lost a battery's energy into a motor, which burnt within 20 s.
        /// </summary>
        [Theory]
        [InlineData("car", "voltage", 6, "O2", "O3")]
        [InlineData("car", "speed", 10, "O2", "O3")]
        [InlineData("car", "torque", 0.01, "O2", "O3")]
        [InlineData("servo-arm", "angle", 40, "O3", "O5")]
        [InlineData("z-axis", "torque", 0.05, "O4")]
        [InlineData("z-axis", "speed", 3, "O4")]
        public void AnActuatorDrivenFromOutsideTakesNothingFromItsCircuit(string example, string mode, double value, params string[] actuators)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':true}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':4}");
            foreach (string a in actuators) Ok(s, "actuator.set", "{'name':'" + a + "','mode':'" + mode + "','value':" + J.N(value)!.ToJsonString() + "}");
            Ok(s, "sim.step", "{'dt':0.05}");   // (heat is booked every 50 ms)
            Ok(s, "circuit.energy", "{'reset':true}");
            var shafts = ((WorldRunner)s.Runner!).Physics!.Shafts().ToList();
            double open0 = Open(s), turned0 = Turned(), got0 = Got();
            Ok(s, "sim.step", "{'dt':0.1,'steps':20}");
            var parts = Ok(s, "circuit.energy")["parts"]!.AsArray();
            double given = 0, worked = 0;
            foreach (string a in actuators)
            {
                var row = parts.Single(x => (string)x!["ref"]! == a)!;
                double own = (double)row["given_j"]!, heat = (double)row["heat_j"]!, work = (double)row["work_j"]!;
                given += own;
                worked += work;
                _out.WriteLine($"{a}: given {own:F4} J, heat {heat:F4}, work {work:F4}");
                Assert.True(heat > -1e-6);
                if (mode == "voltage") Assert.True(own > 0.1);   // its own supply's
                else Assert.InRange(Math.Abs(work), 0, 1e-6);
            }

            double open = Open(s) - open0;
            _out.WriteLine($"electrical account open by {open:F5} J, turned {Turned() - turned0:F3} rad");
            Assert.InRange(Math.Abs(open), 0, 0.005 + 0.002 * given);
            Assert.InRange(Math.Abs(worked - (Got() - got0)), 0, 0.01 * given + 1e-6);
            Assert.True(Math.Abs(Turned() - turned0) > 0.3, "nothing turned");

            // let go, it is its circuit's again
            foreach (string a in actuators) Ok(s, "actuator.set", "{'name':'" + a + "','mode':'release'}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':4}");
            Ok(s, "circuit.energy", "{'reset':true}");
            Ok(s, "sim.step", "{'dt':0.1,'steps':10}");
            foreach (string a in actuators)
            {
                var row = Ok(s, "circuit.energy", "{'ref':'" + a + "'}")["parts"]!.AsArray().Single()!;
                Assert.Equal(0, (double)row["given_j"]!);
                Assert.True((double)row["heat_j"]! > 0.01, a + " takes nothing");
            }

            double Turned() => shafts.Sum(x => Math.Abs(x.Shaft.Angle));
            double Got() => shafts.Sum(x => x.Shaft.DriveWork - x.Shaft.FrictionHeat);
        }

        private static double Open(ApiSession s) =>
            (double)Ok(s, "energy.balance")["accounts"]!.AsArray().Single(x => (string)x!["account"]! == "electrical")!["unaccounted_j"]!;

        /// <summary>[surulen-motor] A motor given a voltage through the API does what the same one wired to a supply of that voltage does: speed, current and warmth.</summary>
        [Theory]
        [InlineData(5)]
        [InlineData(12)]
        public void AMotorOnASupplyOfItsOwnIsAsOneWiredToIt(double volts)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','firmware':false}");
            var ids = Ok(s, "world.edit", "{'ops':[{'op':'add_part','part':'motor-tt','position':[0,0,0.05],'fixed':true},{'op':'add_part','part':'motor-tt','position':[0.3,0,0.05],'fixed':true}," +
                "{'op':'add_part','part':'dc-source','position':[0.3,0.3,0.05],'fixed':true,'params':{'voltage':'" + J.N(volts)!.ToJsonString() + "'}}]}")["ids"]!.AsArray().Select(x => (string)x!).ToArray();
            Ok(s, "world.edit", "{'ops':[{'op':'connect','a':'" + ids[2] + ":+','b':'" + ids[1] + ":A','awg':18},{'op':'connect','a':'" + ids[2] + ":-','b':'" + ids[1] + ":B','awg':18}]}");
            Ok(s, "actuator.set", "{'name':'" + ids[0] + "','mode':'voltage','value':" + J.N(volts)!.ToJsonString() + "}");
            Ok(s, "sim.step", "{'dt':1,'steps':40}");
            var told = Ok(s, "actuator.list").AsArray();
            var (own, wired) = (told.Single(x => (string)x!["name"]! == ids[0])!, told.Single(x => (string)x!["name"]! == ids[1])!);
            _out.WriteLine(own.ToJsonString());
            _out.WriteLine(wired.ToJsonString());
            foreach (var (field, part) in new[] { ("speed_rpm", 0.005), ("current_a", 0.01) })
                Assert.InRange(Math.Abs((double)own[field]! / (double)wired[field]!), 1 - part, 1 + part);
            Assert.InRange((double)own["winding_c"]!, (double)wired["winding_c"]! - 1.5, (double)wired["winding_c"]! + 1.5);
        }

        [Fact]
        public void AWorldsCablesAreToldByTheirIds()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'servo-arm','world':true}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':4}");
            var cable = Ok(s, "circuit.energy")["parts"]!.AsArray().First(x => (bool?)x!["cable"] == true)!;
            string id = (string)cable["ref"]!;
            Assert.Contains(Ok(s, "cable.list").AsArray(), c => (string)c!["id"]! == id);
            Assert.Equal(cable.ToJsonString(), Ok(s, "circuit.energy", "{'ref':'" + id + "'}")["parts"]!.AsArray().Single()!.ToJsonString());
            var wrong = Call(s, "circuit.energy", "{'ref':'yok'}")["error"]!;
            Assert.Contains("yok", (string)wrong["message"]!);
        }

        /// <summary>The count is the run's: brought back, it goes on from where it was, and asking is no part of the state.</summary>
        [Theory]
        [InlineData("servo-arm", true)]
        [InlineData("obstacle-avoider", false)]
        public void ARunBroughtBackKeepsItsCount(string example, bool world)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':" + (world ? "true" : "false") + "}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            Ok(s, "circuit.energy", "{'reset':true}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            Ok(s, "sim.checkpoint", "{'name':'here'}");
            string was = Ok(s, "circuit.energy").ToJsonString();
            Assert.True((bool)Ok(s, "sim.checkpoint_diff", "{'a':'here','b':'now'}")["equal"]!);
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            string later = Ok(s, "circuit.energy").ToJsonString();
            Assert.NotEqual(was, later);
            Ok(s, "sim.checkpoint_restore", "{'id':'here'}");
            Assert.Equal(was, Ok(s, "circuit.energy").ToJsonString());
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            Assert.Equal(later, Ok(s, "circuit.energy").ToJsonString());
        }
    }
}
