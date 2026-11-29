using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Firmware.Xtensa;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>
    /// The radio medium as one emulated ESP32's Wi-Fi sees it (hardware-compatible mode): the same node, networks,
    /// datagrams and streams the fast mode reaches through its HAL, for the firmware's own lwIP.
    /// </summary>
    public sealed class MediumWifiNetwork : IEsp32WifiNetwork
    {
        private readonly RadioMedium _m;
        private readonly Esp32RadioNode _e;
        private readonly Func<double, double> _world;

        /// <param name="toWorld">The world's time for a chip time (the board's clock offset); identity when they agree.</param>
        public MediumWifiNetwork(RadioMedium medium, Esp32RadioNode node, Func<double, double>? toWorld = null)
        {
            _m = medium;
            _e = node;
            _world = toWorld ?? (t => t);
        }

        public Esp32RadioNode Node => _e;

        public byte[] Mac => _e.Mac;

        public void Reset(double t) => _m.ResetNode(_e, _world(t));

        /// <summary>Plugs an emulated board into the medium: its Wi-Fi reaches the node, which is on while the board runs.</summary>
        public static MediumWifiNetwork Attach(RadioMedium medium, Esp32RadioNode node, Firmware.Esp32.Esp32EmulatedBoard board)
        {
            var net = new MediumWifiNetwork(medium, node, t => t + board.ChipTimeOrigin);
            board.Wifi = net;
            node.IsOn = () => board.State == Firmware.Esp32.Esp32BoardState.Running;
            return net;
        }

        public void Mode(int mode) => _m.WifiMode(_e, mode);

        public bool EspNowInit(bool on) => _m.EspNowInit(_e, on);

        // [ble] the emulated board's Bluetooth controller on the same node
        public byte[] BluetoothMac => _e.BluetoothMac;

        public void BleAdvertise(bool on, double interval, byte[] adv, byte[] scanResponse, bool connectable, double t) =>
            _m.BleAdvertiseRaw(_e, on, interval, adv, scanResponse, connectable, _world(t));

        public List<(byte[] Address, int Rssi, bool Connectable, byte[] Adv, byte[] ScanResponse)> BleScan(double from, double to) =>
            _m.BleScan(_e, _world(from), _world(to)).Select(r => (r.Address, (int)Math.Round(r.RssiDbm), r.Connectable, r.Adv, r.ScanResponse)).ToList();

        public int BleConnect(byte[] address, double t) => _m.BleConnect(_e, address, _world(t));

        public List<(string Service, string Uuid, int Handle, uint Properties)> BleServerTable(int connection) => _m.BleServerTable(connection);

        public byte[]? BleRead(int connection, int handle) => _m.BleRead(connection, handle);

        public bool BleWrite(int connection, int handle, byte[] value, double t) => _m.BleWrite(connection, handle, value, _world(t));

        public bool BleSubscribe(int connection, int handle, bool on) => _m.BleSubscribe(connection, handle, on);

        public void BleDisconnect(int connection, double t) => _m.BleDisconnect(connection, _world(t));

        public (int Kind, int Connection, int Handle, byte[] Data, byte[] Peer)? BlePoll(double t) =>
            _m.BlePoll(_e, _world(t)) is { } ev ? (ev.Kind, ev.Connection, ev.Handle, ev.Data, ev.Peer) : ((int, int, int, byte[], byte[])?)null;

        public int BleAddCharacteristic(string service, string uuid, uint properties) => _m.BleAddCharacteristic(_e, service, uuid, properties, live: true);

        public (bool Live, int Version) BleValueState(int connection, int handle) => _m.BleValueState(connection, handle);

        public void BleRequestRead(int connection, int handle, double t) => _m.BleRequestRead(connection, handle, _world(t));

        public void BleSetValue(int handle, byte[] value, bool notify, double t) => _m.BleSetValue(_e, handle, value, notify, _world(t));

        public void BleTableOverAtt(bool on) => _m.BleTableOverAtt(_e, on);

        public void BleDiscovered(int connection) => _m.BleDiscovered(connection);

        public bool BleServerDiscovering(int connection) => _m.BleServerDiscovering(connection);

        // [spp-hci] the emulated board's Bluetooth Classic on the same node's serial links
        public void SppScan(bool connectable, string name, double t, bool paging = false) => _m.SppScan(_e, connectable, name, _world(t), paging);

        public List<(byte[] Address, string Name, int Rssi, bool Legacy)> SppInquire(double t) =>
            _m.SppInquire(_e, _world(t)).Select(f => (f.Node.BluetoothMac, f.Node.SppName, (int)Math.Round(f.Rssi), f.Node.SppPin.Length > 0)).ToList();

        public (string Name, string Pin, bool Master)? SppPage(byte[] address, double t) =>
            _m.SppReach(_e, address, _world(t)) is { } p ? (p.Node.SppName, p.Node.SppPin, p.Node.SppMaster) : ((string, string, bool)?)null;

        public int SppConnect(byte[] address, string pin, double t) => _m.SppConnect(_e, null, address, _world(t), paged: true, pin: pin);

        public int SppWrite(int connection, byte[] data, double t) => _m.SppWrite(_e, connection, data, _world(t));

        public byte[]? SppRead(int connection, int max, double t) => _m.SppRead(_e, connection, max, _world(t));

        public void SppDisconnect(int connection, double t) => _m.SppDisconnect(_e, connection, _world(t));

        public (int Kind, int Connection, byte[] Peer, bool Lost)? SppPoll(double t) =>
            _m.SppPoll(_e, _world(t)) is { } ev ? (ev.Kind, ev.Connection, ev.Peer, ev.Lost) : ((int, int, byte[], bool)?)null;

        // [bp32-hci] game controllers met through the emulated board's own Bluetooth host (Bluepad32 on BTstack)
        public List<(byte[] Address, int Rssi, int Model)> PadInquire(double t) =>
            _m.PadInquire(_e, _world(t)).Select(f => ((byte[])f.Pad.Mac.Clone(), (int)Math.Round(f.Rssi), (int)f.Pad.Model)).ToList();

        public int? PadPage(byte[] address, double t) => _m.PadReach(_e, address, _world(t)) is { } pad ? (int)pad.Model : (int?)null;

        public bool PadAttach(byte[] address, bool paired, double t) => _m.PadAttach(_e, address, paired, _world(t));

        public void PadDetach(byte[] address, double t) => _m.PadDetach(_e, address, _world(t));

        public (byte[] Address, int Model)? PadCalling(double t) =>
            _m.PadCalling(_e, _world(t)) is { } pad ? ((byte[])pad.Mac.Clone(), (int)pad.Model) : ((byte[], int)?)null;

        public Esp32PadInput? PadInput(byte[] address, double t, out bool off)
        {
            if (_m.PadInputFor(_e, address, out off) is not { } s) return null;
            return new Esp32PadInput
            {
                X = s.AxisX, Y = s.AxisY, RX = s.AxisRX, RY = s.AxisRY, Brake = s.Brake, Throttle = s.Throttle,
                Buttons = s.Buttons, Dpad = s.Dpad, Misc = s.MiscButtons,
                GyroX = s.GyroX, GyroY = s.GyroY, GyroZ = s.GyroZ, AccelX = s.AccelX, AccelY = s.AccelY, AccelZ = s.AccelZ,
                Battery = s.Battery, Touch = s.Touch, TouchX = s.TouchX, TouchY = s.TouchY,
            };
        }

        public void PadOutput(byte[] address, (byte R, byte G, byte B)? light, (byte Weak, byte Strong)? motors, double t, byte? players = null) =>
            _m.PadShow(_e, address, f =>
            {
                if (players is { } p) f.PlayerLeds = p;
                if (light is { } l)
                {
                    f.Red = l.R;
                    f.Green = l.G;
                    f.Blue = l.B;
                    f.ColorSet = true;
                }

                if (motors is { } m)
                {
                    // the host's own timer stops it with a report of zeros: the strengths stay, as the fast mode keeps them
                    bool on = m.Weak > 0 || m.Strong > 0;
                    if (on)
                    {
                        f.WeakMotor = m.Weak;
                        f.StrongMotor = m.Strong;
                    }

                    f.RumbleUntil = on ? double.MaxValue : _world(t);
                }
            }, _world(t));

        public bool EspNowSend(byte[] destination, byte[] data, double t) => _m.EspNowSend(_e, destination, data, _world(t));

        public (byte[] Source, byte[] Data, int Rssi)? EspNowReceive(double t) =>
            _m.EspNowReceive(_e, _world(t)) is { } f ? (f.Source, f.Data, (int)Math.Round(f.Rssi)) : ((byte[], byte[], int)?)null;

        public (byte[] Destination, bool Delivered)? EspNowSendDone(double t) =>
            _m.EspNowSendDone(_e, _world(t)) is { } s ? (s.Destination, s.Delivered) : ((byte[], bool)?)null;

        public void Begin(string ssid, string password, double t) => _m.WifiBegin(_e, ssid, password, _world(t));

        public void Disconnect() => _m.WifiDisconnect(_e);

        public (int Status, int Rssi, uint Ip, uint Gateway, int Channel, byte[] Bssid) Status(double t) => _m.WifiStatus(_e, _world(t));

        public List<(string Ssid, int Rssi, int Channel, int Auth, byte[] Bssid)> Scan(double t) => _m.WifiScan(_e, _world(t));

        public bool SoftAp(string ssid, string password, int channel, int maxStations) => _m.SoftAp(_e, ssid, password, channel, maxStations);

        public void StopSoftAp() => _m.StopSoftAp(_e);

        public List<(byte[] Mac, uint Ip, int Rssi)> SoftApStations(double t) => _m.SoftApMembers(_e, _world(t));

        public void UdpBind(ushort port, bool on) => _m.UdpBind(_e, port, on);

        public int UdpSend(uint ip, ushort dstPort, ushort srcPort, byte[] data, double t) => _m.UdpSend(_e, ip, dstPort, srcPort, data, _world(t));

        public (uint Ip, ushort Port, byte[] Data)? UdpReceive(ushort port, double t)
        {
            var p = _m.UdpReceive(_e, port, _world(t));
            return p == null ? null : (p.SrcIp, p.SrcPort, p.Data);
        }

        public void StreamListen(ushort port, bool on) => _m.StreamListen(_e, port, on);

        public int StreamConnect(uint ip, ushort port, double t) => _m.StreamConnect(_e, ip, port, _world(t));

        public (int Id, uint Ip, ushort Port) StreamAccept(ushort port) => _m.StreamAccept(_e, port);

        public int StreamSend(int id, byte[] data, double t) => _m.StreamSend(_e, id, data, _world(t));

        public int StreamReceive(int id, byte[] into, double t) => _m.StreamReceive(_e, id, into, _world(t));

        public void StreamClose(int id) => _m.StreamClose(_e, id);
    }
}
