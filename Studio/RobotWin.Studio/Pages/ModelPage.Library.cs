using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [model-kutuphane] What the Part page adds: ready shapes, solids made from a profile, and the robot parts by kind
    /// (bodies and board plates, brackets and fasteners, motion, power). One list, shown two ways: in the Add panel the
    /// toolbar's + and Shift+A open over the view (the page opens without a library column), and in the Library panel
    /// for whoever keeps it open. Each row is a small picture of what it adds and its name; held under the pointer a
    /// moment, a preview shows it large with what it is, its material and how many measures it takes. Groups start folded;
    /// a search opens what it finds; a click adds at the view's centre, a drag onto the view where it is dropped.
    /// </summary>
    public partial class ModelPage
    {
        private static readonly Dictionary<string, BitmapSource?> LibraryPictures = new Dictionary<string, BitmapSource?>();

        /// <summary>The groups opened this session (they start folded).</summary>
        private static readonly HashSet<string> LibraryOpen = new HashSet<string>(StringComparer.Ordinal);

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

        /// <summary>The groups in order: their key, their title.</summary>
        private static readonly (string Key, string Title)[] LibraryGroups =
        {
            ("shapes", "Şekiller"), ("profiles", "Profilden"), ("chassis", "Gövde ve plakalar"), ("mount", "Braket ve bağlantı"),
            ("motion", "Hareket aktarımı"), ("power", "Güç"),
        };

        /// <summary>One thing the library adds: its key, group, name and the lines its preview shows, how its picture is
        /// built, and how it is added (at a point on the floor when dropped there, at the view's centre when clicked).</summary>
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
                items.Add(new LibraryItem("t:" + tp.Id, tp.Category, name, tip, () => RobotParts.Build(RobotParts.CreateSpec(tp.Id)), ModelGeometry.ParseColor(tp.Color, Colors.Gray), 64,
                    at => AddPart(tp.Id, at), tp.Material, new[] { name, tp.Description, tp.Material }));
            }

            return items;
        }

        /// <summary>The Library panel's list, as the Add panel shows it.</summary>
        private void BuildLibrary() => FillLibrary(Library, _libraryQuery, BuildLibrary, null);

        /// <summary>
        /// Fills <paramref name="host"/> with the groups and their rows for <paramref name="query"/>: the recent ones on top
        /// when there is no search, each group folded until opened (a search opens what it finds). <paramref name="refill"/>
        /// draws it again (a group opened); <paramref name="added"/> runs after an item is added (the Add panel closes).
        /// </summary>
        private void FillLibrary(Panel host, string query, Action refill, Action? added)
        {
            host.Children.Clear();
            var items = LibraryItems();
            string q = query.Trim();
            bool Match(LibraryItem i) => q.Length == 0 || i.Words.Any(w => Shell.Lang.T(w).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 || w.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0);
            int shown = 0;
            if (q.Length == 0 && LibraryRecent.Count > 0)
            {
                var recent = LibraryRecent.Select(k => items.FirstOrDefault(i => i.Key == k)).Where(i => i != null).Select(i => i!).ToList();
                LibraryGroup(host, "recent", "Son kullanılanlar", recent, true, refill, added);
            }

            foreach (var (group, title) in LibraryGroups)
                shown += LibraryGroup(host, group, title, items.Where(i => i.Group == group && Match(i)).ToList(), q.Length > 0 || LibraryOpen.Contains(group), refill, added);

            if (shown == 0)
                host.Children.Add(new TextBlock { Text = Shell.Lang.T("Eşleşen şekil ya da parça yok"), Foreground = Res("B.TextMuted"), Margin = new Thickness(2, 10, 0, 0) });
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
        /// [model-kutuphane] A row dropped on the viewport: the part is added where the floor is under the pointer, on the grid.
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
            else if (e.Key == Key.Enter && FirstRow(Library) is { } first)
            {
                first.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                e.Handled = true;
            }
        }

        private static Button? FirstRow(Panel panel) => panel.Children.OfType<Button>().FirstOrDefault(b => b.Tag is LibraryItem);

        /// <summary>A folding group: its header (a chevron, the name and how many) and, opened, its rows.</summary>
        private int LibraryGroup(Panel host, string key, string title, List<LibraryItem> found, bool open, Action refill, Action? added)
        {
            if (found.Count == 0) return 0;
            var header = new Button { Style = (Style)FindResource("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(2, 3, 2, 3), Margin = new Thickness(0, 2, 0, 2), Focusable = true };
            var row = new DockPanel();
            row.Children.Add(new Icon { Data = Icon(open ? "I.ChevronDown" : "I.Chevron"), Size = 12, Foreground = Res("B.TextMuted"), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            var n = new TextBlock { Text = found.Count.ToString(System.Globalization.CultureInfo.CurrentCulture), Foreground = Res("B.TextMuted"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(n, Dock.Right);
            row.Children.Add(n);
            row.Children.Add(new TextBlock { Text = Shell.Lang.T(title), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("B.Text"), VerticalAlignment = VerticalAlignment.Center });
            header.Content = row;
            header.Click += (_, _) =>
            {
                if (!LibraryOpen.Remove(key)) LibraryOpen.Add(key);
                refill();
            };
            host.Children.Add(header);
            if (!open) return found.Count;
            foreach (var item in found) host.Children.Add(LibraryRow(item, added));
            return found.Count;
        }

        /// <summary>
        /// A row: a small picture of what it adds (drawn when the page is idle, kept for the session) and its name; held under
        /// the pointer half a second, the preview: the picture large, the name, what it is. A click adds it at the view's
        /// centre, a drag onto the viewport where it is dropped.
        /// </summary>
        private Button LibraryRow(LibraryItem item, Action? added)
        {
            string key = item.Key;
            var image = new Image { Width = 22, Height = 22, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var line = new DockPanel();
            line.Children.Add(image);
            if (item.Note != null)
            {
                var note = new TextBlock { Text = Shell.Lang.T(item.Note), FontSize = 12, Foreground = Res("B.TextMuted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                DockPanel.SetDock(note, Dock.Right);
                line.Children.Add(note);
            }

            line.Children.Add(new TextBlock { Text = Shell.Lang.T(item.Name), FontSize = 12, Foreground = Res("B.Text"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var b = new Button
            {
                Content = line, Tag = item, Style = (Style)FindResource("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(18, 2, 6, 2), Margin = new Thickness(0, 0, 0, 1), MinHeight = 28
            };

            // the preview: built when first shown, after the pointer has rested on the row
            var big = new Image { Width = 160, Height = 120, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 8) };
            var preview = new StackPanel { Width = 220 };
            preview.Children.Add(big);
            preview.Children.Add(new TextBlock { Text = Shell.Lang.T(item.Name), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            preview.Children.Add(new TextBlock { Text = item.Tip, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Res("B.TextSecondary") });
            b.ToolTip = new ToolTip { Content = preview, Placement = PlacementMode.Right, HorizontalOffset = 8 };
            ToolTipService.SetInitialShowDelay(b, 500);
            ToolTipService.SetShowDuration(b, 20000);

            b.Click += (_, _) =>
            {
                AddFromLibrary(item, null);
                added?.Invoke();
            };
            Point? down = null;
            b.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(b);
            b.PreviewMouseMove += (_, e) =>
            {
                if (down is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
                var now = e.GetPosition(b);
                if (Math.Abs(now.X - d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                down = null;
                added?.Invoke();   // the Add panel steps aside for the drop
                DragDrop.DoDragDrop(b, new DataObject(LibraryFormat, key), DragDropEffects.Copy);
            };
            b.PreviewMouseLeftButtonUp += (_, _) => down = null;
            void Show(BitmapSource? bmp)
            {
                image.Source = bmp;
                big.Source = bmp;
            }

            if (LibraryPictures.TryGetValue(key, out var cached)) Show(cached);
            else if (Shell.Unattended.Active)
            {
                LibraryPictures[key] = LibraryPicture.Draw(item.Mesh, item.Color);   // a picture is taken at once, not when idle
                Show(LibraryPictures[key]);
            }
            else
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!LibraryPictures.TryGetValue(key, out var bmp))
                    {
                        bmp = LibraryPicture.Draw(item.Mesh, item.Color);
                        LibraryPictures[key] = bmp;
                    }

                    Show(bmp);
                }), DispatcherPriority.ApplicationIdle);
            return b;
        }

        // ------------------------------------------------------------------ the Add panel

        private Popup? _addPanel;

        /// <summary>
        /// [model-kutuphane] The + button's and Shift+A's Add panel over the view: a search box, the library's groups
        /// (folded; a search opens them) with their previews, then reference geometry and an import. Typing searches at once,
        /// Enter adds the first match, Esc closes.
        /// </summary>
        private void ShowAddPanel(UIElement? target)
        {
            if (_addPanel is { IsOpen: true })
            {
                _addPanel.IsOpen = false;
                return;
            }

            var search = new TextBox { Margin = new Thickness(10, 10, 10, 6), Tag = Shell.Lang.T("Şekil ya da parça ara"), Padding = new Thickness(6, 4, 6, 4) };
            var list = new StackPanel { Margin = new Thickness(6, 0, 6, 6) };
            var popup = new Popup { StaysOpen = false, AllowsTransparency = true, PlacementTarget = target ?? (UIElement)_vp, Placement = target != null ? PlacementMode.Bottom : PlacementMode.MousePoint };
            void Refill() => FillLibrary(list, search.Text, Refill, () => popup.IsOpen = false);

            // what is not a library item: SolidWorks' reference geometry, and a mesh from a file
            var extra = new StackPanel { Margin = new Thickness(6, 0, 6, 8) };
            extra.Children.Add(new Separator { Margin = new Thickness(4, 2, 4, 4) });
            void Extra(string text, Action act)
            {
                var b = new Button { Content = Shell.Lang.T(text), Style = (Style)FindResource("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 3, 6, 3), FontSize = 12 };
                b.Click += (_, _) =>
                {
                    popup.IsOpen = false;
                    act();
                };
                extra.Children.Add(b);
            }

            Extra("Referans düzlem", () => _ed.AddReference(ReferenceKind.Plane, DropPoint()));
            Extra("Referans eksen", () => _ed.AddReference(ReferenceKind.Axis, DropPoint()));
            Extra("Referans nokta", () => _ed.AddReference(ReferenceKind.Point, DropPoint()));
            Extra("STL / OBJ / PLY içe aktar…", () => OnImport(this, new RoutedEventArgs()));

            search.TextChanged += (_, _) => Refill();
            search.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    popup.IsOpen = false;
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && FirstRow(list) is { } first)
                {
                    first.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    e.Handled = true;
                }
            };
            Refill();
            var body = new StackPanel();
            body.Children.Add(list);
            body.Children.Add(extra);
            var root = new DockPanel { Width = 300 };
            DockPanel.SetDock(search, Dock.Top);
            root.Children.Add(search);
            root.Children.Add(new ScrollViewer { Content = body, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var frame = new Border { Child = root, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
            frame.SetResourceReference(Border.BackgroundProperty, "B.Raised");
            frame.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            popup.Child = frame;
            popup.Opened += (_, _) => Keyboard.Focus(search);
            _addPanel = popup;
            popup.IsOpen = true;
        }
    }
}
