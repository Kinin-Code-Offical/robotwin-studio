using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [baglantilar] The object's heat links under its mechanical ones: each part it passes heat to through a joint or a
    /// fastening, the path's conductance and, while the world runs, the heat flowing and which way. Shown when the object
    /// is joined to another part (that is where its heat paths are).
    /// </summary>
    public partial class WorldPage
    {
        private TextBlock? _heatLive;
        private string? _heatLiveId;

        private void HeatLinksSection(WorldDocument world, WorldObject o)
        {
            _heatLive = null;
            _heatLiveId = null;
            bool joined = world.Joints.Any(j => j.ObjectB != null && (j.ObjectA == o.Id || j.ObjectB == o.Id));
            if (!joined) return;
            Inspector.Children.Add(Caption("Isı bağları"));
            _heatLive = new TextBlock { Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            _heatLiveId = o.Id;
            Inspector.Children.Add(_heatLive);
            UpdateHeatLinksLive();
        }

        private void UpdateHeatLinksLive()
        {
            if (_heatLive == null || _heatLiveId == null) return;
            var physics = _session.State == RobotWin.Studio.Simulation.SimState.Stopped ? null : _session.Physics;
            if (physics?.HeatLinksOf(_heatLiveId) is not { Count: > 0 } links)
            {
                _heatLive.Text = RobotWin.Studio.Shell.Lang.T("Bağlı parçalarla arasındaki ısı yolları (iletkenlik ve akan ısı) çalışırken burada görünür.");
                return;
            }

            var c = CultureInfo.CurrentCulture;
            string NameOf(string id, string part)
            {
                string name = World?.Find(id)?.Name ?? id;
                return part.Length > 0 ? name + " (" + RobotWin.Studio.Shell.Lang.T(part) + ")" : name;
            }

            _heatLive.Text = string.Join("\n", links.Take(8).Select(l =>
                (l.FlowW >= 0 ? "→ " : "← ") + NameOf(l.OtherId, l.OtherPart) + " · "
                + string.Format(c, RobotWin.Studio.Shell.Lang.T("{0:0.###} W/K · {1} akıyor"), l.ConductanceWK, Watts(Math.Abs(l.FlowW)))));
        }

        private static string Watts(double w) =>
            w >= 1 ? w.ToString("0.00", CultureInfo.CurrentCulture) + " W" : (w * 1000).ToString("0.#", CultureInfo.CurrentCulture) + " mW";
    }
}
