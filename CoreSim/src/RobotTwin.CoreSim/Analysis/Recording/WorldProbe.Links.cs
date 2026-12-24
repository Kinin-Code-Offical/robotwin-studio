using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [r-eksikler] What the render left out until now, as channels too: each radio node's packets (sent, received, lost a
    /// second and in all, its channel) and each physical cable's pull at both plugs and whether they are still in
    /// ("Radyo/&lt;node&gt;", "Kablolar/&lt;cable&gt;"), and [yuk-kayit] each timed load's value with the force and the torque it takes
    /// ("Yükler/&lt;load&gt;"). What is still not recorded is said by <see cref="RecordingCoverage"/>.
    /// </summary>
    public sealed partial class WorldProbe
    {
        private readonly List<(Channel Ch, Func<double> Read)> _links = new List<(Channel, Func<double>)>();
        private readonly List<(Channel Ch, Func<double> Read)> _packets = new List<(Channel, Func<double>)>();   // the radio's, at the circuit's time

        private void DiscoverLinks()
        {
            if (_runner.Radio is { } radio)
            {
                foreach (var node in radio.Nodes)
                {
                    var n = node;
                    string name = string.IsNullOrWhiteSpace(n.Name) ? n.Id : n.Name, g = "Radyo/" + name;
                    Channel C(string key, string label, string unit) => _store.Get("radio/" + n.Id + "/" + key, name + " · " + label, unit, g);
                    _packets.Add((C("tx_rate", "gönderilen paket", "1/s"), () => n.Stats.TxRate(radio.Time)));
                    _packets.Add((C("rx_rate", "alınan paket", "1/s"), () => n.Stats.RxRate(radio.Time)));
                    _packets.Add((C("tx", "gönderilen (toplam)", ""), () => n.Stats.TxPackets));
                    _packets.Add((C("rx", "alınan (toplam)", ""), () => n.Stats.RxPackets));
                    _packets.Add((C("lost", "kaybolan (toplam)", ""), () => n.Stats.LostPackets));
                    _packets.Add((C("channel", "kanal", ""), () => n.Channel));
                }
            }

            var ph = _runner.Physics;
            if (ph == null) return;
            DiscoverLoads(ph);
            foreach (var rope in ph.Ropes)
            {
                var r = rope;
                var cable = _runner.World.Cables.FirstOrDefault(c => c.Id == r.Id);
                string name = cable != null && !string.IsNullOrWhiteSpace(cable.Name) ? cable.Name : r.Id, g = "Kablolar/" + name;
                Channel C(string key, string label, string unit) => _store.Get("rope/" + r.Id + "/" + key, name + " · " + label, unit, g);
                _links.Add((C("ta", "A ucundaki çekme", "N"), () => r.A.Tension));
                _links.Add((C("tb", "B ucundaki çekme", "N"), () => r.B.Tension));
                _links.Add((C("in", "iki fiş de takılı (1)", ""), () => r.A.Attached && r.B.Attached ? 1 : 0));
            }
        }

        /// <summary>[yuk-kayit] A timed load as a recording calls it: its own name, or what it is on, its kind and its id.</summary>
        public static string LoadName(WorldDocument world, TimedLoad l)
        {
            if (!string.IsNullOrWhiteSpace(l.Name)) return l.Name!;
            string on = l.OfWorld ? "Ortam" : (l.OfJoint ? world.Joints.FirstOrDefault(j => j.Id == l.Target)?.RosName : world.Find(l.Target)?.Name) ?? l.Target;
            return on + " · " + WorldPhysics.NameOf(l.Kind).Turkish + " · " + l.Id;
        }

        private readonly HashSet<string> _loadsKept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _loadsGiven = -1;

        /// <summary>[yuk-kayit] The world's timed loads as channels; those put on while it records come in from then on.</summary>
        private void DiscoverLoads(WorldPhysics ph)
        {
            _loadsGiven = ph.TimedLoadsGiven;
            foreach (var l in ph.TimedLoads)
            {
                if (l.Off || !_loadsKept.Add(l.Id)) continue;
                string id = l.Id, name = LoadName(_runner.World, l), g = "Yükler/" + name;
                Channel C(string key, string label, string unit) => _store.Get("load/" + id + "/" + key, name + " · " + label, unit, g);
                bool slide = l.OfJoint && _runner.World.Joints.FirstOrDefault(j => j.Id == l.Target)?.Kind == WorldJointKind.Slider;
                _links.Add((C("value", "değer", TimedLoad.UnitOf(l.Kind, slide)), () => ph.TimedLoadReading(id).Value));
                if (l.OfWorld) continue;
                bool turns = l.Turns || l.OfJoint && !slide;
                if (!turns && l.Kind != TimedLoadKind.Force) _links.Add((C("force", "kuvvet", "N"), () => ph.TimedLoadReading(id).Force));
                if (turns && l.Kind is not (TimedLoadKind.Torque or TimedLoadKind.JointForce)) _links.Add((C("torque", "tork", "N·m"), () => ph.TimedLoadReading(id).Torque));
            }
        }

        private void SampleLinks()
        {
            if (_runner.Physics is { } now && now.TimedLoadsGiven != _loadsGiven) DiscoverLoads(now);
            foreach (var (ch, read) in _links) _store.Set(ch, read());
        }
    }

    /// <summary>
    /// [r-eksikler] What a recording of a world does not hold, said before it runs and beside its result: the render window
    /// lists them so that a missing curve is not taken for a quiet signal.
    /// </summary>
    public static class RecordingCoverage
    {
        public static List<string> NotRecorded(WorldDocument world)
        {
            var list = new List<string>();
            bool Has(string partId) => world.Objects.Any(o => o.PartId == partId);
            if (Has(SensingParts.CameraId))
                list.Add("Kameranın yazılıma giden kareleri (oynatma kameranın görüntüsünü sahneden yeniden çizer; pozlaması ve kare hızı kaydedilir)");
            if (world.Objects.Any(o => o.Kind == WorldObjectKind.Board))
                list.Add("Kartların belleği ve yazmaçları (pinleri, kesmeleri ve seri çıktıları kaydedilir)");
            return list;
        }
    }
}
