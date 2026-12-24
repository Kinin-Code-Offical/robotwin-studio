using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Hil;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [hil-seri] A real Arduino, ESP32 or Pico in the loop over its USB serial line (or TCP): the board runs a sketch with
    /// the RobotWinHil library (tools/hil/RobotWinHil), stands in for a world board and drives the world with its pin
    /// writes, while the world's inputs go to it. [hil-zaman] The run keeps to the wall clock while a real board is in it.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>A line by name before the serial ports and TCP are tried (tests put an in-memory board here).</summary>
        public Func<string, IHilTransport?>? HilTransports { get; set; }

        private void AddHilMethods()
        {
            Add("hil.connect", "{board, port? (COM5, /dev/ttyACM0), tcp? (host:port), baud=115200, wait_hello=true, slow_ms=50, realtime=true} → {board, transport, firmware, connected} — a real board with the RobotWinHil sketch stands in for a world board: its pin writes drive the world, the world board's inputs go to it; the run keeps to the wall clock (errors: port_unavailable, no_hello, already_connected)", HilConnect);
            Add("hil.status", "{board?} → {links[{board, transport, firmware, alive, error, frames_in, frames_out, crc_errors, garbage, lost, round_trip_ms{mean, p95, max, samples}, last_frame_age_ms, outputs[]}], realtime{locked, lag_ms, worst_lag_ms, max_lag_ms, behind, behind_s, slowest{subsystem, ms_per_sim_s}}} — the real boards in the loop and the wall clock lock", HilStatus);
            Add("hil.disconnect", "{board?} → {disconnected} — the real board leaves; the world board's own firmware runs again", p => new JsonObject { ["disconnected"] = R.DisconnectHil(J.Str(p, "board")) });
            Add("hil.ports", "{} → {ports[]} — the serial ports this computer has", _ => new JsonObject { ["ports"] = new JsonArray(SerialHilTransport.Ports().Select(x => (JsonNode)x).ToArray()) });
            Add("modbus.client", "{plc, host, port=502, unit=1, outputs=coil:0 (coil|di|hr|ir:offset), inputs=coil:16 (coil|hr:offset), period_ms=20, timeout_ms=1000} → modbus.client_status — a real PLC stands in for a world PLC over Modbus TCP: the world PLC's input levels I0–I7 are written to it and its outputs Q0–Q7 read back every period; the world PLC's program stops (errors: connect_failed, invalid_param)", ModbusClient);
            Add("modbus.client_status", "{plc} → {plc, host, port, unit, outputs, inputs, period_ms, connected, healthy, polls, errors, last_error, round_trip_ms, outputs_now[], inputs_now[]} — the real PLC's link", p => RemoteStatus(PlcFor(J.ReqStr(p, "plc"))));
            Add("modbus.client_stop", "{plc} → {stopped} — the real PLC leaves; the world PLC's program runs again", ModbusClientStop);
            Add("sim.realtime", "{lock?: bool, max_lag_ms=50} → {locked, lag_ms, worst_lag_ms, max_lag_ms, behind, behind_s, slowest{subsystem, ms_per_sim_s}} — keeps the run to the wall clock (it waits when ahead, and says how far behind it is and which part of the step is slowest when it cannot keep up); without lock it only reports", SimRealtime);
        }

        private JsonNode HilConnect(JsonObject? p)
        {
            var r = R;
            string? board = J.Str(p, "board");
            string? port = J.Str(p, "port");
            string? tcp = J.Str(p, "tcp");
            int baud = (int)(J.Num(p, "baud", 300, 4_000_000) ?? 115200);
            double slow = J.Num(p, "slow_ms", 1, 10_000) ?? 50;
            bool wait = J.Bool(p, "wait_hello", true);
            bool realtime = J.Bool(p, "realtime", true);
            if (port == null && tcp == null) throw ApiException.BadParam("port", "a serial port (hil.ports lists them) or tcp: host:port");
            r.ResolveBoard(board);   // unknown board before the line opens
            IHilTransport line;
            string name = port ?? tcp!;
            if (HilTransports?.Invoke(name) is { } given) line = given;
            else if (tcp != null)
            {
                int colon = tcp.LastIndexOf(':');
                if (colon <= 0 || !int.TryParse(tcp.Substring(colon + 1), out int tcpPort)) throw ApiException.BadParam("tcp", "host:port");
                try
                {
                    line = new TcpHilTransport(tcp.Substring(0, colon), tcpPort);
                }
                catch (Exception ex) when (ex is TimeoutException or System.Net.Sockets.SocketException or AggregateException)
                {
                    throw new ApiException(ApiException.NotFound, tcp + " did not answer: " + Told.Of(ex).English, "port_unavailable", "tcp");
                }
            }
            else
            {
                try
                {
                    line = new SerialHilTransport(port!, baud);
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or PlatformNotSupportedException)
                {
                    var e = new ApiException(ApiException.NotFound, port + " could not be opened: " + Told.Of(ex).English, "port_unavailable", "port") { Received = port };
                    e.Suggestions.AddRange(SerialHilTransport.Ports());
                    throw e;
                }
            }

            var link = r.ConnectHil(board, line, slow, realtime);
            if (wait && !link.WaitHello(2.0))
            {
                r.DisconnectHil(board);
                if (link.Failure is { } broke) throw new ApiException(ApiException.NotFound, "the line to " + name + " broke: " + broke.English, "port_unavailable", port != null ? "port" : "tcp");
                throw new ApiException(ApiException.NotFound, "the board on " + name + " did not say hello in 2 s: is the RobotWinHil sketch on it, at " + baud + " baud?", "no_hello", "port");
            }

            return new JsonObject { ["board"] = link.Board.RefDes, ["transport"] = link.Transport, ["firmware"] = link.Firmware, ["connected"] = true };
        }

        private JsonNode HilStatus(JsonObject? p)
        {
            var r = R;
            string? board = J.Str(p, "board");
            var links = r.HilLinks.Where(h => board == null || h.Board == r.ResolveBoard(board)).Select(h => (JsonNode)h.Status()).ToArray();
            return new JsonObject { ["links"] = new JsonArray(links), ["realtime"] = r.RealtimeJson() };
        }

        private JsonNode ModbusClient(JsonObject? p)
        {
            var plc = PlcFor(J.ReqStr(p, "plc"));
            var physics = ((WorldRunner)R).Physics!;
            string host = J.ReqStr(p, "host");
            int port = (int)(J.Num(p, "port", 1, 65535) ?? 502);
            byte unit = (byte)(J.Num(p, "unit", 0, 255) ?? 1);
            int period = (int)(J.Num(p, "period_ms", 1, 10_000) ?? 20);
            int timeout = (int)(J.Num(p, "timeout_ms", 10, 60_000) ?? 1000);
            string outputs = J.Str(p, "outputs") ?? "coil:0", inputs = J.Str(p, "inputs") ?? "coil:16";
            try
            {
                Industrial.RemotePlc.Address.Parse(outputs, read: true);
            }
            catch (FormatException ex)
            {
                throw ApiException.BadParam("outputs", Told.Of(ex).English);
            }

            try
            {
                Industrial.RemotePlc.Address.Parse(inputs, read: false);
            }
            catch (FormatException ex)
            {
                throw ApiException.BadParam("inputs", Told.Of(ex).English);
            }

            Industrial.RemotePlc remote;
            try
            {
                remote = new Industrial.RemotePlc(host, port, unit, outputs, inputs, period, timeout);
            }
            catch (Exception ex) when (ex is TimeoutException or System.Net.Sockets.SocketException or AggregateException)
            {
                throw new ApiException(ApiException.NotFound, host + ":" + port + " did not answer: " + Told.Of(ex).English, "connect_failed", "host");
            }

            physics.AttachRemotePlc(plc.Object.Id, remote);
            remote.WaitPoll(1000);
            return RemoteStatus(plc);
        }

        private JsonNode ModbusClientStop(JsonObject? p)
        {
            var plc = PlcFor(J.ReqStr(p, "plc"));
            bool had = plc.Remote != null;
            ((WorldRunner)R).Physics!.AttachRemotePlc(plc.Object.Id, null);
            return new JsonObject { ["stopped"] = had };
        }

        private static JsonNode RemoteStatus(Sandbox.MachinePlc plc)
        {
            var r = plc.Remote ?? throw new ApiException(ApiException.NotFound, "PLC '" + plc.Object.Id + "' has no real PLC in its place: modbus.client first", "no_client", "plc");
            return new JsonObject
            {
                ["plc"] = plc.Object.Id,
                ["host"] = r.Host,
                ["port"] = r.Port,
                ["unit"] = r.Unit,
                ["outputs"] = r.OutputsFrom.ToString(),
                ["inputs"] = r.InputsTo.ToString(),
                ["period_ms"] = r.PeriodMs,
                ["connected"] = r.Connected,
                ["healthy"] = r.Healthy,
                ["polls"] = r.Polls,
                ["errors"] = r.Errors,
                ["last_error"] = r.LastError,
                ["round_trip_ms"] = Math.Round(r.RoundTripMs, 3),
                ["outputs_now"] = new JsonArray(r.Outputs().Select(b => (JsonNode)b).ToArray()),
                ["inputs_now"] = plc.Program == null ? null : new JsonArray(plc.Program.Inputs.Take(8).Select(b => (JsonNode)b).ToArray())
            };
        }

        private JsonNode SimRealtime(JsonObject? p)
        {
            var r = R;
            if (p?["lock"] != null) r.LockRealtime(J.Bool(p, "lock", false), J.Num(p, "max_lag_ms", 1, 60_000) ?? r.Realtime.MaxLagMs);
            else if (J.Num(p, "max_lag_ms", 1, 60_000) is double lag) r.Realtime.MaxLagMs = lag;
            return r.RealtimeJson();
        }
    }
}
