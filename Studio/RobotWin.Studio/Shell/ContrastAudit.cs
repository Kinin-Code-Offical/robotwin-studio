using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [theme] Finds text that cannot be read: every visible text of a window against what lies behind it (the solid
    /// backgrounds of its ancestors, the translucent ones mixed over the opaque one under them), as WCAG contrast. Text
    /// that falls back to WPF's default black (an element made in code outside the themed tree, a run with its own
    /// colour) shows up here on the dark themes; light-on-light on the light ones. --contrast-report writes it.
    /// [theme] Text over a 3D view (a label on the world, a measurement, a radio link's strength) is judged against the
    /// scene itself: the window's picture around the text (<see cref="Scene"/>), each point mixed with what the text's own
    /// backing lays over it, and the worst of them counts.
    /// </summary>
    public static class ContrastAudit
    {
        /// <summary>
        /// [theme] The window's picture (the snapshot's), the element it was drawn from and its pixels per unit: the scene
        /// under text over a 3D view is read from it. Null: such text is not judged.
        /// </summary>
        public static (System.Windows.Media.Imaging.BitmapSource Picture, Visual Root, double Scale)? Scene
        {
            get => _scene;
            set
            {
                _scene = value;
                _scenePixels = null;
            }
        }

        private static (System.Windows.Media.Imaging.BitmapSource Picture, Visual Root, double Scale)? _scene;
        private static byte[]? _scenePixels;
        /// <summary>Below this, text is hard to read even when large (WCAG's minimum for large text and controls).</summary>
        public const double Minimum = 3.0;

        /// <summary>[ui-kontrast-aa] What small text must reach (WCAG AA's normal text).</summary>
        public const double Normal = 4.5;

        /// <summary>The ratio every text must reach this run (--contrast-min), in place of the size rule; null: <see cref="Needed"/>.</summary>
        public static double? Threshold { get; set; }

        /// <summary>
        /// [ui-kontrast-aa] What a text of this size (DIP, the px WCAG counts) and weight must reach: 3:1 from 24 px, or from
        /// 18.66 px when bold (large text); 4.5:1 below.
        /// </summary>
        public static double Needed(double size, FontWeight weight) =>
            Threshold ?? (size >= 24 || size >= 18.66 && weight.ToOpenTypeWeight() >= 700 ? Minimum : Normal);

        public sealed record Finding(string Text, double Ratio, Color Fore, Color Back, string Where);

        public static List<Finding> Find(DependencyObject root, Color fallback)
        {
            var found = new List<Finding>();
            var seen = new HashSet<DependencyObject>();
            Walk(root, fallback, found, seen);
            return found;
        }

        private static void Walk(DependencyObject d, Color fallback, List<Finding> found, HashSet<DependencyObject> seen)
        {
            if (!seen.Add(d)) return;
            if (d is UIElement u && !u.IsVisible) return;
            switch (d)
            {
                case TextBlock tb:
                    Check(tb, tb.Text, tb.Foreground, fallback, found, Needed(tb.FontSize, tb.FontWeight));
                    foreach (var run in Runs(tb.Inlines))
                        if (run.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue)
                            Check(tb, run.Text, run.Foreground, fallback, found, Needed(run.FontSize, run.FontWeight));
                    break;
                case TextBox box:
                    Check(box, box.Text, box.Foreground, fallback, found, Needed(box.FontSize, box.FontWeight));
                    CheckEdge(box, fallback, found);
                    break;
                case ComboBox pick:
                    CheckEdge(pick, fallback, found);
                    break;
                case ListBoxItem or TreeViewItem when d is Control picked && Selector.GetIsSelected(picked) | picked is TreeViewItem { IsSelected: true }:
                    CheckSelected(picked, fallback, found);
                    break;
                case Border { Name: SelectedRow.LineName } line:
                    CheckPaint(line, line, line.Background, "seçili satır", fallback, found);
                    break;
                case FrameworkElement fe:
                    CheckDrawn(fe, fallback, found);   // text an element draws itself (3D overlays, canvases, charts)
                    break;
            }

            if (d is Visual || d is System.Windows.Media.Media3D.Visual3D)
            {
                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i), fallback, found, seen);
            }
        }

        /// <summary>
        /// [b62-kutu-karsitligi] The edge of what is typed in or picked from, against the panel it stands on: 3:1 (WCAG 1.4.11). A box
        /// drawn with no edge of its own is judged by the frame round it (a search box in its bar), and left alone when
        /// there is none (a table's cell).
        /// </summary>
        private static void CheckEdge(Control box, Color fallback, List<Finding> found)
        {
            if (!box.IsEnabled || box.ActualWidth < 1 || box.ActualHeight < 1) return;
            var edge = Edge(box, 0);
            FrameworkElement on = box;
            if (edge == null)
            {
                DependencyObject? p = Parent(box);
                for (int i = 0; i < 3 && p != null && edge == null; i++, p = Parent(p))
                    if (p is Border { BorderThickness: { Left: > 0, Top: > 0 } } frame) (edge, on) = (frame, frame);
            }

            if (edge != null) CheckPaint(edge, on, edge.BorderBrush, "kutu kenarı", fallback, found);
        }

        /// <summary>The border a control's template draws round it (a combo box's is its button's).</summary>
        private static Border? Edge(DependencyObject d, int depth)
        {
            if (depth > 4) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is Border { BorderThickness: { Left: > 0, Top: > 0 } } b) return b;
                if (Edge(c, depth + 1) is { } inner) return inner;
            }

            return null;
        }

        /// <summary>[b62-kutu-karsitligi] A selected row is told by the line at its left, not by a grey a shade off the panel.</summary>
        private static void CheckSelected(Control row, Color fallback, List<Finding> found)
        {
            if (!row.IsEnabled || row.ActualWidth < 1 || row.ActualHeight < 1) return;
            var line = row.Template?.FindName("Line", row) as Border;
            CheckPaint(line ?? (FrameworkElement)row, row, line is { IsVisible: true } ? line.Background : Brushes.Transparent, "seçili satır", fallback, found);
        }

        /// <summary>A painted mark (an edge, a line) against what lies behind <paramref name="on"/>.</summary>
        private static void CheckPaint(FrameworkElement mark, FrameworkElement on, Brush? paint, string what, Color fallback, List<Finding> found)
        {
            if (Opacity(mark) < 0.35 || paint is not null and not SolidColorBrush || Clipped(on)) return;
            var backs = Behind(on is Border ? Parent(on) ?? on : on, fallback, new Rect(on.RenderSize), out bool scene);
            if (backs == null) return;
            var brush = paint as SolidColorBrush ?? Brushes.Transparent;
            foreach (var back in backs)
            {
                var c = Over(brush.Color, brush.Opacity, back);
                double ratio = Ratio(c, back);
                if (ratio >= (Threshold ?? Minimum) - 0.005) continue;
                found.Add(new Finding(what, ratio, c, back, Path(on) + (scene ? " (3B sahne üstünde)" : string.Empty)));
                return;
            }
        }

        private static IEnumerable<Run> Runs(InlineCollection inlines)
        {
            foreach (var inline in inlines.ToList())
            {
                if (inline is Run r) yield return r;
                else if (inline is Span s)
                    foreach (var inner in Runs(s.Inlines))
                        yield return inner;
            }
        }

        private static void Check(FrameworkElement e, string text, Brush? fore, Color fallback, List<Finding> found, double need)
        {
            if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetterOrDigit)) return;
            if (!e.IsEnabled || e.ActualWidth < 1 || e.ActualHeight < 1) return;   // a disabled control is dimmed on purpose
            if (fore is not SolidColorBrush fs) return;
            if (fs.Color.A * fs.Opacity < 13) return;   // invisible on purpose (the code editor's input layer under its drawn text)
            if (Opacity(e) < 0.35) return;   // faded out (hints, empty placeholders)
            if (Clipped(e)) return;
            var backs = Behind(e, fallback, new Rect(e.RenderSize), out bool scene);
            if (backs == null) return;   // over a picture or a gradient: not judged
            Color worstFore = default, worstBack = default;
            double worst = double.MaxValue;
            foreach (var back in backs)
            {
                var fc = Over(fs.Color, fs.Opacity, back);
                double ratio = Ratio(fc, back);
                if (ratio >= worst) continue;
                worst = ratio;
                worstFore = fc;
                worstBack = back;
            }

            if (worst >= need) return;
            found.Add(new Finding(text.Length > 60 ? text.Substring(0, 60) + "…" : text, worst, worstFore, worstBack, Path(e) + (scene ? " (3B sahne üstünde)" : string.Empty)));
        }

        /// <summary>
        /// [theme] Text an element draws in its own OnRender (a label over a 3D view, a canvas's designators, a chart's axis):
        /// each run of glyphs in what it drew (<see cref="VisualTreeHelper.GetDrawing"/>) against what lies under its middle,
        /// the element's own fills drawn before it over its ancestors' background. A picture or a gradient under it, or a
        /// 3D view with nothing solid behind, leaves it unjudged.
        /// </summary>
        private static void CheckDrawn(FrameworkElement e, Color fallback, List<Finding> found)
        {
            if (!e.IsEnabled || e.ActualWidth < 1 || e.ActualHeight < 1 || Opacity(e) < 0.35) return;
            DrawingGroup? drawing;
            try
            {
                drawing = VisualTreeHelper.GetDrawing(e);
            }
            catch (InvalidOperationException)
            {
                return;
            }

            if (drawing == null) return;
            // fills drawn so far (their shape, in the element's frame); A < 0: something not solid (a picture, a gradient)
            var paints = new List<(Geometry? Shape, Matrix M, Rect Box, Color C, double A)>();

            void Visit(Drawing d, Matrix m, double opacity)
            {
                switch (d)
                {
                    case DrawingGroup g:
                        var gm = g.Transform is { } t ? t.Value * m : m;
                        foreach (var c in g.Children) Visit(c, gm, opacity * g.Opacity);
                        break;
                    case GeometryDrawing gd when gd.Brush != null && gd.Geometry != null:
                        var box = Rect.Transform(gd.Geometry.Bounds, m);
                        if (gd.Brush is SolidColorBrush sb) paints.Add((gd.Geometry, m, box, sb.Color, sb.Color.A / 255.0 * sb.Opacity * opacity));
                        else paints.Add((gd.Geometry, m, box, Colors.Transparent, -1));
                        break;
                    case ImageDrawing or VideoDrawing:
                        paints.Add((null, m, Rect.Transform(d.Bounds, m), Colors.Transparent, -1));
                        break;
                    case GlyphRunDrawing gr when gr.ForegroundBrush is SolidColorBrush fore && gr.GlyphRun.Characters is { Count: > 0 } chars:
                    {
                        string text = new string(chars.ToArray());
                        if (!text.Any(char.IsLetterOrDigit)) break;
                        double fa = fore.Color.A / 255.0 * fore.Opacity * opacity;
                        if (fa < 0.05) break;
                        var r = Rect.Transform(gr.Bounds, m);
                        var mid = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                        var behinds = Behind(e, fallback, r, out bool scene);
                        if (behinds == null) break;
                        Color worstFore = default, worstBack = default;
                        double worst = double.MaxValue;
                        foreach (var behind in behinds)
                        {
                            Color? under = behind;
                            foreach (var (shape, pm, pbox, pc, pa) in paints)
                            {
                                if (!pbox.Contains(mid) || !Covers(shape, pm, r)) continue;
                                if (pa < 0) under = null;
                                else if (pa >= 0.98) under = Color.FromRgb(pc.R, pc.G, pc.B);
                                else if (under is { } u && pa > 0.02) under = Mix(pc, pa, u);
                            }

                            if (under is not { } back) continue;
                            var fc = Mix(fore.Color, fa, back);
                            double ratio = Ratio(fc, back);
                            if (ratio >= worst) continue;
                            worst = ratio;
                            worstFore = fc;
                            worstBack = back;
                        }

                        // [ui-kontrast-aa] the glyphs' size on screen (their em through the drawing's transform) and weight
                        double drawnSize = gr.GlyphRun.FontRenderingEmSize * Math.Sqrt(Math.Abs(m.Determinant));
                        if (worst >= Needed(drawnSize, gr.GlyphRun.GlyphTypeface?.Weight ?? FontWeights.Normal)) break;
                        string shown = text.Trim();
                        found.Add(new Finding(shown.Length > 60 ? shown.Substring(0, 60) + "…" : shown, worst, worstFore, worstBack, Path(e) + (scene ? " (çizim, 3B sahne üstünde)" : " (çizim)")));
                        break;
                    }
                }
            }

            Visit(drawing, Matrix.Identity, 1);
        }

        /// <summary>
        /// [kontrast-tam] Scrolled out of sight: the middle of it lies outside a panel that cuts off what it holds (a list's
        /// row under the button below the list), so nothing of what lies there is behind it.
        /// </summary>
        private static bool Clipped(UIElement e)
        {
            var mid = new Point(e.RenderSize.Width / 2, e.RenderSize.Height / 2);
            // a text that got no room in its row: the layout cuts it off, and its middle is over what follows it
            if (e is FrameworkElement own && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(own) is { } cut && !cut.Bounds.Contains(mid)) return true;
            for (var p = Parent(e); p != null; p = Parent(p))
            {
                if (p is not UIElement on || p is not ScrollContentPresenter && !on.ClipToBounds) continue;
                try
                {
                    if (!new Rect(on.RenderSize).Contains(e.TransformToAncestor(on).Transform(mid))) return true;
                }
                catch (InvalidOperationException)
                {
                    return false;   // not in the same tree (a popup)
                }
            }

            return false;
        }

        /// <summary>
        /// Whether a drawn shape really lies under a text's box: at its middle and at most points around it (a grid of dots
        /// spans the sheet but covers little of it, and one of its dots may fall in the middle of a letter).
        /// </summary>
        private static bool Covers(Geometry? shape, Matrix m, Rect text)
        {
            int hit = 0;
            foreach (var (x, y) in new[] { (0.5, 0.5), (0.25, 0.25), (0.75, 0.25), (0.25, 0.75), (0.75, 0.75) })
                if (Covers(shape, m, new Point(text.X + x * text.Width, text.Y + y * text.Height))) hit++;
                else if (hit == 0) return false;
            return hit >= 3;
        }

        private static bool Covers(Geometry? shape, Matrix m, Point p)
        {
            if (shape == null) return true;   // a picture: its box
            if (!m.HasInverse) return false;
            var inv = m;
            inv.Invert();
            try
            {
                return shape.FillContains(inv.Transform(p));
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static double Opacity(DependencyObject d)
        {
            double o = 1;
            for (var p = d; p != null; p = Parent(p))
                if (p is UIElement u)
                    o *= u.Opacity;
            return o;
        }

        /// <summary>
        /// What the text is drawn on: the ancestors' solid backgrounds, mixed down to the first opaque one. Only what is
        /// drawn counts: a panel's or border's background (a control's own Background shows only through its template's
        /// border, which is in the tree too). Over a 3D view (<paramref name="scene"/>): the scene's pixels around
        /// <paramref name="box"/> (the text, in <paramref name="e"/>'s frame) with those layers over them, one colour each.
        /// Null: not known (a picture, a gradient, a 3D view without the window's picture).
        /// </summary>
        private static List<Color>? Behind(DependencyObject e, Color fallback, Rect box, out bool scene)
        {
            scene = false;
            var layers = new List<(Color C, double A)>();
            DependencyObject? child = null;
            for (var p = e; p != null; child = p, p = Parent(p))
            {
                // A shape drawn under it in the same panel (a letter on a filled dot): that fill is what it stands on.
                if (p is Panel panel && child is UIElement onPath && e is UIElement text)
                {
                    var fill = Under(panel, onPath, text, out bool view);
                    if (view)
                    {
                        // a 3D view under it: the scene around the text, with what lies between over it
                        scene = true;
                        if (SceneAround(text, box) is not { } samples) return null;
                        return samples.Select(sample => Layered(layers, sample)).ToList();
                    }

                    if (fill is { } f)
                    {
                        layers.Add(f);
                        if (f.A >= 0.98) break;
                    }
                }

                Brush? b = p switch
                {
                    TextBlock t => t.Background,
                    Panel x => x.Background,
                    Border x => x.Background,
                    _ => null
                };
                if (b == null) continue;
                if (b is not SolidColorBrush s) return null;
                double a = s.Color.A / 255.0 * s.Opacity;
                if (a < 0.02) continue;
                layers.Add((s.Color, a));
                if (a >= 0.98) break;
            }

            return new List<Color> { Layered(layers, fallback) };
        }

        /// <summary>The layers (topmost first) over <paramref name="under"/>.</summary>
        private static Color Layered(List<(Color C, double A)> layers, Color under)
        {
            var c = under;
            for (int i = layers.Count - 1; i >= 0; i--) c = Mix(layers[i].C, layers[i].A, c);   // A already holds the colour's own alpha
            return c;
        }

        /// <summary>
        /// [theme] The scene's colours around a text over a 3D view: twelve points on a ring 3 px outside its box, read from
        /// the window's picture (<see cref="Scene"/>). Null without the picture or when the text is not in it (a popup).
        /// </summary>
        private static List<Color>? SceneAround(UIElement text, Rect box)
        {
            if (_scene is not { } sc) return null;
            Rect r;
            try
            {
                r = text.TransformToAncestor(sc.Root).TransformBounds(box);
            }
            catch (InvalidOperationException)
            {
                return null;
            }

            var pic = sc.Picture;
            int w = pic.PixelWidth, h = pic.PixelHeight;
            if (_scenePixels == null)
            {
                var conv = pic.Format == PixelFormats.Pbgra32 || pic.Format == PixelFormats.Bgra32 ? pic : new System.Windows.Media.Imaging.FormatConvertedBitmap(pic, PixelFormats.Pbgra32, null, 0);
                _scenePixels = new byte[w * h * 4];
                conv.CopyPixels(_scenePixels, w * 4, 0);
            }

            r.Inflate(3, 3);
            var samples = new List<Color>();
            for (int k = 0; k < 12; k++)
            {
                // four corners, then two points along each side
                double fx = k < 4 ? (k & 1) : (k - 4) % 2 == 0 ? 1.0 / 3 : 2.0 / 3, fy = k < 4 ? (k >> 1) : 0;
                if (k >= 4)
                {
                    int side = (k - 4) / 2;   // top, bottom, left, right
                    if (side == 1) fy = 1;
                    if (side >= 2)
                    {
                        fy = fx;
                        fx = side == 2 ? 0 : 1;
                    }
                }

                int x = (int)Math.Round((r.X + fx * r.Width) * sc.Scale), y = (int)Math.Round((r.Y + fy * r.Height) * sc.Scale);
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                int o = (y * w + x) * 4;
                samples.Add(Color.FromRgb(_scenePixels[o + 2], _scenePixels[o + 1], _scenePixels[o]));
            }

            return samples.Count > 0 ? samples : null;
        }

        /// <summary>
        /// What an element drawn before <paramref name="onPath"/> in <paramref name="panel"/> paints under the text's
        /// middle: a filled shape (a letter on a dot) or a sibling's background (a combo box's button under its text).
        /// </summary>
        private static (Color C, double A)? Under(Panel panel, UIElement onPath, UIElement text, out bool view)
        {
            view = false;
            Point mid;
            try
            {
                mid = text.TransformToAncestor(panel).Transform(new Point(text.RenderSize.Width / 2, text.RenderSize.Height / 2));
            }
            catch (InvalidOperationException)
            {
                return null;   // not in the same tree (a popup)
            }

            int at = panel.Children.IndexOf(onPath);
            for (int i = at - 1; i >= 0; i--)
            {
                if (panel.Children[i] is not UIElement sibling) continue;
                // [theme] a 3D view drawn under it (WPF's, or the picture our GPU renderer shows in its place)
                if (sibling is System.Windows.Controls.Viewport3D or Render.GpuViewport or Image { Source: System.Windows.Interop.D3DImage } && sibling.IsVisible && sibling.Opacity > 0.05)
                {
                    try
                    {
                        if (sibling.TransformToAncestor(panel).TransformBounds(new Rect(sibling.RenderSize)).Contains(mid))
                        {
                            view = true;
                            return null;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }

                if (Paint(sibling, panel, mid, 0) is { } fill) return fill;
            }

            return null;
        }

        /// <summary>The topmost solid paint of <paramref name="e"/>'s tree at <paramref name="at"/> (in <paramref name="panel"/>'s frame).</summary>
        private static (Color C, double A)? Paint(UIElement e, Visual panel, Point at, int depth)
        {
            if (!e.IsVisible || depth > 6) return null;
            Rect box;
            try
            {
                box = e.TransformToAncestor(panel).TransformBounds(new Rect(e.RenderSize));
            }
            catch (InvalidOperationException)
            {
                return null;
            }

            if (!box.Contains(at)) return null;
            int n = VisualTreeHelper.GetChildrenCount(e);
            for (int i = n - 1; i >= 0; i--)
                if (VisualTreeHelper.GetChild(e, i) is UIElement c && Paint(c, panel, at, depth + 1) is { } inner && inner.A >= 0.98)
                    return inner;
            Brush? own = e switch
            {
                Shape s => s.Fill,
                Border x => x.Background,
                Panel x => x.Background,
                _ => null
            };
            if (own is SolidColorBrush sb && sb.Color.A * sb.Opacity > 250) return (sb.Color, 1.0);
            return null;
        }

        private static DependencyObject? Parent(DependencyObject d) =>
            d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

        /// <summary><paramref name="top"/> over <paramref name="under"/> at exactly <paramref name="alpha"/> (the colour's own alpha already in it).</summary>
        private static Color Mix(Color top, double alpha, Color under)
        {
            alpha = Math.Max(0, Math.Min(1, alpha));
            byte M(byte t, byte u) => (byte)Math.Round(t * alpha + u * (1 - alpha));
            return Color.FromRgb(M(top.R, under.R), M(top.G, under.G), M(top.B, under.B));
        }

        private static Color Over(Color top, double alpha, Color under)
        {
            alpha *= top.A / 255.0;
            byte Mix(byte t, byte u) => (byte)Math.Round(t * alpha + u * (1 - alpha));
            return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
        }

        /// <summary>WCAG 2 contrast ratio of two colours, 1 … 21.</summary>
        public static double Ratio(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        private static double Luminance(Color c)
        {
            static double Channel(byte v)
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }

        private static string Path(DependencyObject e)
        {
            var parts = new List<string>();
            for (var p = e; p != null && parts.Count < 6; p = Parent(p))
            {
                if (p is FrameworkElement f && !string.IsNullOrEmpty(f.Name)) parts.Add(f.GetType().Name + "#" + f.Name);
                else if (p is UserControl || p is Page || p is Window) parts.Add(p.GetType().Name);
            }

            if (parts.Count == 0) parts.Add(e.GetType().Name);
            return string.Join(" < ", parts);
        }

        /// <summary>One line per finding, for --contrast-report.</summary>
        public static string Line(Finding f, string page, string theme) =>
            string.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2:0.0}\t#{3:X2}{4:X2}{5:X2} on #{6:X2}{7:X2}{8:X2}\t{9}\t{10}",
                page, theme, f.Ratio, f.Fore.R, f.Fore.G, f.Fore.B, f.Back.R, f.Back.G, f.Back.B, f.Where, f.Text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '));
    }
}
