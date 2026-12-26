using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[api-olaylar] Every event through the API carries its permanent code and an English message; the Turkish stays beside it.</summary>
    public class ApiEventCodeTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheRunnersOwnEventsHaveCodesAndEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            var started = ((JsonArray)Ok(s, "events.poll")).Single(e => (string)e!["code"]! == EventCodes.WorldStarted)!;
            Assert.Equal("world", (string)started["source"]!);
            Assert.Equal("0 objects, 0 cables, 0 parts solved as one circuit", (string)started["message"]!);
            Assert.Contains("nesne", (string)started["message_tr"]!);
        }

        [Fact]
        public void APhysicsFailureKeepsItsCode()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"water-rocket\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"2 L PET bottle\",\"params\":{\"pressure\":10}}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            var burst = ((JsonArray)Ok(s, "events.poll")).FirstOrDefault(e => (string)e!["code"]! == EventCodes.VesselBurst);
            Assert.False(burst == null, "the bottle over its wall's strength bursts");
            Assert.Equal("failure", (string)burst!["kind"]!);
            Assert.Contains("burst", (string)burst["message"]!);
            Assert.Contains("patladı", (string)burst["message_tr"]!);
        }

        [Fact]
        public void AMachinesMessagesHaveTheirOwnCodes()
        {
            // a leaking cylinder driven out by a Modbus coil: the fault begins, the cylinder reaches its end
            var w = new WorldDocument();
            var cy = w.AddComponent(PartLibrary.Default, "cylinder-20x100", new WorldPose { Z = 0.05 });
            cy.IsStatic = true;
            MachineFaults.Set(cy, MachineFaults.For(cy.PartId).Single(f => f.Id == "leak"), 0);
            var io = w.AddComponent(PartLibrary.Default, "modbus-io-8di8do", new WorldPose { X = -0.4, Y = 0.3 });
            io.Parameters["port"] = "0";
            w.Connect(new CableEnd { ObjectId = io.Id, Pin = "DO1" }, new CableEnd { ObjectId = cy.Id, Pin = "SOL" });
            w.Connect(new CableEnd { ObjectId = io.Id, Pin = "GND" }, new CableEnd { ObjectId = cy.Id, Pin = "GND" });
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var image = r.Physics!.ModbusDevices.Single().Image;
            lock (image.Gate) image.Coils[0] = true;
            r.Step(1.0);

            var events = r.DrainEvents().Select(e => e.ToJson()).ToList();
            var fault = events.Single(e => (string)e["code"]! == EventCodes.FaultInjected);
            Assert.Equal("failure", (string)fault["kind"]!);
            Assert.Equal("Fault: leak", (string)fault["message"]!);
            Assert.StartsWith("Arıza: ", (string)fault["message_tr"]!);
            var extended = events.First(e => (string)e["code"]! == EventCodes.CylinderExtended);
            Assert.Equal("Cylinder extended", (string)extended["message"]!);
            Assert.Equal("Silindir ileride", (string)extended["message_tr"]!);
            Assert.DoesNotContain(events, e => (string)e["code"]! == EventCodes.MachineMessage);
        }

        /// <summary>[api-dil] What the world's compiler warns of was given to the API in Turkish alone.</summary>
        [Fact]
        public void TheCompilersWarningsAreInEnglish()
        {
            var w = new WorldDocument();
            var r1 = w.AddComponent(PartLibrary.Default, "resistor", new WorldPose { X = 0.3 });
            r1.Name = "Shunt";
            r1.Parameters["resistance"] = "abc";
            var r2 = w.AddComponent(PartLibrary.Default, "resistor", new WorldPose { X = 0.6 });
            r2.Name = "Load";
            w.Connect(new CableEnd { ObjectId = r1.Id, Pin = "A" }, new CableEnd { ObjectId = r2.Id, Pin = "Z9" });
            w.Cables[0].Name = "W1";
            w.Objects.Add(new WorldObject { Id = w.NextId("O"), Name = "Main", Kind = WorldObjectKind.Board, DesignId = "gone" });
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var said = r.DrainEvents().Select(e => e.ToJson()).Where(e => (string)e["code"]! == EventCodes.CompilerWarning).ToList();
            var english = said.Select(e => (string)e["message"]!).ToList();
            Assert.Contains("Shunt: 'abc' can't be read for 'resistance'; the simulation uses its default.", english);
            Assert.Contains("Main: board design not found.", english);
            Assert.Contains("Cable W1: an end couldn't find the pin it is connected to.", english);
            Assert.Contains(said, e => (string)e["message_tr"]! == "Main: kart tasarımı bulunamadı.");
            Assert.All(english, m => Assert.DoesNotMatch("[çğıöşüÇĞİÖŞÜ]", m));
        }

        [Fact]
        public void TheCodesAreListedWithWhatTheyMean()
        {
            using var s = new ApiSession();
            var codes = ((JsonArray)Ok(s, "events.codes")).ToDictionary(c => (string)c!["code"]!, c => (string)c!["description"]!);
            Assert.Equal(EventCodes.Descriptions.Count, codes.Count);
            Assert.Contains(EventCodes.VesselBurst, codes.Keys);
            Assert.Contains(EventCodes.FirmwareRunning, codes.Keys);
            Assert.All(codes.Values, d => Assert.False(string.IsNullOrWhiteSpace(d)));
        }
    }
}
