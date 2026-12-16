using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [d10-2] A mesh file whose format carries no unit (STL, OBJ, PLY) is imported in the unit asked for: a small window
    /// shows the size in each unit, suggests the one that gives a plausible size (an OBJ exported in millimetres read as
    /// metres is a 50 m part), and warns when the size is still unusual. STEP, IGES (Open CASCADE converts their unit) and
    /// COLLADA (its own unit) load as they are.
    /// </summary>
    public static class MeshImportUnits
    {
        private static readonly (MeshUnits Unit, string Name)[] Units =
        {
            (MeshUnits.Millimeter, "mm"), (MeshUnits.Centimeter, "cm"), (MeshUnits.Meter, "m"), (MeshUnits.Inch, "inç")
        };

        /// <summary>Whether the file's format says its own unit (nothing to ask).</summary>
        public static bool CarriesUnit(string path) =>
            PartModelFiles.IsCad(path) || path.EndsWith(".dae", StringComparison.OrdinalIgnoreCase);

        private static bool Unusual(double largestMetres) => MeshUnitGuess.Unusual(largestMetres);

        /// <summary>Loads the mesh in the unit the user picks (asked when the format has none); null when cancelled.</summary>
        public static MeshModel? Load(Window? owner, string path)
        {
            if (CarriesUnit(path)) return PartModelFiles.IsCad(path) ? PartModelFiles.LoadMesh(path) : MeshModel.Load(path);
            if (MeshModel.UnitNamedBy(path) is { } named) return MeshModel.Load(path, new MeshLoadOptions { Units = named });   // [ag-birim] the file says it
            var raw = MeshModel.Load(path, new MeshLoadOptions { Units = MeshUnits.Meter });   // the file's numbers as they are
            var unit = Pick(owner, path, raw);
            if (unit == null) return null;
            return MeshModel.Load(path, new MeshLoadOptions { Units = unit.Value });
        }

        /// <summary>[agir-parca] As <see cref="Load"/>, read off the window's thread; <paramref name="known"/>: the unit already given for the files before.</summary>
        public static async System.Threading.Tasks.Task<(MeshModel? Mesh, MeshUnits? Unit)> LoadAsync(Window? owner, string path, MeshUnits? known = null)
        {
            if (CarriesUnit(path)) return (await System.Threading.Tasks.Task.Run(() => PartModelFiles.IsCad(path) ? PartModelFiles.LoadMesh(path) : MeshModel.Load(path)), null);
            var (raw, unit) = await System.Threading.Tasks.Task.Run(() =>
                MeshModel.UnitNamedBy(path) is { } named ? (null, named) : known is { } given ? ((MeshModel?)null, given) : (MeshModel.Load(path, new MeshLoadOptions { Units = MeshUnits.Meter }), MeshUnits.Meter));
            MeshUnits? asked = null;
            if (raw != null)
            {
                asked = Pick(owner, path, raw);
                if (asked == null) return (null, null);
                unit = asked.Value;
            }

            return (await System.Threading.Tasks.Task.Run(() => MeshModel.Load(path, new MeshLoadOptions { Units = unit })), asked);
        }

        private static MeshUnits? Pick(Window? owner, string path, MeshModel raw)
        {
            var size = raw.Bounds.Size;
            double largest = Math.Max(size.X, Math.Max(size.Y, size.Z));
            var formatDefault = path.EndsWith(".stl", StringComparison.OrdinalIgnoreCase) ? MeshUnits.Millimeter : MeshUnits.Meter;
            return Ask(owner, Path.GetFileName(path), size.X, size.Y, size.Z, MeshUnitGuess.Suggest(largest, formatDefault));
        }

        private static string Mm(double metres) =>
            metres >= 1 ? (metres).ToString("0.###", CultureInfo.InvariantCulture) + " m" : (metres * 1000).ToString(metres * 1000 >= 10 ? "0.#" : "0.###", CultureInfo.InvariantCulture) + " mm";

        private static MeshUnits? Ask(Window? owner, string file, double x, double y, double z, MeshUnits suggested)
        {
            MeshUnits? result = null;
            var window = new Window
            {
                Owner = owner,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false
            };
            var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 18), Width = 380 };
            panel.Children.Add(new TextBlock { Text = Lang.T("Modelin birimi"), Style = (Style)Application.Current.FindResource("Text.Title"), FontSize = 17 });
            panel.Children.Add(new TextBlock
            {
                Text = string.Format(CultureInfo.CurrentCulture, Lang.T("{0}: bu dosya biçimi birim taşımaz. Dosyadaki sayılar hangi birimde?"), file),
                Style = (Style)Application.Current.FindResource("Text.Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 12)
            });
            var combo = new ComboBox { Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var (u, name) in Units) combo.Items.Add(new ComboBoxItem { Content = Lang.T(name), Tag = u });
            combo.SelectedIndex = Array.FindIndex(Units, u => u.Unit == suggested);
            panel.Children.Add(combo);
            var size = new TextBlock { Margin = new Thickness(0, 10, 0, 0), Style = (Style)Application.Current.FindResource("Text.Body"), TextWrapping = TextWrapping.Wrap };
            var warn = new TextBlock { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            warn.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
            panel.Children.Add(size);
            panel.Children.Add(warn);
            void Show()
            {
                var u = combo.SelectedItem is ComboBoxItem { Tag: MeshUnits mu } ? mu : MeshUnits.Millimeter;
                double k = u.ToMetres();
                size.Text = Lang.T("Boyut") + ": " + Mm(x * k) + " × " + Mm(y * k) + " × " + Mm(z * k);
                double largest = Math.Max(x, Math.Max(y, z)) * k;
                warn.Text = Unusual(largest)
                    ? Lang.T(largest < 0.001 ? "Bu birimle bir milimetreden küçük: birimi denetleyin." : "Bu birimle 20 metreden büyük: birimi denetleyin.")
                    : string.Empty;
                warn.Visibility = warn.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            combo.SelectionChanged += (_, _) => Show();
            Show();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var ok = new Button { Content = Lang.T("İçe aktar"), MinWidth = 90, IsDefault = true, Style = (Style)Application.Current.FindResource("Btn.Primary") };
            var cancel = new Button { Content = Lang.T("İptal"), MinWidth = 90, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            ok.Click += (_, _) =>
            {
                result = combo.SelectedItem is ComboBoxItem { Tag: MeshUnits mu } ? mu : suggested;
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            var card = new Border
            {
                Margin = new Thickness(20),
                Background = (Brush)Application.Current.FindResource("B.Overlay"),
                BorderBrush = (Brush)Application.Current.FindResource("B.BorderStrong"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Child = panel
            };
            card.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) window.DragMove();
            };
            window.Content = card;
            if (owner == null || App.SnapshotPath != null)
            {
                // a script or a snapshot: the suggestion, without a window
                return suggested;
            }

            window.ShowDialog();
            return result;
        }
    }
}
