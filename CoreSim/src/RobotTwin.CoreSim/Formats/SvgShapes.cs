using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [svg-oku] The shapes of an SVG picture in millimetres from its corner, Y down: circles, ellipses, rectangles, lines, polygons and
    /// paths as outlines, moved by every transform above them, their strokes as an attribute, a style or a class gives them, inherited
    /// where they are. The picture's size is its width and height; pixels are 90 to the inch, 72 in what Illustrator wrote, as Fritzing
    /// counts them.
    /// </summary>
    internal sealed class SvgShapes
    {
        private const string Number = @"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?";
        private static readonly Regex Num = new Regex(Number, RegexOptions.Compiled);
        private static readonly Regex NextNum = new Regex(@"\G[\s,]*(" + Number + ")", RegexOptions.Compiled);
        private static readonly Regex NextFlag = new Regex(@"\G[\s,]*([01])", RegexOptions.Compiled);
        private static readonly Regex Measure = new Regex(@"^\s*(" + Number + @")\s*([A-Za-z]*)\s*$", RegexOptions.Compiled);
        private static readonly HashSet<string> Drawn = new HashSet<string>(StringComparer.Ordinal) { "circle", "ellipse", "rect", "line", "polyline", "polygon", "path" };
        private static readonly HashSet<string> Kept = new HashSet<string>(StringComparer.Ordinal) { "defs", "clipPath", "mask", "pattern", "marker", "symbol" };

        private readonly Dictionary<string, Dictionary<string, string>> _classes = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        private readonly Dictionary<XElement, double[]> _matrices = new Dictionary<XElement, double[]>();
        private readonly double _pixel;

        private SvgShapes(string xml)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 1 << 20 };   // Illustrator names its namespaces as entities
            using (var reader = XmlReader.Create(new StringReader(xml), settings)) Root = XDocument.Load(reader).Root!;
            _pixel = 25.4 / (xml.IndexOf("Adobe Illustrator", StringComparison.OrdinalIgnoreCase) >= 0 ? 72 : 90);
            foreach (var sheet in Root.Descendants().Where(e => e.Name.LocalName == "style"))
                foreach (Match rule in Regex.Matches(sheet.Value, @"([^{}]+)\{([^{}]*)\}"))
                    foreach (Match name in Regex.Matches(rule.Groups[1].Value, @"\.([\w-]+)"))
                    {
                        if (!_classes.TryGetValue(name.Groups[1].Value, out var says)) _classes[name.Groups[1].Value] = says = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (var kv in Declarations(rule.Groups[2].Value)) says[kv.Key] = kv.Value;
                    }

            var box = Numbers((string?)Root.Attribute("viewBox"));
            bool boxed = box.Count == 4 && box[2] > 0 && box[3] > 0;
            Width = Millimetres((string?)Root.Attribute("width")) ?? (boxed ? box[2] : 100) * _pixel;
            Height = Millimetres((string?)Root.Attribute("height")) ?? (boxed ? box[3] : 100) * _pixel;
            double sx = boxed ? Width / box[2] : _pixel, sy = boxed ? Height / box[3] : _pixel;
            _matrices[Root] = new[] { sx, 0, 0, sy, boxed ? -box[0] * sx : 0, boxed ? -box[1] * sy : 0 };
        }

        /// <summary>Reads a picture; an <see cref="XmlException"/> when it is no XML.</summary>
        public static SvgShapes Read(string xml) => new SvgShapes(xml);

        public XElement Root { get; }
        public double Width { get; }
        public double Height { get; }

        /// <summary>The element, or the shapes in it when it is a group, as far as they are shown.</summary>
        public IEnumerable<XElement> ShapesOf(XElement e) => e.DescendantsAndSelf().Where(x => Drawn.Contains(x.Name.LocalName) && Shown(x));

        private bool Shown(XElement e) => e.AncestorsAndSelf().All(x => !Kept.Contains(x.Name.LocalName) && Own(x, "display") != "none") && Style(e, "visibility") != "hidden";

        /// <summary>The element's own word on a property, or that of the nearest one above it that has one.</summary>
        public string? Style(XElement e, string name) => e.AncestorsAndSelf().Select(x => Own(x, name)).FirstOrDefault(v => v != null && v != "inherit");

        private string? Own(XElement e, string name)
        {
            if ((string?)e.Attribute("style") is { } style && Declarations(style).TryGetValue(name, out var said)) return said;
            if ((string?)e.Attribute("class") is { } names)
                foreach (string c in Enumerable.Reverse(names.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)))
                    if (_classes.TryGetValue(c, out var rules) && rules.TryGetValue(name, out var ruled)) return ruled;
            return (string?)e.Attribute(name) is { } own ? own.Trim() : null;
        }

        private static Dictionary<string, string> Declarations(string text)
        {
            var says = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string part in text.Split(';'))
                if (part.IndexOf(':') is > 0 and var i) says[part.Substring(0, i).Trim()] = part.Substring(i + 1).Replace("!important", string.Empty).Trim();
            return says;
        }

        /// <summary>The width of the pen a shape is drawn with, in the shape's own units; 0: it has none. A width given without a colour counts: a pad is drawn so.</summary>
        public double Pen(XElement e)
        {
            string? stroke = Style(e, "stroke"), width = Style(e, "stroke-width");
            if (stroke == "none" || stroke == "transparent" || stroke == null && width == null) return 0;
            return PenWidth(e);
        }

        /// <summary>The width written for the pen, whether it has a colour or not.</summary>
        public double PenWidth(XElement e) => Style(e, "stroke-width") is { } width ? Math.Max(0, Units(width)) : 1;

        private static List<double> Numbers(string? text) => text == null ? new List<double>() : Num.Matches(text).Cast<Match>().Select(m => Parse(m.Value)).ToList();

        private static double Parse(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        /// <summary>A length in the picture's own units: "12", "12px", "0.1in".</summary>
        private double Units(string? s)
        {
            if (s == null || !(Measure.Match(s) is { Success: true } m)) return 0;
            return m.Groups[2].Length == 0 || m.Groups[2].Value.Equals("px", StringComparison.OrdinalIgnoreCase) ? Parse(m.Groups[1].Value) : (Millimetres(s) ?? 0) / _pixel;
        }

        private double? Millimetres(string? s)
        {
            if (s == null || !(Measure.Match(s) is { Success: true } m)) return null;
            double? one = m.Groups[2].Value.ToLowerInvariant() switch
            {
                "in" => 25.4, "mm" => 1, "cm" => 10, "mil" => 0.0254, "pt" => 25.4 / 72, "pc" => 25.4 / 6, "px" => _pixel, "" => 25.4 / 90, _ => (double?)null
            };
            return Parse(m.Groups[1].Value) * one is { } v && v > 0 ? v : (double?)null;
        }

        /// <summary>What takes the element's own coordinates to millimetres: (x, y) goes to (a x + c y + e, b x + d y + f).</summary>
        public double[] Matrix(XElement e)
        {
            if (_matrices.TryGetValue(e, out var known)) return known;
            var t = e.Parent != null ? Matrix(e.Parent) : new double[] { 1, 0, 0, 1, 0, 0 };
            if (e.Name.LocalName == "svg")
            {
                double Attr(string n) => Units((string?)e.Attribute(n));
                t = Times(t, new[] { 1, 0, 0, 1, Attr("x"), Attr("y") });
                var box = Numbers((string?)e.Attribute("viewBox"));
                if (box.Count == 4 && box[2] > 0 && box[3] > 0 && Attr("width") > 0 && Attr("height") > 0)
                {
                    double sx = Attr("width") / box[2], sy = Attr("height") / box[3];
                    t = Times(t, new[] { sx, 0, 0, sy, -box[0] * sx, -box[1] * sy });
                }
            }

            foreach (Match m in Regex.Matches((string?)e.Attribute("transform") ?? string.Empty, @"(\w+)\s*\(([^)]*)\)"))
            {
                var a = Numbers(m.Groups[2].Value);
                double A(int i, double none = 0) => i < a.Count ? a[i] : none;
                double turn = A(0) * Math.PI / 180, c = Math.Cos(turn), s = Math.Sin(turn);
                double[]? n = m.Groups[1].Value switch
                {
                    "matrix" when a.Count == 6 => a.ToArray(),
                    "translate" => new[] { 1, 0, 0, 1, A(0), A(1) },
                    "scale" => new[] { A(0, 1), 0, 0, A(1, A(0, 1)), 0, 0 },
                    "rotate" => new[] { c, s, -s, c, A(1) - c * A(1) + s * A(2), A(2) - s * A(1) - c * A(2) },
                    "skewX" => new[] { 1, 0, Math.Tan(turn), 1, 0, 0 },
                    "skewY" => new[] { 1, Math.Tan(turn), 0, 1, 0, 0 },
                    _ => null
                };
                if (n != null) t = Times(t, n);
            }

            return _matrices[e] = t;
        }

        private static double[] Times(double[] t, double[] n) => new[]
        {
            t[0] * n[0] + t[2] * n[1], t[1] * n[0] + t[3] * n[1], t[0] * n[2] + t[2] * n[3], t[1] * n[2] + t[3] * n[3],
            t[0] * n[4] + t[2] * n[5] + t[4], t[1] * n[4] + t[3] * n[5] + t[5]
        };

        /// <summary>A shape's lines (mm), its pen left out; closed ones do not repeat their first point.</summary>
        public List<(List<(double X, double Y)> Points, bool Closed)> Outline(XElement e)
        {
            double A(string n) => Units((string?)e.Attribute(n));
            var lines = new List<(List<(double X, double Y)> Points, bool Closed)>();
            switch (e.Name.LocalName)
            {
                case "circle":
                case "ellipse":
                {
                    double rx = e.Name.LocalName == "circle" ? A("r") : A("rx"), ry = e.Name.LocalName == "circle" ? A("r") : A("ry");
                    if (rx > 0 && ry > 0) lines.Add((Enumerable.Range(0, 72).Select(k => (A("cx") + rx * Math.Cos(k * Math.PI / 36), A("cy") + ry * Math.Sin(k * Math.PI / 36))).ToList(), true));
                    break;
                }

                case "rect":
                {
                    double x = A("x"), y = A("y"), w = A("width"), h = A("height");
                    if (w <= 0 || h <= 0) break;
                    bool hasX = e.Attribute("rx") != null, hasY = e.Attribute("ry") != null;
                    double rx = Math.Min(w / 2, hasX ? A("rx") : hasY ? A("ry") : 0), ry = Math.Min(h / 2, hasY ? A("ry") : hasX ? A("rx") : 0);
                    bool round = rx > 0 && ry > 0;
                    if (!round) rx = ry = 0;
                    var p = new List<(double X, double Y)>();
                    foreach (var (cx, cy, from) in new[] { (x + w - rx, y + ry, -90), (x + w - rx, y + h - ry, 0), (x + rx, y + h - ry, 90), (x + rx, y + ry, 180) })
                        for (int k = 0; k <= (round ? 9 : 0); k++)
                        {
                            double a = (from + 10 * k) * Math.PI / 180;
                            p.Add((cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)));
                        }

                    lines.Add((p, true));
                    break;
                }

                case "line":
                    lines.Add((new List<(double, double)> { (A("x1"), A("y1")), (A("x2"), A("y2")) }, false));
                    break;
                case "polyline":
                case "polygon":
                {
                    var n = Numbers((string?)e.Attribute("points"));
                    var p = Enumerable.Range(0, n.Count / 2).Select(k => (n[2 * k], n[2 * k + 1])).ToList();
                    if (p.Count > 1) lines.Add((p, e.Name.LocalName == "polygon"));
                    break;
                }

                case "path":
                    lines = Path((string?)e.Attribute("d") ?? string.Empty);
                    break;
            }

            var m = Matrix(e);
            foreach (var (points, _) in lines)
                for (int i = 0; i < points.Count; i++) points[i] = (m[0] * points[i].X + m[2] * points[i].Y + m[4], m[1] * points[i].X + m[3] * points[i].Y + m[5]);
            return lines;
        }

        /// <summary>The words written in a group, in the pen strokes the legends of a board are written with (mm).</summary>
        public List<Pcb.Segment2> Lettering(XElement group)
        {
            var strokes = new List<Pcb.Segment2>();
            foreach (var e in group.DescendantsAndSelf().Where(e => e.Name.LocalName == "text" && Shown(e)))
            {
                var m = Matrix(e);
                var parts = e.Elements().Where(t => t.Name.LocalName == "tspan" && (t.Attribute("x") != null || t.Attribute("y") != null)).DefaultIfEmpty(e);
                foreach (var t in parts)
                {
                    double At(string n) => Numbers((string?)t.Attribute(n) ?? (string?)e.Attribute(n)).FirstOrDefault();
                    string words = Regex.Replace(t.Value, @"\s+", " ").Trim();
                    double tall = 0.7 * (Style(t, "font-size") is { } size ? Units(size) : 16), wide = Pcb.StrokeFont.Measure(words, tall);   // capitals are 0.7 of a font's size
                    if (tall <= 0 || words.Length == 0) continue;
                    double x = At("x") - Style(t, "text-anchor") switch { "middle" => wide / 2, "end" => wide, _ => 0 };
                    Pcb.StrokeFont.Draw((x1, y1, x2, y2, _) => strokes.Add(new Pcb.Segment2(m[0] * x1 + m[2] * y1 + m[4], m[1] * x1 + m[3] * y1 + m[5], m[0] * x2 + m[2] * y2 + m[4], m[1] * x2 + m[3] * y2 + m[5])),
                        words, x, At("y"), tall, 0);
                }
            }

            return strokes;
        }

        /// <summary>A path's data as lines: curves in 16 chords, arcs every 5°. What follows a mistake in it is not drawn, as the standard asks.</summary>
        private static List<(List<(double X, double Y)> Points, bool Closed)> Path(string d)
        {
            var lines = new List<(List<(double X, double Y)> Points, bool Closed)>();
            var line = new List<(double X, double Y)>();
            double x = 0, y = 0, sx = 0, sy = 0, cx = 0, cy = 0;   // the pen, where the line began, and the last curve's handle
            char command = '\0', before = '\0';
            int at = 0;

            bool Take(Regex next, out double v)
            {
                var m = next.Match(d, at);
                v = m.Success ? Parse(m.Groups[1].Value) : 0;
                if (m.Success) at = m.Index + m.Length;
                return m.Success;
            }

            void End(bool closed)
            {
                if (closed && line.Count > 2 && Math.Abs(line[0].X - line[line.Count - 1].X) + Math.Abs(line[0].Y - line[line.Count - 1].Y) < 1e-9) line.RemoveAt(line.Count - 1);
                if (line.Count > 1) lines.Add((line, closed));
                line = new List<(double X, double Y)>();
            }

            void To(double nx, double ny)
            {
                if (line.Count == 0) line.Add((x, y));
                line.Add((nx, ny));
                (x, y) = (nx, ny);
            }

            void Curve(double ax, double ay, double bx, double by, double ex, double ey)
            {
                double x0 = x, y0 = y;
                for (int k = 1; k <= 16; k++)
                {
                    double t = k / 16.0, u = 1 - t;
                    To(u * u * u * x0 + 3 * u * u * t * ax + 3 * u * t * t * bx + t * t * t * ex, u * u * u * y0 + 3 * u * u * t * ay + 3 * u * t * t * by + t * t * t * ey);
                }

                (x, y) = (ex, ey);
            }

            while (at < d.Length)
            {
                if (char.IsWhiteSpace(d[at]) || d[at] == ',')
                {
                    at++;
                    continue;
                }

                if (char.IsLetter(d[at])) command = d[at++];
                else if (command == '\0' || command == 'Z' || command == 'z') break;
                bool relative = char.IsLower(command);
                double ox = relative ? x : 0, oy = relative ? y : 0;
                char kind = char.ToUpperInvariant(command);
                var a = new double[7];
                int needs = kind switch { 'M' or 'L' or 'T' => 2, 'H' or 'V' => 1, 'C' => 6, 'S' or 'Q' => 4, 'A' => 7, 'Z' => 0, _ => -1 };
                bool read = needs >= 0;
                for (int k = 0; k < needs && read; k++) read = Take(kind == 'A' && (k == 3 || k == 4) ? NextFlag : NextNum, out a[k]);
                if (!read) break;
                switch (kind)
                {
                    case 'M':
                        End(false);
                        (x, y) = (sx, sy) = (ox + a[0], oy + a[1]);
                        command = relative ? 'l' : 'L';   // the pairs after it are lines
                        break;
                    case 'L': To(ox + a[0], oy + a[1]); break;
                    case 'H': To(ox + a[0], y); break;
                    case 'V': To(x, oy + a[0]); break;
                    case 'C':
                        (cx, cy) = (ox + a[2], oy + a[3]);
                        Curve(ox + a[0], oy + a[1], cx, cy, ox + a[4], oy + a[5]);
                        break;
                    case 'S':
                    {
                        double hx = before is 'C' or 'S' ? 2 * x - cx : x, hy = before is 'C' or 'S' ? 2 * y - cy : y;
                        (cx, cy) = (ox + a[0], oy + a[1]);
                        Curve(hx, hy, cx, cy, ox + a[2], oy + a[3]);
                        break;
                    }

                    case 'Q':
                    case 'T':
                    {
                        (cx, cy) = kind == 'Q' ? (ox + a[0], oy + a[1]) : before is 'Q' or 'T' ? (2 * x - cx, 2 * y - cy) : (x, y);
                        double ex = ox + a[kind == 'Q' ? 2 : 0], ey = oy + a[kind == 'Q' ? 3 : 1];
                        Curve(x + 2 * (cx - x) / 3, y + 2 * (cy - y) / 3, ex + 2 * (cx - ex) / 3, ey + 2 * (cy - ey) / 3, ex, ey);
                        break;
                    }

                    case 'A':
                        foreach (var (px, py) in Arc(x, y, a[0], a[1], a[2], a[3] > 0, a[4] > 0, ox + a[5], oy + a[6])) To(px, py);
                        break;
                    case 'Z':
                        End(true);
                        (x, y) = (sx, sy);
                        break;
                }

                before = kind;
            }

            End(false);
            return lines;
        }

        /// <summary>An elliptical arc's points after its first, from its ends as SVG gives them (its appendix B.2.4).</summary>
        private static IEnumerable<(double X, double Y)> Arc(double x1, double y1, double rx, double ry, double turn, bool large, bool sweep, double x2, double y2)
        {
            rx = Math.Abs(rx);
            ry = Math.Abs(ry);
            if (rx > 0 && ry > 0 && (x1 != x2 || y1 != y2))
            {
                double p = turn * Math.PI / 180, c = Math.Cos(p), s = Math.Sin(p);
                double u = c * (x1 - x2) / 2 + s * (y1 - y2) / 2, v = -s * (x1 - x2) / 2 + c * (y1 - y2) / 2;
                double over = u * u / (rx * rx) + v * v / (ry * ry);
                if (over > 1) (rx, ry) = (rx * Math.Sqrt(over), ry * Math.Sqrt(over));
                double q = rx * rx * v * v + ry * ry * u * u, k = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - q) / q));
                double cu = k * rx * v / ry, cv = -k * ry * u / rx;
                double cx = c * cu - s * cv + (x1 + x2) / 2, cy = s * cu + c * cv + (y1 + y2) / 2;
                double from = Math.Atan2((v - cv) / ry, (u - cu) / rx), angle = Math.Atan2((-v - cv) / ry, (-u - cu) / rx) - from;
                if (sweep && angle < 0) angle += 2 * Math.PI;
                else if (!sweep && angle > 0) angle -= 2 * Math.PI;
                int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(angle) / (Math.PI / 36)));
                for (int i = 1; i < n; i++)
                {
                    double t = from + angle * i / n;
                    yield return (cx + rx * c * Math.Cos(t) - ry * s * Math.Sin(t), cy + rx * s * Math.Cos(t) + ry * c * Math.Sin(t));
                }
            }

            yield return (x2, y2);
        }
    }
}
