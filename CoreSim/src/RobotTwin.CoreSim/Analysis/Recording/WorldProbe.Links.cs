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
    /// ("Radyo/&lt;node&gt;", "Kablolar/&lt;cable&gt;"). What is still not recorded is said by <see cref="RecordingCoverage"/>.
    /// </summary>
    public sealed partial class WorldProbe
    {
        private readonly List<(Channel Ch, Func<double> Read)> _links = new List<(Channel, Func<double>)>();

        private void DiscoverLinks()
        {
            if (_runner.Radio is { } radio)
            {
                foreach (var node in radio.Nodes)
                {
                    var n = node;
                    string name = string.IsNullOrWhiteSpace(n.Name) ? n.Id : n.Name, g = "Radyo/" + name;
                    Channel C(string key, string label, string unit) => _store.Get("radio/" + n.Id + "/" + key, name + " · " + label, unit, g);
                    _links.Add((C("tx_rate", "gönderilen paket", "1/s"), () => n.Stats.TxRate(radio.Time)));
                    _links.Add((C("rx_rate", "alınan paket", "1/s"), () => n.Stats.RxRate(radio.Time)));
                    _links.Add((C("tx", "gönderilen (toplam)", ""), () => n.Stats.TxPackets));
                    _links.Add((C("rx", "alınan (toplam)", ""), () => n.Stats.RxPackets));
                    _links.Add((C("lost", "kaybolan (toplam)", ""), () => n.Stats.LostPackets));
                    _links.Add((C("channel", "kanal", ""), () => n.Channel));
                }
            }

            var ph = _runner.Physics;
            if (ph == null) return;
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

        private void SampleLinks()
        {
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
            if (Has(SensingParts.CameraId) || Has(SensingParts.LidarId))
                list.Add("Kamera görüntüleri ve LiDAR taramaları (modüllerin pinleri ve seri çıktıları kaydedilir)");
            if (world.Objects.Any(o => WorldPhysics.IsFlexible(o) && WorldPhysics.FlexPlateFor(o, WorldPhysics.FlexSize(o)) != null))
                list.Add("Esnek levhaların hücre hücre gerilmesi (en büyük gerilme, sehim ve parça pozları kaydedilir)");
            if (world.Objects.Any(o => o.Kind == WorldObjectKind.Board))
                list.Add("Kartların belleği ve yazmaçları (pinleri, kesmeleri ve seri çıktıları kaydedilir)");
            return list;
        }
    }
}
