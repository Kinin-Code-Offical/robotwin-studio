using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>
    /// [bp32-hci] Game controllers as an emulated board's own host stack (Bluepad32 on BTstack) meets them, through the
    /// board's Bluetooth controller rather than the fast mode's shortcut: a controller in pairing mode answers inquiries
    /// and pages; once the host has its HID channels open it takes one of the board's controller slots (bonding when it
    /// paired); a bonded controller that is switched on pages its host by itself. The links' supervision, the reports' air
    /// time and their losses stay the medium's (UpdatePads), as for the fast mode.
    /// </summary>
    public sealed partial class RadioMedium
    {
        private GamepadNode? PadAt(byte[] address) => _nodes.OfType<GamepadNode>().FirstOrDefault(p => p.Mac.SequenceEqual(address));

        private bool PadHears(GamepadNode pad, Esp32RadioNode by, double t, out double rssi)
        {
            rssi = by.IsOn() && pad.PoweredOn ? Rssi(pad, by, RadioTech.Bluetooth, t) : -200;
            return rssi >= RadioPropagation.SensitivityDbm(RadioTech.Bluetooth);
        }

        /// <summary>The controllers an inquiry from <paramref name="by"/> hears: in pairing mode, on, not linked.</summary>
        public List<(GamepadNode Pad, double Rssi)> PadInquire(Esp32RadioNode by, double t)
        {
            lock (_gate)
            {
                var found = new List<(GamepadNode, double)>();
                foreach (var pad in _nodes.OfType<GamepadNode>())
                {
                    if (!pad.PairingMode || pad.Host != null || pad.Connecting != null) continue;
                    if (PadHears(pad, by, t, out double rssi)) found.Add((pad, rssi));
                }

                return found;
            }
        }

        /// <summary>The controller a page to <paramref name="address"/> reaches: on, in range, in pairing mode or bonded to the pager.</summary>
        public GamepadNode? PadReach(Esp32RadioNode by, byte[] address, double t)
        {
            lock (_gate)
            {
                var pad = PadAt(address);
                if (pad == null || pad.Host != null || !PadHears(pad, by, t, out _)) return null;
                return pad.PairingMode || pad.BondedHost == by.BluetoothMacText ? pad : null;
            }
        }

        /// <summary>
        /// The host opened the controller's HID channels: it takes the board's first free slot; <paramref name="paired"/>:
        /// the link was paired now (the controller bonds with the host and leaves pairing mode).
        /// </summary>
        public bool PadAttach(Esp32RadioNode host, byte[] address, bool paired, double t)
        {
            lock (_gate)
            {
                var pad = PadAt(address);
                var slot = host.PadSlots.FirstOrDefault(s => s.Pad == null);
                if (pad == null || slot == null || pad.Host != null) return false;
                slot.Pad = pad;
                slot.Seen.CopyFrom(pad.Input);
                slot.Sequence++;
                slot.LastReport = t;
                pad.Host = host;
                pad.Connecting = null;
                pad.BadSince = double.NaN;
                double rssi = Rssi(pad, host, RadioTech.Bluetooth, t);
                if (paired || pad.PairingMode)
                {
                    pad.BondedHost = host.BluetoothMacText;
                    pad.PairingMode = false;
                    Raise(t, pad, $"Eşleştirildi: {pad.Name} ⇄ {host.Name} (BT {host.BluetoothMacText}, kumanda {pad.MacText}, {rssi:0} dBm)");
                }
                else
                {
                    Raise(t, pad, $"Kumanda bağlandı: {pad.Name} ⇄ {host.Name} ({rssi:0} dBm)");
                }

                Emit(pad, RadioTech.Bluetooth, t, 0);
                return true;
            }
        }

        /// <summary>The host let the controller go (it disconnected, or the HID channels closed).</summary>
        public void PadDetach(Esp32RadioNode host, byte[] address, double t)
        {
            lock (_gate)
            {
                if (PadAt(address) is { } pad && pad.Host == host) DropPad(pad, t, "ESP32 bağlantıyı kesti");
            }
        }

        /// <summary>A bonded controller, switched on and in range but not linked, that pages <paramref name="host"/> now.</summary>
        public GamepadNode? PadCalling(Esp32RadioNode host, double t)
        {
            lock (_gate)
            {
                foreach (var pad in _nodes.OfType<GamepadNode>())
                {
                    if (pad.PairingMode || pad.Host != null || pad.Connecting != null || pad.BondedHost != host.BluetoothMacText) continue;
                    if (PadHears(pad, host, t, out double rssi) && rssi >= RadioPropagation.SensitivityDbm(RadioTech.Bluetooth) + 3) return pad;
                }

                return null;
            }
        }

        /// <summary>The controller's input as its host last got it; null when the link is gone (<paramref name="off"/>: it was switched off).</summary>
        public GamepadState? PadInputFor(Esp32RadioNode host, byte[] address, out bool off)
        {
            lock (_gate)
            {
                var pad = PadAt(address);
                off = pad == null || !pad.PoweredOn;
                if (pad == null || pad.Host != host) return null;
                return host.PadSlots.FirstOrDefault(s => s.Pad == pad)?.Seen.Clone();
            }
        }

        /// <summary>What the host's output report asked the controller to show: its lightbar, its motors.</summary>
        public void PadShow(Esp32RadioNode host, byte[] address, Action<GamepadFeedback> change, double t)
        {
            lock (_gate)
            {
                if (PadAt(address) is not { } pad || pad.Host != host) return;
                change(pad.Feedback);
                host.Stats.Sent(t, 79);
            }
        }
    }
}
