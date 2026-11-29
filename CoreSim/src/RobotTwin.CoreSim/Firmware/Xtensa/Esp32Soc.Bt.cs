using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Firmware.Debug;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    public sealed partial class Esp32Soc
    {
        // ================================================================ Bluetooth
        //
        // [ble] The Bluetooth controller is Espressif's closed library (libbtdm_app), driving baseband hardware no document
        // describes; the host stack above it (Bluedroid) is open and runs as built. They meet at VHCI: the host hands HCI
        // packets to esp_vhci_host_send_packet and takes the controller's through the callback it registered. The emulator
        // serves the controller's API (init, enable, status, memory release, transmit power) and VHCI, with an HCI controller
        // of its own (Esp32HciController) on the world's radio; its events and data reach the host through the callback, called
        // at an idle point like the Wi-Fi driver's.

        private Esp32HciController? _hci;
        private uint _vhciRecv, _btMalloc;

        // [ble] The host's "send available" callback, and whether the controller took a packet since it last said so: NimBLE
        // sends its next command only after it (a semaphore the callback gives); Bluedroid takes it as a flow hint.
        private uint _vhciSendAvailable;
        private bool _vhciTook;
        private int _btStatus;   // esp_bt_controller_status_t: 0 idle, 1 initialised, 2 enabled

        /// <summary>[radio-current] The Bluetooth controller is enabled: its radio draws.</summary>
        public bool BluetoothRadioOn => _btStatus == 2;
        private uint _btPool;
        private bool _btPoolRequested;
        private const int BtSlots = 8, BtSlotSize = 1100;
        private readonly bool[] _btBusy = new bool[BtSlots];

        /// <summary>[ble] The chip's Bluetooth controller once the firmware enabled it (null before).</summary>
        public Esp32HciController? Bluetooth => _hci;

        private void BindBluetooth(ElfImage elf)
        {
            _hci = null;
            _vhciRecv = 0;
            _vhciSendAvailable = 0;
            _vhciTook = false;
            _btStatus = 0;
            _btPool = 0;
            _btPoolRequested = false;
            Array.Clear(_btBusy, 0, _btBusy.Length);
            var code = new Dictionary<string, uint>();
            foreach (var symbol in elf.Symbols)
                if (symbol.Value >= IramBase && symbol.Value < IromEnd && !code.ContainsKey(symbol.Name)) code[symbol.Name] = symbol.Value;
            if (!code.TryGetValue("esp_vhci_host_send_packet", out _) || !code.TryGetValue("malloc", out _btMalloc)) return;

            var handlers = new Dictionary<string, Func<XtensaCore, bool>>
            {
                ["esp_bt_controller_init"] = c =>
                {
                    if (_btStatus == 0) _btStatus = 1;
                    if (!_btPoolRequested)
                    {
                        _btPoolRequested = true;
                        CallFirmware(_btMalloc, p => _btPool = p, BtSlots * BtSlotSize);
                    }

                    return Return(c, EspOk);
                },
                ["esp_bt_controller_deinit"] = c =>
                {
                    _btStatus = 0;
                    _hci = null;
                    return Return(c, EspOk);
                },
                ["esp_bt_controller_enable"] = c =>
                {
                    if (_btStatus == 0) return Return(c, 0x103);   // ESP_ERR_INVALID_STATE
                    _btStatus = 2;
                    _hci ??= new Esp32HciController(WifiNetwork) { Log = s => WifiLog?.Invoke(s) };
                    return Return(c, EspOk);
                },
                ["esp_bt_controller_disable"] = c =>
                {
                    if (_btStatus == 2) _btStatus = 1;
                    return Return(c, EspOk);
                },
                ["esp_bt_controller_get_status"] = c => Return(c, (uint)_btStatus),
                ["esp_vhci_host_check_send_available"] = c => Return(c, _hci != null ? 1u : 0u),
                ["esp_vhci_host_register_callback"] = c =>
                {
                    uint callbacks = c.Argument(0);
                    _vhciRecv = callbacks != 0 ? Read32(callbacks + 4) : 0;   // { notify_host_send_available, notify_host_recv }
                    _vhciSendAvailable = callbacks != 0 ? Read32(callbacks) : 0;
                    return Return(c, EspOk);
                },
                ["esp_vhci_host_send_packet"] = c =>
                {
                    uint data = c.Argument(0);
                    int length = (int)(c.Argument(1) & 0xFFFF);
                    var packet = new byte[length];
                    for (int i = 0; i < length; i++) packet[i] = Read8(data + (uint)i);
                    _hci?.FromHost(packet, Seconds);
                    _vhciTook = true;   // the controller has it: it says it can take the next one (see ServiceBluetooth)
                    return Return(c, 0);
                },
                ["esp_ble_tx_power_get"] = c => Return(c, 5),    // ESP_PWR_LVL_P3
                ["esp_bredr_tx_power_get"] = c =>
                {
                    if (c.Argument(0) != 0) Write32(c.Argument(0), 0);
                    if (c.Argument(1) != 0) Write32(c.Argument(1), 7);
                    return Return(c, EspOk);
                },
            };

            foreach (var name in new[]
                     {
                         "esp_bt_mem_release", "esp_bt_controller_mem_release", "esp_ble_tx_power_set", "esp_bredr_tx_power_set",
                         "esp_bredr_sco_datapath_set", "esp_bt_sleep_enable", "esp_bt_sleep_disable", "esp_bt_controller_shutdown",
                         "esp_bt_controller_wakeup_request", "esp_bt_h4tl_eif_io_event_notify", "esp_ble_scan_dupilcate_list_flush",
                         "esp_ble_scan_duplicate_list_flush",
                     })
                handlers.TryAdd(name, c => Return(c, EspOk));

            foreach (var (name, serve) in handlers)
            {
                if (!code.TryGetValue(name, out uint at)) continue;
                foreach (var core in new[] { Pro, App }) core.AddAppTrap(at, serve);
            }

            // [ble] The firmware's own GATT server, watched as it is built (the calls run on): the services and characteristics
            // the app's GATT callback hears of, with their attribute handles, the properties and values the app gives them.
            _gattServices.Clear();
            _pendingProperties.Clear();
            var watched = new Dictionary<string, Func<XtensaCore, bool>>
            {
                ["esp_ble_gatts_register_callback"] = c =>
                {
                    uint callback = c.Argument(0);
                    if (callback != 0)
                        foreach (var core in new[] { Pro, App }) core.AddAppTrap(callback, GattsEvent);
                    return false;
                },
                ["esp_ble_gatts_add_char"] = c =>
                {
                    string uuid = ReadBtUuid(c.Argument(1));
                    byte[]? value = null;
                    uint charVal = c.Argument(4);
                    if (charVal != 0)
                    {
                        int length = Read16(charVal + 2);
                        uint data = Read32(charVal + 4);
                        if (data != 0 && length > 0) value = ReadBytes(data, Math.Min(length, 512));
                    }

                    _pendingProperties[uuid] = ((byte)c.Argument(3), value);
                    return false;
                },
                ["esp_ble_gatts_set_attr_value"] = c =>
                {
                    int length = (int)(c.Argument(1) & 0xFFFF);
                    if (c.Argument(2) != 0) _hci?.SetLocalValue((int)(c.Argument(0) & 0xFFFF), ReadBytes(c.Argument(2), Math.Min(length, 512)));
                    return false;
                },
            };
            foreach (var (name, watch) in watched)
            {
                if (!code.TryGetValue(name, out uint at)) continue;
                foreach (var core in new[] { Pro, App }) core.AddAppTrap(at, watch);
            }
        }

        private readonly Dictionary<int, string> _gattServices = new Dictionary<int, string>();
        private readonly Dictionary<string, (byte Properties, byte[]? Value)> _pendingProperties = new Dictionary<string, (byte, byte[]?)>(StringComparer.Ordinal);

        /// <summary>
        /// The app's GATT server callback (event, interface, parameters): a service created (7), a characteristic added (9), a
        /// descriptor added (10), read from the parameter union as esp_gatts_api.h lays it out (packed UUIDs).
        /// </summary>
        private bool GattsEvent(XtensaCore c)
        {
            uint ev = c.Argument(0), param = c.Argument(2);
            if (param == 0 || Read32(param) != 0) return false;   // the status: only what succeeded
            switch (ev)
            {
                case 7:
                    _gattServices[Read16(param + 4)] = ReadBtUuid(param + 6);
                    break;
                case 9:
                {
                    int handle = Read16(param + 4), service = Read16(param + 6);
                    string uuid = ReadBtUuid(param + 8);
                    var (props, value) = _pendingProperties.TryGetValue(uuid, out var p) ? p : ((byte)0x0A, null);
                    if (_gattServices.TryGetValue(service, out var serviceUuid)) _hci?.AddLocalCharacteristic(serviceUuid, uuid, handle, props, value);
                    break;
                }
                case 10:
                    if (Read16(param + 8) == 2) _hci?.AddLocalDescriptor(Read16(param + 4), (ushort)Read16(param + 10));
                    break;
            }

            return false;
        }

        /// <summary>An esp_bt_uuid_t (packed: a 16-bit length, then the UUID least significant octet first) as text.</summary>
        private string ReadBtUuid(uint at)
        {
            if (at == 0) return string.Empty;
            int length = Read16(at);
            if (length == 2) return Read16(at + 2).ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
            if (length == 4) return Read32Unaligned(at + 2).ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
            var b = ReadBytes(at + 2, 16);
            Array.Reverse(b);
            var h = string.Concat(Array.ConvertAll(b, x => x.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
            return $"{h.Substring(0, 8)}-{h.Substring(8, 4)}-{h.Substring(12, 4)}-{h.Substring(16, 4)}-{h.Substring(20, 12)}";
        }

        private uint Read32Unaligned(uint at) => (uint)(Read8(at) | Read8(at + 1) << 8 | Read8(at + 2) << 16 | Read8(at + 3) << 24);



        /// <summary>Each slice: the controller's link layer, then its packets into the host, each in a free buffer.</summary>
        private void ServiceBluetooth()
        {
            if (_hci == null) return;
            _hci.Service(Seconds);
            if (_vhciTook && _vhciSendAvailable != 0)
            {
                _vhciTook = false;
                CallFirmwareOn(Pro, _vhciSendAvailable, null);   // notify_host_send_available, as the controller's task (core 0) calls it
            }

            if (_btPool == 0 || _vhciRecv == 0) return;
            while (true)
            {
                int slot = Array.IndexOf(_btBusy, false);
                if (slot < 0) break;
                if (!_hci.TakeForHost(Seconds, out var packet)) break;
                if (packet.Length > BtSlotSize) continue;
                uint at = _btPool + (uint)(slot * BtSlotSize);
                for (int i = 0; i < packet.Length; i++) Write8(at + (uint)i, packet[i]);
                _btBusy[slot] = true;
                int captured = slot;
                CallFirmwareOn(Pro, _vhciRecv, _ => _btBusy[captured] = false, at, (uint)packet.Length);   // the host copies it out, on core 0 as the controller's task
            }
        }
    }
}
