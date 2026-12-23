using System;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[e-modbus-basliksiz] A headless run's remote I/O module answers a Modbus TCP master, when the run is asked to open the network.</summary>
    public class HeadlessNetworkTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private const string Module = "{\"ops\":[{\"op\":\"add_part\",\"part\":\"modbus-io-8di8do\",\"name\":\"IO1\",\"params\":{\"port\":0}}]}";

        /// <summary>[api-olaylar] The events by their permanent code, each with its (English) message.</summary>
        private static (string Code, string Message)[] Events(ApiSession s) =>
            ((JsonArray)Ok(s, "events.poll")).Select(e => ((string)e!["code"]!, (string)e["message"]!)).ToArray();

        [Fact]
        public void TheModuleAnswersAModbusMasterWhenTheNetworkIsOpen()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"network\":true}");
            Ok(s, "world.edit", Module);
            string listening = Events(s).FirstOrDefault(e => e.Code == EventCodes.ModbusListening).Message
                ?? throw new Xunit.Sdk.XunitException("no Modbus server opened");
            Assert.StartsWith("Modbus TCP listening: ", listening);
            int port = int.Parse(Regex.Match(listening, @":(\d+) \(").Groups[1].Value);

            using var tcp = new TcpClient("127.0.0.1", port);
            var stream = tcp.GetStream();
            stream.ReadTimeout = 5000;
            // read 8 coils from 0: transaction 7, protocol 0, length 6, unit 1, function 1
            stream.Write(new byte[] { 0, 7, 0, 0, 0, 6, 1, 1, 0, 0, 0, 8 }, 0, 12);
            var reply = new byte[64];
            int n = stream.Read(reply, 0, reply.Length);
            Assert.True(n >= 10, "reply of " + n + " bytes");
            Assert.Equal(7, reply[1]);   // our transaction
            Assert.Equal(1, reply[7]);   // read coils, not an exception
            Assert.Equal(1, reply[8]);   // one byte of coils
        }

        /// <summary>[api-dil] What a server could not do was given to the API in Turkish alone.</summary>
        [Fact]
        public void AServersProblemIsToldInEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"network\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"modbus-io-8di8do\",\"name\":\"IO1\",\"params\":{\"port\":0}}," +
                                "{\"op\":\"add_part\",\"part\":\"modbus-io-8di8do\",\"name\":\"IO2\",\"position\":[1,0,0],\"params\":{\"port\":0}}]}");
            Assert.Equal("IO2: unit ID 1 is used twice on port 0.", Events(s).Last(e => e.Code == EventCodes.ModbusProblem).Message);
        }

        [Fact]
        public void NoPortOpensUnlessAsked()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", Module);
            Assert.DoesNotContain(Events(s), e => e.Code == EventCodes.ModbusListening);
        }
    }
}
