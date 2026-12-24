using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Libraries
{
    // [libs] Fritzing parts (.fzpz = zip of a .fzp module description and SVG views):
    // metadata, connectors → pins, breadboard SVG kept as a flat picture, PCB SVG pads
    // turned into a footprint when they can be located, otherwise a 1×N header.

    public sealed class FritzingPart
    {
        public string ModuleId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Label { get; set; } = "U";
        public string Author { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string Family { get; set; } = string.Empty;
        public List<string> Tags { get; } = new List<string>();
        public Dictionary<string, string> Properties { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<(string Id, string Name, string Type, string Description)> Connectors { get; } = new List<(string, string, string, string)>();

        /// <summary>[fritzing-ped] Connectors joined inside the part (its two GND pins, a button's legs), by their places in <see cref="Connectors"/>.</summary>
        public List<List<int>> Joined { get; } = new List<List<int>>();
        public string? BreadboardSvg { get; set; }
        public string? PcbSvg { get; set; }
        public Footprint? Footprint { get; set; }
        public ImportLog Log { get; } = new ImportLog();
        public string File { get; set; } = string.Empty;
    }

    public static class FritzingImporter
    {
        private const long MaxSvg = 4 * 1024 * 1024;

        /// <param name="mayRead">[parca-al-api] Whether a picture beside a loose .fzp may be read; null: any.</param>
        public static FritzingPart Read(string path, Func<string, bool>? mayRead = null)
        {
            var part = new FritzingPart { File = path };
            try
            {
                if (path.EndsWith(".fzpz", StringComparison.OrdinalIgnoreCase)) ReadArchive(path, part);
                else if (path.EndsWith(".fzp", StringComparison.OrdinalIgnoreCase)) ReadFzp(System.IO.File.ReadAllText(path), part, name => FindLoose(path, name, mayRead));
                else part.Log.Error("Fritzing parçası değil (.fzpz veya .fzp bekleniyordu).", path);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is XmlException || ex is UnauthorizedAccessException)
            {
                part.Log.Error("okunamadı: " + Told.Of(ex).Turkish, path);
            }

            return part;
        }

        private static string? FindLoose(string fzpPath, string image, Func<string, bool>? mayRead)
        {
            // Loose .fzp: SVGs live in ../svg/core/<view>/<file>.
            string? dir = Path.GetDirectoryName(Path.GetFullPath(fzpPath));
            for (int up = 0; up < 3 && dir != null; up++, dir = Path.GetDirectoryName(dir))
            {
                foreach (var candidate in new[] { "core", "contrib", "user", "obsolete" }.Select(d => Path.Combine(dir, "svg", d, image)).Append(Path.Combine(dir, image)))
                {
                    if (mayRead?.Invoke(candidate) != false && System.IO.File.Exists(candidate) && new FileInfo(candidate).Length < MaxSvg) return System.IO.File.ReadAllText(candidate);
                }
            }

            return null;
        }

        private static void ReadArchive(string path, FritzingPart part)
        {
            using var zip = ZipFile.OpenRead(path);
            var fzp = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".fzp", StringComparison.OrdinalIgnoreCase));
            if (fzp == null)
            {
                part.Log.Error(".fzpz içinde .fzp parça tanımı yok.", path);
                return;
            }

            string Text(ZipArchiveEntry e)
            {
                using var r = new StreamReader(e.Open(), Encoding.UTF8);
                return r.ReadToEnd();
            }

            ReadFzp(Text(fzp), part, image =>
            {
                // In an .fzpz "breadboard/foo.svg" is stored flat as "svg.breadboard.foo.svg".
                string flat = "svg." + image.Replace('/', '.').Replace('\\', '.');
                var e = zip.Entries.FirstOrDefault(x => x.Name.Equals(flat, StringComparison.OrdinalIgnoreCase))
                        ?? zip.Entries.FirstOrDefault(x => x.Name.EndsWith(Path.GetFileName(image), StringComparison.OrdinalIgnoreCase) && x.Name.StartsWith("svg.", StringComparison.OrdinalIgnoreCase)
                                                           && x.Name.IndexOf(image.Split('/')[0], StringComparison.OrdinalIgnoreCase) >= 0);
                return e != null && e.Length < MaxSvg ? Text(e) : null;
            });
        }

        private static void ReadFzp(string xml, FritzingPart part, Func<string, string?> openImage)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 32 * 1024 * 1024 };
            XDocument doc;
            using (var reader = XmlReader.Create(new StringReader(xml), settings)) doc = XDocument.Load(reader);
            var m = doc.Root;
            if (m == null || m.Name.LocalName != "module")
            {
                part.Log.Error("Fritzing .fzp değil: kök öğe <module> olmalı.", part.File);
                return;
            }

            string El(string name) => m.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? string.Empty;
            part.ModuleId = (string?)m.Attribute("moduleId") ?? string.Empty;
            part.Title = El("title");
            part.Label = El("label").Length > 0 ? El("label") : "U";
            part.Author = El("author");
            part.Version = El("version");
            part.Description = Regex.Replace(Regex.Replace(El("description"), "<[^>]+>", " "), @"\s+", " ").Trim();
            foreach (var t in m.Descendants().Where(e => e.Name.LocalName == "tag")) part.Tags.Add(t.Value.Trim());
            foreach (var p in m.Descendants().Where(e => e.Name.LocalName == "property"))
            {
                string key = (string?)p.Attribute("name") ?? string.Empty;
                if (key.Length > 0) part.Properties[key] = p.Value.Trim();
            }

            part.Family = part.Properties.TryGetValue("family", out var fam) ? fam : string.Empty;
            if (part.Title.Length == 0) part.Title = part.ModuleId.Length > 0 ? part.ModuleId : "Fritzing parçası";

            // the part's own; the gates of a part drawn in pieces name them again
            var read = new List<((string Id, string Name, string Type, string Description) Connector, PcbPlace Place)>();
            foreach (var c in m.Elements().Where(e => e.Name.LocalName == "connectors").Elements().Where(e => e.Name.LocalName == "connector"))
            {
                string id = (string?)c.Attribute("id") ?? string.Empty;
                string name = (string?)c.Attribute("name") ?? id;
                string type = (string?)c.Attribute("type") ?? "male";
                string desc = c.Elements().FirstOrDefault(e => e.Name.LocalName == "description")?.Value.Trim() ?? string.Empty;
                if (id.Length == 0) continue;
                var places = c.Descendants().Where(e => e.Name.LocalName == "pcbView").SelectMany(e => e.Elements()).Where(e => e.Name.LocalName == "p").ToList();
                string? shape = places.Select(e => ((string?)e.Attribute("svgId"))?.Trim()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
                read.Add(((id, name, type, desc), new PcbPlace
                {
                    Shapes = shape != null ? new[] { shape } : new[] { id + "pin", id + "pad" },
                    OnTop = shape != null && places.All(e => (string?)e.Attribute("layer") == "copper1"),
                    OnBottom = shape != null && places.Any(e => (string?)e.Attribute("layer") == "copper0") && places.All(e => (string?)e.Attribute("layer") != "copper1"),
                    Off = places.Any(e => (string?)e.Attribute("hybrid") == "yes")
                }));
            }

            // connector0, connector1 … in numeric order.
            read = read.OrderBy(c => ConnectorIndex(c.Connector.Id)).ToList();
            part.Connectors.AddRange(read.Select(c => c.Connector));
            if (part.Connectors.Count == 0) part.Log.Error("parçada bağlantı noktası (connector) yok.", part.File);
            foreach (var bus in m.Elements().Where(e => e.Name.LocalName == "buses").Elements().Where(e => e.Name.LocalName == "bus"))
            {
                var ids = new HashSet<string>(bus.Descendants().Select(e => (string?)e.Attribute("connectorId") ?? string.Empty), StringComparer.Ordinal);
                var members = Enumerable.Range(0, read.Count).Where(i => ids.Contains(read[i].Connector.Id)).ToList();
                if (members.Count > 1) part.Joined.Add(members);
            }

            string? Image(string view)
            {
                // the part's own views, not a connector's, which may stand before them
                var layers = m.Descendants().FirstOrDefault(e => e.Name.LocalName == "layers" && e.Parent!.Name.LocalName == view && !string.IsNullOrWhiteSpace((string?)e.Attribute("image")));
                string img = (string?)layers?.Attribute("image") ?? string.Empty;
                return img.Length > 0 ? openImage(img) : null;
            }

            part.BreadboardSvg = Image("breadboardView");
            if (part.BreadboardSvg == null) part.Log.Warn("breadboard görünümü (SVG) bulunamadı; parça resimsiz alınacak.", part.File);
            part.PcbSvg = Image("pcbView");
            part.Footprint = part.PcbSvg != null ? PcbFootprint(part, read.Select(c => c.Place).ToList()) : null;
            if (part.Footprint == null)
            {
                part.Log.Warn($"PCB görünümünden pad konumları çıkarılamadı; 1×{part.Connectors.Count} header (2.54 mm) kılıfı üretildi — Parça oluşturucuda değiştirebilirsiniz.", part.File);
            }

            if (part.Joined.Count > 0) part.Log.Info($"Parçanın içinde birbirine bağlı bacaklar: {part.Joined.Count} grup, {part.Joined.Sum(g => g.Count)} bacak.", part.File);
            part.Log.Info("Fritzing parçalarının elektriksel modeli yoktur (yalnız bağlantı noktaları); bir model Parça oluşturucuda eklenebilir.", part.File);
        }

        private static int ConnectorIndex(string id)
        {
            var m = Regex.Match(id, @"(\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, out int n) ? n : int.MaxValue;
        }

        // ------------------------------------------------------------------ PCB SVG → footprint

        /// <summary>What draws a connector on the board: the shape's id in the picture; on one side's copper alone; or nothing there.</summary>
        private sealed class PcbPlace
        {
            public string[] Shapes = Array.Empty<string>();
            public bool OnTop, OnBottom, Off;
        }

        private static Footprint? PcbFootprint(FritzingPart part, List<PcbPlace> places)
        {
            try
            {
                var svg = SvgShapes.Read(part.PcbSvg!);
                var byId = new Dictionary<string, XElement>(StringComparer.Ordinal);
                foreach (var e in svg.Root.DescendantsAndSelf())
                    if ((string?)e.Attribute("id") is { } id && !byId.ContainsKey(id)) byId[id] = e;

                var pads = new List<Pad>();
                var taken = new HashSet<XElement>();
                var without = new List<string>();
                for (int i = 0; i < part.Connectors.Count; i++)
                {
                    var shape = places[i].Off ? null : places[i].Shapes.Select(id => byId.TryGetValue(id, out var e) ? e : null).FirstOrDefault(e => e != null);
                    if (shape != null) taken.UnionWith(shape.DescendantsAndSelf());
                    var layers = new HashSet<string>(shape?.Ancestors().Select(e => (string?)e.Attribute("id") ?? string.Empty) ?? Array.Empty<string>(), StringComparer.Ordinal);
                    if (shape != null && PadOf(svg, shape, places[i].OnTop && !layers.Contains("copper0")) is { } pad)
                    {
                        pad.Name = (i + 1).ToString(CultureInfo.InvariantCulture);
                        if (!pad.IsThroughHole && !places[i].OnTop && (places[i].OnBottom || layers.Contains("copper0") && !layers.Contains("copper1"))) pad.Layer = CopperLayer.Bottom;
                        pads.Add(pad);
                    }
                    else without.Add(part.Connectors[i].Name);
                }

                if (pads.Count == 0) return null;
                if (without.Count > 0) part.Log.Warn($"PCB görünümünde pedi olmayan bağlantı noktaları: {string.Join(", ", without.Take(12))}{(without.Count > 12 ? " …" : string.Empty)}", part.File);
                foreach (var e in svg.ShapesOf(svg.Root).Where(e => e.Name.LocalName is "circle" or "ellipse" && !taken.Contains(e)
                                                                    && e.AncestorsAndSelf().Any(a => (string?)a.Attribute("id") is { } id && (id == "copper0" || id.IndexOf("nonconn", StringComparison.OrdinalIgnoreCase) >= 0))))
                    if (HoleOf(svg, e) is { } hole && !pads.Any(p => Math.Abs(p.X - hole.X) + Math.Abs(p.Y - hole.Y) < 0.05)) pads.Add(hole);
                double mx = (pads.Min(p => p.X) + pads.Max(p => p.X)) / 2, my = (pads.Min(p => p.Y) + pads.Max(p => p.Y)) / 2;
                var fp = new Footprint { Id = "FZ_" + Regex.Replace(part.Title, "[^A-Za-z0-9_.-]+", "_"), Description = "Fritzing PCB görünümünden: " + part.Title, Height = 5 };
                foreach (var p in pads)
                {
                    p.X = Math.Round(p.X - mx, 4);
                    p.Y = Math.Round(p.Y - my, 4);
                    fp.Pads.Add(p);
                }

                Legend(svg, fp, mx, my);
                fp.FitCourtyard();
                part.Log.Info($"PCB görünümünden {pads.Count(p => p.Name.Length > 0)} pad konumu okundu ({Inv.Mm(svg.Width)}×{Inv.Mm(svg.Height)} mm).", part.File);
                return fp;
            }
            catch (Exception ex) when (ex is XmlException || ex is FormatException || ex is InvalidOperationException || ex is NullReferenceException)
            {
                part.Log.Warn("PCB SVG okunamadı: " + Told.Of(ex).Turkish, part.File);
                return null;
            }
        }

        /// <summary>
        /// [fritzing-ped] The pad a shape, or the shapes of a group, draws: as large as they are with their pens. A ring is a plated hole:
        /// the round shape's diameter less its pen's width, as Fritzing drills it; on the top copper alone it is no hole.
        /// </summary>
        private static Pad? PadOf(SvgShapes svg, XElement element, bool surface)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, drill = 0, most = 0, corner = 0;
            var shape = PadShape.Rect;
            foreach (var e in svg.ShapesOf(element))
            {
                var lines = svg.Outline(e);
                if (lines.Count == 0) continue;
                var m = svg.Matrix(e);
                double pen = svg.Pen(e);
                // a circle on both coppers is a hole's ring, whether its pen has a colour, or is named, or not
                if (e.Name.LocalName == "circle" && !surface && svg.PenWidth(e) * Math.Sqrt(Math.Abs(m[0] * m[3] - m[1] * m[2])) < lines[0].Points.Max(p => p.X) - lines[0].Points.Min(p => p.X)) pen = svg.PenWidth(e);
                double penX = pen * Math.Sqrt(m[0] * m[0] + m[2] * m[2]), penY = pen * Math.Sqrt(m[1] * m[1] + m[3] * m[3]);
                var (x0, y0, x1, y1, area) = Extent(lines.SelectMany(l => l.Points).ToList(), lines.Where(l => l.Closed).Select(l => l.Points).DefaultIfEmpty(new List<(double X, double Y)>()).First());
                double w = x1 - x0, h = y1 - y0;
                (minX, minY, maxX, maxY) = (Math.Min(minX, x0 - penX / 2), Math.Min(minY, y0 - penY / 2), Math.Max(maxX, x1 + penX / 2), Math.Max(maxY, y1 + penY / 2));

                // the hole: inside a ring's pen, or a round outline within the first one
                if (drill == 0 && !surface)
                {
                    if (pen > 0 && (Round(w, h, area) || e.Name.LocalName == "circle")) drill = Math.Max(0, Math.Min(w - penX, h - penY));
                    foreach (var inner in lines.Skip(1).Where(l => l.Closed).Select(l => Extent(l.Points, l.Points)))
                        if (Round(inner.X1 - inner.X0, inner.Y1 - inner.Y0, inner.Area) && inner.X1 - inner.X0 < w && inner.X0 > x0 && inner.Y0 > y0 && inner.X1 < x1 && inner.Y1 < y1)
                            drill = Math.Max(drill, inner.X1 - inner.X0 - penX);
                }

                double covers = (w + penX) * (h + penY) * (area > 0 ? area / (w * h) : 1);   // of a ring and the square round it the square
                if (covers <= most) continue;
                most = covers;
                double low = Math.Min(w, h), full = w * h, cut = full - area;   // what its corners leave of the rectangle round it
                shape = area <= 0 || cut < 0.02 * full ? PadShape.Rect : Round(w, h, area) ? PadShape.Circle : Math.Abs(cut - (1 - Math.PI / 4) * low * low) < 0.03 * full ? PadShape.Oval : PadShape.RoundRect;
                corner = shape == PadShape.RoundRect ? Math.Min(0.5, Math.Sqrt(cut / (4 - Math.PI)) / low) : 0.25;
            }

            if (maxX - minX < 0.05 && maxY - minY < 0.05) return null;   // a point that marks a place, with no copper
            double width = Math.Round(maxX - minX, 4), height = Math.Round(maxY - minY, 4);
            if (shape == PadShape.Circle && Math.Abs(width - height) > 0.02 * width) shape = PadShape.Oval;
            return new Pad
            {
                X = (minX + maxX) / 2, Y = (minY + maxY) / 2, Width = Math.Max(0.05, width), Height = Math.Max(0.05, height), Shape = shape, CornerRatio = Math.Round(corner, 4),
                Drill = Math.Round(drill, 4), Layer = CopperLayer.Top
            };
        }

        /// <summary>A hole that belongs to no connector, for a screw or a peg: bare, or plated where a ring is drawn round it.</summary>
        private static Pad? HoleOf(SvgShapes svg, XElement circle)
        {
            if (svg.Outline(circle).FirstOrDefault().Points is not { } ring) return null;
            var m = svg.Matrix(circle);
            double pen = svg.Pen(circle) * Math.Sqrt(Math.Abs(m[0] * m[3] - m[1] * m[2]));
            var (x0, y0, x1, y1, _) = Extent(ring, ring);
            double drill = Math.Round(Math.Min(x1 - x0, y1 - y0) - pen, 4), across = Math.Round(Math.Min(x1 - x0, y1 - y0) + pen, 4);
            return drill > 0.05 ? new Pad { X = (x0 + x1) / 2, Y = (y0 + y1) / 2, Width = across, Height = across, Drill = drill, Shape = PadShape.Circle, NonPlated = pen <= 0 } : null;
        }

        /// <summary>Holes for a part of hundreds of connectors and no board picture, such as a breadboard: rows of fifty.</summary>
        private static Footprint Grid(int n)
        {
            var fp = new Footprint { Id = "FZ_GRID_" + n.ToString(CultureInfo.InvariantCulture), Height = 8.5 };
            for (int i = 0; i < n; i++)
                fp.Pads.Add(new Pad { Name = (i + 1).ToString(CultureInfo.InvariantCulture), X = (i % 50 - 24.5) * 2.54, Y = (i / 50 - (n - 1) / 50 / 2.0) * 2.54, Width = 1.7, Height = 1.7, Drill = 1 });
            fp.FitCourtyard();
            return fp;
        }

        private static bool Round(double w, double h, double area) => w > 0 && Math.Abs(w - h) < 0.02 * w && Math.Abs(area / (w * h) - Math.PI / 4) < 0.02;

        /// <summary>The box round the points, and the area of a closed line among them.</summary>
        private static (double X0, double Y0, double X1, double Y1, double Area) Extent(List<(double X, double Y)> points, List<(double X, double Y)> ring)
        {
            double area = 0;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) area += (ring[j].X * ring[i].Y - ring[i].X * ring[j].Y) / 2;
            return (points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y), Math.Abs(area));
        }

        /// <summary>The part's legend from the picture's silkscreen; without one the picture's frame, where it lies round the pads.</summary>
        private static void Legend(SvgShapes svg, Footprint fp, double mx, double my)
        {
            var silk = svg.Root.Descendants().Where(e => ((string?)e.Attribute("id") ?? string.Empty).StartsWith("silk", StringComparison.OrdinalIgnoreCase) && (string?)e.Attribute("id") != "silkscreen0").Take(1).ToList();
            var lines = silk.SelectMany(svg.ShapesOf).Where(e => svg.Pen(e) > 0 || svg.Style(e, "fill") != "none").SelectMany(svg.Outline).ToList();
            foreach (var stroke in silk.SelectMany(svg.Lettering))
                fp.Silkscreen.Add(new Segment2(Math.Round(stroke.X1 - mx, 4), Math.Round(stroke.Y1 - my, 4), Math.Round(stroke.X2 - mx, 4), Math.Round(stroke.Y2 - my, 4)));
            foreach (var (points, closed) in lines)
            {
                var last = points[0];
                for (int i = 1; i < points.Count + (closed ? 1 : 0); i++)
                {
                    var p = points[i % points.Count];
                    bool end = i == points.Count - (closed ? 0 : 1);
                    if (!end && Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) < 0.1) continue;   // finer than the legend's own pen
                    if (p != last) fp.Silkscreen.Add(new Segment2(Math.Round(last.X - mx, 4), Math.Round(last.Y - my, 4), Math.Round(p.X - mx, 4), Math.Round(p.Y - my, 4)));
                    last = p;
                }
            }

            if (fp.Silkscreen.Count is > 0 and <= 4000) return;
            fp.Silkscreen.Clear();
            double x0 = Math.Round(-mx, 4), y0 = Math.Round(-my, 4), x1 = Math.Round(svg.Width - mx, 4), y1 = Math.Round(svg.Height - my, 4);
            fp.Silkscreen.Add(new Segment2(x0, y0, x1, y0));
            fp.Silkscreen.Add(new Segment2(x1, y0, x1, y1));
            fp.Silkscreen.Add(new Segment2(x1, y1, x0, y1));
            fp.Silkscreen.Add(new Segment2(x0, y1, x0, y0));
        }

        /// <summary>The Fritzing part as a RobotWin user part (no electrical model).</summary>
        public static CustomPart? ToCustomPart(FritzingPart fz, ImportLog log)
        {
            log.AddRange(fz.Log.Issues);
            if (fz.Connectors.Count == 0) return null;
            bool connector = Regex.IsMatch(fz.Family + " " + string.Join(" ", fz.Tags), "header|connector|terminal|konnekt", RegexOptions.IgnoreCase);
            var spec = new UserPartSpec
            {
                RefPrefix = Regex.Match(fz.Label, "^[A-Za-z]+").Value is { Length: > 0 } pre ? pre : "U",
                Symbol = connector ? UserSymbolStyle.Connector : UserSymbolStyle.Box,
                BodyLabel = fz.Title,
                Source = "Fritzing " + Path.GetFileName(fz.File),
                BreadboardSvg = fz.BreadboardSvg,
                Keywords = string.Join(" ", fz.Tags)
            };
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int n = fz.Connectors.Count;
            for (int i = 0; i < n; i++)
            {
                var c = fz.Connectors[i];
                string name = string.IsNullOrWhiteSpace(c.Name) ? (i + 1).ToString(CultureInfo.InvariantCulture) : c.Name.Trim();
                if (!names.Add(name))
                {
                    name = name + "_" + (i + 1).ToString(CultureInfo.InvariantCulture);
                    names.Add(name);
                }

                var type = Regex.IsMatch(name, "^(GND|VCC|VIN|5V|3V3|3\\.3V|VDD|V\\+|\\+5V)$", RegexOptions.IgnoreCase) ? PinElectricalType.PowerIn : PinElectricalType.Passive;
                string pad = (i + 1).ToString(CultureInfo.InvariantCulture);
                if (fz.Footprint != null && fz.Footprint.Pads.All(p => p.Name != pad)) pad = string.Empty;   // told as a pin without a solder joint
                spec.Pins.Add(new UserPin { Name = name, Pad = pad, Type = type, Side = i < (n + 1) / 2 ? PinSide.Left : PinSide.Right, Description = c.Description });
            }

            if (fz.Joined.Count > 0)
            {
                // what the part joins inside stays joined in the circuit: a milliohm between its legs
                var net = new StringBuilder(".subckt JOINED_PINS");
                for (int g = 0; g < fz.Joined.Count; g++)
                    foreach (int at in fz.Joined[g]) net.Append($" P{at + 1}_{g + 1}");
                net.Append('\n');
                for (int g = 0; g < fz.Joined.Count; g++)
                {
                    var group = fz.Joined[g];
                    for (int k = 0; k < group.Count; k++)
                    {
                        spec.Model.PinMap[$"P{group[k] + 1}_{g + 1}"] = spec.Pins[group[k]].Name;
                        if (k > 0) net.Append($"R{g + 1}_{k} P{group[0] + 1}_{g + 1} P{group[k] + 1}_{g + 1} 1m\n");
                    }
                }

                spec.Model.Kind = UserModelKind.Subcircuit;
                spec.Model.SubcircuitName = "JOINED_PINS";
                spec.Model.SpiceText = net.Append(".ends\n").ToString();
            }

            var fp = fz.Footprint ?? (n <= 200 ? PackageGenerator.Generate(new PackageSpec { Family = PackageFamily.Header, Pins = n, Rows = 1, Pitch = 2.54, Height = 8.5 }) : Grid(n));
            string id = "fz-" + Regex.Replace((fz.ModuleId.Length > 0 ? fz.ModuleId : fz.Title).ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            if (id.Length > 60) id = id.Substring(0, 60).TrimEnd('-');
            var part = new CustomPart
            {
                Id = id,
                Name = fz.Title,
                BasePartId = "udef-" + id,
                Category = "Fritzing" + (fz.Family.Length > 0 ? " · " + fz.Family : string.Empty),
                Description = fz.Description.Length > 300 ? fz.Description.Substring(0, 300) + "…" : fz.Description,
                Author = fz.Author.Length > 0 ? fz.Author : "Fritzing",
                Manufacturer = fz.Properties.TryGetValue("manufacturer", out var mf) ? mf : string.Empty,
                PartNumber = fz.Properties.TryGetValue("mpn", out var mpn) ? mpn : fz.Properties.TryGetValue("part number", out var pn) ? pn : string.Empty,
                Source = "Fritzing",
                Definition = spec,
                Footprint = CustomFootprint.From(fp),
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["footprint"] = fp.Id }
            };
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "model", "footprint" };
            foreach (var kv in fz.Properties.Where(kv => kv.Key != "family").Take(12))
            {
                string key = Regex.Replace(kv.Key.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
                if (key.Length == 0 || !keys.Add(key)) continue;
                spec.Parameters.Add(new UserParameter { Key = key, Label = kv.Key, Value = kv.Value });
            }

            return part;
        }
    }
}
