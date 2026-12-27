using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Pcb;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using static RobotWin.Studio.Pcb.PcbForms;
using Track = RobotTwin.CoreSim.Pcb.Track;
using Path = System.IO.Path;
using Geometry = System.Windows.Media.Geometry;

namespace RobotWin.Studio.Pages
{
    public partial class PcbPage
    {
        // ================================================================ responsive layout

        /// <summary>
        /// Fits the toolbar to the page width: full labels, then icon-only secondary buttons,
        /// then icon-only everything, then rarely used actions in the "⋯" menu. Below 900 px
        /// the properties panel becomes a toggled overlay so the board keeps the space.
        /// </summary>
        private void ApplyLayout()
        {
            double width = ActualWidth;
            if (width <= 0) return;
            bool narrow = width < 900;
            if (narrow != _narrow || _toolbarLevel < 0)
            {
                // [dock-min] the properties panel is a dock panel: a narrow page hides it (the toggle brings it back), a wide one keeps what was chosen
                bool first = _toolbarLevel < 0;
                _narrow = narrow;
                if (_dock != null && (narrow || !first)) _dock.SetVisible("properties", !narrow);
            }
            StatusBar.Margin = new Thickness(width < 760 ? 70 : 120, 0, 10, 6);
            CursorText.Visibility = width < 680 ? Visibility.Collapsed : Visibility.Visible;

            bool slim = width < 1000;   // [parca-tablosu] on a small window the parts' table waits in …
            if (slim != _slim) (_slim, _toolbarLevel) = (slim, -1);
            double available = width - 20;   // toolbar grid margins
            for (int level = 0; level <= 4; level++)
            {
                ApplyToolbarLevel(level);
                // Measure is cached up the tree: flush layout so the new label visibility counts.
                ToolbarLeft.UpdateLayout();
                ToolbarRight.UpdateLayout();
                ToolbarLeft.Measure(new Size(double.PositiveInfinity, 44));
                ToolbarRight.Measure(new Size(double.PositiveInfinity, 44));
                if (ToolbarLeft.DesiredSize.Width + ToolbarRight.DesiredSize.Width + 16 <= available) break;
            }
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            // Templates may not be applied on the first pass: re-check once layout has settled.
            Dispatcher.BeginInvoke(new Action(ApplyLayout), DispatcherPriority.Loaded);
        }

        private IEnumerable<(Button Button, int Level)> Labelled() => new[]
        {
            (AddPartButton, 1), (SyncButton, 1), (SetupButton, 1), (PartTableButton, 1), (FootprintButton, 1),
            (ModuleButton, 1), (KiCadButton, 1), (DrcButton, 2), (ExportButton, 2), (KiCadInButton, 1)
        };

        private bool _slim;

        private void ApplyToolbarLevel(int level)
        {
            if (level == _toolbarLevel) return;
            _toolbarLevel = level;
            foreach (var (button, from) in Labelled())
            {
                // [toolbar] icons only at every width (the user's ask): the name is in the tooltip
                foreach (var tb in FindLabels(button)) tb.Visibility = Visibility.Collapsed;
            }

            ActiveLayerBox.Width = level >= 2 ? 92 : 118;
            var overflow = new (UIElement Item, string Label, RoutedEventHandler Click)[]
            {
                (SyncButton, "Şematikten güncelle", OnSync), (PartTableButton, "Parça tablosu", OnPartTable)
            };
            // [araclar] the rare ones always in …: the footprint editor, a module, KiCad both ways
            var rare = new (UIElement Item, string Label, RoutedEventHandler Click)[]
            {
                (SetupButton, "Kart ayarları…", OnBoardSetup), (FootprintButton, "Footprint düzenleyici…", OnFootprintEditor), (ModuleButton, "Modül yap…", OnSaveAsModule),
                (KiCadButton, "KiCad'e aktar…", OnExportKiCad), (KiCadInButton, "KiCad'den al…", OnImportKiCadLayout)
            };
            OverflowList.Children.Clear();
            OverflowList.Children.Add(GridToggle);   // [secim-cubugu] the view's two switches
            OverflowList.Children.Add(Angle45Toggle);
            OverflowList.Children.Add(PageOverlays.Divider(Orientation.Vertical, stretch: true));
            foreach (var (item, label, click, isRare) in overflow.Select(x => (x.Item, x.Label, x.Click, false)).Concat(rare.Select(x => (x.Item, x.Label, x.Click, true))))
            {
                bool inMenu = level >= 3 || isRare || _slim && item == PartTableButton;
                item.Visibility = inMenu ? Visibility.Collapsed : Visibility.Visible;
                if (!inMenu) continue;
                var b = new Button { Content = label, Style = S("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Left, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 2) };
                b.Click += (s, e) =>
                {
                    OverflowPopup.IsOpen = false;
                    click(s, e);
                };
                OverflowList.Children.Add(b);
            }

            AddBoardCommands(OverflowList);   // [b48-ikinci-kart]
            View3DToggle.Visibility = level >= 4 ? Visibility.Collapsed : Visibility.Visible;
            if (level >= 4)
            {
                var b = new Button { Content = "3D görünüm", Style = S("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Left, HorizontalAlignment = HorizontalAlignment.Stretch };
                b.Click += (_, _) =>
                {
                    OverflowPopup.IsOpen = false;
                    Show3D(!(View3D.Visibility == Visibility.Visible));
                };
                OverflowList.Children.Add(b);
            }

            Sep1.Margin = level >= 2 ? new Thickness(6, 0, 6, 0) : new Thickness(10, 0, 10, 0);
            OverflowButton.Visibility = Visibility.Visible;
        }

        private static IEnumerable<TextBlock> FindLabels(DependencyObject root)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            if (n == 0 && root is ContentControl cc && cc.Content is DependencyObject content)
            {
                foreach (var t in FindLabels(content)) yield return t;
                yield break;
            }

            if (root is TextBlock tb && Equals(tb.Tag, "label")) yield return tb;
            if (root is Panel panel)
            {
                foreach (UIElement child in panel.Children)
                {
                    foreach (var t in FindLabels(child)) yield return t;
                }

                yield break;
            }

            for (int i = 0; i < n; i++)
            {
                foreach (var t in FindLabels(VisualTreeHelper.GetChild(root, i))) yield return t;
            }
        }

        /// <summary>[secim-cubugu] Drawing the grid and keeping lines to 45°: switches in the … list (their names are in the palette too).</summary>
        private readonly CheckBox GridToggle = new CheckBox { Content = "Izgara", IsChecked = true, Margin = new Thickness(10, 6, 10, 6) }, Angle45Toggle = new CheckBox { Content = "45°", Margin = new Thickness(10, 6, 10, 6) };

        internal void ToggleGrid()
        {
            GridToggle.IsChecked = GridToggle.IsChecked != true;
            OnHeadsGrid(this, new RoutedEventArgs());
        }

        internal void Toggle45()
        {
            Angle45Toggle.IsChecked = Angle45Toggle.IsChecked != true;
            OnHeads45(this, new RoutedEventArgs());
        }

        private void OnOverflow(object sender, RoutedEventArgs e) => OverflowPopup.IsOpen = !OverflowPopup.IsOpen;

        // [araclar] the rare actions for the command palette (they are no longer buttons of their own)
        internal void OpenFootprintEditor() => OnFootprintEditor(this, new RoutedEventArgs());

        internal void SaveAsModule() => OnSaveAsModule(this, new RoutedEventArgs());

        internal void ExportKiCad() => OnExportKiCad(this, new RoutedEventArgs());

        internal void ImportKiCadLayout() => OnImportKiCadLayout(this, new RoutedEventArgs());

        internal void FindOnBoard() => OnHeadsFind(this, new RoutedEventArgs());

        private void OnPanelToggle(object sender, RoutedEventArgs e) => _dock?.SetVisible("properties", PanelToggle.IsChecked == true);

        /// <summary>Shows the properties panel at a tab, wherever it is docked (out of its strip, back from hidden).</summary>
        private void ShowPanel(int tab)
        {
            Tabs.SelectedIndex = tab;
            if (_dock != null && (_dock.PlaceOf("properties") == DockPlace.Hidden || _dock.IsMinimized(_dock.PlaceOf("properties")) || _dock.Collapsed))
                _dock.SetVisible("properties", true);
        }
    }
}
