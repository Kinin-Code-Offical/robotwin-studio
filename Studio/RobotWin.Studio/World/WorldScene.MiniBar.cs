using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [men-mini] A small toolbar under the selection's label in the view: what is done most to a picked part, where the
    /// eye already is (frame it, duplicate it, fix it to what it stands on, switch it off, join it to another, delete it).
    /// Each button only names its action; the page does it (<see cref="MiniBarAction"/>) as its keys do. It goes while the
    /// world runs, while dragging and with the label (the view's overlay menu).
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly SelectionBar _miniBar = new SelectionBar();   // [secim-cubugu] the bar every editor uses; here it stands under the selection's label

        private readonly TranslateTransform _miniBarAt = new TranslateTransform();

        private bool _chromeHidden;

        /// <summary>[men-pasta] The selection's label and toolbar out of the way (a pie menu is open over them).</summary>
        public bool SelectionChromeHidden
        {
            get => _chromeHidden;
            set
            {
                if (_chromeHidden == value) return;
                _chromeHidden = value;
                PlaceTechLabel();
            }
        }

        /// <summary>A mini toolbar button was pressed: "frame", "duplicate", "fix", "active", "joint" or "delete".</summary>
        public event Action<string>? MiniBarAction;

        private bool? _miniBarAssembly;

        /// <summary>The bar's buttons: an assembly's has the pattern of copies too.</summary>
        private void FillMiniBar()
        {
            bool assembly = World?.IsAssembly == true;
            if (_miniBarAssembly == assembly) return;
            _miniBarAssembly = assembly;
            SelectionAction Named(string action, string icon, string tip) => new SelectionAction(icon, tip, () => MiniBarAction?.Invoke(action));
            var actions = new System.Collections.Generic.List<SelectionAction>
            {
                Named("frame", "I.FitSelection", "Sığdır (F)"), Named("rotate", "I.Rotate", "Döndürme adımı kadar çevir (Ctrl+E)"), Named("duplicate", "I.Copy", "Çoğalt (Ctrl+D)")
            };
            if (assembly) actions.Add(Named("pattern", "I.Pattern", "Desenle çoğalt"));
            actions.Add(Named("fix", "I.Pin", "Sabitle / serbest bırak"));
            actions.Add(Named("active", "I.Eye", "Etkinleştir / devre dışı bırak (Alt+Shift+A)"));
            actions.Add(Named("joint", "I.Joint", "Başka bir nesneye bağla (B)"));
            actions.Add(Named("delete", "I.Delete", "Sil (Del)"));
            _miniBar.SetActions(actions);
        }

        private void InitMiniBar()
        {
            FillMiniBar();
            _miniBar.RenderTransform = _miniBarAt;
            Children.Add(_miniBar);
            Panel.SetZIndex(_miniBar, 1001);
        }

        /// <summary>Under the label (at its left edge), or hidden when the label is, the world runs or a part is dragged.</summary>
        private void PlaceMiniBar(double x, double y, double labelHeight, bool shown)
        {
            if (!shown || ReadOnly || Selected == null || _drag != null || Session is { State: not Simulation.SimState.Stopped })
            {
                _miniBar.Visibility = Visibility.Collapsed;
                return;
            }

            FillMiniBar();
            _miniBar.Visibility = Visibility.Visible;
            _miniBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var d = _miniBar.DesiredSize;
            double top = y + labelHeight + 4;
            if (top + d.Height > ActualHeight - 4) top = y - d.Height - 4;   // no room under the label: above it
            double bx = Math.Max(4, Math.Min(ActualWidth - d.Width - 4, x)), by = Math.Max(4, top);
            (bx, by) = BesideOverlays(bx, by, d);   // [dunya-duzenleme] not under a tool strip
            _miniBarAt.X = Math.Round(bx);
            _miniBarAt.Y = Math.Round(by);
        }
    }
}
