using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [arac-kollari] The arms, fingers and forks jointed to a vehicle: made through the API, driven by a servo of the circuit, and one
    /// servo shared by a gripper's two fingers (docs/gelistirici/tasarim/arac-kollari-api.md).
    /// </summary>
    public class VehicleLinksTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public VehicleLinksTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Send(ApiSession s, string method, string args = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args.Replace('\'', '"') + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonArray Links(ApiSession s) => Ok(s, "circuit.vehicle")["links"]!.AsArray();

        private static ApiSession Car()
        {
            var s = new ApiSession();
            Ok(s, "circuit.new", "{'title':'arm car'}");
            Ok(s, "circuit.edit", @"{'ops':[
                {'op':'add_part','part':'bat-4aa','ref':'BT1','x':0,'y':0},{'op':'add_part','part':'motor-tt','ref':'M1','x':40,'y':0},{'op':'add_part','part':'motor-tt','ref':'M2','x':60,'y':0},
                {'op':'add_part','part':'servo-sg90','ref':'SV1','x':20,'y':0},{'op':'add_part','part':'signal-generator','ref':'G1','x':20,'y':20,'params':{'frequency':50,'amplitude':5,'duty':0.05,'rs':1}},
                {'op':'connect','a':'BT1.+','b':'SV1.V+','net':'V'},{'op':'connect','a':'BT1.-','b':'SV1.GND','net':'GND'},{'op':'connect','a':'G1.-','b':'SV1.GND','net':'GND'},{'op':'connect','a':'G1.+','b':'SV1.SIG','net':'SIG'},
                {'op':'vehicle','kind':'rover','arena':'empty','mass_g':900}]}");
            return s;
        }

        /// <summary>What a link is given is what it is read with, and a part of it changed leaves the rest.</summary>
        [Fact]
        public void ALinkIsMadeReadAndChanged()
        {
            using var s = Car();
            Assert.Empty(Links(s));
            Ok(s, "circuit.edit", @"{'ops':[{'op':'link','name':'arm','joint':'hinge','x':0.08,'y':0.01,'z':0.03,'axis':[0,1,0],'length':0.12,'width':0.02,'thickness':0.006,'material':'PETG','mass_g':30,
                'lower':-80,'upper':80,'servo':'SV1','servo_zero_deg':95,'servo_scale':-0.5,'friction':0.001,'break_force':50,'break_torque':2},
                {'op':'link','name':'claw','parent':'ARM','joint':'slider','x':0.12,'axis':[1,0,0],'lower':0,'upper':0.02}]}");
            var arm = Links(s)[0]!;
            Assert.Equal("{\"name\":\"arm\",\"parent\":null,\"joint\":\"hinge\",\"x\":0.08,\"y\":0.01,\"z\":0.03,\"axis\":[0,1,0],\"length\":0.12,\"width\":0.02,\"thickness\":0.006,\"material\":\"PETG\",\"mass_g\":30," +
                "\"lower\":-80,\"upper\":80,\"servo\":\"SV1\",\"servo_zero_deg\":95,\"servo_scale\":-0.5,\"friction\":0.001,\"break_force\":50,\"break_torque\":2}", arm.ToJsonString());
            Assert.Equal(("arm", 0.02), ((string)Links(s)[1]!["parent"]!, (double)Links(s)[1]!["upper"]!));

            Ok(s, "circuit.edit", "{'ops':[{'op':'link','name':'arm','new_name':'boom','length':0.2,'mass_g':null,'lower':null,'break_force':null}]}");
            var boom = Links(s)[0]!;
            Assert.Equal(("boom", 0.2, "SV1", 80.0), ((string)boom["name"]!, (double)boom["length"]!, (string)boom["servo"]!, (double)boom["upper"]!));
            Assert.All(new[] { "mass_g", "lower", "break_force" }, f => Assert.Null(boom[f]));
            Assert.Equal("boom", (string)Links(s)[1]!["parent"]!);

            // a renamed servo keeps its arm, one taken off leaves it hanging
            Ok(s, "circuit.edit", "{'ops':[{'op':'set','ref':'SV1','new_ref':'SV7'}]}");
            Assert.Equal("SV7", (string)Links(s)[0]!["servo"]!);
            Ok(s, "circuit.edit", "{'ops':[{'op':'remove','ref':'SV7'}]}");
            Assert.Null(Links(s)[0]!["servo"]);
            Ok(s, "edit.undo");

            // what hangs on a link goes with it, and comes back with it
            var gone = Ok(s, "circuit.edit", "{'ops':[{'op':'link','name':'boom','remove':true}]}")["results"]![0]!["removed"]!.AsArray();
            Assert.Equal(new[] { "boom", "claw" }, gone.Select(x => (string)x!));
            Assert.Empty(Links(s));
            Ok(s, "edit.undo");
            Assert.Equal(2, Links(s).Count);
            Ok(s, "circuit.edit", "{'ops':[{'op':'vehicle','kind':'quadcopter'}]}");
            Assert.Empty(Links(s));
        }

        /// <summary>A link that cannot be is refused by the name of what is wrong with it, and nothing of the edit stays.</summary>
        [Theory]
        [InlineData("'name':'arm','parent':'leg'", "parent", "leg")]
        [InlineData("'name':'arm','parent':'finger'", "parent", "itself")]
        [InlineData("'name':'arm','parent':'arm'", "parent", "itself")]
        [InlineData("'name':'arm','joint':'ball'", "joint", "hinge")]
        [InlineData("'name':'arm','joint':'slider'", "joint", "servo turns a hinge")]
        [InlineData("'name':'finger','joint':'slider','servo':'SV1'", "servo", "servo turns a hinge")]
        [InlineData("'name':'finger','servo':'M1'", "servo", "no servo")]
        [InlineData("'name':'arm','axis':[0,0,0]", "axis", "direction")]
        [InlineData("'name':'arm','lower':50,'upper':-50", "lower", "over the upper")]
        [InlineData("'name':'finger','joint':'fixed','upper':5", "upper", "does not move")]
        [InlineData("'name':'arm','servo_scale':0", "servo_scale", "0.01")]
        [InlineData("'name':'arm','length':0", "length", "0.005")]
        [InlineData("'name':'arm','new_name':'finger'", "new_name", "another link")]
        [InlineData("'name':' '", "name", "needs a name")]
        [InlineData("'name':'finger','remove':true,'x':1", "x", "taken off")]
        [InlineData("'name':'arm','material':'unobtainium'", "material", "unobtainium")]
        public void ALinkThatCannotBeIsToldByWhatIsWrong(string fields, string param, string says)
        {
            using var s = Car();
            Ok(s, "circuit.edit", "{'ops':[{'op':'link','name':'arm','servo':'SV1'},{'op':'link','name':'finger','parent':'arm'}]}");
            string before = Links(s).ToJsonString();
            var e = Send(s, "circuit.edit", "{'ops':[{'op':'link','name':'new one'},{'op':'link'," + fields + "}]}")["error"];
            Assert.True(e != null, fields);
            Assert.Equal(param, (string)e!["data"]!["param"]!);
            Assert.Contains(says, (string)e["message"]!);
            Assert.Equal(before, Links(s).ToJsonString());
        }

        /// <summary>An arm made through the API goes where its servo's pulse sends it, and is there as an object of the run.</summary>
        [Fact]
        public void AnArmFollowsItsServo()
        {
            using var s = Car();
            Ok(s, "circuit.edit", "{'ops':[{'op':'link','name':'arm','x':0.08,'z':0.03,'length':0.1,'mass_g':20,'servo':'SV1'}]}");
            Ok(s, "circuit.run");
            Ok(s, "sim.step", "{'dt':0.01,'steps':100}");
            double Pitch(string id) => (double)Ok(s, "object.get_pose", "{'id':'" + id + "'}")["rpy"]![1]! * 180 / Math.PI;
            double pitch = Pitch("link:arm") - Pitch("vehicle");
            _out.WriteLine($"{pitch:F2}° to a car that leans {Pitch("vehicle"):F2}°");
            // 1 ms of its 0.544 … 2.4 ms: 44.2° of 180, so 45.8° up from level about y
            Assert.Equal(-45.8, pitch, 1.5);
        }

        /// <summary>
        /// Two fingers on one servo (the second mirrored) close on a block no harder than the servo's own stall torque, and take from the circuit
        /// what one arm that is stopped takes: each had a whole servo, and only the last one's current was drawn.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void FingersOnOneServoShareIt(int fingers)
        {
            var (mech, sim) = Stalled(fingers);
            var servo = mech.Links[0].Servo!;
            double torque = mech.Links.Sum(l => Math.Abs(l.ServoMotor!.MotorTorque)), whole = ServoMotor.ForModel("SG90").StallTorque * mech.Links[0].ServoMotor!.SupplyVoltage / 4.8;
            _out.WriteLine($"{fingers}: {torque:F4} N·m of {whole:F4}, {servo.SupplyCurrent:F4} A, horn {servo.AngleDeg:F1}°, joints {string.Join(" ", mech.Links.Select(l => l.JointValue.ToString("F1", CultureInfo.InvariantCulture)))}");
            Assert.Equal(whole, torque, 0.02 * whole);
            double v = Math.Min(1.4, mech.Links[0].ServoMotor!.SupplyVoltage / 4.8);
            Assert.Equal(servo.IdleCurrent + (servo.StallCurrent - servo.IdleCurrent) * v, servo.SupplyCurrent, 0.03 * servo.StallCurrent);
            Assert.Equal(90 + mech.Links[0].JointValue, servo.AngleDeg, 6);
        }

        /// <summary>Arms held at their joints' ends by a servo sent on beyond them.</summary>
        private static (MechatronicSystem Mech, AnalogSimulator Sim) Stalled(int fingers)
        {
            var sch = new Schematic();
            void Tie(SchematicPart part, params (string Pin, string Net)[] ties)
            {
                foreach (var (pin, net) in ties) VehicleTemplates.Tie(sch, Lib, part, pin, net);
            }

            Tie(sch.AddPart(Lib, "bat-4aa", new GridPoint(0, 0)), ("+", "V"), ("-", "GND"));
            var servo = sch.AddPart(Lib, "servo-sg90", new GridPoint(20, 0));
            Tie(servo, ("V+", "V"), ("GND", "GND"), ("SIG", "SIG"));
            var gen = sch.AddPart(Lib, "signal-generator", new GridPoint(20, 20));
            foreach (var (k, value) in new[] { ("frequency", "50"), ("amplitude", "5"), ("duty", "0.1"), ("rs", "1") }) gen.Parameters[k] = value;
            Tie(gen, ("+", "SIG"), ("-", "GND"));
            foreach (int x in new[] { 40, 60 }) sch.AddPart(Lib, "motor-tt", new GridPoint(x, 0));
            var a = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
            for (int i = 0; i < fingers; i++)
                a.Links.Add(new LinkMount { Name = "finger" + i, X = 0.09, Y = 0.03 * (i - 1), Z = 0.03, AxisY = 0, AxisZ = 1, Length = 0.05, Width = 0.01, Thickness = 0.01, Mass = 0.004, Lower = -10, Upper = 10, ServoRefDes = servo.RefDes, ServoScale = i % 2 == 0 ? 1 : -1 });
            sch.Assembly = a;
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            var mech = new MechatronicSystem(a, sch, Lib, compiled, sim);
            sim.Initialize();
            for (int k = 0; k < 1000; k++)
            {
                sim.Step(1e-3);
                mech.Advance(1e-3);
            }

            return (mech, sim);
        }

        /// <summary>The assembly of a vehicle has no links, and says so.</summary>
        [Fact]
        public void AnAssemblySaysWhichLinksItLeftOut()
        {
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-links-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                using var s = new ApiSession();
                string file = Path.Combine(dir, "fork.rwproj").Replace('\\', '/');
                Ok(s, "world.load", "{'example':'obstacle-avoider','firmware':false}");
                Ok(s, "circuit.open");
                Ok(s, "circuit.edit", "{'ops':[{'op':'link','name':'fork','x':0.09},{'op':'link','name':'tine','parent':'fork'}]}");
                Ok(s, "circuit.save", "{'path':'" + file + "'}");
                Ok(s, "circuit.open", "{'path':'" + file + "'}");
                string told = Ok(s, "assembly.sync").ToJsonString();
                _out.WriteLine(told);
                Assert.Contains("fork, tine", told);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
