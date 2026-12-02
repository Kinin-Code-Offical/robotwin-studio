using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [model-kutuphane] The Part page's library, as CAD libraries are laid out (a content library's search over its groups, a
    /// shape panel's tiles of the shape itself): a search box; three groups that fold — ready shapes, solids made from a
    /// profile (they need a sketch or take a default one) and robot parts; each tile a picture of its own geometry at its
    /// default size, drawn here from the mesh it adds, and its whole name. What a tile is (a part's description, its material
    /// and how many parameters it takes) is in its tooltip, not in the panel.
    /// </summary>
    public partial class ModelPage
    {
        private static readonly Dictionary<string, BitmapSource?> LibraryPictures = new Dictionary<string, BitmapSource?>();
        private static readonly HashSet<string> LibraryFolded = new HashSet<string>(StringComparer.Ordinal);
        private string _libraryQuery = string.Empty;

        private static readonly (PrimitiveKind Kind, string Tip)[] LibraryShapes =
        {
            (PrimitiveKind.Box, "Dikdörtgen kutu: en, boy, yükseklik, köşe yuvarlatma"),
            (PrimitiveKind.Cylinder, "Silindir: çap ve yükseklik"),
            (PrimitiveKind.Cone, "Koni ya da kesik koni"),
            (PrimitiveKind.Sphere, "Küre"),
            (PrimitiveKind.Torus, "Simit (halka)"),
            (PrimitiveKind.Tube, "Boru: dış ve iç çap"),
            (PrimitiveKind.Wedge, "Kama"),
            (PrimitiveKind.Plate, "Delikli plaka: delik ızgaralı montaj plakası"),
            (PrimitiveKind.Helix, "Helis (yay): bir kesit bir eksen çevresinde sarılır"),
        };

        private static readonly (PrimitiveKind Kind, string Tip)[] LibraryProfiles =
        {
            (PrimitiveKind.Extrude, "Profil: bir eskiz kalınlık kazanır (ekstrüzyon)"),
            (PrimitiveKind.Revolve, "Döner gövde: bir eskiz bir eksen çevresinde döner"),
            (PrimitiveKind.Loft, "Geçiş (loft): iki ya da daha çok kesit arasında"),
            (PrimitiveKind.Sweep, "Süpürme (sweep): bir kesit bir yol boyunca"),
            (PrimitiveKind.Wrap, "Sarma (wrap): bir eskiz bir yüzeye sarılır"),
            (PrimitiveKind.Boundary, "Sınır ile katı: kapalı sınır eğrilerinden yüzey"),
        };

        /// <summary>One thing the library adds: its tile's key, name and tooltip, how its picture is built, and how it is added
        /// (at a point on the floor when dropped there, at the view's centre when clicked).</summary>
        private sealed record LibraryItem(string Key, string Group, string Name, string Tip, Func<PolyMesh> Mesh, Color Color, double Height, Action<Vec3?> Add, string? Note, string[] Words);

        /// <summary>[model-kutuphane] What was added last (newest first, at most six), for this session.</summary>
        private static readonly List<string> LibraryRecent = new List<string>();

        private List<LibraryItem> LibraryItems()
        {
            var items = new List<LibraryItem>();
            foreach (var (kind, tip) in LibraryShapes)
                items.Add(new LibraryItem("p:" + kind, "shapes", PrimitiveSchema.Name(kind), Shell.Lang.T(tip), () => PrimitiveBuilder.Build(PrimitiveSchema.Create(kind)), ShapeColor, 46,
                    at => _ed.AddPrimitive(kind, at ?? DropPoint()), null, new[] { PrimitiveSchema.Name(kind), tip }));
            foreach (var (kind, tip) in LibraryProfiles)
                items.Add(new LibraryItem("p:" + kind, "profiles", PrimitiveSchema.Name(kind), Shell.Lang.T(tip) + "\n" + Shell.Lang.T("örnek bir eskizle eklenir, Özellikler panelinde değiştirilir"),
                    () => PrimitiveBuilder.Build(PrimitiveSchema.Create(kind)), ShapeColor, 46, at => _ed.AddPrimitive(kind, at ?? DropPoint()), null, new[] { PrimitiveSchema.Name(kind), tip }));
            foreach (var part in RobotParts.All.Where(x => x.Id != "enclosure-lid"))
            {
                var tp = part;
                string name = tp.Id == "enclosure" ? "Muhafaza kutusu + kapak" : tp.Name;
                string tip = Shell.Lang.T(tp.Description) + "\n" + Shell.Lang.T(tp.Material) + " · " + Shell.Lang.T($"{tp.Params.Count} parametre") +
                             " · " + Shell.Lang.T("ölçüleri Özellikler panelinde; Tab ile düzenlenebilir ağa döner");
                items.Add(new LibraryItem("t:" + tp.Id, "parts", name, tip, () => RobotParts.Build(RobotParts.CreateSpec(tp.Id)), ModelGeometry.ParseColor(tp.Color, Colors.Gray), 64,
                    at => AddPart(tp.Id, at), tp.Material, new[] { name, tp.Description, tp.Material }));
            }

            return items;
        }

        private void BuildLibrary()
        {
            Library.Children.Clear();
            var items = LibraryItems();
            string q = _libraryQuery.Trim();
            bool Match(LibraryItem i) => q.Length == 0 || i.Words.Any(w => Shell.Lang.T(w).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 || w.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0);
            int shown = 0;
            if (q.Length == 0 && LibraryRecent.Count > 0)
            {
                var recent = LibraryRecent.Select(k => items.FirstOrDefault(i => i.Key == k)).Where(i => i != null).Select(i => i!).ToList();
                LibraryGroup("recent", "Son kullanılanlar", recent.Count, 3, recent.Select(i => LibraryTile(i, 40)));
            }

            foreach (var (group, title, columns) in new[] { ("shapes", "Şekiller", 3), ("profiles", "Profilden", 3), ("parts", "Robot parçaları", 2) })
            {
                var found = items.Where(i => i.Group == group && Match(i)).ToList();
                shown += LibraryGroup(group, title, found.Count, columns, found.Select(i => LibraryTile(i, i.Height)));
            }

            if (shown == 0)
                Library.Children.Add(new TextBlock { Text = "Eşleşen şekil ya da parça yok", Foreground = Res("B.TextMuted"), Margin = new Thickness(2, 10, 0, 0) });
        }

        /// <summary>Adds a library item (at a floor point when dropped) and remembers it among the recent ones.</summary>
        private void AddFromLibrary(LibraryItem item, Vec3? at)
        {
            item.Add(at);
            LibraryRecent.Remove(item.Key);
            LibraryRecent.Insert(0, item.Key);
            if (LibraryRecent.Count > 6) LibraryRecent.RemoveAt(LibraryRecent.Count - 1);
            if (_libraryQuery.Trim().Length == 0) Dispatcher.BeginInvoke(new Action(BuildLibrary), DispatcherPriority.Background);
        }

        /// <summary>
        /// [model-kutuphane] A tile dropped on the viewport: the part is added where the floor is under the pointer, on the grid.
        /// </summary>
        private void HookLibraryDrop()
        {
            _vp.AllowDrop = true;
            _vp.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(LibraryFormat) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            _vp.Drop += (_, e) =>
            {
                if (e.Data.GetData(LibraryFormat) is not string key || LibraryItems().FirstOrDefault(i => i.Key == key) is not { } item) return;
                Vec3? at = _vp.Cam.OnPlane(e.GetPosition(_vp), Vec3.Zero, Vec3.UnitZ);
                if (at is { } p)
                {
                    double g = Math.Max(1, _ed.Doc.GridMm);
                    at = new Vec3(Math.Round(p.X / g) * g, Math.Round(p.Y / g) * g, 0);
                }

                AddFromLibrary(item, at);
                e.Handled = true;
            };
        }

        private const string LibraryFormat = "RobotWin.ModelLibrary";

        private static readonly Color ShapeColor = LibraryPicture.ShapeColor;

        private void OnLibrarySearch(object sender, TextChangedEventArgs e)
        {
            _libraryQuery = LibrarySearch.Text;
            BuildLibrary();
        }

        private void OnLibrarySearchKey(object sender, KeyEventArgs e)
        {
            // Esc clears the search; Enter adds the first thing it found
            if (e.Key == Key.Escape && LibrarySearch.Text.Length > 0)
            {
                LibrarySearch.Text = string.Empty;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && FirstTile(Library) is { } first)
            {
                first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                e.Handled = true;
            }
        }

        private static Button? FirstTile(Panel panel) =>
            panel.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().SelectMany(g => g.Children.OfType<Button>()).FirstOrDefault();

        /// <summary>A folding group: its header (a chevron, the name and how many it shows) and its tiles in a grid.</summary>
        private int LibraryGroup(string key, string title, int count, int columns, IEnumerable<FrameworkElement> tiles)
        {
            if (count == 0) return 0;
            bool folded = LibraryFolded.Contains(key) && _libraryQuery.Trim().Length == 0;   // a search shows what it finds
            var header = new Button { Style = (Style)FindResource("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(2, 3, 2, 3), Margin = new Thickness(0, 4, 0, 4), Focusable = true };
            var row = new DockPanel();
            row.Children.Add(new Icon { Data = Icon(folded ? "I.Chevron" : "I.ChevronDown"), Size = 12, Foreground = Res("B.TextMuted"), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            var n = new TextBlock { Text = count.ToString(System.Globalization.CultureInfo.CurrentCulture), Foreground = Res("B.TextMuted"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(n, Dock.Right);
            row.Children.Add(n);
            row.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("B.Text"), VerticalAlignment = VerticalAlignment.Center });
            header.Content = row;
            header.Click += (_, _) =>
            {
                if (!LibraryFolded.Remove(key)) LibraryFolded.Add(key);
                BuildLibrary();
            };
            Library.Children.Add(header);
            if (folded) return count;
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, Margin = new Thickness(0, 0, -6, 6) };
            foreach (var t in tiles) grid.Children.Add(t);
            Library.Children.Add(grid);
            return count;
        }

        /// <summary>
        /// A tile: the picture of what it adds (drawn when the page is idle, kept for the session) and its whole name; a click
        /// adds it at the view's centre, a drag onto the viewport where it is dropped.
        /// </summary>
        private FrameworkElement LibraryTile(LibraryItem item, double pictureHeight)
        {
            string key = item.Key, name = item.Name, tip = item.Tip;
            var mesh = item.Mesh;
            var color = item.Color;
            string? note = item.Note;
            var image = new Image { Height = pictureHeight, Stretch = Stretch.Uniform, Margin = new Thickness(0, 2, 0, 4) };
            var stack = new StackPanel();
            stack.Children.Add(image);
            stack.Children.Add(new TextBlock { Text = name, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Res("B.Text"), MaxHeight = 34 });
            if (note != null)
                stack.Children.Add(new TextBlock { Text = note, FontSize = 12, TextAlignment = TextAlignment.Center, Foreground = Res("B.TextMuted"), Margin = new Thickness(0, 1, 0, 0) });
            var b = new Button
            {
                Content = stack, Padding = new Thickness(4, 4, 4, 6), Margin = new Thickness(0, 0, 6, 6), VerticalContentAlignment = VerticalAlignment.Top,
                ToolTip = Shell.Lang.T(name) + "\n" + tip
            };
            b.Click += (_, _) => AddFromLibrary(item, null);
            Point? down = null;
            b.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(b);
            b.PreviewMouseMove += (_, e) =>
            {
                if (down is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
                var now = e.GetPosition(b);
                if (Math.Abs(now.X - d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                down = null;
                DragDrop.DoDragDrop(b, new DataObject(LibraryFormat, key), DragDropEffects.Copy);
            };
            b.PreviewMouseLeftButtonUp += (_, _) => down = null;
            if (LibraryPictures.TryGetValue(key, out var cached)) image.Source = cached;
            else
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!LibraryPictures.TryGetValue(key, out var bmp))
                    {
                        bmp = LibraryPicture.Draw(mesh, color);
                        LibraryPictures[key] = bmp;
                    }

                    image.Source = bmp;
                }), DispatcherPriority.ApplicationIdle);
            return b;
        }
    }
}
