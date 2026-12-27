using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [hmi-designer] The operator panel's designer, laid out as HMI editors are: the palette on the left in sections
    /// (indicators, controls, alarms, general), the panel on a grid in the middle (drag an element in, drag it about, pull
    /// a corner to size it; arrows nudge), the selected element's properties on the right (label, PLC and variable, range
    /// and unit, a trend's series and window, a motor's start / stop / running / fault variables, place and size), and the
    /// alarms in their own tab (variable, level, condition, threshold, text). [b50-kucuk-duzenleyiciler] Several are picked
    /// with Ctrl or a frame: they move, line up, spread evenly, go over or under the others and to another screen together;
    /// the right-click menu and the common keys are <see cref="EditCommands"/>. Every change is one undoable edit of the world.
    /// </summary>
    internal sealed class HmiDesigner : Window
    {
        private WorldDocument _world;
        private readonly Action<string, Action> _edit;
        private readonly Action<bool> _steps;
        private readonly Canvas _canvas = new Canvas { ClipToBounds = true };
        private readonly Border _paper = new Border();
        private readonly ScaleTransform _zoom = new ScaleTransform(1, 1);
        private readonly StackPanel _props = new StackPanel();
        private readonly StackPanel _alarms = new StackPanel();
        private readonly Rectangle _outline = new Rectangle { StrokeThickness = 1.5, IsHitTestVisible = false };
        private readonly Rectangle[] _handles = Enumerable.Range(0, 4).Select(_ => new Rectangle { Width = 9, Height = 9, StrokeThickness = 1, IsHitTestVisible = false }).ToArray();
        private readonly Dictionary<HmiWidget, FrameworkElement> _items = new Dictionary<HmiWidget, FrameworkElement>();
        private HmiWidget? _selected;   // the one picked last
        private readonly List<HmiWidget> _picked = new List<HmiWidget>();   // all that are picked, that one among them
        private readonly List<Rectangle> _marks = new List<Rectangle>();   // the outlines when they are several
        private readonly Rectangle _frame = new Rectangle { StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private List<HmiWidget>? _framing;   // what was picked before the frame being drawn
        private Point _pasteAt;
        private const string ClipFormat = "RobotWin.Hmi";
        internal EditCommands Commands { get; }
        private string _screen = string.Empty;   // [hmi-screens] the screen being designed ("": the first)
        private readonly StackPanel _screens = new StackPanel();

        // a drag on the panel: moving the selection, or one of its corners (0 top-left, 1 top-right, 2 bottom-right, 3 bottom-left)
        private int _corner = -1;
        private bool _moving, _moved;
        private Point _from;
        private Rect _start;
        private readonly Dictionary<HmiWidget, Rect> _starts = new Dictionary<HmiWidget, Rect>();
        private bool _toggled;

        private HmiPanelSettings Panel => _world.HmiPanel ?? new HmiPanelSettings();

        private List<HmiWidget> Widgets => _world.Hmi ?? new List<HmiWidget>();

        /// <summary>The screen being designed, by name (the first when none is picked or it is gone).</summary>
        private string Screen => Panel.ScreenNames.Contains(_screen) ? _screen : Panel.ScreenNames[0];

        /// <summary>The widgets on the screen being designed.</summary>
        private List<HmiWidget> OnScreen => Widgets.Where(w => Panel.ScreenOf(w) == Screen).ToList();

        private List<WorldObject> Plcs => _world.Objects.Where(o => o.PartId == CellParts.PlcId).ToList();

        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        /// <param name="steps">[hmi-geri-al] The world's own undo (false) and redo (true): every change here is a step of it.</param>
        public HmiDesigner(Window? owner, WorldDocument world, Action<string, Action> edit, Action<bool> steps)
        {
            _world = world;
            _edit = edit;
            _steps = steps;
            Owner = owner;
            Title = Lang.T("HMI tasarımcısı");
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 1360;
            Height = 860;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Shell.WindowPlace.Keep(this, "hmi");
            ShowInTaskbar = false;
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(ForegroundProperty, "B.Text");
            _outline.Stroke = R<Brush>("B.Accent");
            _frame.Stroke = R<Brush>("B.Accent");
            Commands = new EditCommands
            {
                Any = () => _picked.Count > 0,
                Copy = () => EditClipboard.Put(ClipFormat, System.Text.Json.JsonSerializer.Serialize(InOrder())),
                Paste = Paste,
                CanPaste = () => EditClipboard.Has(ClipFormat),
                Duplicate = () => Put(InOrder(), Screen, _picked.Min(w => w.X) + 16, _picked.Min(w => w.Y) + 16, "çoğaltıldı"),
                Delete = Remove,
                SelectAll = () => Pick(OnScreen),
                Own = OwnItems
            };
            foreach (var h in _handles)
            {
                h.Fill = R<Brush>("B.Surface");
                h.Stroke = R<Brush>("B.Accent");
            }

            var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            root.Children.Add(Head());
            var palette = new ScrollViewer { Content = Palette(), Width = 196, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(palette, Dock.Left);
            root.Children.Add(palette);
            var props = new ScrollViewer { Content = _props, Width = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(props, Dock.Right);
            root.Children.Add(props);

            _paper.Child = _canvas;
            _paper.LayoutTransform = _zoom;
            _paper.Background = R<Brush>("B.Base");
            _paper.BorderBrush = R<Brush>("B.BorderStrong");
            _paper.BorderThickness = new Thickness(1);
            _paper.HorizontalAlignment = HorizontalAlignment.Left;
            _paper.VerticalAlignment = VerticalAlignment.Top;
            _paper.Margin = new Thickness(16);
            var stage = new ScrollViewer
            {
                Content = _paper, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = R<Brush>("B.Canvas"), Focusable = true,
            };
            _canvas.AllowDrop = true;
            _canvas.Drop += OnDrop;
            _canvas.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent("rw-hmi-kind") ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            _canvas.MouseLeftButtonDown += OnDown;
            _canvas.MouseMove += OnMove;
            _canvas.MouseLeftButtonUp += OnUp;
            _canvas.MouseRightButtonUp += (_, e) =>
            {
                _pasteAt = e.GetPosition(_canvas);
                var under = OnScreen.LastOrDefault(w => Bounds(w).Contains(_pasteAt));
                if (under == null) Pick(Array.Empty<HmiWidget>());
                else if (!_picked.Contains(under)) Pick(new[] { under });
                Focus();
                Commands.Open(_canvas);
                e.Handled = true;
            };
            var tabs = new TabControl();
            tabs.Items.Add(new TabItem { Header = Lang.T("Panel"), Content = stage });
            tabs.Items.Add(new TabItem { Header = Lang.T("Alarmlar"), Content = new ScrollViewer { Content = _alarms, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12) } });
            root.Children.Add(tabs);
            PreviewKeyDown += OnKey;

            Content = new Border
            {
                Margin = new Thickness(20), Background = R<Brush>("B.Overlay"), BorderBrush = R<Brush>("B.BorderStrong"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Child = root,
            };
            SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "B.Text");

            if (_world.Hmi is { Count: > 0 } list && list.Any(w => w.Width <= 0 || w.Height <= 0))
                _edit("HMI paneli yerleştirildi", () => HmiLayout.Place(list, Panel));   // a panel made before the designer
            Rebuild();
            BuildAlarms();
        }

        // ---------------------------------------------------------------- head: title, screen, grid, zoom

        private UIElement Head()
        {
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            head.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Control) DragMove();
            };
            var close = new Button { Content = Lang.T("Kapat"), Style = R<Style>("Btn.Ghost"), MinWidth = 90, IsCancel = true };
            close.Click += (_, _) => Close();
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(new TextBlock { Text = Lang.T("HMI tasarımcısı"), Style = R<Style>("Text.Title"), FontSize = 18, Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center });
            var p = Panel;
            var sizes = HmiPanelSettings.Presets.Select(s => (s.W, s.H)).ToList();
            if (!sizes.Contains((p.Width, p.Height))) sizes.Insert(0, (p.Width, p.Height));
            var screen = Combo(sizes, (p.Width, p.Height), s =>
            {
                _edit($"HMI paneli {s.Item1:0} × {s.Item2:0}", () =>
                {
                    var panel = _world.HmiPanel ??= new HmiPanelSettings();
                    panel.Width = s.Item1;
                    panel.Height = s.Item2;
                });
                Rebuild();
            }, s => string.Format(CultureInfo.CurrentCulture, "{0:0} × {1:0}", s.Item1, s.Item2));
            screen.Width = 120;
            screen.ToolTip = null;
            var grid = Combo(new[] { 0.0, 4, 8, 16 }, p.Grid, g =>
            {
                _edit($"HMI ızgarası {g:0}", () => (_world.HmiPanel ??= new HmiPanelSettings()).Grid = g);
                Rebuild();
            },
                g => g <= 0 ? Lang.T("Izgara yok") : Lang.T($"Izgara {g:0} px"));
            grid.Width = 110;
            // the whole screen in view when it opens: 75 % when the middle is narrower than the panel
            double start = Width - 650 >= p.Width ? 1.0 : Width - 650 >= p.Width * 0.75 ? 0.75 : 0.5;
            _zoom.ScaleX = _zoom.ScaleY = start;
            var zoom = Combo(new[] { 0.5, 0.75, 1.0, 1.25, 1.5 }, start, z => _zoom.ScaleX = _zoom.ScaleY = z, z => (z * 100).ToString("0", CultureInfo.CurrentCulture) + " %");
            zoom.Width = 80;
            foreach (var c in new FrameworkElement[] { screen, grid, zoom })
            {
                c.Margin = new Thickness(0, 0, 8, 0);
                bar.Children.Add(c);
            }

            head.Children.Add(bar);
            DockPanel.SetDock(head, Dock.Top);
            return head;
        }

        // ---------------------------------------------------------------- palette

        private UIElement Palette()
        {
            var stack = new StackPanel();
            stack.Children.Add(Overline(Lang.T("Panel ekranları"), 0));
            stack.Children.Add(_screens);   // [hmi-screens] filled by BuildScreens
            foreach (var (section, kinds) in new[]
                     {
                         ("Göstergeler", new[] { HmiWidget.Lamp, HmiWidget.Number, HmiWidget.Bar, HmiWidget.Gauge, HmiWidget.Trend }),
                         ("Kontroller", new[] { HmiWidget.Button, HmiWidget.Switch, HmiWidget.SetPoint, HmiWidget.Motor }),
                         ("Alarm", new[] { HmiWidget.Alarms }),
                         ("Genel", new[] { HmiWidget.Text, HmiWidget.Navigate }),
                     })
            {
                stack.Children.Add(Overline(Lang.T(section), 14));
                var wrap = new WrapPanel();
                foreach (string kind in kinds) wrap.Children.Add(Tile(kind));
                stack.Children.Add(wrap);
            }

            return stack;
        }

        private Button Tile(string kind)
        {
            var content = new StackPanel { Width = 76 };
            content.Children.Add(new Path { Data = Geometry.Parse(Glyph(kind)), Stroke = R<Brush>("B.Text"), StrokeThickness = 1.6, Width = 24, Height = 24, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 4) });
            content.Children.Add(new TextBlock { Text = Lang.T(HmiElements.KindName(kind)), FontSize = TypeScale.Caption, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var tile = new Button { Content = content, Style = R<Style>("Btn.Ghost"), Padding = new Thickness(4, 6, 4, 6), Margin = new Thickness(0, 0, 4, 4), ToolTip = Lang.T(HmiElements.KindName(kind)) };
            Point down = default;
            tile.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(tile);
            tile.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(tile);
                if (Math.Abs(p.X - down.X) + Math.Abs(p.Y - down.Y) < 6) return;
                DragDrop.DoDragDrop(tile, new DataObject("rw-hmi-kind", kind), DragDropEffects.Copy);
            };
            tile.Click += (_, _) => Add(kind, null);
            return tile;
        }

        /// <summary>A flat line glyph per kind for the palette.</summary>
        private static string Glyph(string kind) => kind switch
        {
            HmiWidget.Lamp => "M12,4 A8,8 0 1 1 11.99,4 M12,9 A3,3 0 1 1 11.99,9",
            HmiWidget.Number => "M3,7 L21,7 L21,17 L3,17 Z M7,10 L7,14 M11,10 L14,10 L11,14 L14,14 M17,10 L19,10 L17,12 L19,12 L17,14",
            HmiWidget.Bar => "M3,9 L21,9 L21,15 L3,15 Z M3,12 L14,12",
            HmiWidget.Gauge => "M4,17 A8,8 0 1 1 20,17 M12,12 L16,8",
            HmiWidget.Trend => "M3,4 L3,20 L21,20 M4,16 L9,11 L13,14 L20,6",
            HmiWidget.Button => "M4,7 L20,7 L20,17 L4,17 Z M8,12 L16,12",
            HmiWidget.Switch => "M7,8 L17,8 A4,4 0 0 1 17,16 L7,16 A4,4 0 0 1 7,8 M17,9.5 A2.5,2.5 0 1 1 16.99,9.5",
            HmiWidget.SetPoint => "M3,7 L21,7 L21,17 L3,17 Z M8,10 L8,14 M14,12 L18,12 M16,10 L16,14",
            HmiWidget.Motor => "M12,4 A8,8 0 1 1 11.99,4 M8,15 L8,9 L12,13 L16,9 L16,15",
            HmiWidget.Alarms => "M12,3 L21,19 L3,19 Z M12,9 L12,13 M12,15.5 L12,16.5",
            HmiWidget.Navigate => "M3,7 L21,7 L21,17 L3,17 Z M8,12 L16,12 M13,9 L16,12 L13,15",
            _ => "M5,6 L19,6 M12,6 L12,19",
        };

        // ---------------------------------------------------------------- adding, removing, duplicating

        private void Add(string kind, Point? at)
        {
            if (Plcs.Count == 0 && HmiWidget.Bound(kind))
            {
                MessageText(Lang.T("PLC yok"));
                return;
            }

            var (w, h) = HmiWidget.DefaultSize(kind);
            var widget = new HmiWidget { Kind = kind, Plc = Plcs.FirstOrDefault()?.Id ?? string.Empty, Width = w, Height = h, Screen = Screen == Panel.ScreenNames[0] ? string.Empty : Screen };
            if (kind == HmiWidget.Navigate) widget.Target = Panel.ScreenNames.FirstOrDefault(n => n != Screen) ?? string.Empty;
            if (kind == HmiWidget.Text) widget.Label = Lang.T("Başlık");
            if (at is { } p)
            {
                widget.X = Clamp(HmiLayout.Snap(p.X - w / 2, Panel.Grid), 0, Panel.Width - w);
                widget.Y = Clamp(HmiLayout.Snap(p.Y - h / 2, Panel.Grid), 0, Panel.Height - h);
            }
            else
            {
                widget.Width = widget.Height = 0;
                HmiLayout.Place(OnScreen.Concat(new[] { widget }).ToList(), Panel);
            }

            _edit($"HMI: {HmiElements.KindName(kind)} eklendi", () => (_world.Hmi ??= new List<HmiWidget>()).Add(widget));
            Choose(widget);
            Rebuild();
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData("rw-hmi-kind") is string kind) Add(kind, e.GetPosition(_canvas));
        }

        private void Remove()
        {
            if (_picked.Count == 0) return;
            _edit($"HMI: {What()} kaldırıldı", () => _world.Hmi?.RemoveAll(_picked.Contains));
            if (_world.Hmi is { Count: 0 }) _world.Hmi = null;
            Choose();
            Rebuild();
        }

        /// <summary>What is picked, in the order it is drawn.</summary>
        private List<HmiWidget> InOrder() => Widgets.Where(_picked.Contains).ToList();

        /// <summary>What an edit's name says it was done to: the kind of one, how many of several.</summary>
        private string What() => _picked.Count == 1 ? HmiElements.KindName(_picked[0].Kind) : $"{_picked.Count} öğe";

        /// <summary>Picks these and no other, without drawing (what follows builds the panel again).</summary>
        private void Choose(params HmiWidget[] widgets)
        {
            _picked.Clear();
            _picked.AddRange(widgets);
            _selected = widgets.Length > 0 ? widgets[widgets.Length - 1] : null;
        }

        private void Pick(IEnumerable<HmiWidget> widgets)
        {
            Choose(widgets.ToArray());
            PlaceSelection();
            Properties();
        }

        private void Paste()
        {
            if (EditClipboard.Get(ClipFormat) is not { } text) return;
            List<HmiWidget>? part;
            try
            {
                part = System.Text.Json.JsonSerializer.Deserialize<List<HmiWidget>>(text);
            }
            catch (System.Text.Json.JsonException)
            {
                return;
            }

            if (part is not { Count: > 0 }) return;
            foreach (var w in part.Where(w => HmiWidget.Bound(w.Kind) && Plcs.All(p => p.Id != w.Plc))) w.Plc = Plcs.FirstOrDefault()?.Id ?? string.Empty;   // from another world
            Put(part, Screen, HmiLayout.Snap(_pasteAt.X, Panel.Grid), HmiLayout.Snap(_pasteAt.Y, Panel.Grid), "yapıştırıldı");
        }

        /// <summary>Copies of these on a screen, picked there.</summary>
        private void Put(IReadOnlyCollection<HmiWidget> part, string screen, double x, double y, string done)
        {
            var copies = HmiLayout.CopyTo(part, Panel, screen, x, y);
            if (copies.Count == 0) return;
            Choose(copies.ToArray());
            _edit($"HMI: {What()} {done}", () => (_world.Hmi ??= new List<HmiWidget>()).AddRange(copies));
            _screen = screen;
            Rebuild();
        }

        private void Arrange(string done, Action<List<HmiWidget>> change)
        {
            var list = InOrder();
            _edit($"HMI: {What()} {done}", () => change(list));
            Rebuild();
        }

        private static readonly (HmiAlign To, string Name, string Glyph)[] Edges =
        {
            (HmiAlign.Left, "Sola hizala", "M4,3 L4,21 M8,6 L20,6 L20,10 L8,10 Z M8,14 L15,14 L15,18 L8,18 Z"),
            (HmiAlign.Center, "Yatayda ortala", "M12,3 L12,6 M12,10 L12,14 M12,18 L12,21 M5,6 L19,6 L19,10 L5,10 Z M8,14 L16,14 L16,18 L8,18 Z"),
            (HmiAlign.Right, "Sağa hizala", "M20,3 L20,21 M4,6 L16,6 L16,10 L4,10 Z M9,14 L16,14 L16,18 L9,18 Z"),
            (HmiAlign.Top, "Üste hizala", "M3,4 L21,4 M6,8 L10,8 L10,20 L6,20 Z M14,8 L18,8 L18,15 L14,15 Z"),
            (HmiAlign.Middle, "Düşeyde ortala", "M3,12 L6,12 M10,12 L14,12 M18,12 L21,12 M6,5 L10,5 L10,19 L6,19 Z M14,8 L18,8 L18,16 L14,16 Z"),
            (HmiAlign.Bottom, "Alta hizala", "M3,20 L21,20 M6,4 L10,4 L10,16 L6,16 Z M14,9 L18,9 L18,16 L14,16 Z"),
        };

        private static readonly (bool Across, string Name, string Glyph)[] Spreads =
        {
            (true, "Yatayda eşit dağıt", "M4,3 L4,21 M20,3 L20,21 M9,7 L15,7 L15,17 L9,17 Z"),
            (false, "Düşeyde eşit dağıt", "M3,4 L21,4 M3,20 L21,20 M7,9 L17,9 L17,15 L7,15 Z"),
        };

        private void OwnItems(ContextMenu m)
        {
            if (_picked.Count == 0)
            {
                var add = new MenuItem { Header = Lang.T("Ekle") };
                var at = _pasteAt;
                foreach (string kind in HmiWidget.Kinds) add.Items.Add(EditCommands.Item(HmiElements.KindName(kind), () => Add(kind, at)));
                m.Items.Add(add);
                return;
            }

            if (_picked.Count > 1)
            {
                var align = new MenuItem { Header = Lang.T("Hizala") };
                foreach (var (to, name, _) in Edges) align.Items.Add(EditCommands.Item(name, () => Arrange("hizalandı", l => HmiLayout.Align(l, to))));
                align.Items.Add(new Separator());
                foreach (var (across, name, _) in Spreads) align.Items.Add(EditCommands.Item(name, () => Arrange("dağıtıldı", l => HmiLayout.Distribute(l, across)), null, _picked.Count > 2));
                m.Items.Add(align);
            }

            m.Items.Add(EditCommands.Item("Öne getir", () => Arrange("öne getirildi", l => HmiLayout.Reorder(_world.Hmi!, l, front: true))));
            m.Items.Add(EditCommands.Item("Arkaya gönder", () => Arrange("arkaya gönderildi", l => HmiLayout.Reorder(_world.Hmi!, l, front: false))));
            var others = Panel.ScreenNames.Where(n => n != Screen).ToList();
            if (others.Count == 0) return;
            var to2 = new MenuItem { Header = Lang.T("Ekrana kopyala") };
            foreach (string name in others)
            {
                var i = EditCommands.Item(name, () => Put(InOrder(), name, _picked.Min(w => w.X), _picked.Min(w => w.Y), "kopyalandı"));
                i.Header = HmiElements.ScreenName(name);
                HmiElements.Own(i);
                to2.Items.Add(i);
            }

            m.Items.Add(to2);
        }

        private static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(Math.Max(lo, hi), v));

        private void MessageText(string text)
        {
            _props.Children.Clear();
            _props.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = R<Brush>("B.Warning") });
        }

        // ---------------------------------------------------------------- the panel

        private void Rebuild()
        {
            var p = Panel;
            _canvas.Width = p.Width;
            _canvas.Height = p.Height;
            _canvas.Background = GridBrush(p.Grid);
            _canvas.Children.Clear();
            _items.Clear();
            BuildScreens();
            var ctx = new HmiContext { Live = false, PlcName = id => _world.Find(id)?.Name ?? id };
            foreach (var w in OnScreen)
            {
                var item = HmiElements.Build(w, ctx, new List<Action>());
                Canvas.SetLeft(item, w.X);
                Canvas.SetTop(item, w.Y);
                _canvas.Children.Add(item);
                _items[w] = item;
            }

            Choose(_picked.Where(OnScreen.Contains).ToArray());
            _marks.Clear();
            _canvas.Children.Add(_outline);
            _canvas.Children.Add(_frame);
            foreach (var h in _handles) _canvas.Children.Add(h);
            PlaceSelection();
            Properties();
        }

        /// <summary>The grid as a dotted fill of the panel (flat, the theme's border colour).</summary>
        private Brush GridBrush(double grid)
        {
            var bg = R<Brush>("B.Base");
            if (grid < 4) return bg;
            double step = grid * Math.Max(1, Math.Round(16 / grid));
            var dot = new GeometryDrawing(R<Brush>("B.Border"), null, new RectangleGeometry(new Rect(0, 0, 1, 1)));
            var cell = new GeometryDrawing(bg, null, new RectangleGeometry(new Rect(0, 0, step, step)));
            var group = new DrawingGroup();
            group.Children.Add(cell);
            group.Children.Add(dot);
            return new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, step, step), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        }

        private void PlaceSelection()
        {
            // several: an outline round each; one: with its corners, to size it
            bool on = _picked.Count == 1 && _items.ContainsKey(_picked[0]);
            int several = _picked.Count > 1 ? _picked.Count : 0;
            while (_marks.Count < several)
            {
                var mark = new Rectangle { StrokeThickness = 1.5, IsHitTestVisible = false, Stroke = R<Brush>("B.Accent") };
                _marks.Add(mark);
                _canvas.Children.Add(mark);
            }

            for (int i = 0; i < _marks.Count; i++)
            {
                _marks[i].Visibility = i < several ? Visibility.Visible : Visibility.Collapsed;
                if (i < several) Round(_marks[i], Bounds(_picked[i]));
            }

            _outline.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            foreach (var h in _handles) h.Visibility = _outline.Visibility;
            if (!on) return;
            var r = Bounds(_selected!);
            Round(_outline, r);
            var corners = Corners(r);
            for (int i = 0; i < 4; i++)
            {
                Canvas.SetLeft(_handles[i], corners[i].X - 4.5);
                Canvas.SetTop(_handles[i], corners[i].Y - 4.5);
            }
        }

        private static void Round(Rectangle mark, Rect r)
        {
            Canvas.SetLeft(mark, r.X - 2);
            Canvas.SetTop(mark, r.Y - 2);
            mark.Width = r.Width + 4;
            mark.Height = r.Height + 4;
        }

        private Rect Bounds(HmiWidget w) =>
            _items.TryGetValue(w, out var item) ? new Rect(Canvas.GetLeft(item), Canvas.GetTop(item), item.Width, item.Height) : new Rect(w.X, w.Y, w.Width, w.Height);

        private static Point[] Corners(Rect r) => new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft };

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            var p = e.GetPosition(_canvas);
            Focus();
            _corner = -1;
            _toggled = false;
            bool more = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
            if (_selected != null && _picked.Count == 1 && !more)
            {
                var corners = Corners(Bounds(_selected));
                for (int i = 0; i < 4; i++)
                    if (Math.Abs(p.X - corners[i].X) <= 7 && Math.Abs(p.Y - corners[i].Y) <= 7) _corner = i;
            }

            if (_corner < 0)
            {
                // the topmost element under the pointer (the last drawn)
                var hit = OnScreen.LastOrDefault(w => Bounds(w).Contains(p));
                _from = p;
                if (hit == null)
                {
                    // from an empty place: a frame that picks what it touches
                    _framing = more ? _picked.ToList() : new List<HmiWidget>();
                    if (!more) Pick(_framing);
                    _canvas.CaptureMouse();
                    e.Handled = true;
                    return;
                }

                if (more)
                {
                    _toggled = true;
                    if (_picked.Contains(hit))
                    {
                        Pick(_picked.Where(w => !ReferenceEquals(w, hit)).ToList());
                        e.Handled = true;
                        return;
                    }

                    Pick(_picked.Concat(new[] { hit }).ToList());
                }
                else if (!_picked.Contains(hit)) Pick(new[] { hit });
                else _selected = hit;
            }

            if (_selected == null) return;
            _moving = true;
            _moved = false;
            _from = p;
            _start = Bounds(_selected);
            _starts.Clear();
            foreach (var w in _picked) _starts[w] = Bounds(w);
            _canvas.CaptureMouse();
            e.Handled = true;
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(_canvas);
            if (_framing is { } before && e.LeftButton == MouseButtonState.Pressed)
            {
                var r0 = new Rect(_from, p);
                Canvas.SetLeft(_frame, r0.X);
                Canvas.SetTop(_frame, r0.Y);
                _frame.Width = r0.Width;
                _frame.Height = r0.Height;
                _frame.Visibility = Visibility.Visible;
                var now = before.Concat(OnScreen.Where(w => Bounds(w).IntersectsWith(r0))).Distinct().ToList();
                if (now.Count != _picked.Count || !now.All(_picked.Contains)) Pick(now);
                return;
            }

            if (!_moving || _selected == null || e.LeftButton != MouseButtonState.Pressed)
            {
                _canvas.Cursor = _selected != null && _picked.Count == 1 && Corners(Bounds(_selected)).Any(c => Math.Abs(p.X - c.X) <= 7 && Math.Abs(p.Y - c.Y) <= 7) ? Cursors.SizeNWSE : null;
                return;
            }

            double dx = p.X - _from.X, dy = p.Y - _from.Y, g = Panel.Grid;
            if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 3) return;
            _moved = true;
            var r = _start;
            if (_corner < 0)
            {
                // the one held goes by the grid, the others keep their places beside it, all of them on the panel
                double mx = HmiLayout.Snap(_start.X + dx, g) - _start.X, my = HmiLayout.Snap(_start.Y + dy, g) - _start.Y;
                mx = Clamp(mx, -_starts.Values.Min(s => s.X), Panel.Width - _starts.Values.Max(s => s.Right));
                my = Clamp(my, -_starts.Values.Min(s => s.Y), Panel.Height - _starts.Values.Max(s => s.Bottom));
                foreach (var (w, at) in _starts)
                {
                    Canvas.SetLeft(_items[w], at.X + mx);
                    Canvas.SetTop(_items[w], at.Y + my);
                }

                PlaceSelection();
                return;
            }
            else
            {
                double left = _start.Left, top = _start.Top, right = _start.Right, bottom = _start.Bottom;
                if (_corner is 0 or 3) left = Clamp(HmiLayout.Snap(left + dx, g), 0, right - 40);
                else right = Clamp(HmiLayout.Snap(right + dx, g), left + 40, Panel.Width);
                if (_corner is 0 or 1) top = Clamp(HmiLayout.Snap(top + dy, g), 0, bottom - 30);
                else bottom = Clamp(HmiLayout.Snap(bottom + dy, g), top + 30, Panel.Height);
                r = new Rect(left, top, right - left, bottom - top);
            }

            var item = _items[_selected];
            Canvas.SetLeft(item, r.X);
            Canvas.SetTop(item, r.Y);
            item.Width = r.Width;
            item.Height = r.Height;
            PlaceSelection();
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (_framing != null)
            {
                _framing = null;
                _frame.Visibility = Visibility.Collapsed;
                _canvas.ReleaseMouseCapture();
                return;
            }

            if (!_moving) return;
            _moving = false;
            _canvas.ReleaseMouseCapture();
            if (_selected == null) return;
            if (!_moved)
            {
                if (!_toggled && _picked.Count > 1) Pick(new[] { _selected });   // a click on one of several picks it alone
                return;
            }

            var places = _picked.ToDictionary(w => w, Bounds);
            _edit(_corner < 0 ? $"HMI: {What()} taşındı" : $"HMI: {What()} boyutlandı", () =>
            {
                foreach (var (w, r) in places)
                {
                    w.X = r.X;
                    w.Y = r.Y;
                    w.Width = r.Width;
                    w.Height = r.Height;
                }
            });
            Rebuild();
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (ctrl && e.Key is Key.Z or Key.Y && Keyboard.FocusedElement is not TextBox && !_moving)
            {
                _steps(e.Key == Key.Y || shift);
                e.Handled = true;
                return;
            }

            if (EditCommands.Typing || _moving || _framing != null) return;
            if (!_canvas.IsVisible) return;   // the alarms' tab
            _pasteAt = _canvas.IsMouseOver ? Mouse.GetPosition(_canvas) : _picked.Count > 0 ? new Point(_picked.Min(w => w.X) + 16, _picked.Min(w => w.Y) + 16) : new Point(16, 16);
            Commands.OnKey(_canvas, e);
            if (e.Handled || _picked.Count == 0) return;
            if (e.Key == Key.Escape && _picked.Count > 0)
            {
                Pick(Array.Empty<HmiWidget>());   // the first Esc lets go, the next closes
                e.Handled = true;
                return;
            }

            if (Keyboard.FocusedElement is ComboBox or System.Windows.Controls.Primitives.ButtonBase or ListBoxItem or TabItem) return;   // the arrows are theirs
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 || Panel.Grid <= 0 ? 1 : Panel.Grid;
            (double dx, double dy) = e.Key switch
            {
                Key.Left => (-step, 0.0),
                Key.Right => (step, 0.0),
                Key.Up => (0.0, -step),
                Key.Down => (0.0, step),
                _ => (0.0, 0.0),
            };
            if (dx != 0 || dy != 0)
            {
                dx = Clamp(dx, -_picked.Min(w => w.X), Panel.Width - _picked.Max(w => w.X + w.Width));
                dy = Clamp(dy, -_picked.Min(w => w.Y), Panel.Height - _picked.Max(w => w.Y + w.Height));
                _edit($"HMI: {What()} kaydırıldı", () =>
                {
                    foreach (var w in _picked)
                    {
                        w.X += dx;
                        w.Y += dy;
                    }
                });
                Rebuild();
                e.Handled = true;
            }
        }

        // ---------------------------------------------------------------- properties

        private void Properties()
        {
            if (Theme.FieldFocus.Waits(_props, Properties)) return;   // [ui-tik-kaybi]
            _props.Children.Clear();
            if (_selected == null)
            {
                // [hmi-screens] the screen being designed: its name, removal
                string screen = Screen;
                var names = Panel.ScreenNames;
                _props.Children.Add(Overline(Lang.T("Ekran"), 0));
                _props.Children.Add(Row(Lang.T("Ad"), Text(screen, v =>
                {
                    string name = v.Trim();
                    if (name.Length == 0 || names.Contains(name)) return;
                    _edit($"HMI ekranı: {name}", () =>
                    {
                        var panel = _world.HmiPanel ??= new HmiPanelSettings();
                        if (panel.Screens == null) panel.Screens = new List<string>(panel.ScreenNames);
                        HmiLayout.RenameScreen(_world.Hmi ?? new List<HmiWidget>(), panel, screen, name);
                    });
                    _screen = name;
                    Rebuild();
                }), 160));
                _props.Children.Add(Caption(Lang.T(names[0] == screen ? "Panel bu ekranla açılır." : "Ekran düğmeleri bu ekranı açar."), 0));
                if (names.Count > 1)
                {
                    _props.Children.Add(Buttons(Button(Lang.T("Ekranı sil"), (_, _) =>
                    {
                        _edit($"HMI ekranı silindi: {screen}", () => HmiLayout.RenameScreen(_world.Hmi ?? new List<HmiWidget>(), _world.HmiPanel ??= new HmiPanelSettings(), screen, null));
                        if (_world.Hmi is { Count: 0 }) _world.Hmi = null;
                        _screen = string.Empty;
                        Rebuild();
                    }, tip: "Ekranı ve üstündeki öğeleri siler")));
                }

                _props.Children.Add(Overline(Lang.T("Panel")));
                _props.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("Öğe", Widgets.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("Boyut", $"{Panel.Width:0} × {Panel.Height:0} px"),
                    ("Alarm", RobotWin.Studio.Theme.InfoTable.Count(_world.HmiAlarms?.Count ?? 0))));
                _props.Children.Add(Caption(Lang.T("Seçili öğe yok."), 8));
                return;
            }

            if (_picked.Count > 1)
            {
                Several();
                return;
            }

            var w = _selected;
            void Set(string what, Action change)
            {
                _edit($"HMI: {what}", change);
                Rebuild();
            }

            _props.Children.Add(Overline(Lang.T(HmiElements.KindName(w.Kind)), 0));
            _props.Children.Add(Row(Lang.T("Etiket"), Text(w.Label, v => Set("etiket", () => w.Label = v.Trim())), 160));
            if (w.Kind == HmiWidget.Navigate)
            {
                var targets = Panel.ScreenNames.Where(n => n != Screen).ToList();
                if (targets.Count == 0) _props.Children.Add(Caption(Lang.T("Başka ekran yok"), 0));
                else _props.Children.Add(Row(Lang.T("Açtığı ekran"), Combo(targets, targets.Contains(w.Target) ? w.Target : targets[0], v => Set("ekran düğmesi", () => w.Target = v)), 160));
            }

            var plcs = Plcs;
            if (HmiWidget.Bound(w.Kind) && plcs.Count > 0)
            {
                var plc = plcs.FirstOrDefault(o => o.Id == w.Plc) ?? plcs[0];
                _props.Children.Add(Row("PLC", Combo(plcs, plc, o => Set("PLC", () => w.Plc = o.Id), o => o.Name), 160));
                var vars = HmiElements.PlcVariables(plc);
                var program = HmiCheck.Compile(plc, out _);
                // [k30] a variable the PLC's program does not have is said under its box (a typo used to leave the element dead)
                void Unknown(string variable)
                {
                    if (program == null || variable.Trim().Length == 0 || HmiCheck.Knows(program, variable)) return;
                    string? near = HmiCheck.Nearest(program, variable);
                    var note = Caption(near != null
                        ? string.Format(CultureInfo.CurrentCulture, Lang.T("'{0}' {1} programında yok. En yakın ad: {2}."), variable.Trim(), plc.Name, near)
                        : string.Format(CultureInfo.CurrentCulture, Lang.T("'{0}' {1} programında yok."), variable.Trim(), plc.Name), 0);
                    note.SetResourceReference(TextBlock.ForegroundProperty, "B.Danger");
                    _props.Children.Add(note);
                }

                if (w.Kind != HmiWidget.Motor)
                {
                    _props.Children.Add(Row(Lang.T(w.Kind == HmiWidget.Trend ? "Seri 1" : "Değişken"), VariableBox(vars, w.Variable, v => Set("değişken", () => w.Variable = v)), 160));
                    Unknown(w.Variable);
                }
                if (w.Kind == HmiWidget.Trend)
                {
                    foreach (string role in new[] { "2", "3", "4" })
                    {
                        _props.Children.Add(Row(Lang.T($"Seri {role}"), VariableBox(vars, w.Role(role), v => Set("seri", () => w.SetRole(role, v))), 160));
                        Unknown(w.Role(role));
                    }
                    _props.Children.Add(Row(Lang.T("Süre (s)"), Number(w.Seconds, v => Set("trend süresi", () => w.Seconds = v), 1, 3600), 160));
                }

                if (w.Kind == HmiWidget.Motor)
                {
                    foreach (var (role, name) in new[] { (HmiWidget.RoleStart, "Başlat"), (HmiWidget.RoleStop, "Durdur"), (HmiWidget.RoleRunning, "Çalışıyor"), (HmiWidget.RoleFault, "Arıza") })
                    {
                        _props.Children.Add(Row(Lang.T(name), VariableBox(vars, w.Role(role), v => Set(name, () => w.SetRole(role, v))), 160));
                        Unknown(w.Role(role));
                    }
                }
            }
            else if (HmiWidget.Bound(w.Kind))
            {
                _props.Children.Add(Caption(Lang.T("Dünyada PLC yok."), 0));
            }

            if (w.Kind is HmiWidget.Bar or HmiWidget.Gauge or HmiWidget.SetPoint or HmiWidget.Trend)
            {
                _props.Children.Add(Overline(Lang.T("Değer aralığı")));
                _props.Children.Add(Row(Lang.T("En küçük"), Number(w.Min, v => Set("aralık", () => w.Min = v), double.MinValue, double.MaxValue, true), 160));
                _props.Children.Add(Row(Lang.T("En büyük"), Number(w.Max, v => Set("aralık", () => w.Max = v), double.MinValue, double.MaxValue, true), 160));
            }

            if (w.Kind is HmiWidget.Number or HmiWidget.Bar or HmiWidget.Gauge or HmiWidget.SetPoint)
                _props.Children.Add(Row(Lang.T("Birim"), Text(w.Unit, v => Set("birim", () => w.Unit = v.Trim())), 160));

            _props.Children.Add(Overline(Lang.T("Konum ve boyut")));
            _props.Children.Add(Row("X", Number(w.X, v => Set("konum", () => w.X = Clamp(v, 0, Panel.Width - w.Width)), 0, 10000, true), 160));
            _props.Children.Add(Row("Y", Number(w.Y, v => Set("konum", () => w.Y = Clamp(v, 0, Panel.Height - w.Height)), 0, 10000, true), 160));
            _props.Children.Add(Row(Lang.T("Genişlik"), Number(w.Width, v => Set("boyut", () => w.Width = Math.Max(40, v)), 40, 4000), 160));
            _props.Children.Add(Row(Lang.T("Yükseklik"), Number(w.Height, v => Set("boyut", () => w.Height = Math.Max(30, v)), 30, 4000), 160));
            _props.Children.Add(Buttons(
                Button(Lang.T("Çoğalt"), (_, _) => Commands.Duplicate!(), tip: "Ctrl+D"),
                Button(Lang.T("Sil"), (_, _) => Remove(), tip: "Delete")));
        }

        /// <summary>[b50-kucuk-duzenleyiciler] Several picked: how many, to line them up, to spread them evenly.</summary>
        private void Several()
        {
            _props.Children.Add(Overline(Lang.T($"{_picked.Count} öğe seçili"), 0));
            WrapPanel Row(IEnumerable<(string Name, string Glyph, Action Act, bool On)> items)
            {
                var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
                foreach (var (name, glyph, act, on) in items)
                {
                    var b = new Button
                    {
                        Style = R<Style>("Btn.Icon"), ToolTip = Lang.T(name), IsEnabled = on, Margin = new Thickness(0, 0, 4, 0),
                        Content = new Path { Data = Geometry.Parse(glyph), Stroke = R<Brush>("B.Text"), StrokeThickness = 1.6, Width = 18, Height = 18, Stretch = Stretch.Uniform },
                    };
                    System.Windows.Automation.AutomationProperties.SetName(b, Lang.T(name));
                    b.Click += (_, _) => act();
                    row.Children.Add(b);
                }

                return row;
            }

            _props.Children.Add(Row(Edges.Select(a => (a.Name, a.Glyph, (Action)(() => Arrange("hizalandı", l => HmiLayout.Align(l, a.To))), true))));
            _props.Children.Add(Row(Spreads.Select(s => (s.Name, s.Glyph, (Action)(() => Arrange("dağıtıldı", l => HmiLayout.Distribute(l, s.Across))), _picked.Count > 2))));
            _props.Children.Add(Buttons(
                Button(Lang.T("Çoğalt"), (_, _) => Commands.Duplicate!(), tip: "Ctrl+D"),
                Button(Lang.T("Sil"), (_, _) => Remove(), tip: "Delete")));
        }

        /// <summary>[hmi-screens] The screens as chips (the one designed is checked) and "+ Ekran".</summary>
        private void BuildScreens()
        {
            _screens.Children.Clear();
            var wrap = new WrapPanel();
            foreach (string name in Panel.ScreenNames)
            {
                string n = name;
                var chip = new System.Windows.Controls.Primitives.ToggleButton
                {
                    Content = HmiElements.ScreenName(n), IsChecked = n == Screen, Style = R<Style>("Chip"), Margin = new Thickness(0, 0, 4, 4),
                    ToolTip = Lang.T($"{Widgets.Count(w => Panel.ScreenOf(w) == n)} öğe"),
                };
                HmiElements.Own(chip);
                chip.Click += (_, _) =>
                {
                    _screen = n;
                    Choose();
                    Rebuild();
                };
                wrap.Children.Add(chip);
            }

            var add = new Button { Content = Lang.T("+ Ekran"), Style = R<Style>("Btn.Ghost"), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 4), ToolTip = Lang.T("Ekran ekle") };
            add.Click += (_, _) =>
            {
                var names = Panel.ScreenNames;
                int k = names.Count + 1;
                string name = Lang.T($"Ekran {k}");
                while (names.Contains(name)) name = Lang.T($"Ekran {++k}");
                _edit($"HMI ekranı eklendi: {name}", () =>
                {
                    var panel = _world.HmiPanel ??= new HmiPanelSettings();
                    panel.Screens = new List<string>(panel.ScreenNames) { name };
                });
                _screen = name;
                Choose();
                Rebuild();
            };
            wrap.Children.Add(add);
            _screens.Children.Add(wrap);
        }

        /// <summary>A variable: one of the PLC's (its program compiled now) or an address typed in (%MW3).</summary>
        private static ComboBox VariableBox(List<string> vars, string value, Action<string> commit)
        {
            var box = new ComboBox { IsEditable = true, ItemsSource = new[] { string.Empty }.Concat(vars).ToList(), Text = value, ToolTip = null };
            string current = value;
            void Commit()
            {
                string v = (box.Text ?? string.Empty).Trim();
                if (v == current) return;
                current = v;
                commit(v);
            }

            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is string s)
                {
                    box.Text = s;
                    Commit();
                }
            };
            box.LostKeyboardFocus += (_, _) => Commit();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
            };
            return box;
        }

        // ---------------------------------------------------------------- alarms

        private void BuildAlarms()
        {
            if (Theme.FieldFocus.Waits(_alarms, BuildAlarms)) return;   // [ui-tik-kaybi]
            _alarms.Children.Clear();
            var plcs = Plcs;
            if (plcs.Count == 0)
            {
                _alarms.Children.Add(new TextBlock { Text = Lang.T("Dünyada PLC yok"), Foreground = R<Brush>("B.Warning") });
                return;
            }

            var head = AlarmRow();
            foreach (var (text, col) in new[] { ("PLC", 0), ("Değişken", 1), ("Düzey", 2), ("Koşul", 3), ("Eşik", 4), ("Metin", 5) })
            {
                var t = new TextBlock { Text = Lang.T(text), Style = R<Style>("Text.Caption") };
                Grid.SetColumn(t, col);
                head.Children.Add(t);
            }

            _alarms.Children.Add(head);
            foreach (var a in _world.HmiAlarms ?? new List<HmiAlarm>())
            {
                var alarm = a;
                void Set(Action change)
                {
                    _edit("HMI alarmı değişti", change);
                    BuildAlarms();
                }

                var row = AlarmRow();
                var plc = plcs.FirstOrDefault(o => o.Id == alarm.Plc) ?? plcs[0];
                var cells = new FrameworkElement[]
                {
                    Combo(plcs, plc, o => Set(() => alarm.Plc = o.Id), o => o.Name),
                    VariableBox(HmiElements.PlcVariables(plc), alarm.Variable, v => Set(() => alarm.Variable = v)),
                    Combo(HmiAlarm.Levels, alarm.Level, v => Set(() => alarm.Level = v)),
                    Combo(HmiAlarm.Conditions, alarm.Condition, v => Set(() => alarm.Condition = v)),
                    Number(alarm.Threshold, v => Set(() => alarm.Threshold = v), double.MinValue, double.MaxValue, true),
                    Text(alarm.Text, v => Set(() => alarm.Text = v.Trim())),
                };
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i].Margin = new Thickness(0, 0, 6, 0);
                    Grid.SetColumn(cells[i], i);
                    row.Children.Add(cells[i]);
                }

                var del = new Button { Content = "×", Style = R<Style>("Btn.Ghost"), Padding = new Thickness(6, 0, 6, 0), ToolTip = Lang.T("Alarmı sil") };
                del.Click += (_, _) => Set(() =>
                {
                    _world.HmiAlarms?.Remove(alarm);
                    if (_world.HmiAlarms is { Count: 0 }) _world.HmiAlarms = null;
                });
                Grid.SetColumn(del, 6);
                row.Children.Add(del);
                _alarms.Children.Add(row);
            }

            var add = Button(Lang.T("+ Alarm ekle"), (_, _) =>
            {
                _edit("HMI alarmı eklendi", () => (_world.HmiAlarms ??= new List<HmiAlarm>()).Add(new HmiAlarm { Plc = plcs[0].Id, Level = HmiAlarm.High, Condition = ">=", Threshold = 1 }));
                BuildAlarms();
            });
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 8, 0, 0);
            _alarms.Children.Add(add);
        }

        private static Grid AlarmRow()
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            foreach (double width in new[] { 150.0, 170, 80, 70, 90, 0, 36 })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = width > 0 ? new GridLength(width) : new GridLength(1, GridUnitType.Star) });
            return g;
        }

        /// <summary>
        /// The world changed from outside (an undo or redo puts a new copy in its place, another tab became active): the
        /// designer follows the active world, the selection kept by its place in the list; with no world it closes.
        /// </summary>
        internal void Rebind(WorldDocument? world)
        {
            if (world == null)
            {
                Close();
                return;
            }

            var picked = _picked.Select(w => Widgets.IndexOf(w)).ToList();
            _world = world;
            Choose(picked.Where(i => i >= 0 && i < Widgets.Count).Select(i => Widgets[i]).ToArray());
            Rebuild();
            BuildAlarms();
        }

        /// <summary>--snapshot: the designer on the world's panel, the first element selected.</summary>
        internal void SelectFirstForSnapshot()
        {
            Choose(new[] { OnScreen.FirstOrDefault(w => w.Kind == HmiWidget.Gauge) ?? OnScreen.FirstOrDefault() }.OfType<HmiWidget>().ToArray());
            Rebuild();
        }

        /// <summary>--snapshot: the first few elements picked together.</summary>
        internal void SelectSeveralForSnapshot(int count)
        {
            Choose(OnScreen.Take(count).ToArray());
            Rebuild();
        }

        internal void AddForCheck(string kind, double x, double y) => Add(kind, new Point(x, y));

        /// <summary>For the self-test: what is on the screen being designed.</summary>
        internal IReadOnlyList<HmiWidget> Shown => OnScreen;
    }
}
