using System.Collections.Generic;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    /// <summary>
    /// The world's Wi-Fi as one emulated ESP32 sees it: the networks in range, its station's association, and the
    /// datagrams and streams it exchanges with the other nodes (the radio medium, for one node). Times are the chip's
    /// seconds; the implementation maps them to the world's.
    /// </summary>
    public interface IEsp32WifiNetwork
    {
        /// <summary>The station's base MAC (the soft-AP's is one more).</summary>
        byte[] Mac { get; }

        /// <summary>The chip (re)started: the network forgets its association and its sockets.</summary>
        void Reset(double t);

        void Mode(int mode);

        void Begin(string ssid, string password, double t);

        void Disconnect();

        /// <summary>wl_status_t (3 connected, 1 no such network, 4 refused, 6/0 trying), RSSI, the station's IP and the gateway's (little-endian as on the wire), channel, BSSID.</summary>
        (int Status, int Rssi, uint Ip, uint Gateway, int Channel, byte[] Bssid) Status(double t);

        List<(string Ssid, int Rssi, int Channel, int Auth, byte[] Bssid)> Scan(double t);

        /// <summary>Opens the chip's own access point (192.168.4.1, the stations numbered from .2).</summary>
        bool SoftAp(string ssid, string password, int channel, int maxStations);

        void StopSoftAp();

        /// <summary>The stations on the chip's access point: MAC, address, signal.</summary>
        List<(byte[] Mac, uint Ip, int Rssi)> SoftApStations(double t);

        void UdpBind(ushort port, bool on);

        int UdpSend(uint ip, ushort dstPort, ushort srcPort, byte[] data, double t);

        (uint Ip, ushort Port, byte[] Data)? UdpReceive(ushort port, double t);

        void StreamListen(ushort port, bool on);

        /// <summary>A stream to a listening node: its id (&gt; 0), −2 unreachable, −3 refused.</summary>
        int StreamConnect(uint ip, ushort port, double t);

        (int Id, uint Ip, ushort Port) StreamAccept(ushort port);

        int StreamSend(int id, byte[] data, double t);

        /// <summary>Arrived bytes: count, 0 nothing yet, −1 closed and drained.</summary>
        int StreamReceive(int id, byte[] into, double t);

        void StreamClose(int id);

        /// <summary>[espnow] ESP-NOW on or off; false while the Wi-Fi is off (it rides on the Wi-Fi radio).</summary>
        bool EspNowInit(bool on) => false;

        /// <summary>[espnow] One frame to a MAC (FF:FF:FF:FF:FF:FF: everyone on the channel); false when ESP-NOW is off.</summary>
        bool EspNowSend(byte[] destination, byte[] data, double t) => false;

        /// <summary>[espnow] The next frame that has arrived by now: sender, data, signal.</summary>
        (byte[] Source, byte[] Data, int Rssi)? EspNowReceive(double t) => null;

        /// <summary>[espnow] The next send whose outcome is known by now: to whom, acknowledged or not.</summary>
        (byte[] Destination, bool Delivered)? EspNowSendDone(double t) => null;

        /// <summary>[ble] The Bluetooth address (the base MAC + 2, as the chip's eFuse gives it), most significant octet first.</summary>
        byte[] BluetoothMac
        {
            get
            {
                var m = (byte[])Mac.Clone();
                m[5] = (byte)(m[5] + 2);
                return m;
            }
        }

        /// <summary>[ble] Advertising on or off, with the host stack's advertising and scan-response data (AD structures).</summary>
        void BleAdvertise(bool on, double interval, byte[] adv, byte[] scanResponse, bool connectable, double t)
        {
        }

        /// <summary>[ble] What the node heard advertising in [from, to]: address, signal, connectable, the data on the air.</summary>
        List<(byte[] Address, int Rssi, bool Connectable, byte[] Adv, byte[] ScanResponse)> BleScan(double from, double to) =>
            new List<(byte[], int, bool, byte[], byte[])>();

        /// <summary>[ble] A connection to an advertising peer (as central): its id, or −1 while it cannot be made.</summary>
        int BleConnect(byte[] address, double t) => -1;

        /// <summary>[ble] The connected peer's GATT table: service, characteristic UUID, handle, Arduino's property bits.</summary>
        List<(string Service, string Uuid, int Handle, uint Properties)> BleServerTable(int connection) => new List<(string, string, int, uint)>();

        byte[]? BleRead(int connection, int handle) => null;

        bool BleWrite(int connection, int handle, byte[] value, double t) => false;

        bool BleSubscribe(int connection, int handle, bool on) => false;

        void BleDisconnect(int connection, double t)
        {
        }

        /// <summary>[ble] The next link event due by now: 1 notification, 2 write, 3 connected, 4 disconnected, 5 subscribed; the peer's address.</summary>
        (int Kind, int Connection, int Handle, byte[] Data, byte[] Peer)? BlePoll(double t) => null;

        /// <summary>[ble] A characteristic of the board's own GATT server, for the world's clients: the medium's handle (its value is live: the server answers reads).</summary>
        int BleAddCharacteristic(string service, string uuid, uint properties) => -1;

        /// <summary>[ble] Whether a peer's characteristic is a firmware's own, and how often its value changed.</summary>
        (bool Live, int Version) BleValueState(int connection, int handle) => (false, 0);

        /// <summary>[ble] Asks a live characteristic's server for its value.</summary>
        void BleRequestRead(int connection, int handle, double t)
        {
        }

        /// <summary>[ble] A server characteristic's value; with notify, the subscribed clients get it.</summary>
        void BleSetValue(int handle, byte[] value, bool notify, double t)
        {
        }

        /// <summary>[ble] The board's GATT table is found over ATT when a client connects (its host stack's building it is not watched).</summary>
        void BleTableOverAtt(bool on)
        {
        }

        /// <summary>[ble] The board's table is found on this connection: its clients stop waiting for it.</summary>
        void BleDiscovered(int connection)
        {
        }

        /// <summary>[ble] Whether a connection's server is still finding its table.</summary>
        bool BleServerDiscovering(int connection) => false;

        /// <summary>[spp-hci] Page scan on (connectable, found under <paramref name="name"/>) or off; <paramref name="paging"/>: the host pages a slave.</summary>
        void SppScan(bool connectable, string name, double t, bool paging = false)
        {
        }

        /// <summary>[spp-hci] The discoverable Classic devices an inquiry hears: address, name, signal, and whether they pair with a PIN only (no Secure Simple Pairing).</summary>
        List<(byte[] Address, string Name, int Rssi, bool Legacy)> SppInquire(double t) => new List<(byte[], string, int, bool)>();

        /// <summary>[spp-hci] The device a page to <paramref name="address"/> reaches: its name, its legacy PIN ("" when it pairs with SSP), whether it is a master; null when none answers.</summary>
        (string Name, string Pin, bool Master)? SppPage(byte[] address, double t) => null;

        /// <summary>[spp-hci] The serial link to the paged slave at <paramref name="address"/>, with the host's PIN: its id, or −1.</summary>
        int SppConnect(byte[] address, string pin, double t) => -1;

        int SppWrite(int connection, byte[] data, double t) => -1;

        /// <summary>[spp-hci] What has arrived on the link by now (at most <paramref name="max"/> bytes); null when it closed and is drained.</summary>
        byte[]? SppRead(int connection, int max, double t) => null;

        void SppDisconnect(int connection, double t)
        {
        }

        /// <summary>[spp-hci] The next serial link event due by now: 1 a master opened one to this slave, 2 one closed (lost: without a goodbye).</summary>
        (int Kind, int Connection, byte[] Peer, bool Lost)? SppPoll(double t) => null;

        /// <summary>[bp32-hci] Game controllers an inquiry hears (in pairing mode): address, signal, model (0 DualSense, 1 DualShock 4, 2 Xbox).</summary>
        List<(byte[] Address, int Rssi, int Model)> PadInquire(double t) => new List<(byte[], int, int)>();

        /// <summary>[bp32-hci] The controller a page reaches (in pairing mode, or bonded to this board): its model; null when none answers.</summary>
        int? PadPage(byte[] address, double t) => null;

        /// <summary>[bp32-hci] The host opened the controller's HID channels: it takes a slot (bonding when it paired now).</summary>
        bool PadAttach(byte[] address, bool paired, double t) => false;

        /// <summary>[bp32-hci] The host let the controller go.</summary>
        void PadDetach(byte[] address, double t)
        {
        }

        /// <summary>[bp32-hci] A bonded controller that pages this board now (switched on, in range, not linked): its address and model.</summary>
        (byte[] Address, int Model)? PadCalling(double t) => null;

        /// <summary>[bp32-hci] The controller's input now; null when its link is gone (<paramref name="off"/>: switched off).</summary>
        Esp32PadInput? PadInput(byte[] address, double t, out bool off)
        {
            off = false;
            return null;
        }

        /// <summary>[bp32-hci] The host's output report: the lightbar, the motors, the player LEDs (each null: unchanged).</summary>
        void PadOutput(byte[] address, (byte R, byte G, byte B)? light, (byte Weak, byte Strong)? motors, double t, byte? players = null)
        {
        }
    }

    /// <summary>[bp32-hci] A game controller's input in Bluepad32's units (sticks −511…512, triggers 0…1023, its button masks).</summary>
    public sealed class Esp32PadInput
    {
        public int X, Y, RX, RY, Brake, Throttle;
        public int Buttons, Dpad, Misc;
        public int GyroX, GyroY, GyroZ, AccelX, AccelY, AccelZ;
        public int Battery;
        public bool Touch;
        public double TouchX, TouchY;
    }
}
