using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Sandbox.Radio;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] The radio of a run in this process.</summary>
    internal sealed class RunnerRadio : IEngineRadio
    {
        /// <summary>How long a transmission is told of (s): a scene draws its ring as long.</summary>
        private const double Told = 2.2;

        /// <summary>How long after its last flash a remote still counts as shining (s).</summary>
        private const double Shines = 0.25;

        private readonly RadioMedium _air;

        public RunnerRadio(RadioMedium air) => _air = air;

        public RadioReading Read() => new RadioReading(
            _air.Nodes.Select(Reading).ToList(), Links(), _air.Servers.Select(Reading).ToList(), _air.Ir.Emitters.Count,
            _air.Ir.Receivers.Select(r => new IrReceiverReading(r.Name, r.Active, _air.Ir.Emitters.Where(e => _air.Ir.LineOfSight(e, r)).Select(e => e.Name).ToList())).ToList());

        public RadioWaves Waves(bool transmissions, bool links)
        {
            double now = _air.Time;
            var beams = new List<IrBeamReading>();
            if (links)
                foreach (var e in _air.Ir.Emitters.Where(e => e.LastActivity >= now - Shines))
                    foreach (var r in _air.Ir.Receivers) beams.Add(new IrBeamReading(e.Id, e.Position(), r.Id, r.Position(), _air.Ir.LineOfSight(e, r)));
            return new RadioWaves(now, transmissions ? _air.Emissions(now - Told) : new List<RadioEmission>(), links ? Links() : new List<RadioLinkReading>(), beams);
        }

        private List<RadioLinkReading> Links() =>
            _air.Links().Select(l => new RadioLinkReading(l.A.Id, l.A.Name, l.A.Position(), l.B.Id, l.B.Name, l.B.Position(), l.RssiDbm, l.Label)).ToList();

        public void SetAir(double pathLossExponent, double fadingDb)
        {
            _air.Propagation.PathLossExponent = pathLossExponent;
            _air.Propagation.ShadowingSigmaDb = fadingDb;
        }

        public GamepadReading? GamepadOf(string objectId) => _air.Find(objectId) is GamepadNode pad
            ? new GamepadReading(Reading(pad), pad.ModelName, pad.Host is { } host ? _air.Rssi(pad, host, RadioTech.Bluetooth, _air.Time) : (double?)null, pad.Input.ToString())
            : null;

        public RadioNodeReading? BoardOf(string objectId) =>
            _air.Nodes.OfType<Esp32RadioNode>().FirstOrDefault(n => string.Equals(n.Id, objectId, StringComparison.OrdinalIgnoreCase)
                || n.Id.StartsWith(objectId + "/", StringComparison.OrdinalIgnoreCase)) is { } board ? Reading(board) : null;

        public NetServerReading? ServerOf(string objectId) => Server(objectId) is { } s ? Reading(s) : null;
        public IReadOnlyList<string> ServerLog(string objectId, int lines) => Server(objectId)?.LogTail(lines) ?? Array.Empty<string>();
        private NetServer? Server(string id) => _air.Servers.FirstOrDefault(s => s.Id == id);

        public void ForgetHost(string gamepadId)
        {
            if (_air.Find(gamepadId) is GamepadNode pad) pad.BondedHost = null;
        }

        private RadioNodeReading Reading(RadioNode n) =>
            new RadioNodeReading(n.Id, n.Name, n.Kind, n.MacText, n.BluetoothMacText, n.Channel, n.Stats.TxRate(_air.Time), n.Stats.RxRate(_air.Time), n.Stats.LostPackets, n.Status);

        private static NetServerReading Reading(NetServer s) => new NetServerReading(
            s.Id, s.Name, RadioMedium.FormatIp(s.Ip), s.AnyName, s.Hostnames.ToList(), s.Broker.Clients, s.Broker.Published, s.Broker.RetainedCount, s.HttpRequests, s.NtpRequests);
    }
}
