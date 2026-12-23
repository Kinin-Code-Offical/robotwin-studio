using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.World
{
    /// <summary>[yuk-cizelgesi] A kind of clip as the timeline offers it: what it puts on a part, its name, its icon and its colour.</summary>
    internal sealed class LoadClipKind
    {
        public LoadClipKind(TimedLoadKind kind, bool held, string name, string icon, string brush)
        {
            Kind = kind;
            Held = held;
            Name = name;
            Icon = icon;
            Brush = brush;
        }

        public TimedLoadKind Kind { get; }

        /// <summary>It lasts when it is put on; else it is given at once.</summary>
        public bool Held { get; }

        public string Name { get; }
        public string Icon { get; }
        public string Brush { get; }

        public static readonly LoadClipKind[] All =
        {
            new LoadClipKind(TimedLoadKind.Force, true, "Kuvvet", "I.Force", "B.Danger"),
            new LoadClipKind(TimedLoadKind.Torque, true, "Tork", "I.Rotate", "B.Warning"),
            new LoadClipKind(TimedLoadKind.Impulse, false, "Darbe yükü", "I.Bolt", "B.Info"),
            new LoadClipKind(TimedLoadKind.Velocity, true, "Hız", "I.Move", "B.Success"),
            new LoadClipKind(TimedLoadKind.Spin, true, "Dönme hızı", "I.Loop", "B.Accent"),
            new LoadClipKind(TimedLoadKind.Acceleration, true, "İvme", "I.Accelerate", "B.TextSecondary"),
            new LoadClipKind(TimedLoadKind.Wind, true, "Rüzgâr", "I.Wind", "B.Info"),
            new LoadClipKind(TimedLoadKind.Gravity, true, "Yerçekimi", "I.Gravity", "B.Text"),
            new LoadClipKind(TimedLoadKind.Twist, false, "Döndürme darbesi", "I.Reset", "B.Info"),
            new LoadClipKind(TimedLoadKind.Velocity, false, "Anlık hız", "I.Move", "B.Success"),
            new LoadClipKind(TimedLoadKind.Spin, false, "Anlık dönme", "I.Loop", "B.Accent"),
            new LoadClipKind(TimedLoadKind.JointForce, true, "Eklem yükü", "I.Joint", "B.Warning"),
            new LoadClipKind(TimedLoadKind.JointSpeed, true, "Eklem hızı", "I.Loop", "B.Success"),
            new LoadClipKind(TimedLoadKind.JointPosition, true, "Eklem konumu", "I.Pin", "B.Accent"),
        };

        /// <summary>The kinds the toolbar has; the others are in the right-click menu.</summary>
        public const int OnBar = 8;

        /// <summary>[yuk-ortam] It is put on the whole world, in the timeline's own lane for it.</summary>
        public bool OfWorld => Kind is TimedLoadKind.Wind or TimedLoadKind.Gravity;

        /// <summary>[yuk-eklem] It is put on a hinge or a slide.</summary>
        public bool OfJoint => Kind is TimedLoadKind.JointForce or TimedLoadKind.JointSpeed or TimedLoadKind.JointPosition;

        public static LoadClipKind Of(TimedLoad l) =>
            All.First(k => k.Kind == l.Kind && (k.Held == !l.AtOnce || k.Kind is not (TimedLoadKind.Velocity or TimedLoadKind.Spin)));
    }

    /// <summary>
    /// [yuk-cizelgesi] The world's timeline: a lane for every object that has something put on it, a clip for each force,
    /// torque, blow, speed and acceleration. A clip is dragged along its lane, onto another lane or onto an object in the
    /// scene, pulled longer or shorter at its ends, eased in and out by its upper corners, cut, copied and repeated; the run's
    /// moment goes over them. The world and its undo are the page's: the timeline hands it each change whole.
    /// </summary>
    internal sealed class LoadTimeline : Grid
    {
        private const double HeaderWidth = 176, RulerHeight = 22, LaneHeight = 30, BarHeight = 12, Edge = 6, MinClip = 10;

        private sealed class Row
        {
            public WorldObject Object = null!;
            public readonly List<List<TimedLoad>> Lanes = new List<List<TimedLoad>>();
            public double Top;

            public double Height => Math.Max(1, Lanes.Count) * LaneHeight;
        }

        private enum Grab
        {
            None, Move, Start, End, Rise, Fall, Cursor, Pan, Bar, BarStart, BarEnd, New
        }

        private readonly Plot _plot;
        private readonly Head _head;
        private readonly Canvas _over = new Canvas();
        private readonly TextBlock _clock;
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<string> _opened = new List<string>();   // lanes opened for an object with nothing on it yet
        private readonly HashSet<string> _picked = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, TimedLoad> _ghosts = new Dictionary<string, TimedLoad>(StringComparer.Ordinal);   // what is being dragged, as it would be
        private static readonly List<TimedLoad> Clipboard = new List<TimedLoad>();

        private double _from, _span = 10, _scroll, _cursor, _now = double.NaN;
        private bool _snap = true;

        /// <summary>[elle-cekme] A part pulled with the mouse in the running world leaves its pull here as a clip.</summary>
        public bool KeepPulls { get; set; }

        private Grab _grab;
        private Point _down;
        private double _downTime, _downFrom, _downSpan;
        private bool _moved;
        private string? _hot, _overObject;   // the clip under the pointer; the object a clip is held over
        private LoadClipKind? _new;
        private double _snapLine = double.NaN;
        private Point _pointer;
        private bool _inside;
        private ModifierKeys _mods;
        private bool _checking;   // the check's own pointer, not the mouse

        public LoadTimeline()
        {
            Focusable = true;
            FocusVisualStyle = null;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            _clock = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0), MinWidth = 64 };
            _clock.SetResourceReference(TextBlock.FontFamilyProperty, "F.Mono");
            _clock.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            Children.Add(Bar());
            _plot = new Plot(this);
            _head = new Head(this) { IsHitTestVisible = false };
            foreach (var e in new UIElement[] { _plot, _head, _over })
            {
                SetRow(e, 1);
                Children.Add(e);
            }

            _plot.MouseDown += OnDown;
            MouseMove += OnMove;
            MouseUp += OnUp;
            LostMouseCapture += (_, _) =>
            {
                if (_grab != Grab.None && !_checking) Cancel();
            };
            _plot.MouseLeave += (_, _) =>
            {
                _inside = false;
                if (_grab == Grab.None) Hot(null);
                _head.InvalidateVisual();
            };
            _plot.MouseWheel += OnWheel;
            SizeChanged += (_, _) => Draw();
            WhileShown.Theme(this, Draw);
        }

        // ------------------------------------------------------------------ what the page gives it

        /// <summary>The world it shows; null: none.</summary>
        public WorldDocument? World { get; private set; }

        /// <summary>A change to the world, as one step of its undo.</summary>
        public Action<string, Action<WorldDocument>>? Edit { get; set; }

        /// <summary>A clip was picked (null: none).</summary>
        public Action<string?>? Picked { get; set; }

        /// <summary>A lane's name was clicked: its object.</summary>
        public Action<string>? PickObject { get; set; }

        /// <summary>The object under a point of the screen in the scene, or null.</summary>
        public Func<Point, string?>? ObjectAt { get; set; }

        /// <summary>The object a clip is held over in the scene (null: none), to be lit there.</summary>
        public Action<string?>? HeldOver { get; set; }

        /// <summary>The object picked in the scene, or null.</summary>
        public Func<string?>? SceneObject { get; set; }

        /// <summary>A new load of a kind for an object, with a size that suits it.</summary>
        public Func<WorldDocument, LoadClipKind, string, double, TimedLoad>? Make { get; set; }

        /// <summary>[yuk-tetik] When what a clip waits for happened in the run (s); null while it waits.</summary>
        public Func<string, double?>? HappenedAt { get; set; }

        private readonly Dictionary<string, double> _happened = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>What a clip's times are counted from as it is drawn: what it waits for, once it has happened.</summary>
        private double Zero(TimedLoad l) => l.When != null && _happened.TryGetValue(l.Id, out double at) ? at : 0;

        /// <summary>The events of the run so far, taken over; true when one is new or gone.</summary>
        private bool ReadEvents()
        {
            bool changed = false;
            foreach (var l in World?.Loads ?? new List<TimedLoad>())
            {
                if (l.When == null && !_happened.ContainsKey(l.Id)) continue;
                if (l.When != null && !double.IsNaN(_now) && HappenedAt?.Invoke(l.Id) is { } at)
                {
                    changed |= !_happened.TryGetValue(l.Id, out double was) || was != at;
                    _happened[l.Id] = at;
                }
                else changed |= _happened.Remove(l.Id);
            }

            return changed;
        }

        private double _stillFrom, _stillSpan;   // the part of the time in view as the run began

        public string? PickedLoad => _picked.Count == 1 ? _picked.First() : null;

        public void Show(WorldDocument? world)
        {
            if (!ReferenceEquals(World, world))
            {
                _opened.Clear();
                _picked.Clear();
                _from = 0;
                _scroll = 0;
                _cursor = 0;
                World = world;
                Fit();
            }

            if (world != null) _picked.RemoveWhere(id => world.Loads?.Any(l => l.Id == id) != true);
            Draw();
        }

        /// <summary>The run's moment (s); NaN: it is stopped.</summary>
        public double Now
        {
            get => _now;
            set
            {
                if (value.Equals(_now)) return;
                if (double.IsNaN(_now)) (_stillFrom, _stillSpan) = (_from, _span);
                bool stopped = double.IsNaN(value);
                _now = value;
                if (stopped && _grab == Grab.None && _span == _stillSpan && _from != _stillFrom)
                {
                    _from = _stillFrom;   // the run took the view along: back where the clips are
                    _plot.InvalidateVisual();
                }

                if (!double.IsNaN(value) && _grab == Grab.None && (value > _from + _span || value < _from))
                {
                    _from = Math.Max(0, value - 0.1 * _span);
                    _plot.InvalidateVisual();
                }

                if (_grab == Grab.None && ReadEvents())
                {
                    Draw();
                    return;
                }

                ShowClock();
                _head.InvalidateVisual();
            }
        }

        public void Pick(string? id)
        {
            _picked.Clear();
            if (id != null) _picked.Add(id);
            Draw();
        }

        /// <summary>A lane for an object with nothing on it yet.</summary>
        public void OpenLane(string objectId)
        {
            if (!_opened.Contains(objectId)) _opened.Add(objectId);
            Draw();
        }

        private static string T(string s) => Lang.T(s);

        private Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

        // ------------------------------------------------------------------ the toolbar

        private FrameworkElement Bar()
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            bar.Children.Add(_clock);
            foreach (var kind in LoadClipKind.All.Take(LoadClipKind.OnBar))
            {
                var k = kind;
                var chip = Button(k.Icon, k.Name);
                chip.SetResourceReference(Control.ForegroundProperty, k.Brush);
                Point? down = null;
                chip.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    down = e.GetPosition(this);
                    e.Handled = true;
                    chip.CaptureMouse();
                };
                chip.PreviewMouseMove += (_, e) =>
                {
                    if (down is not { } d || (e.GetPosition(this) - d).Length < 4) return;
                    down = null;
                    chip.ReleaseMouseCapture();
                    _new = k;
                    _grab = Grab.New;
                    _moved = true;
                    CaptureMouse();
                };
                chip.PreviewMouseLeftButtonUp += (_, _) =>
                {
                    chip.ReleaseMouseCapture();
                    if (down == null) return;
                    down = null;
                    if (TargetFor(k, SceneObject?.Invoke() ?? PickedRow()) is { } id) Add(k, id, _cursor);
                };
                chip.Click += (_, _) =>
                {
                    // from the keyboard
                    if (TargetFor(k, SceneObject?.Invoke() ?? PickedRow()) is { } id) Add(k, id, _cursor);
                };
                bar.Children.Add(chip);
            }

            bar.Children.Add(Rule());
            var cut = Button("I.Cut", "Böl (S)");
            cut.Click += (_, _) => Split(_cursor);
            bar.Children.Add(cut);
            var magnet = new System.Windows.Controls.Primitives.ToggleButton
            {
                IsChecked = true, ToolTip = T("Yapışma"), Width = 26, Height = 26, MinHeight = 0, Padding = new Thickness(0),
                Content = new Icon { Size = 15 }
            };
            ((Icon)magnet.Content).SetResourceReference(Icon.DataProperty, "I.Magnet");
            magnet.SetResourceReference(StyleProperty, "Toggle.Tool");
            magnet.Click += (_, _) => _snap = magnet.IsChecked == true;
            bar.Children.Add(magnet);
            var hand = new System.Windows.Controls.Primitives.ToggleButton
            {
                ToolTip = T("Elle çekmeyi klip yap"), Width = 26, Height = 26, MinHeight = 0, Padding = new Thickness(0), Content = new Icon { Size = 15 }
            };
            ((Icon)hand.Content).SetResourceReference(Icon.DataProperty, "I.Hand");
            hand.SetResourceReference(StyleProperty, "Toggle.Tool");
            hand.Click += (_, _) => KeepPulls = hand.IsChecked == true;
            bar.Children.Add(hand);
            var fit = Button("I.ZoomFit", "Sığdır");
            fit.Click += (_, _) =>
            {
                Fit();
                Draw();
            };
            bar.Children.Add(fit);
            return bar;
        }

        private static Button Button(string icon, string tip)
        {
            var b = new Button { Width = 26, Height = 26, ToolTip = T(tip), Content = new Icon { Size = 15 } };
            ((Icon)b.Content).SetResourceReference(Icon.DataProperty, icon);
            b.SetResourceReference(StyleProperty, "Btn.Icon");
            return b;
        }

        private static FrameworkElement Rule()
        {
            var r = new Border { Width = 1, Margin = new Thickness(6, 5, 6, 5) };
            r.SetResourceReference(Border.BackgroundProperty, "B.Border");
            return r;
        }

        /// <summary>[yuk-ortam] What the lane of the whole world stands for.</summary>
        private static readonly WorldObject Around = new WorldObject { Id = TimedLoad.World, Name = "Ortam" };

        private static WorldObject? On(WorldDocument world, string id) =>
            id == TimedLoad.World ? Around : world.Find(id) ?? (Moving(world, id) is { } j ? new WorldObject { Id = j.Id, Name = JointName(world, j) } : null);

        /// <summary>[yuk-eklem] A hinge or a slide of the world by its id.</summary>
        public static WorldJoint? Moving(WorldDocument world, string id) =>
            world.Joints.FirstOrDefault(j => j.Id == id && j.Kind is WorldJointKind.Hinge or WorldJointKind.Slider && j.Id == id);

        /// <summary>A joint by the part that moves on it: "Kol (menteşe)".</summary>
        public static string JointName(WorldDocument world, WorldJoint j) =>
            (world.Find(j.ObjectA) is { } o ? Lang.T(o.Name) : j.RosName) + " (" + Lang.T(j.Kind == WorldJointKind.Hinge ? "menteşe" : "kızak") + ")";

        /// <summary>A load's unit where it is: a joint load on a slide is in N and m.</summary>
        public static string Unit(WorldDocument? world, TimedLoad l) =>
            TimedLoad.UnitOf(l.Kind, l.OfJoint && world != null && Moving(world, l.Target)?.Kind == WorldJointKind.Slider);

        /// <summary>Whether a load can be put on that: a part's on a part, the world's on the world, a joint's on a joint.</summary>
        private bool Fits(TimedLoad l, string target) =>
            World != null && (target == TimedLoad.World ? l.OfWorld : Moving(World, target) != null ? l.OfJoint : !l.OfWorld && !l.OfJoint);

        /// <summary>What a kind goes on when it is asked for somewhere: the world for a wind or a gravity, else that part (none: what is picked in the scene).</summary>
        private string? TargetFor(LoadClipKind kind, string? there) =>
            kind.OfWorld ? TimedLoad.World : there != null && there != TimedLoad.World && (World == null || Moving(World, there) != null == kind.OfJoint) ? there : kind.OfJoint ? null : SceneObject?.Invoke();

        private string? PickedRow()
        {
            if (World?.Loads is { } loads && PickedLoad is { } id) return loads.FirstOrDefault(l => l.Id == id)?.Target;
            return _opened.LastOrDefault();
        }

        private void ShowClock() => _clock.Text = Time(double.IsNaN(_now) ? _cursor : _now, 0.001) + " s";

        private static string Time(double t, double step)
        {
            int digits = Math.Max(0, Math.Min(6, (int)Math.Ceiling(-Math.Log10(Math.Max(1e-6, step)) - 1e-9)));
            return t.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentCulture);
        }

        // ------------------------------------------------------------------ its places

        private double PlotWidth => Math.Max(20, _plot.ActualWidth - HeaderWidth - 2);

        private double X(double t) => HeaderWidth + (t - _from) / _span * PlotWidth;

        private double TimeAt(double x) => _from + (x - HeaderWidth) / PlotWidth * _span;

        private double ContentEnd => Math.Max(5, (World?.Loads?.Count > 0 ? World.Loads.Max(l => l.End + Zero(l)) : 0) * 1.08);

        private double BarEnd => Math.Max(ContentEnd, Math.Max(_from + _span, double.IsNaN(_now) ? 0 : _now));

        private void Fit()
        {
            _from = 0;
            _span = ContentEnd;
        }

        /// <summary>A clip as it is drawn now: the one being dragged as it would be, one that waited where its event put it.</summary>
        private TimedLoad Shown(TimedLoad l)
        {
            var s = _ghosts.TryGetValue(l.Id, out var g) ? g : l;
            if (!(Zero(s) is var zero && zero > 0)) return s;
            s = s.Clone();
            s.Start += zero;
            return s;
        }

        private void Arrange()
        {
            _rows.Clear();
            if (World == null) return;
            var order = new List<string>();
            if (World.Loads?.Any(l => l.OfWorld) == true) order.Add(TimedLoad.World);
            foreach (var l in World.Loads ?? new List<TimedLoad>())
                if (!order.Contains(l.Target)) order.Add(l.Target);   // a clip held over another lane leaves its own where it is
            foreach (var id in _opened)
                if (!order.Contains(id)) order.Add(id);
            if (SceneObject?.Invoke() is { } picked && !order.Contains(picked)) order.Add(picked);   // what is picked in the scene can be given something at once
            double y = 0;
            foreach (var id in order)
            {
                if (On(World, id) is not { } o) continue;
                var row = new Row { Object = o, Top = y };
                foreach (var l in (World.Loads ?? new List<TimedLoad>()).Where(l => Shown(l).Target == id).OrderBy(l => Shown(l).Start).ThenBy(l => l.Id, StringComparer.Ordinal))
                {
                    var s = Shown(l);
                    var lane = row.Lanes.FirstOrDefault(c => c.All(x => Shown(x).End <= s.Start + 1e-9 && (!Shown(x).AtOnce || X(Shown(x).Start) + 12 < X(s.Start)) || s.End <= Shown(x).Start - 1e-9));
                    if (lane == null) row.Lanes.Add(lane = new List<TimedLoad>());
                    lane.Add(l);
                }

                _rows.Add(row);
                y += row.Height;
            }

            double most = Math.Max(0, y - (_plot.ActualHeight - RulerHeight - BarHeight));
            _scroll = Math.Max(0, Math.Min(most, _scroll));
        }

        private double RowsHeight => _rows.Count == 0 ? 0 : _rows[_rows.Count - 1].Top + _rows[_rows.Count - 1].Height;

        private readonly List<(Row Row, double Top, double Bottom)> _held = new List<(Row, double, double)>();   // the lanes as a drag found them

        /// <summary>The lane at a height; while something is dragged, of the lanes as they were when it was taken (they make room for it, and the pointer would slip from one to the next).</summary>
        private Row? RowAt(double y)
        {
            foreach (var (row, top, bottom) in _held)
                if (y >= RulerHeight + top - _scroll && y < RulerHeight + bottom - _scroll) return _rows.FirstOrDefault(r => r.Object.Id == row.Object.Id);
            return _held.Count > 0 ? null : _rows.FirstOrDefault(r => y >= RulerHeight + r.Top - _scroll && y < RulerHeight + r.Top + r.Height - _scroll);
        }

        private Rect ClipRect(Row row, int lane, TimedLoad l, int time = 0)
        {
            double at = l.Start + time * l.Every, x = X(at), w = l.AtOnce ? MinClip : Math.Max(3, X(at + l.Duration) - x);
            return new Rect(l.AtOnce ? x - MinClip / 2 : x, RulerHeight + row.Top + lane * LaneHeight - _scroll + 3, w, LaneHeight - 6);
        }

        private (TimedLoad Load, Rect At)? ClipAt(Point p)
        {
            if (p.Y < RulerHeight || p.Y > _plot.ActualHeight - BarHeight || p.X < HeaderWidth) return null;
            foreach (var row in _rows)
                for (int k = 0; k < row.Lanes.Count; k++)
                    foreach (var l in row.Lanes[k])
                    {
                        var s = Shown(l);
                        var r = ClipRect(row, k, s);
                        if (r.Contains(p)) return (l, r);
                        for (int i = 1; i < s.Times && i < 2000; i++)
                            if (ClipRect(row, k, s, i) is var again && again.X <= p.X && again.Contains(p)) return (l, r);
                    }

            return null;
        }

        private Rect ThumbRect()
        {
            double total = BarEnd, w = PlotWidth, y = _plot.ActualHeight - BarHeight + 3;
            double a = HeaderWidth + _from / total * w, b = HeaderWidth + (_from + _span) / total * w;
            return new Rect(a, y, Math.Max(24, b - a), BarHeight - 5);
        }

        // ------------------------------------------------------------------ the mouse

        private Grab GrabAt(Point p, out TimedLoad? load)
        {
            load = null;
            if (p.Y >= _plot.ActualHeight - BarHeight)
            {
                var t = ThumbRect();
                return p.X < HeaderWidth ? Grab.None : Math.Abs(p.X - t.Left) <= Edge ? Grab.BarStart : Math.Abs(p.X - t.Right) <= Edge ? Grab.BarEnd : Grab.Bar;
            }

            if (p.Y < RulerHeight) return p.X >= HeaderWidth ? Grab.Cursor : Grab.None;
            if (ClipAt(p) is not { } hit) return Grab.None;
            load = hit.Load;
            var l = Shown(load);
            var r = hit.At;
            if (l.AtOnce) return Grab.Move;
            var (rise, fall) = l.Ramps();
            if (r.Width > 34 && p.Y < r.Top + 10)
            {
                if (l.Track == null && Math.Abs(p.X - X(l.Start + rise)) <= 7) return Grab.Rise;
                if (l.Track == null && Math.Abs(p.X - X(l.Start + l.Duration - fall)) <= 7) return Grab.Fall;
            }

            if (p.X > r.Right - Math.Min(Edge, r.Width / 3) && p.X <= r.Right) return Grab.End;
            return p.X < r.Left + Math.Min(Edge, r.Width / 3) && p.X >= r.Left ? Grab.Start : Grab.Move;
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            Down(e.GetPosition(_plot), e.ChangedButton, e.ClickCount, Keyboard.Modifiers);
        }

        private void Down(Point p, MouseButton button, int clicks, ModifierKeys mods)
        {
            Focus();
            _mods = mods;
            _down = p;
            _downTime = TimeAt(p.X);
            _downFrom = _from;
            _downSpan = _span;
            _moved = false;
            if (button == MouseButton.Middle)
            {
                Take(Grab.Pan);
                return;
            }

            var grab = GrabAt(p, out var load);
            if (button == MouseButton.Right)
            {
                if (load != null && !_picked.Contains(load.Id)) PickOne(load.Id);
                Menu(p, load);
                return;
            }

            if (button != MouseButton.Left) return;
            if (p.X < HeaderWidth && p.Y >= RulerHeight)
            {
                if (RowAt(p.Y) is not { } row) return;
                if (p.X > HeaderWidth - 26 && row.Lanes.Count > 0) Switch(row);
                else PickObject?.Invoke(row.Object.Id);
                return;
            }

            if (load != null)
            {
                if (mods.HasFlag(ModifierKeys.Control))
                {
                    if (!_picked.Add(load.Id)) _picked.Remove(load.Id);
                    Picked?.Invoke(PickedLoad);
                    Draw();
                    return;
                }

                if (!_picked.Contains(load.Id)) PickOne(load.Id);
                _hot = load.Id;
                if (clicks == 2)
                {
                    TypeValue(load);
                    return;
                }
            }
            else if (grab is Grab.None or Grab.Cursor)
            {
                if (grab == Grab.None && _picked.Count > 0) PickOne(null);
                grab = Grab.Cursor;
                SetCursor(Snapped(_downTime, null));
            }

            Take(grab);
        }

        private void Take(Grab grab)
        {
            if (grab == Grab.None) return;
            _grab = grab;
            foreach (var r in _rows) _held.Add((r, r.Top, r.Top + r.Height));
            CaptureMouse();
        }

        private void PickOne(string? id)
        {
            _picked.Clear();
            if (id != null) _picked.Add(id);
            Picked?.Invoke(id);
            Draw();
        }

        private void SetCursor(double t)
        {
            _cursor = Math.Max(0, t);
            ShowClock();
            _head.InvalidateVisual();
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (!_checking) Move(e.GetPosition(_plot), Keyboard.Modifiers);
        }

        private void Move(Point p, ModifierKeys mods)
        {
            _mods = mods;
            _pointer = p;
            _inside = p.X >= 0 && p.Y >= 0 && p.X < _plot.ActualWidth && p.Y < _plot.ActualHeight;
            if (_grab == Grab.None)
            {
                if (!_inside) return;
                var grab = GrabAt(p, out var load);
                Hot(load?.Id);
                Cursor = grab switch
                {
                    Grab.Start or Grab.End or Grab.BarStart or Grab.BarEnd => Cursors.SizeWE,
                    Grab.Rise or Grab.Fall => Cursors.Hand,
                    _ => Cursors.Arrow
                };
                return;
            }

            if (!_moved && _grab is not (Grab.Cursor or Grab.Pan or Grab.Bar or Grab.BarStart or Grab.BarEnd) && (p - _down).Length < 3) return;
            _moved = true;
            double dt = (p.X - _down.X) / PlotWidth * _downSpan, total = BarEnd;
            switch (_grab)
            {
                case Grab.Cursor:
                    SetCursor(Snapped(TimeAt(p.X), null));
                    return;
                case Grab.Pan:
                    _from = Math.Max(0, _downFrom - dt);
                    break;
                case Grab.Bar:
                    _from = Math.Max(0, _downFrom + (p.X - _down.X) / PlotWidth * total);
                    break;
                case Grab.BarStart:
                {
                    double end = _downFrom + _downSpan;
                    _from = Math.Max(0, Math.Min(end - 0.002, _downFrom + (p.X - _down.X) / PlotWidth * total));
                    _span = end - _from;
                    break;
                }

                case Grab.BarEnd:
                    _span = Math.Max(0.002, _downSpan + (p.X - _down.X) / PlotWidth * total);
                    break;
                case Grab.New:
                    Over(p);
                    break;
                default:
                    Reshape(p, dt);
                    break;
            }

            Draw();
        }

        /// <summary>The clips held, as they would be let go here.</summary>
        private void Reshape(Point p, double dt)
        {
            if (World?.Loads is not { } loads || _hot == null || loads.FirstOrDefault(l => l.Id == _hot) is not { } held) return;
            _ghosts.Clear();
            _snapLine = double.NaN;
            double zero = Zero(held);
            if (_grab == Grab.Move)
            {
                double start = Snapped(held.Start + zero + dt, held.Duration, _picked) - zero, by = start - held.Start;
                by = Math.Max(by, -loads.Where(l => _picked.Contains(l.Id)).Min(l => l.Start));
                Over(p);
                string? target = _overObject ?? (_inside ? RowAt(p.Y)?.Object.Id : null);
                foreach (var l in loads.Where(l => _picked.Contains(l.Id)))
                {
                    var g = l.Clone();
                    g.Start = Round(l.Start + by);
                    if (target != null && Fits(l, target) && RowAt(_down.Y)?.Object.Id != target) g.Target = target;
                    _ghosts[l.Id] = g;
                }

                return;
            }

            var c = held.Clone();
            double end = held.Start + held.Duration;
            switch (_grab)
            {
                case Grab.Start:
                    c.Start = Round(Math.Max(0, Math.Min(end - 0.001, Snapped(held.Start + zero + dt, null, _picked) - zero)));
                    c.Duration = Round(end - c.Start);
                    break;
                case Grab.End:
                    c.Duration = Round(Math.Max(0.001, Snapped(end + zero + dt, null, _picked) - zero - held.Start));
                    if (c.Repeat > 1) c.Every = Math.Max(c.Every, c.Duration);
                    break;
                case Grab.Rise:
                    c.Rise = Round(Math.Max(0, Math.Min(held.Duration - held.Fall, held.Ramps().Rise + dt)));
                    break;
                case Grab.Fall:
                    c.Fall = Round(Math.Max(0, Math.Min(held.Duration - held.Rise, held.Ramps().Fall - dt)));
                    break;
            }

            _ghosts[held.Id] = c;
        }

        /// <summary>What the pointer holds a clip over in the scene.</summary>
        private void Over(Point p)
        {
            string? id = _inside ? null : ObjectAt?.Invoke(_plot.PointToScreen(p));
            if (id == _overObject) return;
            _overObject = id;
            HeldOver?.Invoke(id);
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!_checking) Up(e.GetPosition(_plot));
        }

        private void Up(Point p)
        {
            if (_grab == Grab.None) return;
            var (grab, moved, over) = (_grab, _moved, _overObject);
            var made = _ghosts.Values.ToList();
            var kind = _new;
            Clear();
            if (grab == Grab.New && kind != null)
            {
                string? id = over ?? (_inside ? TargetFor(kind, RowAt(p.Y)?.Object.Id) : null);
                if (id != null) Add(kind, id, over != null ? _cursor : Math.Max(0, Snapped(TimeAt(p.X), null)));
            }
            else if (moved && made.Count > 0)
            {
                Edit?.Invoke(grab == Grab.Move ? "Klip taşındı" : "Klip değişti", w =>
                {
                    foreach (var g in made)
                    {
                        int i = w.Loads?.FindIndex(l => l.Id == g.Id) ?? -1;
                        if (i >= 0) w.Loads![i] = g;
                    }
                });
            }

            Draw();
        }

        private void Cancel()
        {
            Clear();
            Draw();
        }

        private void Clear()
        {
            _grab = Grab.None;
            _held.Clear();
            _ghosts.Clear();
            _new = null;
            _snapLine = double.NaN;
            if (_overObject != null) HeldOver?.Invoke(null);
            _overObject = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
        }

        private void Hot(string? id)
        {
            if (_hot == id) return;
            _hot = id;
            _plot.InvalidateVisual();
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            var p = e.GetPosition(_plot);
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                double t = TimeAt(Math.Max(HeaderWidth, p.X));
                _span = Math.Max(0.002, Math.Min(1e6, _span * Math.Pow(1.2, -e.Delta / 120.0)));
                _from = Math.Max(0, t - (Math.Max(HeaderWidth, p.X) - HeaderWidth) / PlotWidth * _span);
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) _from = Math.Max(0, _from - e.Delta / 120.0 * _span * 0.1);
            else _scroll -= e.Delta / 120.0 * LaneHeight;
            Draw();
        }

        private static double Round(double t) => Math.Round(t, 6);

        /// <summary>A time by what it lies near: the ruler's lines, the cursor, the run's moment and the clips' ends; a held clip by either of its own ends.</summary>
        private double Snapped(double t, double? length, HashSet<string>? but = null)
        {
            double per = _span / PlotWidth, step = Math.Max(1e-4, Nice(_span / Math.Max(1, PlotWidth / 70)) / 5);
            _snapLine = double.NaN;
            double fine = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-6, per))));
            double plain = Math.Max(0, Math.Round(t / fine) * fine);
            if (!_snap || _mods.HasFlag(ModifierKeys.Alt)) return plain;
            var marks = new List<double> { 0, _cursor };
            if (!double.IsNaN(_now)) marks.Add(_now);
            foreach (var l in World?.Loads ?? new List<TimedLoad>())
            {
                if (but?.Contains(l.Id) == true) continue;
                marks.Add(Zero(l) + l.Start);
                marks.Add(Zero(l) + l.Start + l.Duration);
            }

            double best = 7 * per, found = double.NaN;
            void Try(double at, double mark)
            {
                if (Math.Abs(mark - at) >= best) return;
                best = Math.Abs(mark - at);
                found = t + mark - at;
                _snapLine = mark;
            }

            foreach (double m in marks)
            {
                Try(t, m);
                if (length is { } n) Try(t + n, m);
            }

            if (!double.IsNaN(found)) return Math.Max(0, found);
            double line = Math.Round(t / step) * step;
            return Math.Max(0, Math.Abs(line - t) < 5 * per ? line : plain);
        }

        private static double Nice(double raw)
        {
            double p = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-9, raw)))), m = raw / p;
            return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * p;
        }

        // ------------------------------------------------------------------ what is done to the clips

        public void Add(LoadClipKind kind, string objectId, double time)
        {
            if (kind.OfWorld) objectId = TimedLoad.World;
            if (World == null || Make == null || On(World, objectId) == null || kind.OfWorld != (objectId == TimedLoad.World) || kind.OfJoint != (Moving(World, objectId) != null)) return;
            TimedLoad? made = null;
            Edit?.Invoke(kind.Name + " eklendi", w =>
            {
                made = Make(w, kind, objectId, Round(time));
                made.Id = w.NextId("L");
                (w.Loads ??= new List<TimedLoad>()).Add(made);
            });
            if (made != null) PickOne(made.Id);
        }

        private List<TimedLoad> PickedLoads() => World?.Loads?.Where(l => _picked.Contains(l.Id)).ToList() ?? new List<TimedLoad>();

        private void Change(string status, Action<TimedLoad> change)
        {
            var ids = new HashSet<string>(_picked);
            Edit?.Invoke(status, w =>
            {
                foreach (var l in w.Loads ?? new List<TimedLoad>())
                    if (ids.Contains(l.Id)) change(l);
            });
        }

        public void Delete()
        {
            if (_picked.Count == 0) return;
            var ids = new HashSet<string>(_picked);
            foreach (var l in PickedLoads()) OpenQuietly(l.Target);
            Edit?.Invoke(ids.Count == 1 ? "Klip silindi" : "Klipler silindi", w =>
            {
                w.Loads?.RemoveAll(l => ids.Contains(l.Id));
                if (w.Loads?.Count == 0) w.Loads = null;
            });
            PickOne(null);
        }

        private void OpenQuietly(string id)
        {
            if (!_opened.Contains(id)) _opened.Add(id);   // a lane emptied stays where it was
        }

        /// <summary>The clips again, after themselves.</summary>
        public void Duplicate()
        {
            var of = PickedLoads();
            if (of.Count == 0) return;
            double first = of.Min(l => l.Start), last = of.Max(l => Math.Max(l.End, l.Start + 0.1));
            Put(of, last - first, null, false);
        }

        private void Copy()
        {
            if (_picked.Count == 0) return;
            Clipboard.Clear();
            Clipboard.AddRange(PickedLoads().Select(l => l.Clone()));
        }

        private void Paste(double at, string? objectId)
        {
            if (Clipboard.Count == 0) return;
            Put(Clipboard, at - Clipboard.Min(l => l.Start), objectId, true);
        }

        private void Put(List<TimedLoad> of, double by, string? objectId, bool toMoment)
        {
            if (World == null) return;
            var made = new List<string>();
            var from = of.Select(l => l.Clone()).ToList();
            Edit?.Invoke(from.Count == 1 ? "Klip çoğaltıldı" : "Klipler çoğaltıldı", w =>
            {
                foreach (var l in from)
                {
                    if (objectId != null && Fits(l, objectId)) l.Target = objectId;
                    if (On(w, l.Target) == null) continue;
                    l.Id = w.NextId("L");
                    if (l.When == null || !toMoment) l.Start = Round(Math.Max(0, l.Start + by));   // (a delay after an event is not a moment of the run)
                    (w.Loads ??= new List<TimedLoad>()).Add(l);
                    made.Add(l.Id);
                }
            });
            _picked.Clear();
            foreach (var id in made) _picked.Add(id);
            Picked?.Invoke(PickedLoad);
            Draw();
        }

        /// <summary>The picked clips (none picked: every clip there) cut in two at a time.</summary>
        public void Split(double moment)
        {
            bool Crossed(TimedLoad l) => !l.AtOnce && l.Times == 1 && moment - Zero(l) > l.Start + 1e-6 && moment - Zero(l) < l.Start + l.Duration - 1e-6;
            var ids = new HashSet<string>((World?.Loads ?? new List<TimedLoad>()).Where(l => Crossed(l) && (_picked.Count == 0 || _picked.Contains(l.Id))).Select(l => l.Id));
            if (ids.Count == 0) return;
            Edit?.Invoke("Klip bölündü", w =>
            {
                foreach (var l in w.Loads!.Where(l => ids.Contains(l.Id)).ToList())
                {
                    var late = l.Clone();
                    double at = moment - Zero(l);
                    late.Id = w.NextId("L");
                    late.Start = Round(at);
                    late.Duration = Round(l.Start + l.Duration - at);
                    late.Rise = 0;
                    if (l.HasFunctions)
                    {
                        late.GoOnFrom(at - l.Start, l.Duration);   // [yuk-formul] its functions go on where the first half leaves them
                        l.GoOnFrom(0, l.Duration);
                    }

                    if (l.Track != null) late.Track = l.Track.Skip(3 * Math.Min(l.Track.Length / 3 - 1, (int)Math.Round((at - l.Start) / l.TrackEvery))).ToArray();   // [elle-cekme] the rest of what was recorded
                    l.Duration = Round(at - l.Start);
                    l.Fall = 0;
                    if (l.Kind is TimedLoadKind.Impulse or TimedLoadKind.Twist)
                    {
                        // a blow's own whole is shared out as its time
                        double share = l.Duration / (l.Duration + late.Duration);
                        late.Vector = l.Vector * (1 - share);
                        l.Vector *= share;
                    }

                    w.Loads!.Insert(w.Loads.IndexOf(l) + 1, late);
                }
            });
        }

        private void Switch(Row row)
        {
            var ids = new HashSet<string>(row.Lanes.SelectMany(l => l).Select(l => l.Id));
            bool off = row.Lanes.SelectMany(l => l).Any(l => !l.Off);
            Edit?.Invoke(off ? "İz kapatıldı" : "İz açıldı", w =>
            {
                foreach (var l in w.Loads!.Where(l => ids.Contains(l.Id))) l.Off = off;
            });
        }

        /// <summary>A key while the timeline has the keyboard; false when it is not one of its own.</summary>
        public bool Key(Key key, ModifierKeys mods)
        {
            bool ctrl = mods == ModifierKeys.Control, plain = mods == ModifierKeys.None;
            switch (key)
            {
                case System.Windows.Input.Key.Escape when _grab != Grab.None:
                    Cancel();
                    return true;
                case System.Windows.Input.Key.Delete when plain:
                    Delete();
                    return true;
                case System.Windows.Input.Key.S when plain:
                    Split(_cursor);
                    return true;
                case System.Windows.Input.Key.D when ctrl:
                    Duplicate();
                    return true;
                case System.Windows.Input.Key.C when ctrl:
                    Copy();
                    return true;
                case System.Windows.Input.Key.X when ctrl:
                    Copy();
                    Delete();
                    return true;
                case System.Windows.Input.Key.V when ctrl:
                    Paste(_cursor, null);
                    return true;
                case System.Windows.Input.Key.A when ctrl:
                    foreach (var l in World?.Loads ?? new List<TimedLoad>()) _picked.Add(l.Id);
                    Picked?.Invoke(PickedLoad);
                    Draw();
                    return true;
                case System.Windows.Input.Key.Home when plain:
                    SetCursor(0);
                    _from = 0;
                    Draw();
                    return true;
                case System.Windows.Input.Key.F when plain:
                    Fit();
                    Draw();
                    return true;
                case System.Windows.Input.Key.Left or System.Windows.Input.Key.Right when plain || mods == ModifierKeys.Shift:
                {
                    double step = Nice(_span / Math.Max(1, PlotWidth / 70)) / (plain ? 10 : 1) * (key == System.Windows.Input.Key.Left ? -1 : 1);
                    if (_picked.Count == 0) SetCursor(_cursor + step);
                    else
                    {
                        double by = Math.Max(step, -PickedLoads().Min(l => l.Start));
                        Change("Klip taşındı", l => l.Start = Round(l.Start + by));
                    }

                    return true;
                }
            }

            return false;
        }

        // ------------------------------------------------------------------ menus

        private void Menu(Point p, TimedLoad? load)
        {
            if (World == null) return;
            double time = Math.Max(0, Snapped(TimeAt(Math.Max(HeaderWidth, p.X)), null));
            var m = new ContextMenu();
            MenuItem Item(string text, Action act, string? keys = null, bool on = true)
            {
                var i = new MenuItem { Header = T(text), InputGestureText = keys ?? string.Empty, IsEnabled = on };
                i.Click += (_, _) => act();
                return i;
            }

            if (load != null)
            {
                m.Items.Add(Item("Değer…", () => TypeValue(load)));
                var shape = new MenuItem { Header = T("Dalga biçimi"), IsEnabled = !load.AtOnce && load.Track == null };
                foreach (var (s, name) in Shapes)
                {
                    var which = s;
                    if (TimedLoad.IsWave(s) && load.Kind is TimedLoadKind.Impulse or TimedLoadKind.Twist && TimedLoad.IsWave(s)) continue;
                    var i = Item(name, () => Change("Biçim değişti", l =>
                    {
                        l.Shape = which;
                        if (TimedLoad.IsWave(which) && !(l.Frequency > 0)) l.Frequency = Nice(5 / Math.Max(1e-3, l.Duration));
                    }));
                    i.IsCheckable = true;
                    i.IsChecked = load.Shape == s;
                    shape.Items.Add(i);
                }

                m.Items.Add(shape);
                m.Items.Add(Item("Böl", () => Split(time), "S", !load.AtOnce && load.Times == 1));
                m.Items.Add(Item("Tekrarla", () => Change("Klip tekrarlanıyor", l =>
                {
                    l.Repeat = 5;
                    l.Every = Math.Max(Round(Nice(2 * Math.Max(0.05, l.Duration))), l.Duration);
                }), null, load.Times == 1));
                m.Items.Add(Item(load.Off ? "Aç" : "Kapat", () => Change(load.Off ? "Klip açıldı" : "Klip kapatıldı", l => l.Off = !load.Off)));
                m.Items.Add(new Separator());
                m.Items.Add(Item("Çoğalt", Duplicate, "Ctrl+D"));
                m.Items.Add(Item("Kopyala", Copy, "Ctrl+C"));
                m.Items.Add(Item("Sil", Delete, "Del"));
            }
            else
            {
                string? on = RowAt(p.Y)?.Object.Id ?? SceneObject?.Invoke();
                void Kinds(ItemsControl into, string id)
                {
                    foreach (var kind in LoadClipKind.All.Where(k => k.OfWorld == (id == TimedLoad.World) && k.OfJoint == (Moving(World, id) != null)))
                    {
                        var k = kind;
                        var i = Item(k.Name, () => Add(k, id, time));
                        var icon = new Icon { Size = 14 };
                        icon.SetResourceReference(Icon.DataProperty, k.Icon);
                        icon.SetResourceReference(Icon.ForegroundProperty, k.Brush);
                        i.Icon = icon;
                        into.Items.Add(i);
                    }

                    // [yuk-eklem] and the hinges and slides this part moves on or carries
                    foreach (var j in World.Joints.Where(j => Moving(World, j.Id) != null && (j.ObjectA == id || j.ObjectB == id)).Take(20))
                    {
                        var sub = new MenuItem { Header = JointName(World, j) };
                        Lang.SetKeep(sub, true);
                        Kinds(sub, j.Id);
                        into.Items.Add(sub);
                    }
                }

                if (on != null && on != TimedLoad.World) Kinds(m, on);
                else if (on == null)
                    foreach (var o in World.Objects.Where(o => !o.IsStatic && o.Kind != WorldObjectKind.Empty).Take(60))
                    {
                        var sub = new MenuItem { Header = T(o.Name) };
                        Lang.SetKeep(sub, true);
                        Kinds(sub, o.Id);
                        m.Items.Add(sub);
                    }

                if (m.Items.Count > 0) m.Items.Add(new Separator());
                Kinds(m, TimedLoad.World);
                m.Items.Add(new Separator());
                m.Items.Add(Item("Yapıştır", () => Paste(time, RowAt(p.Y)?.Object.Id), "Ctrl+V", Clipboard.Count > 0));
            }

            m.PlacementTarget = _plot;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }

        public static readonly (TimedLoadShape Shape, string Name)[] Shapes =
        {
            (TimedLoadShape.Constant, "Sabit"), (TimedLoadShape.HalfSine, "Yarım sinüs"), (TimedLoadShape.Sine, "Sinüs"), (TimedLoadShape.Square, "Kare"), (TimedLoadShape.Triangle, "Üçgen")
        };

        /// <summary>[yuk-tetik] What a clip can wait for, as the panel lists it.</summary>
        public static readonly (LoadEvent Event, string Name)[] Events =
        {
            (LoadEvent.Contact, "Değince"), (LoadEvent.Enter, "Bölgeye girince"), (LoadEvent.Exit, "Bölgeden çıkınca"), (LoadEvent.Above, "Pin gerilimi aşınca"),
            (LoadEvent.Below, "Pin gerilimi altına inince"), (LoadEvent.Break, "Kırılınca")
        };

        /// <summary>What a clip waits for, in a word or two on it.</summary>
        public static string EventText(LoadTrigger when) => when.Event switch
        {
            LoadEvent.Above => "> " + when.Level.ToString("0.###", CultureInfo.CurrentCulture) + " V",
            LoadEvent.Below => "< " + when.Level.ToString("0.###", CultureInfo.CurrentCulture) + " V",
            var e => T(Events.First(x => x.Event == e).Name)
        };

        /// <summary>The clip's size typed over it: its vector keeps its way.</summary>
        private void TypeValue(TimedLoad load)
        {
            foreach (var row in _rows)
                for (int k = 0; k < row.Lanes.Count; k++)
                {
                    if (!row.Lanes[k].Contains(load)) continue;
                    var r = ClipRect(row, k, Shown(load));
                    var box = new TextBox { Width = load.HasFunctions ? 220 : 120, Height = LaneHeight - 4, Text = load.OfJoint ? FunctionBox.Shown(load.XOf, load.X) : load.Size ?? load.Vector.Length.ToString("0.####", CultureInfo.CurrentCulture), HorizontalContentAlignment = HorizontalAlignment.Right };
                    string typed = box.Text;
                    if (load.HasFunctions)
                    {
                        box.HorizontalContentAlignment = HorizontalAlignment.Left;
                        box.SetResourceReference(Control.FontFamilyProperty, "F.Mono");
                    }

                    Canvas.SetLeft(box, Math.Max(HeaderWidth + 2, Math.Min(_plot.ActualWidth - box.Width - 4, r.Left)));
                    Canvas.SetTop(box, r.Top - 1);
                    _over.Children.Clear();
                    _over.Children.Add(box);
                    bool done = false;
                    void Close(bool take)
                    {
                        if (done) return;
                        done = true;
                        _over.Children.Remove(box);
                        Focus();
                        if (!take || box.Text == typed) return;
                        string id = load.Id, written = FunctionBox.Clean(box.Text);
                        bool number = double.TryParse(written, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
                        if (!number && TimedLoad.CanFollow(load.Kind) && !load.AtOnce && load.Track == null && TimedLoad.FunctionProblem(written, load.Series) == null)
                        {
                            Edit?.Invoke("Değer değişti", w =>
                            {
                                if (w.Loads?.FirstOrDefault(l => l.Id == id) is not { } l) return;
                                if (l.OfJoint) l.XOf = written;
                                else l.Size = written;   // [yuk-formul] a function of the time typed over the clip
                            });
                            return;
                        }

                        if (!NumberCheck.TryTake(box, out double v, Unit(World, load), load.OfJoint ? -1e9 : 0, 1e9)) return;
                        Edit?.Invoke("Değer değişti", w =>
                        {
                            if (w.Loads?.FirstOrDefault(l => l.Id == id) is not { } l) return;
                            if (l.OfJoint)
                            {
                                (l.X, l.XOf) = (v, null);
                                return;
                            }

                            l.Size = l.Turning ? written : null;
                            double n = l.Vector.Length;
                            l.Vector = n > 1e-12 ? l.Vector * (v / n) : new Vec3(v, 0, 0);
                        });
                    }

                    box.KeyDown += (_, e) =>
                    {
                        if (e.Key is not (System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape)) return;
                        e.Handled = true;
                        Close(e.Key == System.Windows.Input.Key.Enter);
                    };
                    box.LostKeyboardFocus += (_, _) => Close(true);
                    box.Loaded += (_, _) =>
                    {
                        box.Focus();
                        box.SelectAll();
                    };
                    return;
                }
        }

        // ------------------------------------------------------------------ its check

        /// <summary>
        /// --fault timeline: what a person does with the mouse, given to the timeline's own handlers at the places its clips are
        /// drawn at: a clip moved, pulled longer and shorter, eased in, taken to another lane and onto an object in the scene,
        /// cut, copied, deleted and brought back by undo. Each step says what it expected and what came.
        /// </summary>
        public IEnumerable<(string What, bool Ok, string Got)> Check(Func<string, Point?> onScreen, Action undo)
        {
            _checking = true;
            var w = World!;
            Fit();
            Draw();
            Point At(string id, double along, double down = 0.6)
            {
                foreach (var row in _rows)
                    for (int k = 0; k < row.Lanes.Count; k++)
                        foreach (var l in row.Lanes[k].Where(l => l.Id == id))
                        {
                            var r = ClipRect(row, k, Shown(l));
                            return new Point(r.Left + along * r.Width, r.Top + down * r.Height);
                        }

                return new Point(double.NaN, double.NaN);
            }

            void Drag(Point from, Point to, ModifierKeys mods = ModifierKeys.Alt)
            {
                Down(from, MouseButton.Left, 1, ModifierKeys.None);
                Move(from + (to - from) * 0.5, mods);
                Move(to, mods);
                Up(to);
            }

            TimedLoad L(string id) => w.Loads!.First(l => l.Id == id);
            double second = PlotWidth / _span, grain = 3 / second;
            bool Near(double a, double b) => Math.Abs(a - b) <= grain;
            string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

            var first = w.Loads!.First(l => !l.AtOnce && l.Times == 1);
            string id = first.Id;
            double start = first.Start, length = first.Duration;
            Drag(At(id, 0.5), At(id, 0.5) + new Vector(0.4 * second, 0));
            yield return ("klip 0,4 s ileri taşındı", Near(L(id).Start, start + 0.4) && Near(L(id).Duration, length), N(L(id).Start) + " s, " + N(L(id).Duration) + " s");
            undo();
            yield return ("geri alınca yerine döndü", Near(L(id).Start, start), N(L(id).Start));
            Drag(At(id, 1) - new Vector(2, 0), At(id, 1) + new Vector(0.5 * second - 2, 0));
            yield return ("sağ ucundan uzadı", Near(L(id).Duration, length + 0.5) && L(id).Start == start, N(L(id).Duration));
            Drag(At(id, 0) + new Vector(2, 0), At(id, 0) + new Vector(0.3 * second + 2, 0));
            yield return ("sol ucundan kısaldı, sonu yerinde", Near(L(id).Start, start + 0.3) && Near(L(id).Start + L(id).Duration, start + length + 0.5), N(L(id).Start) + " – " + N(L(id).Start + L(id).Duration));
            PickOne(id);
            double rise = L(id).Ramps().Rise;
            var corner = new Point(X(L(id).Start + rise), At(id, 0, 0.1).Y);
            Drag(corner, corner + new Vector(0.2 * second, 0));
            yield return ("girişi yumuşadı", Near(L(id).Rise, rise + 0.2), N(L(id).Rise));
            string other = _rows.First(r => r.Object.Id != L(id).Target).Object.Id;
            double there = RulerHeight + _rows.First(r => r.Object.Id == other).Top - _scroll + LaneHeight / 2, when = L(id).Start;
            Drag(At(id, 0.5), new Point(At(id, 0.5).X, there));
            yield return ("başka ize taşındı", L(id).Target == other && Near(L(id).Start, when), L(id).Target + " " + N(L(id).Start));
            string? aim = w.Objects.Select(o => o.Id).FirstOrDefault(o => o != other && onScreen(o) is { } at && ObjectAt?.Invoke(at) == o);
            if (aim != null)
            {
                Drag(At(id, 0.5), _plot.PointFromScreen(onScreen(aim)!.Value));
                yield return ("3B görünümdeki cisme bırakıldı", L(id).Target == aim, L(id).Target + " (" + aim + ")");
            }
            else yield return ("3B görünümde bir cisim bulunmalı", false, "yok");

            // a kind dragged from the bar onto a lane, as a chip's handler starts it
            int count = w.Loads!.Count;
            _new = LoadClipKind.All[0];
            _grab = Grab.New;
            _moved = true;
            var lane = new Point(X(2.5), RulerHeight + _rows[0].Top - _scroll + LaneHeight / 2);
            Move(lane, ModifierKeys.Alt);
            Up(lane);
            var made = w.Loads[w.Loads.Count - 1];
            yield return ("çubuktan ize kuvvet bırakıldı", w.Loads.Count == count + 1 && made.Kind == TimedLoadKind.Force && Near(made.Start, 2.5) && made.Target == _rows[0].Object.Id && made.Problem() == null, N(made.Start) + " " + made.Target);
            yield return ("yeni klip seçildi", PickedLoad == made.Id, PickedLoad ?? "yok");
            Split(made.Start + 0.25);
            yield return ("bölündü", w.Loads.Count == count + 2 && Near(L(made.Id).Duration, 0.25), w.Loads.Count + ", " + N(L(made.Id).Duration));
            Key(System.Windows.Input.Key.D, ModifierKeys.Control);
            yield return ("Ctrl+D çoğalttı", w.Loads.Count == count + 3, w.Loads.Count.ToString(CultureInfo.InvariantCulture));
            Key(System.Windows.Input.Key.Delete, ModifierKeys.None);
            yield return ("Delete sildi", w.Loads.Count == count + 2, w.Loads.Count.ToString(CultureInfo.InvariantCulture));
            // snapping: let go 4 px from another clip's start, it lands on it
            var mark = w.Loads.First(l => l.Id != id && l.Start > 0.3);
            var from = At(id, 0.5);
            Drag(from, from + new Vector((mark.Start - L(id).Start) * second + 4, 0), ModifierKeys.None);
            yield return ("yapıştı", Math.Abs(L(id).Start - mark.Start) < 1e-9 || Math.Abs(L(id).Start + L(id).Duration - mark.Start) < 1e-9, N(L(id).Start) + " / " + N(mark.Start));
            // one that waits: at the run's start until its event, then from where that was
            var asks = HappenedAt;
            double before = At(id, 0).X, delay = L(id).Start;
            L(id).When = new LoadTrigger { Event = LoadEvent.Contact };
            HappenedAt = _ => null;
            Now = 0.5;
            yield return ("olayı bekleyen klip yerinde", Math.Abs(At(id, 0).X - before) < 0.5, N(At(id, 0).X - before));
            HappenedAt = _ => 0.75;
            Now = 1;
            yield return ("olay olunca klip ona gitti", Math.Abs(At(id, 0).X - before - 0.75 * second) < 1, N(At(id, 0).X - before));
            from = At(id, 0.5);
            Drag(from, from + new Vector(0.25 * second, 0));
            yield return ("olaydan sonraki gecikmesi değişti", Near(L(id).Start, delay + 0.25), N(L(id).Start));
            Now = double.NaN;
            yield return ("koşu durunca başa döndü", Math.Abs(At(id, 0).X - X(L(id).Start)) < 0.5, N(At(id, 0).X));
            HappenedAt = asks;
            double span = _span;
            _checking = false;
            yield return ("ölçek değişmedi", span == _span, N(_span));
        }

        // ------------------------------------------------------------------ the drawing

        public void Draw()
        {
            Arrange();
            _plot.InvalidateVisual();
            _head.InvalidateVisual();
            ShowClock();
        }

        /// <summary>"12 N", with the sign or the axis it goes along where it goes along one.</summary>
        public static string ValueText(TimedLoad l, WorldDocument? world = null)
        {
            if (l.OfJoint) return (l.XOf ?? l.X.ToString(Math.Abs(l.X) >= 100 ? "0" : "0.###", CultureInfo.CurrentCulture)) + " " + Unit(world, l);
            if (l.HasFunctions)
            {
                // [yuk-formul] its functions as written: the size's along its axis, else its parts'
                string unit = " " + TimedLoad.UnitOf(l.Kind);
                string Part(string axis, string? f, double number) => f != null ? axis + " " + f : number != 0 ? axis + " " + number.ToString("0.###", CultureInfo.CurrentCulture) : string.Empty;
                string parts = string.Join(" · ", new[] { Part("X", l.XOf, l.X), Part("Y", l.YOf, l.Y), Part("Z", l.ZOf, l.Z) }.Where(x => x.Length > 0));
                if (l.Size == null) return parts + unit;
                string along = l.Turning ? " · " + parts : l.Vector.LengthSquared > 0 ? ValueText(new TimedLoad { Kind = l.Kind, Vector = l.Vector }) is var plain && plain.LastIndexOfAny(new[] { 'X', 'Y', 'Z' }) is var k && k > 0
                    ? (plain[k - 1] == '−' ? " −" : " ") + plain[k] : string.Empty : string.Empty;
                return l.Size + unit + along;
            }

            var v = l.Vector;
            double n = v.Length;
            string number = n.ToString(n >= 100 ? "0" : n >= 10 ? "0.#" : "0.###", CultureInfo.CurrentCulture) + " " + TimedLoad.UnitOf(l.Kind);
            if (!(n > 0)) return number;
            foreach (var (c, axis) in new[] { (v.X, "X"), (v.Y, "Y"), (v.Z, "Z") })
                if (Math.Abs(Math.Abs(c) - n) < 1e-9 * n) return number + (c < 0 ? " −" : " ") + axis;
            return number;
        }

        private sealed class Plot : FrameworkElement
        {
            private readonly LoadTimeline _t;

            public Plot(LoadTimeline t)
            {
                _t = t;
                ClipToBounds = true;
            }

            protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

            protected override void OnRender(DrawingContext dc)
            {
                double w = ActualWidth, h = ActualHeight;
                if (w < 40 || h < 30) return;
                Brush text = _t.Res("B.Text"), quiet = _t.Res("B.TextSecondary"), line = _t.Res("B.Border"), strong = _t.Res("B.BorderStrong");
                var face = new Typeface("Segoe UI");
                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                FormattedText F(string s, Brush b, double size, double most)
                {
                    var f = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, b, dpi) { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                    f.MaxTextWidth = Math.Max(1, most);
                    return f;
                }

                dc.DrawRectangle(_t.Res("B.Base"), null, new Rect(0, 0, w, h));
                var thin = new Pen(line, 1);
                thin.Freeze();

                // the ruler's lines go down through the lanes
                double step = Nice(_t._span / Math.Max(1, _t.PlotWidth / 70)), minor = step / 5;
                double bottom = h - BarHeight;
                dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, 0, Math.Max(0, w - HeaderWidth), bottom)));
                for (long i = (long)Math.Ceiling(_t._from / step - 1e-9); i * step <= _t._from + _t._span; i++)
                {
                    double x = Math.Round(_t.X(i * step)) + 0.5;
                    dc.DrawLine(thin, new Point(x, RulerHeight), new Point(x, bottom));
                }

                dc.Pop();

                // ---- the lanes
                dc.PushClip(new RectangleGeometry(new Rect(0, RulerHeight, w, Math.Max(0, bottom - RulerHeight))));
                var lit = _t._grab is Grab.Move or Grab.New && _t._inside ? _t.RowAt(_t._pointer.Y) : null;
                foreach (var row in _t._rows)
                {
                    double y = RulerHeight + row.Top - _t._scroll;
                    if (y > bottom || y + row.Height < RulerHeight) continue;
                    if (ReferenceEquals(row, lit)) dc.DrawRectangle(_t.Res("B.Hover"), null, new Rect(HeaderWidth, y, w - HeaderWidth, row.Height));
                    for (int k = 0; k < row.Lanes.Count; k++)
                        foreach (var l in row.Lanes[k])
                            DrawClip(dc, row, k, _t.Shown(l), _t._picked.Contains(l.Id), _t._hot == l.Id, F);
                    dc.DrawRectangle(_t.Res("B.Surface"), null, new Rect(0, y, HeaderWidth, row.Height));
                    bool off = row.Lanes.Count > 0 && row.Lanes.SelectMany(x => x).All(x => x.Off), chosen = _t.SceneObject?.Invoke() == row.Object.Id;
                    if (chosen) dc.DrawRectangle(_t.Res("B.Primary"), null, new Rect(0, y, 2, row.Height));
                    var name = F(T(row.Object.Name), off ? _t.Res("B.TextMuted") : text, 12, HeaderWidth - 40);
                    dc.DrawText(name, new Point(10, y + (LaneHeight - name.Height) / 2));
                    if (row.Lanes.Count > 0) DrawIcon(dc, off ? "I.EyeOff" : "I.Eye", new Point(HeaderWidth - 22, y + (LaneHeight - 14) / 2), 14, quiet);
                    dc.DrawLine(thin, new Point(0, y + row.Height - 0.5), new Point(w, y + row.Height - 0.5));
                }

                // a kind held over a lane, as it would land
                if (_t._grab == Grab.New && _t._new is { } kind && _t._inside && lit != null)
                {
                    double x = _t.X(Math.Max(0, _t.Snapped(_t.TimeAt(_t._pointer.X), null)));
                    dc.DrawRectangle(null, new Pen(_t.Res(kind.Brush), 1.5), new Rect(x, RulerHeight + lit.Top - _t._scroll + 3, kind.Held ? Math.Max(MinClip, _t.X(1) - _t.X(0)) : MinClip, LaneHeight - 6));
                }

                dc.Pop();
                dc.DrawLine(thin, new Point(HeaderWidth - 0.5, 0), new Point(HeaderWidth - 0.5, bottom));

                // ---- the ruler
                dc.DrawRectangle(_t.Res("B.Surface"), null, new Rect(0, 0, w, RulerHeight));
                dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, 0, Math.Max(0, w - HeaderWidth), RulerHeight)));
                for (long i = (long)Math.Ceiling(_t._from / minor - 1e-9); i * minor <= _t._from + _t._span; i++)
                {
                    double x = Math.Round(_t.X(i * minor)) + 0.5;
                    bool main = i % 5 == 0;
                    dc.DrawLine(new Pen(main ? strong : line, 1), new Point(x, main ? RulerHeight - 8 : RulerHeight - 4), new Point(x, RulerHeight));
                    if (!main) continue;
                    var tick = F(Time(i * minor, step), quiet, 10, 80);
                    if (x + 4 + tick.Width < w) dc.DrawText(tick, new Point(x + 4, 2));
                }

                dc.Pop();
                dc.DrawLine(thin, new Point(0, RulerHeight - 0.5), new Point(w, RulerHeight - 0.5));

                // ---- the part of the time in view, its ends to be pulled
                dc.DrawRectangle(_t.Res("B.Surface"), null, new Rect(0, bottom, w, BarHeight));
                var thumb = _t.ThumbRect();
                dc.DrawRoundedRectangle(strong, null, thumb, 3, 3);
                var grip = _t.Res("B.TextSecondary");
                dc.DrawRoundedRectangle(grip, null, new Rect(thumb.Left, thumb.Top, 4, thumb.Height), 2, 2);
                dc.DrawRoundedRectangle(grip, null, new Rect(thumb.Right - 4, thumb.Top, 4, thumb.Height), 2, 2);
                if (_t.RowsHeight > bottom - RulerHeight)
                {
                    double room = bottom - RulerHeight, size = Math.Max(16, room * room / _t.RowsHeight);
                    dc.DrawRectangle(strong, null, new Rect(w - 3, RulerHeight + (room - size) * _t._scroll / Math.Max(1, _t.RowsHeight - room), 3, size));
                }
            }

            private void DrawIcon(DrawingContext dc, string key, Point at, double size, Brush brush)
            {
                if (TryFindResource(key) is not Geometry g) return;
                double s = size / 24;
                dc.PushTransform(new TranslateTransform(at.X, at.Y));
                dc.PushTransform(new ScaleTransform(s, s));
                dc.DrawGeometry(null, new Pen(brush, 1.5 / s) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
                dc.Pop();
                dc.Pop();
            }

            private void DrawClip(DrawingContext dc, Row row, int lane, TimedLoad l, bool picked, bool hot, Func<string, Brush, double, double, FormattedText> f)
            {
                var kind = LoadClipKind.Of(l);
                var colour = _t.Res(l.Off ? "B.TextMuted" : kind.Brush);
                var first = _t.ClipRect(row, lane, l);
                double right = ActualWidth;
                bool bad = l.Problem() != null;
                for (int i = Math.Min(l.Times, 2000) - 1; i >= 0; i--)
                {
                    var r = _t.ClipRect(row, lane, l, i);
                    if (r.Right < HeaderWidth || r.Left > right) continue;
                    dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, r.Top - 2, Math.Max(0, right - HeaderWidth), r.Height + 4)));
                    if (i > 0) dc.PushOpacity(0.55);
                    if (l.AtOnce)
                    {
                        // given at once: a flag at its moment
                        double x = _t.X(l.Start + i * l.Every);
                        var flag = new StreamGeometry();
                        using (var c = flag.Open())
                        {
                            c.BeginFigure(new Point(x, r.Top), true, true);
                            c.LineTo(new Point(x + MinClip, r.Top + r.Height * 0.3), true, false);
                            c.LineTo(new Point(x, r.Top + r.Height * 0.6), true, false);
                        }

                        dc.DrawGeometry(colour, null, flag);
                        dc.DrawLine(new Pen(picked ? _t.Res("B.Text") : colour, 2), new Point(x, r.Top), new Point(x, r.Bottom));
                    }
                    else
                    {
                        dc.DrawRoundedRectangle(_t.Res("B.Raised"), null, r, 3, 3);
                        var shape = ShapeOf(l, r);
                        dc.PushOpacity(0.42);
                        dc.PushClip(new RectangleGeometry(r, 3, 3));
                        dc.DrawGeometry(colour, null, shape);
                        dc.Pop();
                        dc.Pop();
                        var edge = new Pen(bad ? _t.Res("B.Danger") : picked ? _t.Res("B.Text") : colour, picked ? 1.6 : 1);
                        if (l.When != null && !_t._happened.ContainsKey(l.Id)) edge.DashStyle = new DashStyle(new[] { 3.0, 2.0 }, 0);   // [yuk-tetik] it waits
                        dc.DrawRoundedRectangle(null, edge, new Rect(r.X + 0.5, r.Y + 0.5, Math.Max(1, r.Width - 1), r.Height - 1), 3, 3);
                    }

                    if (i > 0) dc.Pop();
                    dc.Pop();
                }

                if (first.Left > right || first.Right < HeaderWidth - 200) return;
                string label = string.IsNullOrEmpty(l.Name) ? ValueText(l, _t.World) : l.Name + " · " + ValueText(l, _t.World);
                if (l.When is { } when) label = EventText(when) + " · " + label;   // [yuk-tetik]
                dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, first.Top, Math.Max(0, right - HeaderWidth), first.Height)));
                double at = l.AtOnce ? _t.X(l.Start) + MinClip + 3 : Math.Max(first.Left, HeaderWidth) + 6, most = l.AtOnce ? Room(row, lane, l, at) : first.Right - at - 4;
                if (l.When != null && most > 18)
                {
                    DrawIcon(dc, "I.Bell", new Point(at, first.Top + (first.Height - 12) / 2), 12, _t.Res(l.Off ? "B.TextMuted" : "B.Text"));
                    at += 16;
                    most -= 16;
                }

                if (most > 14)
                {
                    var t = f(label, _t.Res(l.Off ? "B.TextMuted" : "B.Text"), 11, most);
                    dc.DrawText(t, new Point(at, first.Top + (first.Height - t.Height) / 2));
                }

                if (!l.AtOnce && (picked || hot) && first.Width > 34)
                {
                    var (rise, fall) = l.Ramps();
                    foreach (double x in new[] { _t.X(l.Start + rise), _t.X(l.Start + l.Duration - fall) })
                        dc.DrawRectangle(_t.Res("B.Text"), null, new Rect(Math.Max(first.Left, Math.Min(first.Right - 6, x - 3)), first.Top, 6, 6));
                }

                dc.Pop();
            }

            /// <summary>The room a label has after a flag: to the next clip of its lane.</summary>
            private double Room(Row row, int lane, TimedLoad l, double from)
            {
                double next = row.Lanes[lane].Select(x => _t.Shown(x)).Where(x => x.Id != l.Id && x.Start > l.Start).Select(x => _t.X(x.Start)).DefaultIfEmpty(ActualWidth).Min();
                return Math.Min(next, l.Times > 1 ? _t.X(l.Start + l.Every) : ActualWidth) - from - 4;
            }

            /// <summary>The clip's value over its time as a filled outline: from the bottom up, a wave's two ways either side of its middle.</summary>
            private static Geometry ShapeOf(TimedLoad l, Rect r)
            {
                var (most, wave) = l.Peak();
                double zero = wave ? r.Top + r.Height / 2 : r.Bottom, tall = wave ? r.Height / 2 : r.Height;
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(r.Left, zero), true, true);
                    var (rise, fall) = l.Ramps();
                    if (l.HasFunctions && (l.FollowsThePart || !(most > 0)))
                    {
                        c.LineTo(new Point(r.Left, r.Top), true, false);   // [yuk-formul] what it gives depends on the run: no curve of it
                        c.LineTo(new Point(r.Right, r.Top), true, false);
                    }
                    else if (l.HasFunctions)
                    {
                        int n = (int)Math.Max(8, Math.Min(1200, r.Width));
                        for (int i = 0; i <= n; i++) c.LineTo(new Point(r.Left + r.Width * i / n, zero - l.SignedAt(l.Duration * Math.Min(i + 1e-6, n - 1e-6) / n) / most * tall), true, false);
                    }
                    else if (l.Track == null && l.Shape == TimedLoadShape.Constant)
                    {
                        c.LineTo(new Point(r.Left + rise / l.Duration * r.Width, r.Top), true, false);
                        c.LineTo(new Point(r.Right - fall / l.Duration * r.Width, r.Top), true, false);
                    }
                    else
                    {
                        int n = (int)Math.Max(8, Math.Min(1200, r.Width));
                        for (int i = 0; i <= n; i++) c.LineTo(new Point(r.Left + r.Width * i / n, zero - l.ShapeAt(l.Duration * Math.Min(i + 1e-6, n - 1e-6) / n) * tall), true, false);
                    }

                    c.LineTo(new Point(r.Right, zero), true, false);
                }

                g.Freeze();
                return g;
            }
        }

        /// <summary>The cursor and the run's moment, over the plot: they move without the clips being drawn again.</summary>
        private sealed class Head : FrameworkElement
        {
            private readonly LoadTimeline _t;

            public Head(LoadTimeline t)
            {
                _t = t;
                ClipToBounds = true;
            }

            protected override void OnRender(DrawingContext dc)
            {
                double h = ActualHeight - BarHeight;
                if (h < RulerHeight) return;
                void Line(double time, Brush brush, double wide, bool head)
                {
                    double x = _t.X(time);
                    if (x < HeaderWidth - 1 || x > ActualWidth + 1) return;
                    dc.DrawLine(new Pen(brush, wide), new Point(x, head ? 8 : RulerHeight), new Point(x, h));
                    if (!head) return;
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(new Point(x - 5, 4), true, true);
                        c.LineTo(new Point(x + 5, 4), true, false);
                        c.LineTo(new Point(x + 5, 10), true, false);
                        c.LineTo(new Point(x, 15), true, false);
                        c.LineTo(new Point(x - 5, 10), true, false);
                    }

                    dc.DrawGeometry(brush, null, g);
                }

                if (_t._grab != Grab.None && !double.IsNaN(_t._snapLine)) Line(_t._snapLine, _t.Res("B.Warning"), 1, false);
                Line(_t._cursor, _t.Res("B.TextSecondary"), 1, true);
                if (!double.IsNaN(_t._now)) Line(_t._now, _t.Res("B.Primary"), 1.5, true);
            }
        }
    }
}
