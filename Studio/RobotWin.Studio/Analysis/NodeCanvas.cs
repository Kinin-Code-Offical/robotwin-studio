using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RobotWin.Studio.Editor;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Analysis
{
    /// <summary>[dugum] One node as the canvas draws it: its title, its output and inputs (each with a type), its settings' lines.</summary>
    public sealed class NodeItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public List<string> Lines { get; } = new List<string>();
        public double X { get; set; }
        public double Y { get; set; }
        public List<(string Key, string Label, int Type)> Inputs { get; } = new List<(string, string, int)>();

        /// <summary>Its outputs (an end node has none): a function's one, a timer's Q and ET.</summary>
        public List<(string Key, string Label, int Type)> Outputs { get; } = new List<(string, string, int)>();
    }

    /// <summary>
    /// [dugum] The node editor's canvas, one for the measurement graph and the PLC's FBD: nodes with typed sockets (each
    /// type its colour), links drawn from an output to an input and refused when the types do not fit, the value on each
    /// link while there is one. Drag a node to move it, drag from an output to an input to link (from a linked input to take
    /// its link off and lay it elsewhere), Shift+A or a double-click to add, the wheel to zoom, the right or middle button to
    /// pan. [b50-kucuk-duzenleyiciler] Several are picked with Ctrl or a frame and go together; a right click without a drag
    /// opens the menu, with the common keys (<see cref="EditCommands"/>). The owner keeps the graph; the canvas asks it
    /// (<see cref="Connect"/>, <see cref="CopyOf"/>, <see cref="PasteOf"/>) and tells it what changed.
    /// </summary>
    public sealed class NodeCanvas : FrameworkElement
    {
        public const double NodeWidth = 196, Header = 28, Row = 22, LineHeight = 17;

        public List<NodeItem> Nodes { get; } = new List<NodeItem>();

        public List<(string From, string Output, string To, string Input)> Links { get; } = new List<(string, string, string, string)>();

        /// <summary>Each type's colour (by its number), and its name for a refusal.</summary>
        public Color[] TypeColors { get; set; } = { Color.FromRgb(0x4A, 0x9E, 0xFF), Color.FromRgb(0xF2, 0xB1, 0x3A), Color.FromRgb(0x4C, 0xC3, 0x8A) };

        public string[] TypeNames { get; set; } = { "sinyal", "0/1", "sayı" };

        /// <summary>[plc-fbd] The FBD's pin colours: BOOL green, a number blue, a TIME orange, a variable of any type grey.</summary>
        public static readonly Color[] FbdTypeColors =
        {
            Color.FromRgb(0x4C, 0xC3, 0x8A), Color.FromRgb(0x4A, 0x9E, 0xFF), Color.FromRgb(0xF2, 0xB1, 0x3A), Color.FromRgb(0x9A, 0xA0, 0xA6)
        };

        /// <summary>The value a node's output carries now (node, output; null: none yet), drawn on its links.</summary>
        public Func<string, string, string?>? ValueOf { get; set; }

        /// <summary>Asked when a link is laid (from, output, to, input): null takes it, a text refuses it (shown on the canvas).</summary>
        public Func<string, string, string, string, string?>? Connect { get; set; }

        /// <summary>[plc-fbd] The FBD's pin colours and names on this canvas.</summary>
        public void UseFbdTypes()
        {
            TypeColors = FbdTypeColors;
            TypeNames = new[] { "BOOL", Shell.Lang.T("sayı"), "TIME", Shell.Lang.T("herhangi") };
        }

        /// <summary>The node picked last (null: none).</summary>
        public string? Selected { get; private set; }

        /// <summary>Every node picked.</summary>
        public IReadOnlyCollection<string> Picked => _picked;

        /// <summary>The nodes given as text, to copy.</summary>
        public Func<IReadOnlyCollection<string>, string>? CopyOf { get; set; }

        /// <summary>Puts copied text in with its corner at the point (null: beside the originals); the new nodes' ids.</summary>
        public Func<string, Point?, IReadOnlyList<string>>? PasteOf { get; set; }

        /// <summary>The clipboard format of this graph's nodes.</summary>
        public string ClipFormat { get; set; } = "RobotWin.Nodes";

        /// <summary>The menu's word for adding ("Düğüm ekle").</summary>
        public string AddText { get; set; } = "Düğüm ekle";

        /// <summary>The menu and the common keys.</summary>
        internal EditCommands Commands { get; }

        public event Action? SelectionChanged;

        /// <summary>Nodes were dragged or nudged: each with its new place.</summary>
        public event Action<IReadOnlyList<(string Id, double X, double Y)>>? Moved;

        public event Action<IReadOnlyCollection<string>>? DeleteRequested;
        public event Action<Point>? AddRequested;
        public event Action<string, string>? Unlinked;

        private double _zoom = 1, _ox = 40, _oy = 40;
        private readonly HashSet<string> _picked = new HashSet<string>(StringComparer.Ordinal);
        private string? _dragNode;
        private readonly Dictionary<string, Vector> _grab = new Dictionary<string, Vector>(StringComparer.Ordinal);
        private bool _dragged;
        private Point? _frame;   // a frame being drawn from here (the canvas's own coordinates)
        private HashSet<string> _framed = new HashSet<string>(StringComparer.Ordinal);   // what was picked before it
        private Point? _menuAt;   // the right button went down here and has not moved
        private Point _pasteAt;
        private (string From, string Output)? _dragLink;
        private Point _mouse;
        private Point? _panFrom;
        private string _refusal = "";
        private DateTime _refusedAt;

        public NodeCanvas()
        {
            Focusable = true;
            ClipToBounds = true;
            FocusVisualStyle = null;
            Commands = new EditCommands
            {
                Any = () => _picked.Count > 0,
                Copy = () =>
                {
                    if (CopyOf != null) EditClipboard.Put(ClipFormat, CopyOf(_picked));
                },
                Paste = () => Put(EditClipboard.Get(ClipFormat), _pasteAt),
                CanPaste = () => EditClipboard.Has(ClipFormat),
                Duplicate = () => Put(CopyOf?.Invoke(_picked), null),
                Delete = () => DeleteRequested?.Invoke(_picked.ToList()),
                SelectAll = () => Pick(Nodes.Select(n => n.Id)),
                Own = m =>
                {
                    var at = _pasteAt;
                    if (_picked.Count == 0) m.Items.Add(EditCommands.Item(AddText, () => AddRequested?.Invoke(at), "Shift+A"));
                    m.Items.Add(EditCommands.Item("Sığdır", FitAll, "F"));
                }
            };
        }

        private void Put(string? text, Point? at)
        {
            if (text == null || PasteOf == null) return;
            if (at is { } p) at = new Point(Math.Round(p.X / 4) * 4, Math.Round(p.Y / 4) * 4);
            Pick(PasteOf(text, at));
            Focus();
        }

        public void Select(string? id)
        {
            if (Selected == id && _picked.Count == (id == null ? 0 : 1)) return;
            Pick(id == null ? Array.Empty<string>() : new[] { id });
        }

        /// <summary>Picks these nodes and no other; the last is the one whose settings show.</summary>
        public void Pick(IEnumerable<string> ids)
        {
            var list = ids.ToList();
            _picked.Clear();
            _picked.UnionWith(list);
            Selected = list.Count > 0 ? list[list.Count - 1] : null;
            SelectionChanged?.Invoke();
            InvalidateVisual();
        }

        /// <summary>After the nodes were filled again: what is gone is no longer picked.</summary>
        public void KeepPicked()
        {
            var there = new HashSet<string>(Nodes.Select(n => n.Id), StringComparer.Ordinal);
            if (_picked.IsSubsetOf(there)) return;
            Pick(_picked.Where(there.Contains).OrderBy(id => id == Selected).ToList());
        }

        /// <summary>A refusal shown on the canvas for a few seconds.</summary>
        public void Refuse(string text)
        {
            _refusal = text;
            _refusedAt = DateTime.Now;
            InvalidateVisual();
        }

        /// <summary>Every node in view, at a zoom between 0.5 and 1.25.</summary>
        public void FitAll()
        {
            if (Nodes.Count == 0 || ActualWidth < 10) return;
            double x0 = Nodes.Min(n => n.X), y0 = Nodes.Min(n => n.Y), x1 = Nodes.Max(n => n.X + NodeWidth), y1 = Nodes.Max(n => n.Y + HeightOf(n));
            _zoom = Math.Max(0.5, Math.Min(1.25, Math.Min((ActualWidth - 60) / Math.Max(1, x1 - x0), (ActualHeight - 60) / Math.Max(1, y1 - y0))));
            _ox = (ActualWidth - (x1 - x0) * _zoom) / 2 - x0 * _zoom;
            _oy = (ActualHeight - (y1 - y0) * _zoom) / 2 - y0 * _zoom;
            InvalidateVisual();
        }

        /// <summary>The canvas point (the graph's own coordinates) under a point on screen.</summary>
        public Point ToGraph(Point screen) => new Point((screen.X - _ox) / _zoom, (screen.Y - _oy) / _zoom);

        private Point ToScreen(double x, double y) => new Point(_ox + x * _zoom, _oy + y * _zoom);

        public static double HeightOf(NodeItem n) => Header + n.Outputs.Count * Row + n.Inputs.Count * Row + n.Lines.Count * LineHeight + 8;

        private static Point OutputAt(NodeItem n, int i) => new Point(n.X + NodeWidth, n.Y + Header + i * Row + Row / 2);

        private static Point InputAt(NodeItem n, int i) => new Point(n.X, n.Y + Header + n.Outputs.Count * Row + i * Row + Row / 2);

        private Brush Res(string key, Color fallback) => TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

        private FormattedText Text(string s, Brush brush, double size, Typeface face) =>
            new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size * _zoom, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        private Color TypeColor(int t) => TypeColors[Math.Max(0, Math.Min(TypeColors.Length - 1, t))];

        protected override void OnRender(DrawingContext dc)
        {
            var canvas = Res("B.Canvas", Colors.Black);
            var surface = Res("B.Surface", Colors.Black);
            var border = Res("B.Border", Colors.Gray);
            var text = Res("B.Text", Colors.White);
            var muted = Res("B.TextSecondary", Colors.Gray);
            var accent = Res("B.Accent", Colors.DodgerBlue);
            dc.DrawRectangle(canvas, null, new Rect(0, 0, ActualWidth, ActualHeight));

            // the grid: a dot every 24 units
            double step = 24 * _zoom;
            if (step >= 8)
            {
                var dot = border;
                for (double x = _ox % step; x < ActualWidth; x += step)
                for (double y = _oy % step; y < ActualHeight; y += step)
                    dc.DrawRectangle(dot, null, new Rect(x, y, 1.2, 1.2));
            }

            var byId = Nodes.ToDictionary(n => n.Id);
            // links under the nodes, each in its output's colour, its value on a pill half way
            foreach (var (from, output, to, input) in Links)
            {
                if (!byId.TryGetValue(from, out var a) || !byId.TryGetValue(to, out var b)) continue;
                int i = b.Inputs.FindIndex(p => p.Key == input);
                int o = a.Outputs.FindIndex(p => p.Key == output);
                if (i < 0 || o < 0) continue;
                var p0 = OutputAt(a, o);
                var p1 = InputAt(b, i);
                DrawLink(dc, ToScreen(p0.X, p0.Y), ToScreen(p1.X, p1.Y), TypeColor(a.Outputs[o].Type), _picked.Contains(from) || _picked.Contains(to));
                if (ValueOf?.Invoke(from, output) is { Length: > 0 } value)
                {
                    var s0 = ToScreen(p0.X, p0.Y);
                    var s1 = ToScreen(p1.X, p1.Y);
                    var mid = new Point((s0.X + s1.X) / 2, (s0.Y + s1.Y) / 2);
                    var ft = Text(value, text, 11, Typefaces.Mono);
                    var pill = new Rect(mid.X - ft.Width / 2 - 7 * _zoom, mid.Y - ft.Height / 2 - 2 * _zoom, ft.Width + 14 * _zoom, ft.Height + 4 * _zoom);
                    dc.DrawRoundedRectangle(surface, new Pen(border, 1), pill, pill.Height / 2, pill.Height / 2);
                    dc.DrawText(ft, new Point(pill.X + 7 * _zoom, pill.Y + 2 * _zoom));
                }
            }

            if (_dragLink is { } drag && byId.TryGetValue(drag.From, out var src) && src.Outputs.FindIndex(p => p.Key == drag.Output) is int so && so >= 0)
            {
                var p0 = OutputAt(src, so);
                DrawLink(dc, ToScreen(p0.X, p0.Y), _mouse, TypeColor(src.Outputs[so].Type), true);
            }

            foreach (var n in Nodes)
            {
                var tl = ToScreen(n.X, n.Y);
                var box = new Rect(tl.X, tl.Y, NodeWidth * _zoom, HeightOf(n) * _zoom);
                bool picked = _picked.Contains(n.Id);
                dc.DrawRoundedRectangle(surface, new Pen(picked ? accent : border, picked ? 2 : 1), box, 6 * _zoom, 6 * _zoom);
                // the header: a strip in the output's colour (an end's in the input's), the title
                int kind = n.Outputs.Count > 0 ? n.Outputs[0].Type : n.Inputs.Count > 0 ? n.Inputs[0].Type : 0;
                dc.DrawRectangle(new SolidColorBrush(TypeColor(kind)), null, new Rect(box.X + 1, box.Y + 6 * _zoom, 3 * _zoom, (Header - 12) * _zoom));
                dc.DrawText(Text(Clip(n.Title, 28), text, 12.5, Typefaces.UiSemi), new Point(box.X + 12 * _zoom, box.Y + 6 * _zoom));
                dc.DrawLine(new Pen(border, 1), new Point(box.X, box.Y + Header * _zoom), new Point(box.Right, box.Y + Header * _zoom));
                for (int i = 0; i < n.Outputs.Count; i++)
                {
                    var lbl = Text(n.Outputs[i].Label, muted, 11.5, Typefaces.Ui);
                    var at = OutputAt(n, i);
                    var op = ToScreen(at.X, at.Y);
                    dc.DrawText(lbl, new Point(op.X - lbl.Width - 12 * _zoom, op.Y - lbl.Height / 2));
                    Socket(dc, op, TypeColor(n.Outputs[i].Type), surface);
                }

                for (int i = 0; i < n.Inputs.Count; i++)
                {
                    var ip = InputAt(n, i);
                    var sp = ToScreen(ip.X, ip.Y);
                    var lbl = Text(n.Inputs[i].Label, muted, 11.5, Typefaces.Ui);
                    dc.DrawText(lbl, new Point(sp.X + 12 * _zoom, sp.Y - lbl.Height / 2));
                    Socket(dc, sp, TypeColor(n.Inputs[i].Type), surface);
                }

                double ly = n.Y + Header + n.Outputs.Count * Row + n.Inputs.Count * Row + 2;
                foreach (var line in n.Lines)
                {
                    var lp = ToScreen(n.X + 12, ly);
                    dc.DrawText(Text(Clip(line, 30), muted, 11, Typefaces.Mono), lp);
                    ly += LineHeight;
                }
            }

            if (_frame is Point f)
            {
                var a = ToScreen(f.X, f.Y);
                dc.DrawRectangle(null, new Pen(accent, 1) { DashStyle = DashStyles.Dash }, new Rect(a, _mouse));
            }

            if (_refusal.Length > 0 && (DateTime.Now - _refusedAt).TotalSeconds < 6)
            {
                var ft = new FormattedText(_refusal, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typefaces.Ui, 12, Res("B.Danger", Colors.IndianRed), VisualTreeHelper.GetDpi(this).PixelsPerDip)
                    { MaxTextWidth = Math.Max(50, ActualWidth - 24) };
                dc.DrawRectangle(surface, new Pen(border, 1), new Rect(8, ActualHeight - ft.Height - 18, ft.Width + 16, ft.Height + 10));
                dc.DrawText(ft, new Point(16, ActualHeight - ft.Height - 13));
            }
        }

        private static string Clip(string s, int max) => s.Length <= max ? s : s.Substring(0, max - 1) + "…";

        private void Socket(DrawingContext dc, Point at, Color c, Brush ring) =>
            dc.DrawEllipse(new SolidColorBrush(c), new Pen(ring, 2), at, 6 * _zoom, 6 * _zoom);

        private void DrawLink(DrawingContext dc, Point a, Point b, Color c, bool strong)
        {
            double dx = Math.Max(40 * _zoom, Math.Abs(b.X - a.X) / 2);
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(a, false, false);
                ctx.BezierTo(new Point(a.X + dx, a.Y), new Point(b.X - dx, b.Y), b, true, false);
            }

            g.Freeze();
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(c), (strong ? 3 : 2) * Math.Max(0.75, _zoom)), g);
        }

        // ---- hits ----

        private (NodeItem Node, int Input)? InputUnder(Point screen)
        {
            foreach (var n in Enumerable.Reverse(Nodes))
                for (int i = 0; i < n.Inputs.Count; i++)
                {
                    var p = InputAt(n, i);
                    if ((ToScreen(p.X, p.Y) - screen).Length <= 10) return (n, i);
                }

            return null;
        }

        private (NodeItem Node, int Output)? OutputUnder(Point screen)
        {
            foreach (var n in Enumerable.Reverse(Nodes))
                for (int i = 0; i < n.Outputs.Count; i++)
                {
                    var p = OutputAt(n, i);
                    if ((ToScreen(p.X, p.Y) - screen).Length <= 10) return (n, i);
                }

            return null;
        }

        private NodeItem? NodeUnder(Point screen)
        {
            var g = ToGraph(screen);
            return Enumerable.Reverse(Nodes).FirstOrDefault(n => g.X >= n.X && g.X <= n.X + NodeWidth && g.Y >= n.Y && g.Y <= n.Y + HeightOf(n));
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            Focus();
            _mouse = e.GetPosition(this);
            if (e.ChangedButton == MouseButton.Right || e.ChangedButton == MouseButton.Middle)
            {
                _panFrom = _mouse;
                _menuAt = e.ChangedButton == MouseButton.Right ? _mouse : (Point?)null;
                CaptureMouse();
                e.Handled = true;
                return;
            }

            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2 && NodeUnder(_mouse) == null)
            {
                AddRequested?.Invoke(ToGraph(_mouse));
                e.Handled = true;
                return;
            }

            if (OutputUnder(_mouse) is { } output)
            {
                _dragLink = (output.Node.Id, output.Node.Outputs[output.Output].Key);
            }
            else if (InputUnder(_mouse) is { } input)
            {
                // a linked input: its link comes off and follows the pointer, to be laid elsewhere or dropped
                var (node, i) = input;
                var link = Links.FirstOrDefault(l => l.To == node.Id && l.Input == node.Inputs[i].Key);
                if (link.From != null)
                {
                    Links.Remove(link);
                    Unlinked?.Invoke(link.To, link.Input);
                    _dragLink = (link.From, link.Output);
                }
            }
            else if (NodeUnder(_mouse) is { } n)
            {
                bool more = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
                if (more && _picked.Contains(n.Id)) Pick(_picked.Where(id => id != n.Id).ToList());
                else
                {
                    if (more) Pick(_picked.Concat(new[] { n.Id }).ToList());
                    else if (!_picked.Contains(n.Id)) Select(n.Id);
                    _dragNode = n.Id;
                    _dragged = more;   // with Ctrl the others stay picked when nothing is dragged
                    var g = ToGraph(_mouse);
                    _grab.Clear();
                    foreach (var o in Nodes.Where(o => _picked.Contains(o.Id)).ToList())
                    {
                        _grab[o.Id] = new Vector(g.X - o.X, g.Y - o.Y);
                        Nodes.Remove(o);
                        Nodes.Add(o);   // on top
                    }
                }
            }
            else
            {
                // from an empty place: a frame that picks what it touches
                _framed = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0 ? new HashSet<string>(_picked, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
                _frame = ToGraph(_mouse);
                if (_framed.Count == 0) Select(null);
            }

            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var at = e.GetPosition(this);
            if (_menuAt is Point still && (at - still).Length < 4) return;   // not a drag yet
            _menuAt = null;
            if (_panFrom is Point from)
            {
                _ox += at.X - from.X;
                _oy += at.Y - from.Y;
                _panFrom = at;
            }
            else if (_dragNode != null && Nodes.FirstOrDefault(n => n.Id == _dragNode) is { } n)
            {
                // the one held goes by the grid, the others keep their places beside it
                var g = ToGraph(at);
                double dx = Math.Round((g.X - _grab[n.Id].X) / 4) * 4 - n.X, dy = Math.Round((g.Y - _grab[n.Id].Y) / 4) * 4 - n.Y;
                if (dx != 0 || dy != 0)
                {
                    _dragged = true;
                    foreach (var o in Nodes.Where(o => _picked.Contains(o.Id)))
                    {
                        o.X += dx;
                        o.Y += dy;
                    }
                }
            }

            _mouse = at;
            if (_frame is Point f)
            {
                var r = new Rect(f, ToGraph(at));
                var inside = Nodes.Where(o => r.IntersectsWith(new Rect(o.X, o.Y, NodeWidth, HeightOf(o)))).Select(o => o.Id);
                var now = _framed.Concat(inside).Distinct().ToList();
                if (now.Count != _picked.Count || !now.All(_picked.Contains)) Pick(now);
            }

            if (_panFrom != null || _dragNode != null || _dragLink != null || _frame != null) InvalidateVisual();
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            var at = e.GetPosition(this);
            if (_dragLink is { } drag && InputUnder(at) is { } input)
            {
                var (node, i) = input;
                var refusal = Connect?.Invoke(drag.From, drag.Output, node.Id, node.Inputs[i].Key);
                if (refusal != null) Refuse(refusal);
            }

            string? clicked = _dragNode != null && !_dragged ? _dragNode : null;
            if (_dragNode != null && _dragged) TellMoved();
            bool menu = _menuAt != null && e.ChangedButton == MouseButton.Right;
            _dragNode = null;
            _dragLink = null;
            _panFrom = null;
            _menuAt = null;
            _frame = null;
            ReleaseMouseCapture();
            if (clicked != null) Select(clicked);   // a click on one of several picks it alone
            InvalidateVisual();
            if (!menu) return;
            if (NodeUnder(at) is { } under)
            {
                if (!_picked.Contains(under.Id)) Select(under.Id);
            }
            else Select(null);
            _pasteAt = ToGraph(at);
            Commands.Open(this);
            e.Handled = true;
        }

        private void TellMoved() => Moved?.Invoke(Nodes.Where(n => _picked.Contains(n.Id)).Select(n => (n.Id, n.X, n.Y)).ToList());

        private void Nudge(double dx, double dy)
        {
            foreach (var n in Nodes.Where(n => _picked.Contains(n.Id)))
            {
                n.X += dx;
                n.Y += dy;
            }

            TellMoved();
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            var at = e.GetPosition(this);
            var g = ToGraph(at);
            _zoom = Math.Max(0.35, Math.Min(2.5, _zoom * (e.Delta > 0 ? 1.12 : 1 / 1.12)));
            _ox = at.X - g.X * _zoom;
            _oy = at.Y - g.Y * _zoom;
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            _pasteAt = ToGraph(IsMouseOver ? _mouse : new Point(ActualWidth / 2 - NodeWidth / 2, ActualHeight / 2 - Header));
            Commands.OnKey(this, e);
            if (e.Handled) return;
            double step = Keyboard.Modifiers == ModifierKeys.Shift ? 4 : 24;
            if (_picked.Count > 0 && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                Nudge(e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0, e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _picked.Count > 0)
            {
                Select(null);
                e.Handled = true;
            }
            else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                AddRequested?.Invoke(ToGraph(_mouse));
                e.Handled = true;
            }
            else if (e.Key == Key.Home || (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.None))
            {
                FitAll();
                e.Handled = true;
            }
        }
    }
}
