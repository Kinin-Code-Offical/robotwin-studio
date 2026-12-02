using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-cesit-2] The radio links in the view: a line between each two nodes on the same channel, from the recording's
    /// radio channels (packets sent, received and lost, the channel), coloured by how many packets went missing over the last
    /// second (green none, amber some, red half or more) and as thick as the traffic between them.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly CheckBox _radioOn = new CheckBox { IsChecked = false, ToolTip = "Radyo bağlantıları: aynı kanaldaki düğümler arasında çizgi, son bir saniyedeki paket kaybına göre renkli (yeşil kayıpsız, kırmızı yarısı kayıp)" };

        /// <summary>The radio links on or off (snapshots, scripts).</summary>
        public void SetRadioLinks(bool on) => _radioOn.IsChecked = on;

        private bool HasRadio() => _result?.Channels.Channels.Any(c => c.Name.StartsWith("radio/", StringComparison.Ordinal)) == true;

        private void RadioOverlay(Model3DGroup g, int i, StringBuilder legend)
        {
            if (_radioOn.IsChecked != true || _result == null) return;
            var store = _result.Channels;
            var ids = store.Channels.Select(c => c.Name).Where(n => n.StartsWith("radio/", StringComparison.Ordinal) && n.EndsWith("/channel", StringComparison.Ordinal))
                .Select(n => n.Substring(6, n.Length - 6 - 8)).Distinct().ToList();
            if (ids.Count < 2)
            {
                legend.AppendLine(Shell.Lang.T("Radyo: bağlantı kuracak iki düğüm yok"));
                return;
            }

            double now = store.Time(i);
            int back = i;
            while (back > 0 && store.Time(back) > now - 1) back--;
            double V(string id, string key, int k) => store.Find("radio/" + id + "/" + key) is { } c && k < c.Count && double.IsFinite(c[k]) ? c[k] : 0;
            var nodes = new List<(string Id, Vec3 At, double Channel, double Loss, double Rate)>();
            foreach (var id in ids)
            {
                var owner = _world.Find(id) ?? _world.Find(id.Split('/')[0]);   // a board's node: "<part>/<its chip>"
                if (owner == null || AnalysisRun.RecordedPose(store, owner.Id, i) is not { } pose) continue;
                double lost = V(id, "lost", i) - V(id, "lost", back), got = V(id, "rx", i) - V(id, "rx", back);
                double loss = lost + got > 0 ? lost / (lost + got) : 0;
                var top = pose.Position + new Vec3(0, 0, 0.012);   // where the physics has its antenna (WorldRadio)
                nodes.Add((id, top, V(id, "channel", i), loss, V(id, "tx_rate", i) + V(id, "rx_rate", i)));
            }

            int links = 0;
            double worst = -1;
            string worstPair = string.Empty;
            for (int a = 0; a < nodes.Count; a++)
                for (int b = a + 1; b < nodes.Count; b++)
                {
                    if (Math.Abs(nodes[a].Channel - nodes[b].Channel) > 0.5) continue;
                    double loss = Math.Max(nodes[a].Loss, nodes[b].Loss), rate = Math.Min(nodes[a].Rate, nodes[b].Rate);
                    var mesh = new MeshGeometry3D();
                    double w = 0.0015 + 0.0015 * Math.Min(3, Math.Log10(1 + rate));
                    Line(mesh, nodes[a].At, nodes[b].At, w);
                    // green → amber → red as the lost share goes 0 → 0.5
                    double x = Math.Min(1, loss / 0.5);
                    var c = x < 0.5
                        ? Color.FromRgb((byte)(0x22 + (0xF5 - 0x22) * x * 2), (byte)(0xC5 + (0x9E - 0xC5) * x * 2), (byte)(0x5E + (0x0B - 0x5E) * x * 2))
                        : Color.FromRgb((byte)(0xF5 + (0xEF - 0xF5) * (x - 0.5) * 2), (byte)(0x9E + (0x44 - 0x9E) * (x - 0.5) * 2), (byte)(0x0B + (0x44 - 0x0B) * (x - 0.5) * 2));
                    var m = new MaterialGroup();
                    m.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
                    m.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb((byte)(c.R / 3), (byte)(c.G / 3), (byte)(c.B / 3)))));
                    g.Children.Add(new GeometryModel3D(mesh, m) { BackMaterial = m });
                    links++;
                    if (loss > worst)
                    {
                        worst = loss;
                        worstPair = NameOfBody(nodes[a].Id) + " – " + NameOfBody(nodes[b].Id);
                    }
                }

            if (links == 0) return;
            legend.AppendLine(Shell.Lang.T("Radyo") + ": " + links + " " + Shell.Lang.T("bağlantı") + " · " + Shell.Lang.T("en kayıplı") + " " + worstPair + " %" + (worst * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                + " (" + Shell.Lang.T("son bir saniye") + ")");
        }
    }
}
