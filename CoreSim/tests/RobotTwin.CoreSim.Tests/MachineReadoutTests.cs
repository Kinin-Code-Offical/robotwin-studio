using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [makine-okuma] What a program reads of the world's machines is what the world worked out, in the unit it says: a vacuum
    /// cup's vacuum is the pressure its holding force comes from (it read a thousandth of it), a robot's linear axis is in
    /// metres (it said radians), and propellers, fans and magnets are in the list too.
    /// </summary>
    public class MachineReadoutTests
    {
        private readonly ITestOutputHelper _out;

        public MachineReadoutTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        [Fact]
        public void ACupsVacuumIsThePressureItHoldsBy()
        {
            var w = WorldCatalog.Build("factory-cell", Lib)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var tool = r.Physics!.Tools.First(t => t.IsVacuum);
            var read = MachineQuantities.Of(r.Physics, w).Where(q => q.Object.Id == tool.Object.Id).ToDictionary(q => q.Key, q => q);
            Assert.Equal("kPa", read["vac"].Unit);
            for (int i = 0; i < 1500 && !(read["hold"].Read() > 0.5); i++) r.Step(0.01);
            double vacuum = read["vac"].Read(), force = read["fhold"].Read();
            // F = 0.8·p·A: the cup's own size comes out of what is read, 50 mm across
            double across = 2 * Math.Sqrt(force / (0.8 * vacuum * 1000) / Math.PI);
            _out.WriteLine($"{vacuum:F1} kPa holds {force:F1} N: a cup {across * 1000:F1} mm across");
            Assert.InRange(vacuum, 20, 95);
            Assert.InRange(across, 0.0499, 0.0501);
        }

        [Fact]
        public void ARobotsLinearAxisIsInMetres()
        {
            var w = WorldCatalog.Build("scara-cell", Lib)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var arm = r.Physics!.Arms.Single();
            Assert.Contains(arm.Model.Joints, j => j.IsPrismatic);
            var axes = MachineQuantities.Of(r.Physics, w).Where(q => q.Object.Id == arm.Object.Id && q.Key != "state").ToList();
            Assert.Equal(arm.Model.Joints.Select(j => j.IsPrismatic ? "m" : "rad"), axes.Select(q => q.Unit));
        }

        [Fact]
        public void APropellerAFanAndAMagnetAreReadThroughTheApi()
        {
            var w = WorldCatalog.Build("prop-stand", Lib)!;
            var prop = w.Objects.First(o => ReadyParts.Of(o)?.Kind == ReadyPartKind.Propeller);
            var fan = w.AddComponent(Lib, "fan-4010-5v", new WorldPose { X = 0.6, Z = 0.005 });
            fan.IsStatic = true;
            var pack = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = 0.8 });
            w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "+" }, new CableEnd { ObjectId = fan.Id, Pin = "+" }, 22);
            w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "-" }, new CableEnd { ObjectId = fan.Id, Pin = "-" }, 22);
            var magnet = w.AddBody("box", 0.0127, 0.0127, 0.00635, new WorldPose { X = -0.6, Z = 0.028 }, "PLA");
            magnet.IsStatic = true;
            magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
            w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose { X = -0.6 }, "ÇELİK");   // 1.6 kg: it stays down

            using var s = new ApiSession();
            JsonNode Ok(string method, JsonObject p) => s.Call(method, p)!;
            Ok("world.load", new JsonObject { ["world_json"] = w.ToJson(), ["firmware"] = false });
            Ok("sim.step", new JsonObject { ["dt"] = 0.001, ["duration"] = 1.0 });
            var listed = Ok("machine.list", new JsonObject()).AsArray().ToDictionary(m => (string)m!["id"]!, m => m!["quantities"]!.AsArray().ToDictionary(q => (string)q!["key"]!, q => (string)q!["unit"]!));
            JsonNode Get(string id) => Ok("machine.get", new JsonObject { ["id"] = id });

            var p = Get(prop.Id);
            double rpm = (double)p["rpm"]!, thrust = (double)p["thrust"]!, torque = (double)p["torque"]!, power = (double)p["power"]!;
            _out.WriteLine($"propeller {p.ToJsonString()}\nfan {Get(fan.Id).ToJsonString()}\nmagnet {Get(magnet.Id).ToJsonString()}");
            Assert.Equal(new[] { "rpm", "N", "N·m", "W" }, new[] { "rpm", "thrust", "torque", "power" }.Select(k => listed[prop.Id][k]));
            Assert.InRange(rpm, 18000, 34000);
            Assert.InRange(thrust, 0.1, 0.4);
            Assert.InRange(power / (torque * rpm * 2 * Math.PI / 60), 0.9999, 1.0001);

            var f = Get(fan.Id);
            Assert.InRange((double)f["rpm"]!, 5000, 8000);
            Assert.InRange((double)f["air"]! / (10.2 * (double)f["rpm"]! / 6000), 0.98, 1.02);   // m³/h, its rated flow by its speed
            var m = Get(magnet.Id);
            Assert.InRange((double)m["gap"]!, 0.0079, 0.0081);
            Assert.True((double)m["pull"]! > 0.5, "it pulls the steel under it");
        }
    }
}
