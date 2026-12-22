using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Theme;
using Track = RobotTwin.CoreSim.Pcb.Track;

namespace RobotWin.Studio.Pages
{
    /// <summary>[secim-cubugu] The bar beside what is picked on the board, and the top bar's groups (automatic work, the view).</summary>
    public partial class PcbPage
    {
        private readonly SelectionBar _selectionBar = new SelectionBar();

        internal SelectionBar SelectionTools => _selectionBar;

        private void InitSelectionBar()
        {
            Grid.SetColumn(_selectionBar, 3);
            Panel.SetZIndex(_selectionBar, 5);
            ContentGrid.Children.Add(_selectionBar);
            _selectionBar.View = Canvas;
            _selectionBar.Obstacles = () => SelectionBar.StripsOver(_overlays, Canvas).Concat(Shown(LayerBar)).Concat(Shown(ToolOptions));
            _selectionBar.Actions = SelectionActions;
            Canvas.Drawn += _selectionBar.Follow;
            Canvas.SelectionChanged += (_, _) => _selectionBar.Refresh();
            Canvas.IsVisibleChanged += (_, _) =>
            {
                if (!Canvas.IsVisible) _selectionBar.Follow(null);   // the 3D view is up
            };

            ToolFlyout.Attach(AutoButton, new[]
            {
                new ToolChoice("Place", "Otomatik yerleştir", "I.Place"), new ToolChoice("Route", "Otomatik rota", "I.Route"),
                new ToolChoice("Fill", "Dolguları doldur", "I.Fill", "B"), new ToolChoice("Teardrop", "Damla…", "I.Via")
            }, below: true);
            ToolFlyout.Attach(ViewButton, new[]
            {
                new ToolChoice("Fit", "Kartı sığdır", "I.ZoomFit", "Home"), new ToolChoice("Selection", "Seçime sığdır", "I.FitSelection"),
                new ToolChoice("In", "Yakınlaştır", "I.ZoomIn", "+"), new ToolChoice("Out", "Uzaklaştır", "I.ZoomOut", "−")
            }, below: true);
        }

        /// <summary>--select-part: parts picked for a picture.</summary>
        internal void SelectForSnapshot(IEnumerable<string> refs) => Canvas.SetSelection(Board.Components.Where(c => refs.Contains(c.RefDes, StringComparer.OrdinalIgnoreCase)));

        private IEnumerable<Rect> Shown(FrameworkElement over)
        {
            if (over.IsVisible && over.ActualWidth > 0) yield return new Rect(over.TranslatePoint(new Point(0, 0), Canvas), new Size(over.ActualWidth, over.ActualHeight));
        }

        private IReadOnlyList<SelectionAction> SelectionActions()
        {
            var picked = Canvas.Picked;
            var actions = new List<SelectionAction>();
            void Add(string icon, string tip, Action run) => actions.Add(new SelectionAction(icon, tip, run));

            var parts = picked.OfType<BoardComponent>().ToList();
            bool drawn = picked.Any(o => o is BoardText || o is BoardGraphic { Shape: not (GraphicShape.Table or GraphicShape.Image) });
            bool copper = picked.Count > 0 && picked.All(o => o is Track or Via);
            if (parts.Count > 0 || drawn) Add("I.Rotate", "Döndür (R)", () => Canvas.RotateSelection());
            if (parts.Count > 0)
            {
                Add("I.FlipSide", "Öbür yüze çevir (F)", Canvas.FlipSelection);
                bool locked = parts.All(c => c.Locked);
                Add("I.Lock", locked ? "Kilidi aç (L)" : "Kilitle (L)", Canvas.ToggleLock);
            }
            else if (drawn) Add("I.Mirror", "Aynala", Canvas.MirrorSelection);

            if (copper)
            {
                if (picked.Count == 1 && picked[0] is Track) Add("I.Route", "Tüm yolu seç (U)", Canvas.SelectWholeTrack);
                Add("I.Eye", "Hattı vurgula", Canvas.HighlightSelectedNet);
            }
            else if (picked.Count == 1 && picked[0] is Zone) Add("I.Fill", "Yeniden doldur (B)", () => OnFillZones(this, new RoutedEventArgs()));

            if (picked.All(o => o is not Pcb.BoardCanvas.OutlineSelection))
            {
                if (!copper) Add("I.Copy", "Çoğalt (Ctrl+D)", Canvas.Duplicate);
                Add("I.Delete", "Sil (Del)", Canvas.DeleteSelection);
            }

            Add("I.More", "Diğer işlemler", () => Canvas.OpenSelectionMenu(_selectionBar));
            return actions;
        }

        // ---------------------------------------------------------------- the top bar's groups

        private void OnAuto(object sender, RoutedEventArgs e) => RunAuto(AutoButton.Tag as string);

        /// <summary>The automatic work by name (the palette and the group's button).</summary>
        internal void RunAuto(string? what)
        {
            var (sender, e) = ((object)AutoButton, new RoutedEventArgs());
            switch (what)
            {
                case "Route": OnRoute(sender, e); break;
                case "Fill": OnFillZones(sender, e); break;
                case "Teardrop": OnTeardrops(AutoButton, e); break;
                default: OnPlace(sender, e); break;
            }
        }

        internal void OpenBoardSetup() => OnBoardSetup(this, new RoutedEventArgs());

        private void OnView(object sender, RoutedEventArgs e)
        {
            switch (ViewButton.Tag as string)
            {
                case "Selection": Canvas.FitSelection(); break;
                case "In": Canvas.ZoomBy(1.25); break;
                case "Out": Canvas.ZoomBy(0.8); break;
                default: OnFit(sender, e); break;
            }
        }
    }
}
