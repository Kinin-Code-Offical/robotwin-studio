using System;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hil-modbus-istemci] A real PLC drives the simulated machine over Modbus TCP: the hydraulic press's PLC is stood in
    /// for by a Modbus server whose "program" (a thread here) sets the forward valve until the extended sensor comes on.
    /// The client writes the world's sensors to the PLC and reads its outputs back; a server's exception answer is named.
    /// </summary>
    [Collection("Alone")]   // timed exchanges with a server on this machine: not beside the physics tests that load every core
    public sealed class ModbusClientTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheClientReadsAndWritesEveryTable()
        {
            using var server = new ModbusTcpServer(IPAddress.Loopback, 0);
            var image = new ModbusImage(32, 32, 32, 32);
            server.Units[1] = image;
            server.Start();
            using var c = new ModbusTcpClient("127.0.0.1", server.Port);
            c.WriteCoils(1, 3, new[] { true, false, true });
            c.WriteCoil(1, 10, true);
            c.WriteRegister(1, 2, 1234);
            c.WriteRegisters(1, 5, new ushort[] { 7, 65535 });
            lock (image.Gate)
            {
                image.DiscreteInputs[4] = true;
                image.InputRegisters[1] = 42;
            }

            Assert.Equal(new[] { true, false, true }, c.ReadCoils(1, 3, 3));
            Assert.True(c.ReadCoils(1, 10, 1)[0]);
            Assert.Equal(new ushort[] { 1234 }, c.ReadHoldingRegisters(1, 2, 1));
            Assert.Equal(new ushort[] { 7, 65535 }, c.ReadHoldingRegisters(1, 5, 2));
            Assert.True(c.ReadDiscreteInputs(1, 4, 1)[0]);
            Assert.Equal(42, c.ReadInputRegisters(1, 1, 1)[0]);
            var e = Assert.Throws<ModbusException>(() => c.ReadHoldingRegisters(1, 500, 1));
            Assert.Equal(2, e.Code);
            Assert.Contains("illegal data address", e.Message);
        }

        [Fact]
        public void ARealPlcDrivesThePressOverModbus()
        {
            using var server = new ModbusTcpServer(IPAddress.Loopback, 0);
            var image = new ModbusImage(64, 64, 64, 64);
            server.Units[1] = image;
            server.Start();
            using var stop = new CancellationTokenSource();
            // the real PLC's program: forward (Q0, coil 0) until the extended sensor (I0, written to coil 16) comes on
            var program = new Thread(() =>
            {
                while (!stop.IsCancelled())
                {
                    lock (image.Gate) image.Coils[0] = !image.Coils[16];
                    Thread.Sleep(2);
                }
            }) { IsBackground = true };
            program.Start();

            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"hydraulic-press\"}");
            string id = (string)((JsonArray)Ok(s, "plc.list"))[0]!["id"]!;
            var status = Ok(s, "modbus.client", "{\"plc\":\"" + id + "\",\"host\":\"127.0.0.1\",\"port\":" + server.Port + ",\"period_ms\":10,\"timeout_ms\":10000}");   // a loaded machine (the whole suite at once) answers late
            Assert.True((bool)status["connected"]!);
            Assert.Equal("coil:0", (string)status["outputs"]!);
            Assert.Equal("coil:16", (string)status["inputs"]!);
            Ok(s, "sim.realtime", "{\"lock\":true,\"max_lag_ms\":500}");
            bool extended = false;
            for (int i = 0; i < 200 && !extended; i++)
            {
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                lock (image.Gate) extended = image.Coils[16];
            }

            stop.Cancel();
            Assert.True(extended, "the cylinder reached its end: the press's EXT sensor came back to the real PLC");
            status = Ok(s, "modbus.client_status", "{\"plc\":\"" + id + "\"}");
            Assert.True((long)status["polls"]! > 10, status.ToJsonString());
            Assert.Equal(0L, (long)status["errors"]!);
            Assert.True((bool)((JsonArray)status["inputs_now"]!)[0]!);

            Assert.True((bool)Ok(s, "modbus.client_stop", "{\"plc\":\"" + id + "\"}")["stopped"]!);
            Assert.True((bool)Ok(s, "plc.get", "{\"id\":\"" + id + "\"}")["running"]!);   // its own program again
        }

        [Fact]
        public void AnAddressThePlcDoesNotHaveIsNamedAndTheOutputsGoOff()
        {
            using var server = new ModbusTcpServer(IPAddress.Loopback, 0);
            server.Units[1] = new ModbusImage(64, 64, 64, 64);
            server.Start();
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"hydraulic-press\"}");
            string id = (string)((JsonArray)Ok(s, "plc.list"))[0]!["id"]!;
            Assert.Equal("invalid_param", (string)Request(s, "modbus.client", "{\"plc\":\"" + id + "\",\"host\":\"127.0.0.1\",\"port\":" + server.Port + ",\"inputs\":\"di:0\"}")["error"]!["data"]!["reason"]!);
            Ok(s, "modbus.client", "{\"plc\":\"" + id + "\",\"host\":\"127.0.0.1\",\"port\":" + server.Port + ",\"outputs\":\"hr:500\",\"period_ms\":5}");
            // until its first answer has come (a loaded machine is late), then a step for the outputs to fall
            for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed.TotalSeconds < 20; Thread.Sleep(20))
                if ((long)Ok(s, "modbus.client_status", "{\"plc\":\"" + id + "\"}")["errors"]! > 0) break;
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            var status = Ok(s, "modbus.client_status", "{\"plc\":\"" + id + "\"}");
            Assert.False((bool)status["healthy"]!);
            Assert.Contains("illegal data address", (string)status["last_error"]!);
            Assert.All((JsonArray)status["outputs_now"]!, o => Assert.False((bool)o!));
            var events = (JsonArray)Ok(s, "events.poll", "{}");
            Assert.Contains(events, e => (string?)e!["code"] == EventCodes.RemotePlcLost);
        }
    }

    internal static class CancellationExtensions
    {
        public static bool IsCancelled(this CancellationTokenSource s) => s.IsCancellationRequested;
    }
}
