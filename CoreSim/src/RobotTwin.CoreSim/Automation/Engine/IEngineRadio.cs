using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Radio;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] What an app reads of a run's radio and tells it (<see cref="IEngine.Radio"/>): Wi-Fi, BLE, Bluetooth, infrared and the servers behind the router.</summary>
    public interface IEngineRadio
    {
        /// <summary>Every radio, link and server as they are now.</summary>
        RadioReading Read();

        /// <summary>What a scene draws over the world: the transmissions of the last seconds, the links and the infrared beams.</summary>
        RadioWaves Waves(bool transmissions, bool links);

        /// <summary>The place's path loss exponent and its fading (dB, one standard deviation).</summary>
        void SetAir(double pathLossExponent, double fadingDb);

        GamepadReading? GamepadOf(string objectId);

        /// <summary>The ESP32 of a board object: standing alone, or the first on a designed board.</summary>
        RadioNodeReading? BoardOf(string objectId);

        NetServerReading? ServerOf(string objectId);

        /// <summary>The last lines of a server's log.</summary>
        IReadOnlyList<string> ServerLog(string objectId, int lines);

        /// <summary>A controller forgets the board it is paired with.</summary>
        void ForgetHost(string gamepadId);
    }

    /// <summary>A radio: its addresses, channel, packets a second and lost ones, and what it is doing.</summary>
    public sealed record RadioNodeReading(string Id, string Name, RadioNodeKind Kind, string Mac, string BluetoothMac, int Channel, double TxRate, double RxRate, long Lost, string Status);

    /// <summary>A controller: its radio and model, the level at its board (dBm; null: none), and what is held on it.</summary>
    public sealed record GamepadReading(RadioNodeReading Radio, string Model, double? RssiDbm, string Input);

    /// <summary>Two radios that are joined: who, where (m), the level (dBm) and by what.</summary>
    public sealed record RadioLinkReading(string A, string NameA, Vec3 PlaceA, string B, string NameB, Vec3 PlaceB, double RssiDbm, string Label);

    /// <summary>A server on the world's internet: its address, the names it answers to and what it served.</summary>
    public sealed record NetServerReading(
        string Id, string Name, string Ip, bool AnyName, IReadOnlyList<string> Hostnames, IReadOnlyList<string> MqttClients, long MqttPublished, int MqttRetained,
        long HttpRequests, long NtpRequests);

    /// <summary>An infrared receiver: whether a carrier falls on it, and the remotes in its sight.</summary>
    public sealed record IrReceiverReading(string Name, bool Carrier, IReadOnlyList<string> InSight);

    public sealed record RadioReading(
        IReadOnlyList<RadioNodeReading> Nodes, IReadOnlyList<RadioLinkReading> Links, IReadOnlyList<NetServerReading> Servers, int IrEmitters, IReadOnlyList<IrReceiverReading> IrReceivers);

    /// <summary>An infrared remote that shines and a receiver, and whether its light gets there.</summary>
    public sealed record IrBeamReading(string Emitter, Vec3 From, string Receiver, Vec3 To, bool Seen);

    public sealed record RadioWaves(double Time, IReadOnlyList<RadioEmission> Transmissions, IReadOnlyList<RadioLinkReading> Links, IReadOnlyList<IrBeamReading> Beams);
}
