using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;
using RobotWin.Studio.Input;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>[radio] The hands on a running world's radio: controllers, pairing, USB cables, infrared remotes.</summary>
    public sealed partial class WorldSession
    {
        private readonly Dictionary<string, IGamepadSource> _padSources = new Dictionary<string, IGamepadSource>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[surus-olcum] The bench's driving: a controller's report by the run's time (--bench with ROBOTWIN_BENCH_DRIVE=1).</summary>
        internal static Action<double, GamepadState>? BenchDrive;

        /// <summary>A controller paired with an ESP32 (controller object id, ESP32 node) — the page stores the bond.</summary>
        public event Action<string, Esp32RadioNode>? GamepadPaired;

        /// <summary>The run is over: the controllers' lights and rumble as they were.</summary>
        private void ReleasePads()
        {
            foreach (var s in _padSources.Values)
            {
                try
                {
                    s.SetFeedback(new GamepadFeedback { Blue = 64 }, 0);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is ObjectDisposedException)
                {
                }
            }

            _padSources.Clear();
        }

        /// <summary>[nvs] Raised when a stopped run left the boards' flash different from what the world held (the document changed).</summary>
        public event Action? FlashKept;

        /// <summary>Whether a board's UART reaches the serial monitor (USB cable plugged, or no cable in a legacy world).</summary>
        private bool SerialRouted(string objectId) => World == null || WorldUsb.SerialConnected(World, objectId);

        /// <summary>Per rendered frame: controller inputs in, lightbar and rumble out.</summary>
        private void RadioFrame()
        {
            var radio = Radio;
            if (radio == null || World == null) return;
            foreach (var pad in radio.Nodes.OfType<GamepadNode>())
            {
                var o = World.Find(pad.Id);
                if (o == null) continue;
                string want = o.Parameters.TryGetValue("source", out var s) ? s : "otomatik";
                if (!_padSources.TryGetValue(pad.Id, out var src) || !src.IsConnected || (src is VirtualGamepadSource && want != "sanal" && GamepadInputs.Connected.Count > 0) || SourceMismatch(src, want))
                {
                    src = GamepadInputs.Resolve(want);
                    _padSources[pad.Id] = src;
                }

                try
                {
                    if (!src.Read(pad.Input)) pad.Input.Clear();
                    BenchDrive?.Invoke(Time, pad.Input);   // [surus-olcum] the bench drives in place of a hand
                    src.SetFeedback(pad.Feedback, Time);
                    Journal?.AddPad(Time, pad.Id, pad.Input);   // [replay] the report as the world receives it
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is ObjectDisposedException || ex is DllNotFoundException)
                {
                    pad.Input.Clear();
                }
            }
        }

        private static bool SourceMismatch(IGamepadSource src, string want) => want switch
        {
            "sanal" => src.Kind != "virtual",
            "xinput" => src.Kind != "xinput" && GamepadInputs.Connected.Any(c => c.Kind == "xinput"),
            "dualsense" => src.Kind != "dualsense" && src.Kind != "dualshock4" && GamepadInputs.Connected.Any(c => c.Kind is "dualsense" or "dualshock4"),
            _ => false
        };

        /// <summary>Name of the input feeding a controller object right now.</summary>
        public string? GamepadSourceName(string objectId) => _padSources.TryGetValue(objectId, out var s) ? s.Name : null;

        public GamepadNode? GamepadNodeOf(string objectId) => Radio?.Find(objectId) as GamepadNode;

        /// <summary>The ESP32 radio node of a board object (free-standing or the first ESP32 on a designed board).</summary>
        public Esp32RadioNode? Esp32NodeOf(string objectId) =>
            Radio?.Nodes.OfType<Esp32RadioNode>().FirstOrDefault(n => string.Equals(n.Id, objectId, StringComparison.OrdinalIgnoreCase) || n.Id.StartsWith(objectId + "/", StringComparison.OrdinalIgnoreCase));

        /// <summary>Puts a controller into pairing mode (like holding PS + Create on a DualSense).</summary>
        public bool StartPairing(string objectId)
        {
            if (GamepadNodeOf(objectId) is not { } pad || Radio == null) return false;
            Radio.StartPairing(pad);
            Note(RobotTwin.CoreSim.Automation.InputEvent.Pairing, objectId);
            AddLog(new SimLogEntry(Time, World?.Find(objectId)?.Name ?? objectId, "Eşleştirme modu: Bluepad32 çalıştıran bir ESP32 aranıyor (ışık çubuğu yanıp sönüyor)", AnalogEventKind.StateChange));
            return true;
        }

        public void SetGamepadPower(string objectId, bool on)
        {
            if (GamepadNodeOf(objectId) is not { } pad) return;
            pad.PoweredOn = on;
            Note(RobotTwin.CoreSim.Automation.InputEvent.GamepadPower, objectId, on ? 1 : 0);
        }

        /// <summary>Plugs / unplugs a USB cable while simulating: VBUS switch and serial routing follow the "plugged" parameter.</summary>
        public void SetUsbPlugged(WorldObject host, bool plugged)
        {
            host.Parameters["plugged"] = plugged ? "true" : "false";
            Note(RobotTwin.CoreSim.Automation.InputEvent.Usb, host.Id, plugged ? 1 : 0);
            if (Circuit == null || World == null) return;
            if (!host.Parameters.TryGetValue("target", out var target) || string.IsNullOrWhiteSpace(target)) return;
            bool switched = WorldUsb.SetPlugged(Circuit, target, plugged);
            string board = World.Find(target)?.Name ?? target;
            AddLog(new SimLogEntry(Time, host.Name, plugged
                ? $"USB takıldı → {board}: 5 V VBUS ve seri monitör bağlı"
                : $"USB çıkarıldı → {board}: güç ve seri bağlantı kesildi", AnalogEventKind.StateChange));
            if (!switched) AddLog(new SimLogEntry(Time, host.Name, "Bu kartın USB beslemesi kablo ile kurulmadı; değişiklik bir sonraki çalıştırmada geçerli olur.", AnalogEventKind.Warning));
        }

        /// <summary>One NEC key press from an IR remote object.</summary>
        public bool SendIr(string objectId, byte command)
        {
            if (Radio == null || World?.Find(objectId) is not { } o) return false;
            var e = Radio.Ir.Emitters.FirstOrDefault(x => x.Id == objectId);
            if (e == null) return false;
            byte address = WorldRadio.ParseByte(o.Parameters.TryGetValue("address", out var a) ? a : null);
            Radio.Ir.PressKey(e, Time, address, command);   // [api-ir] a frame every 108 ms: two quick presses ran into each other
            Note(RobotTwin.CoreSim.Automation.InputEvent.Ir, objectId, command);
            int seen = Radio.Ir.Receivers.Count(r => Radio.Ir.LineOfSight(e, r));
            AddLog(new SimLogEntry(Time, o.Name, $"IR NEC adres 0x{address:X2} komut 0x{command:X2} gönderildi · görüş hattındaki alıcı: {seen}", AnalogEventKind.StateChange));
            return true;
        }
    }
}
