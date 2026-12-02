using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [d6-7] The energy ledger drawn: the accounts energy left on the left, those it reached on the right, and between
    /// them a band for every flow, as wide as the joules it carried (the widest the height a band may take, the thinnest
    /// still a line). A band shows its own flow when the pointer is on it. Flat colours, one per account.
    /// </summary>
    public sealed class EnergyFlowDiagram : FrameworkElement
    {
        private static readonly string[] Order = { "Chemical", "Electrical", "Mechanical", "Fluid", "Elastic", "Vapour", "Thermal", "Room" };

        private readonly List<(string From, string To, double Joules)> _flows;
        private readonly List<(Geometry Shape, string Text)> _bands = new List<(Geometry, string)>();
        private readonly Func<string, string> _name;

        /// <param name="flows">Every coupling's booking: from, to (the ledger's account names) and joules.</param>
        /// <param name="name">An account's name as it is shown.</param>
        public EnergyFlowDiagram(IEnumerable<(string From, string To, double Joules)> flows, Func<string, string> name)
        {
            _name = name;
            _flows = flows.Where(f => f.Joules > 1e-9 && f.From != f.To)
                .GroupBy(f => (f.From, f.To)).Select(g => (g.Key.From, g.Key.To, g.Sum(x => x.Joules)))
                .OrderBy(f => Rank(f.From)).ThenBy(f => Rank(f.To)).ToList();
            MinHeight = 140;
            System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 100);
            System.Windows.Automation.AutomationProperties.SetName(this, Lang.T("Enerji akış şeması"));
        }

        /// <summary>Whether there is anything to draw.</summary>
        public bool HasFlows => _flows.Count > 0;

        private static int Rank(string account)
        {
            int i = Array.IndexOf(Order, account);
            return i < 0 ? Order.Length : i;
        }

        private static Color ColorOf(string account) => LinePlot.Palette[Math.Max(0, Rank(account)) % LinePlot.Palette.Length];

        private static string Joules(double j) =>
            j >= 1000 ? (j / 1000).ToString("0.##", CultureInfo.CurrentCulture) + " kJ"
            : j >= 1 ? j.ToString("0.##", CultureInfo.CurrentCulture) + " J"
            : (j * 1000).ToString("0.#", CultureInfo.CurrentCulture) + " mJ";

        protected override void OnRender(DrawingContext dc)
        {
            _bands.Clear();
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // the whole area takes the pointer
            if (_flows.Count == 0 || w < 200 || h < 80) return;
            var text = (Brush)Application.Current.FindResource("B.Text");
            var muted = (Brush)Application.Current.FindResource("B.TextMuted");
            var face = new Typeface((FontFamily)Application.Current.FindResource("F.Ui"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            var sources = _flows.GroupBy(f => f.From).Select(g => (Account: g.Key, Total: g.Sum(x => x.Joules))).OrderBy(x => Rank(x.Account)).ToList();
            var sinks = _flows.GroupBy(f => f.To).Select(g => (Account: g.Key, Total: g.Sum(x => x.Joules))).OrderBy(x => Rank(x.Account)).ToList();
            const double gap = 10, top = 8, nodeW = 10, labelW = 150;
            double usable = h - 2 * top;
            double total = _flows.Sum(f => f.Joules);
            double scale(int count) => Math.Max(0, usable - gap * (count - 1)) / total;
            double k = Math.Min(scale(sources.Count), scale(sinks.Count));
            const double least = 1.5;   // a flow too small to be seen is still a line

            double Thick(double j) => Math.Max(least, j * k);
            var left = Place(sources.Select(s => (s.Account, _flows.Where(f => f.From == s.Account).Sum(f => Thick(f.Joules)), s.Total)).ToList());
            var right = Place(sinks.Select(s => (s.Account, _flows.Where(f => f.To == s.Account).Sum(f => Thick(f.Joules)), s.Total)).ToList());

            Dictionary<string, (double Y, double H, double Total)> Place(List<(string Account, double Height, double Total)> nodes)
            {
                double used = nodes.Sum(n => n.Height) + gap * (nodes.Count - 1);
                double y = top + Math.Max(0, (usable - used) / 2);
                var at = new Dictionary<string, (double, double, double)>();
                foreach (var (account, height, sum) in nodes)
                {
                    at[account] = (y, height, sum);
                    y += height + gap;
                }

                return at;
            }

            double x0 = labelW, x1 = w - labelW;
            var outAt = left.ToDictionary(p => p.Key, p => p.Value.Y);
            var inAt = right.ToDictionary(p => p.Key, p => p.Value.Y);
            foreach (var (from, to, joules) in _flows)
            {
                double t = Thick(joules);
                double ya = outAt[from], yb = inAt[to];
                outAt[from] += t;
                inAt[to] += t;
                double xa = x0 + nodeW, xb = x1, mid = (xa + xb) / 2;
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(xa, ya), true, true);
                    c.BezierTo(new Point(mid, ya), new Point(mid, yb), new Point(xb, yb), true, false);
                    c.LineTo(new Point(xb, yb + t), true, false);
                    c.BezierTo(new Point(mid, yb + t), new Point(mid, ya + t), new Point(xa, ya + t), true, false);
                }

                g.Freeze();
                var col = ColorOf(from);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x88, col.R, col.G, col.B)), null, g);
                _bands.Add((g, Lang.T(_name(from)) + " → " + Lang.T(_name(to)) + ": " + Joules(joules)));
            }

            void Nodes(Dictionary<string, (double Y, double H, double Total)> nodes, double x, bool labelLeft)
            {
                foreach (var (account, (y, height, sum)) in nodes)
                {
                    dc.DrawRectangle(new SolidColorBrush(ColorOf(account)), null, new Rect(x, y, nodeW, Math.Max(least, height)));
                    var name = new FormattedText(Lang.T(_name(account)), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, TypeScale.Body, text, dpi);
                    var value = new FormattedText(Joules(sum), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, TypeScale.Caption, muted, dpi);
                    double cy = y + Math.Max(least, height) / 2 - (name.Height + value.Height) / 2;
                    double tx = labelLeft ? x - 8 - Math.Max(name.Width, value.Width) : x + nodeW + 8;
                    dc.DrawText(name, new Point(labelLeft ? x - 8 - name.Width : tx, cy));
                    dc.DrawText(value, new Point(labelLeft ? x - 8 - value.Width : tx, cy + name.Height));
                }
            }

            Nodes(left, x0, true);
            Nodes(right, x1, false);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = e.GetPosition(this);
            string? hit = null;
            foreach (var (shape, label) in _bands)
            {
                if (!shape.FillContains(p)) continue;
                hit = label;
                break;
            }

            if (Equals(ToolTip, hit)) return;
            ToolTip = hit;
        }
    }
}
