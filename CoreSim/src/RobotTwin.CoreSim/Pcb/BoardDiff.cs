using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>[kicad-in] One difference between this board and a KiCad layout of it.</summary>
    public sealed class BoardChange
    {
        public string What { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }

        /// <summary>Applying the layout carries it over (false: only reported, e.g. a part the schematic does not have).</summary>
        public bool Applies { get; set; }

        public override string ToString() => Text;
    }

    /// <summary>
    /// [kicad-in] What a KiCad layout changes on this board, and carrying it over: placements are matched by reference
    /// designator (moved, turned, flipped, locked); tracks and vias net by net, and pours, rule areas, holes, texts, drawings and
    /// dimensions one by one, by where they lie and how they are set, so what KiCad left alone stays as it is here; the outline by
    /// its shape. Footprints, values and nets stay this project's: a part KiCad has and the schematic does not is reported, not added.
    /// </summary>
    public static class BoardDiff
    {
        private const double Tolerance = 0.005;   // mm: below the file's precision after a round trip

        public static List<BoardChange> Compare(BoardDocument board, KiCadLayout layout) => new Plan(board, layout).Changes;

        /// <summary>Carries over what <see cref="Compare"/> lists as applying. Returns how many changes it made.</summary>
        public static int Apply(BoardDocument board, KiCadLayout layout)
        {
            var plan = new Plan(board, layout);
            foreach (var step in plan.Steps) step();
            if (plan.Steps.Count > 0 && board.Zones.Count > 0) ZoneFiller.FillAll(board);
            return plan.Changes.Count(c => c.Applies);
        }

        private sealed class Plan
        {
            private readonly BoardDocument _board;
            private readonly KiCadLayout _layout;
            private readonly double _dx, _dy;   // the outline's corner is where this board's is
            private readonly Dictionary<string, string> _nets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly List<Action> _regroup = new List<Action>();

            public List<BoardChange> Changes { get; } = new List<BoardChange>();
            public List<Action> Steps { get; } = new List<Action>();

            public Plan(BoardDocument board, KiCadLayout layout)
            {
                _board = board;
                _layout = layout;
                if (layout.Size != null)
                {
                    var own = KiCadOutline.Bounds(board);
                    static double Corner(double own, double file) => Math.Abs(own - file) < 2e-3 ? file : own;   // written from here: exactly where it was
                    (_dx, _dy) = (Corner(own.MinX, layout.Shift.X), Corner(own.MinY, layout.Shift.Y));
                }

                NameNets();
                Make();
                Parts();
                Copper();
                Pours();
                Drawn();
                Origins();
                if (_regroup.Count > 0) Add("groups", F($"{_regroup.Count} öğenin grubu değişti"), 0, 0, () => _regroup.ForEach(g => g()));
            }

            /// <summary>A place of the layout in this board's frame, without the noise its sums leave.</summary>
            private double Across(double x) => Math.Round(x + _dx, 6) + 0.0;

            private double Down(double y) => Math.Round(y + _dy, 6) + 0.0;

            private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

            private void Add(string what, string text, double x, double y, Action? step)
            {
                Changes.Add(new BoardChange { What = what, Text = text, X = x, Y = y, Applies = step != null });
                if (step != null) Steps.Add(step);
            }

            // ------------------------------------------------------------------ nets

            /// <summary>
            /// KiCad names a net after its sheet ("/PWM") or a pad ("Net-(R1-Pad2)") where this board has its own name: the pads both
            /// have say which is which.
            /// </summary>
            private void NameNets()
            {
                var votes = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
                var ours = new HashSet<string>(_board.Components.SelectMany(c => c.PadNets.Values).Concat(_board.Tracks.Select(t => t.Net)), StringComparer.OrdinalIgnoreCase);
                var named = new Dictionary<string, BoardComponent>(StringComparer.OrdinalIgnoreCase);   // the first of each name, as the board finds it
                foreach (var c in _board.Components) named.TryAdd(c.RefDes, c);
                foreach (var k in _layout.Components)
                {
                    if (!named.TryGetValue(k.RefDes, out var comp)) continue;
                    foreach (var (pad, net) in k.PadNets.Select(p => (p.Key, p.Value)))
                    {
                        if (!comp.PadNets.TryGetValue(pad, out var own) || string.IsNullOrEmpty(own)) continue;
                        if (!votes.TryGetValue(net, out var count)) votes[net] = count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        count[own] = (count.TryGetValue(own, out int n) ? n : 0) + 1;
                    }
                }

                foreach (var (net, count) in votes.Select(v => (v.Key, v.Value)))
                {
                    var most = count.OrderByDescending(c => c.Value).ThenByDescending(c => string.Equals(c.Key, net, StringComparison.OrdinalIgnoreCase)).ThenBy(c => c.Key, StringComparer.Ordinal).First();
                    if (count.TryGetValue(net, out int same) && same == most.Value) continue;
                    _nets[net] = most.Key;
                }

                foreach (var net in _layout.Tracks.Select(t => t.Net).Concat(_layout.Vias.Select(v => v.Net)).Concat(_layout.Zones.Select(z => z.Net)).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (!votes.ContainsKey(net) && net.StartsWith("/", StringComparison.Ordinal) && !ours.Contains(net) && ours.Contains(net.Substring(1))) _nets[net] = net.Substring(1);
            }

            private string Net(string? net) => net == null ? string.Empty : _nets.TryGetValue(net, out var own) ? own : net;

            // ------------------------------------------------------------------ what the board is

            private void Make()
            {
                var stack = _board.Stackup;
                int layers = PcbLayers.Normalize(_layout.CopperLayers);
                if (layers != stack.CopperLayers) Add("layers", F($"Bakır katman: {stack.CopperLayers} → {layers}"), 0, 0, () => stack.CopperLayers = layers);
                if (_layout.Thickness is double t && Math.Abs(t - stack.Thickness) > 1e-4) Add("stackup", F($"Kart kalınlığı: {stack.Thickness:0.###} → {t:0.###} mm"), 0, 0, () => stack.Thickness = t);
                if (_layout.Stackup is { } k)
                {
                    if (k.OuterCopperUm is double outer && Math.Abs(outer - _board.Rules.CopperThicknessUm) > 0.05) Add("stackup", F($"Dış katman bakırı: {_board.Rules.CopperThicknessUm:0.#} → {outer:0.#} µm"), 0, 0, () => _board.Rules.CopperThicknessUm = Math.Round(outer, 3));
                    if (k.InnerCopperUm is double inner && Math.Abs(inner - stack.InnerCopperUm) > 0.05) Add("stackup", F($"İç katman bakırı: {stack.InnerCopperUm:0.#} → {inner:0.#} µm"), 0, 0, () => stack.InnerCopperUm = Math.Round(inner, 3));
                    if (k.PrepregThickness is double prepreg && layers > 2 && Math.Abs(prepreg - stack.PrepregThickness) > 1e-4) Add("stackup", F($"Prepreg kalınlığı: {stack.PrepregThickness:0.###} → {prepreg:0.###} mm"), 0, 0, () => stack.PrepregThickness = prepreg);
                    if (k.SolderMaskThickness is double mask && Math.Abs(mask - stack.SolderMaskThickness) > 1e-5) Add("stackup", F($"Lehim maskesinin kalınlığı: {stack.SolderMaskThickness:0.####} → {mask:0.####} mm"), 0, 0, () => stack.SolderMaskThickness = mask);
                    if (k.Dielectric is { Length: > 0 } material && material != stack.Dielectric) Add("stackup", F($"Yalıtkan: {stack.Dielectric} → {material}"), 0, 0, () => stack.Dielectric = material);
                    if (k.DielectricConstant is double er && Math.Abs(er - stack.DielectricConstant) > 1e-4) Add("stackup", F($"Yalıtkanın εr değeri: {stack.DielectricConstant:0.###} → {er:0.###}"), 0, 0, () => stack.DielectricConstant = er);
                    if (k.LossTangent is double loss && Math.Abs(loss - stack.LossTangent) > 1e-6) Add("stackup", F($"Yalıtkanın kayıp tanjantı: {stack.LossTangent:0.#####} → {loss:0.#####}"), 0, 0, () => stack.LossTangent = loss);
                    if (k.Finish is { Length: > 0 } finish && finish != stack.Finish) Add("stackup", F($"Yüzey kaplaması: {stack.Finish} → {finish}"), 0, 0, () => stack.Finish = finish);
                    if (k.MaskColor is { } colour && colour != stack.MaskColor) Add("stackup", F($"Lehim maskesinin rengi: {BoardStackup.MaskColorName(stack.MaskColor)} → {BoardStackup.MaskColorName(colour)}"), 0, 0, () => stack.MaskColor = colour);
                }

                Outline();
            }

            private void Outline()
            {
                if (_layout.Size is not { } size) return;
                if (_layout.Outline.Count < 3)
                {
                    // drawn, but not closed: only how far it reaches
                    if (_board.Outline.Count == 0 && (Math.Abs(size.Width - _board.Width) > 0.05 || Math.Abs(size.Height - _board.Height) > 0.05))
                        Add("size", Sizes(_board.Width, _board.Height, size.Width, size.Height), 0, 0, () => (_board.Width, _board.Height) = (Math.Round(size.Width, 4), Math.Round(size.Height, 4)));
                    return;
                }

                var shape = Shaped();
                List<PcbPoint> a = _board.OutlinePolygon(), b = shape.OutlinePolygon();
                if (Along(a, b, 0.02) && Along(b, a, 0.02)) return;
                var own = KiCadOutline.Bounds(_board);
                (double w0, double h0) = (own.MaxX - own.MinX, own.MaxY - own.MinY);
                bool sized = Math.Abs(size.Width - w0) > 0.02 || Math.Abs(size.Height - h0) > 0.02;
                Add(sized ? "size" : "outline", sized ? Sizes(w0, h0, size.Width, size.Height) : "Kartın dış hattının biçimi değişti", 0, 0, () =>
                {
                    _board.Outline = shape.Outline;
                    (_board.Width, _board.Height, _board.CornerRadius) = (shape.Width, shape.Height, shape.CornerRadius);
                });
            }

            private static string Sizes(double w0, double h0, double w, double h) => F($"Kart ölçüsü: {w0:0.##} × {h0:0.##} → {w:0.##} × {h:0.##} mm");

            private static bool Along(List<PcbPoint> points, List<PcbPoint> ring, double within) =>
                points.All(p => Enumerable.Range(0, ring.Count).Any(i => ToSegment(p, ring[i], ring[(i + 1) % ring.Count]) < within));

            private static double ToSegment(PcbPoint p, PcbPoint a, PcbPoint b)
            {
                double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
                double t = l2 < 1e-18 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2));
                return Math.Sqrt(Math.Pow(p.X - a.X - t * dx, 2) + Math.Pow(p.Y - a.Y - t * dy, 2));
            }

            /// <summary>A bare board of this one's rules in the layout's shape (this one's own where the layout has none).</summary>
            private BoardDocument Shaped()
            {
                var made = new BoardDocument { Width = _board.Width, Height = _board.Height, CornerRadius = _board.CornerRadius, Rules = _board.Rules, Outline = new List<OutlinePoint>(_board.Outline) };
                if (_layout.Outline.Count < 3) return made;
                var moved = _layout.Outline.Select(p => new OutlinePoint(Across(p.X), Down(p.Y), p.Radius)).ToList();
                made.Outline = moved;
                if (KiCadOutline.Rectangle(moved) is { } plain)
                {
                    made.Outline = new List<OutlinePoint>();
                    (made.Width, made.Height, made.CornerRadius) = plain;
                    return made;
                }

                var reach = KiCadOutline.Bounds(made);
                (made.Width, made.Height) = (Math.Round(reach.MaxX, 4), Math.Round(reach.MaxY, 4));
                return made;
            }

            // ------------------------------------------------------------------ parts

            private void Parts()
            {
                var placed = _layout.Components.GroupBy(c => c.RefDes, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                foreach (var comp in _board.Components)
                {
                    if (!placed.TryGetValue(comp.RefDes, out var k))
                    {
                        Add("missing", $"{comp.RefDes} KiCad kartında yok", comp.X, comp.Y, null);
                        continue;
                    }

                    double x = Across(k.X), y = Down(k.Y);
                    int rot = Quarter(k.Rotation);
                    bool turned = (rot - comp.Rotation % 360 + 360) % 360 != 0;
                    if (Math.Abs(k.Rotation - rot) > 0.01 && Math.Abs(k.Rotation - rot - 360) > 0.01)
                        Add("angle", F($"{comp.RefDes} KiCad'de {k.Rotation:0.#}° döndürülmüş: en yakın çeyrek tur ({rot}°) alınır"), x, y, turned ? () => { } : (Action?)null);
                    if (Math.Abs(x - comp.X) > Tolerance || Math.Abs(y - comp.Y) > Tolerance)
                        Add("moved", F($"{comp.RefDes} taşındı: ({comp.X:0.###}, {comp.Y:0.###}) → ({x:0.###}, {y:0.###}) mm"), x, y, () => (comp.X, comp.Y) = (x, y));
                    if (turned) Add("turned", F($"{comp.RefDes} döndürüldü: {(comp.Rotation % 360 + 360) % 360}° → {rot}°"), x, y, () => comp.Rotation = rot);
                    if (k.Side != comp.Side) Add("flipped", $"{comp.RefDes} öbür yüze alındı: {(k.Side == CopperLayer.Bottom ? "alt" : "üst")}", x, y, () => comp.Side = k.Side);
                    if (k.Locked != comp.Locked) Add("locked", k.Locked ? $"{comp.RefDes} kilitlendi" : $"{comp.RefDes} kilidi açıldı", x, y, () => comp.Locked = k.Locked);
                    Group(comp.Group, k.Group, g => comp.Group = g);

                    string footprint = k.Footprint.Contains(':') ? k.Footprint.Substring(k.Footprint.IndexOf(':') + 1) : k.Footprint;
                    if (footprint.Length > 0 && !string.Equals(footprint, comp.FootprintId, StringComparison.OrdinalIgnoreCase))
                        Add("footprint", $"{comp.RefDes} KiCad'de başka ayak iziyle: {footprint} (bu projede {comp.FootprintId}; ayak izi şemadan gelir, değişmez)", x, y, null);
                    if (k.Value.Length > 0 && !string.IsNullOrEmpty(comp.Value) && !string.Equals(k.Value, comp.Value, StringComparison.Ordinal))
                        Add("value", $"{comp.RefDes} KiCad'de {k.Value} değerinde (bu projede {comp.Value}; değer şemadan gelir, değişmez)", x, y, null);
                    foreach (var (pad, own) in comp.PadNets.Select(p => (p.Key, p.Value)))
                    {
                        string theirs = k.PadNets.TryGetValue(pad, out var n) ? Net(n) : string.Empty;
                        if (string.IsNullOrEmpty(own) || string.Equals(theirs, own, StringComparison.OrdinalIgnoreCase)) continue;
                        Add("nets", theirs.Length == 0 ? $"{comp.RefDes} parçasının {pad} pedi KiCad'de boşta (bu projede {own}; bağlantı şemadan gelir, değişmez)"
                            : $"{comp.RefDes} parçasının {pad} pedi KiCad'de {theirs} hattında (bu projede {own}; bağlantı şemadan gelir, değişmez)", x, y, null);
                        break;   // one is enough to send the reader to the schematic
                    }
                }

                var known = new HashSet<string>(_board.Components.Select(c => c.RefDes), StringComparer.OrdinalIgnoreCase);
                foreach (var k in _layout.Components)
                    if (!known.Contains(k.RefDes)) Add("extra", $"{k.RefDes} ({k.Footprint}) yalnız KiCad'de: şemaya eklenmeden alınmaz", Across(k.X), Down(k.Y), null);
            }

            private static int Quarter(double degrees) => (int)(((Math.Round(degrees / 90) * 90) % 360 + 360) % 360);

            private void Group(string? own, string? theirs, Action<string?> set)
            {
                string? a = string.IsNullOrEmpty(own) ? null : own, b = string.IsNullOrEmpty(theirs) ? null : theirs;
                if (a != b) _regroup.Add(() => set(b));
            }

            // ------------------------------------------------------------------ copper

            private void Copper()
            {
                int layers = PcbLayers.Normalize(_layout.CopperLayers);
                var tracks = _layout.Tracks.Select(t => new Track { X1 = Across(t.X1), Y1 = Down(t.Y1), X2 = Across(t.X2), Y2 = Down(t.Y2), Width = t.Width, Layer = t.Layer, Net = Net(t.Net), Group = t.Group }).ToList();
                var vias = _layout.Vias.Select(v => new Via { X = Across(v.X), Y = Down(v.Y), Diameter = v.Diameter, Drill = v.Drill, StartLayer = v.StartLayer, EndLayer = v.EndLayer, Net = Net(v.Net), Group = v.Group }).ToList();
                ILookup<string, T> ByNet<T>(IEnumerable<T> all, Func<T, string> netOf) => all.ToLookup(i => netOf(i) ?? string.Empty, StringComparer.OrdinalIgnoreCase);
                ILookup<string, Track> ours = ByNet(_board.Tracks, t => t.Net), theirs = ByNet(tracks, t => t.Net);
                ILookup<string, Via> ourVias = ByNet(_board.Vias, v => v.Net), theirVias = ByNet(vias, v => v.Net);
                foreach (var net in ours.Concat<IGrouping<string, object>>(theirs).Concat(ourVias).Concat(theirVias).Select(g => g.Key).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList())
                {
                    List<Track> a = ours[net].ToList(), b = theirs[net].ToList();
                    List<Via> va = ourVias[net].ToList(), vb = theirVias[net].ToList();
                    var t = Match(a, b, Same, i => i.Group, (i, g) => i.Group = g);
                    var v = Match(va, vb, (p, q) => Same(p.X, q.X) && Same(p.Y, q.Y) && Same(p.Diameter, q.Diameter) && Same(p.Drill, q.Drill) && p.Span(_board.LayerCount) == q.Span(layers), i => i.Group, (i, g) => i.Group = g);
                    if (t.Gone.Count + t.New.Count + v.Gone.Count + v.New.Count == 0) continue;
                    double la = a.Sum(i => i.Length), lb = b.Sum(i => i.Length);
                    string name = net.Length == 0 ? "(hatsız)" : net;
                    bool told = a.Count != b.Count || va.Count != vb.Count || Math.Abs(la - lb) >= 0.05;
                    var at = t.New.FirstOrDefault() ?? t.Gone.FirstOrDefault();
                    var hole = v.New.FirstOrDefault() ?? v.Gone.FirstOrDefault();
                    Add("routed", told ? F($"{name}: {a.Count} yol {la:0.0} mm, {va.Count} via → {b.Count} yol {lb:0.0} mm, {vb.Count} via") : F($"{name}: {t.New.Count + v.New.Count} yol ya da via yer veya ölçü değiştirdi"),
                        at?.X1 ?? hole?.X ?? 0, at?.Y1 ?? hole?.Y ?? 0, () =>
                        {
                            Replace(_board.Tracks, t);
                            Replace(_board.Vias, v);
                        });
                }
            }

            private static bool Same(Track t, Track u) => u.Layer == t.Layer && Same(u.Width, t.Width) &&
                (Same(u.X1, t.X1) && Same(u.Y1, t.Y1) && Same(u.X2, t.X2) && Same(u.Y2, t.Y2) || Same(u.X1, t.X2) && Same(u.Y1, t.Y2) && Same(u.X2, t.X1) && Same(u.Y2, t.Y1));

            private void Pours()
            {
                // a pour of the whole board is written as the board's inset outline: read back as that while it still is
                var whole = KiCadExporter.ZoneOutline(Shaped());
                var zones = _layout.Zones.Select(z =>
                {
                    var made = z.CloneSettings();
                    made.Net = Net(z.Net);
                    made.Outline = Moved(z.Outline);
                    if (Along(made.Outline, whole, 0.05) && Along(whole, made.Outline, 0.05)) made.Outline = new List<PcbPoint>();
                    if (Same(made.Clearance, _board.ClassFor(made.Net).Clearance)) made.Clearance = 0;
                    made.Group = z.Group;
                    return made;
                }).ToList();
                double Gap(Zone z) => z.Clearance > 0 ? z.Clearance : _board.ClassFor(z.Net).Clearance;
                List<PcbPoint> Edge(Zone z) => z.IsWholeBoard ? whole : z.Outline;
                var m = Match(_board.Zones, zones, (a, b) => string.Equals(a.Net, b.Net, StringComparison.OrdinalIgnoreCase) && a.Layer == b.Layer && (a.Name ?? string.Empty) == b.Name && a.Priority == b.Priority
                    && a.PadConnection == b.PadConnection && a.IslandRemoval == b.IslandRemoval && (a.IslandRemoval != IslandRemoval.BelowArea || Same(a.MinIslandArea, b.MinIslandArea))
                    && Same(Gap(a), Gap(b)) && Same(Math.Max(a.MinWidth, 0.01), b.MinWidth) && Same(a.ThermalGap, b.ThermalGap) && Same(a.ThermalSpokeWidth, b.ThermalSpokeWidth) && Ring(Edge(a), Edge(b)), z => z.Group, (z, g) => z.Group = g);
                Tell("zones", m, _board.Zones, zones.Count, (a, b, n) => F($"Bakır dolgu: {a} → {b} ({n} farklı)"), z => z.Outline.FirstOrDefault());

                var areas = _layout.RuleAreas.Select(r => new RuleArea { Name = r.Name, Outline = Moved(r.Outline), Layers = r.Layers, NoTracks = r.NoTracks, NoVias = r.NoVias, NoPour = r.NoPour, NoParts = r.NoParts }).ToList();
                int count = PcbLayers.Normalize(_layout.CopperLayers);
                bool On(RuleArea a, RuleArea b) => PcbLayers.Stack(count).All(l => a.OnLayer(l) == b.OnLayer(l));
                var r = Match(_board.RuleAreas.Where(a => a.Outline.Count >= 3).ToList(), areas, (a, b) => a.Name == b.Name && a.NoTracks == b.NoTracks && a.NoVias == b.NoVias && a.NoPour == b.NoPour && a.NoParts == b.NoParts && On(a, b) && Ring(a.Outline, b.Outline), _ => null, (_, _) => { });
                Tell("areas", r, _board.RuleAreas, areas.Count, (a, b, n) => F($"Yasak bölge: {a} → {b} ({n} farklı)"), a => a.Outline.FirstOrDefault());

                var holes = _layout.Holes.Select(h => new MountingHole { X = Across(h.X), Y = Down(h.Y), Drill = h.Drill, PadDiameter = h.PadDiameter, Net = Net(h.Net), Group = h.Group }).ToList();
                var o = Match(_board.MountingHoles, holes, (a, b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Drill, b.Drill) && a.Plated == b.Plated && (!a.Plated || Same(a.PadDiameter, b.PadDiameter) && string.Equals(a.Net ?? string.Empty, b.Net, StringComparison.OrdinalIgnoreCase)),
                    h => h.Group, (h, g) => h.Group = g);
                Tell("holes", o, _board.MountingHoles, holes.Count, (a, b, n) => F($"Montaj delikleri: {a} → {b} ({n} farklı)"), h => new PcbPoint(h.X, h.Y));
            }

            // ------------------------------------------------------------------ drawings

            private void Drawn()
            {
                var texts = _layout.Texts.Select(t => new BoardText { Text = t.Text, X = Across(t.X), Y = Down(t.Y), Size = t.Size, BoxWidth = t.BoxWidth, Border = t.Border, Thickness = t.Thickness, Layer = t.Layer, Rotation = t.Rotation, Group = t.Group }).ToList();
                var ours = _board.Texts.Where(t => !string.IsNullOrWhiteSpace(t.Text)).ToList();
                var m = Match(ours, texts, SameText, t => t.Group, (t, g) => t.Group = g);
                Tell("texts", m, _board.Texts, texts.Count, (a, b, n) => F($"Yazılar: {a} → {b} ({n} farklı)"), t => new PcbPoint(t.X, t.Y), ours.Count);

                var graphics = _layout.Graphics.Select(g => new BoardGraphic
                {
                    Shape = g.Shape, Layer = g.Layer, Width = g.Width, Filled = g.Filled, Group = g.Group, ImageData = g.ImageData, ColumnWidths = g.ColumnWidths, RowHeights = g.RowHeights, Cells = g.Cells, TextSize = g.TextSize,
                    Points = Moved(g.Points),
                }).ToList();
                var drawn = _board.Graphics.Where(g => g.IsComplete).ToList();
                var d = Match(drawn, graphics, SameGraphic, g => g.Shape == GraphicShape.Table ? null : g.Group, (g, name) => g.Group = name);   // KiCad gives a table no id to be grouped by
                Tell("graphics", d, _board.Graphics, graphics.Count, (a, b, n) => F($"Çizimler: {a} → {b} ({n} farklı)"), g => g.Points.FirstOrDefault(), drawn.Count);

                var dimensions = _layout.Dimensions.Select(i => new BoardDimension
                {
                    X1 = Across(i.X1), Y1 = Down(i.Y1), X2 = Across(i.X2), Y2 = Down(i.Y2), Offset = i.Offset, TextSize = i.TextSize, Layer = i.Layer, Kind = i.Kind, Vertical = i.Vertical, Text = i.Text, Group = i.Group,
                }).ToList();
                static double Out(BoardDimension i) => i.Kind switch { DimensionKind.Radial => Math.Max(1, Math.Abs(i.Offset)), DimensionKind.Leader or DimensionKind.Center => 0, _ => i.Offset };
                var s = Match(_board.Dimensions, dimensions, (a, b) => a.Kind == b.Kind && a.Layer == b.Layer && a.Vertical == b.Vertical && Same(a.X1, b.X1) && Same(a.Y1, b.Y1) && Same(a.X2, b.X2) && Same(a.Y2, b.Y2)
                    && Same(Out(a), Out(b)) && (a.Kind == DimensionKind.Center || Same(a.TextSize, b.TextSize) && a.Label() == b.Label()), i => i.Group, (i, g) => i.Group = g);
                Tell("dimensions", s, _board.Dimensions, dimensions.Count, (a, b, n) => F($"Ölçüler: {a} → {b} ({n} farklı)"), i => new PcbPoint(i.X1, i.Y1));
            }

            private static bool SameText(BoardText a, BoardText b)
            {
                if (a.Layer != b.Layer || !Same(a.X, b.X) || !Same(a.Y, b.Y) || !Same(a.Size, b.Size) || !Same(a.Thickness, b.Thickness) || ((a.Rotation - b.Rotation) % 360 + 360) % 360 != 0 || a.IsBox != b.IsBox) return false;
                if (!a.IsBox) return a.Text == b.Text;
                var (wa, ha) = Silk.TextBoxSize(a);
                var (wb, hb) = Silk.TextBoxSize(b);
                return a.Border == b.Border && Same(wa, wb) && Same(ha, hb) && Silk.TextBoxLines(a).SequenceEqual(Silk.TextBoxLines(b));
            }

            private static bool SameGraphic(BoardGraphic a, BoardGraphic b)
            {
                if (a.Shape != b.Shape || a.Layer != b.Layer || a.Shape != GraphicShape.Image && !Same(a.Width, b.Width)) return false;
                bool At(int i, int j) => Same(a.Points[i].X, b.Points[j].X) && Same(a.Points[i].Y, b.Points[j].Y);
                bool Corners(double tolerance)
                {
                    double Lo(BoardGraphic g, Func<PcbPoint, double> c) => Math.Min(c(g.Points[0]), c(g.Points[1]));
                    double Hi(BoardGraphic g, Func<PcbPoint, double> c) => Math.Max(c(g.Points[0]), c(g.Points[1]));
                    return Math.Abs(Lo(a, p => p.X) - Lo(b, p => p.X)) < tolerance && Math.Abs(Hi(a, p => p.X) - Hi(b, p => p.X)) < tolerance
                        && Math.Abs(Lo(a, p => p.Y) - Lo(b, p => p.Y)) < tolerance && Math.Abs(Hi(a, p => p.Y) - Hi(b, p => p.Y)) < tolerance;
                }

                switch (a.Shape)
                {
                    case GraphicShape.Line:
                        return At(0, 0) && At(1, 1) || At(0, 1) && At(1, 0);
                    case GraphicShape.Rectangle:
                        return a.Filled == b.Filled && Corners(Tolerance);
                    case GraphicShape.Circle:
                        return a.Filled == b.Filled && At(0, 0) && Same(a.Radius, b.Radius);
                    case GraphicShape.Arc:
                        // an arc through nearly a line has a far centre: its ends and middle say where it is
                        var (fa, sa) = a.ArcAngles();
                        var (fb, sb) = b.ArcAngles();
                        return Enumerable.Range(0, 3).All(i => Same(X(a, fa + sa * i / 2), X(b, fb + sb * i / 2)) && Same(Y(a, fa + sa * i / 2), Y(b, fb + sb * i / 2)));
                    case GraphicShape.Polygon:
                        return a.Filled == b.Filled && Ring(a.Points, b.Points);
                    case GraphicShape.Bezier:
                        return At(0, 0) && At(1, 1) && At(2, 2) && At(3, 3) || At(0, 3) && At(1, 2) && At(2, 1) && At(3, 0);
                    case GraphicShape.Image:
                        return a.ImageData == b.ImageData && Corners(0.02);
                    case GraphicShape.Table:
                        return At(0, 0) && Same(a.CellTextSize, b.CellTextSize) && List(a.ColumnWidths, b.ColumnWidths) && List(a.RowHeights, b.RowHeights)
                            && Enumerable.Range(0, a.Rows * a.Columns).All(i => a.Cell(i / a.Columns, i % a.Columns) == b.Cell(i / a.Columns, i % a.Columns));
                    default:
                        return false;
                }

                static double X(BoardGraphic g, double angle) => g.Points[0].X + g.Radius * Math.Cos(angle);
                static double Y(BoardGraphic g, double angle) => g.Points[0].Y + g.Radius * Math.Sin(angle);
                static bool List(List<double>? p, List<double>? q) => (p?.Count ?? 0) == (q?.Count ?? 0) && (p == null || p.Zip(q!, (i, j) => Same(i, j)).All(s => s));
            }

            // ------------------------------------------------------------------ origins

            private void Origins()
            {
                // KiCad's (0, 0) is its page's corner and means none; a board drawn away from it was moved to its own corner
                void One(string text, PcbPoint? own, PcbPoint? theirs, Action<PcbPoint?> set)
                {
                    PcbPoint? there = theirs is { } p ? new PcbPoint(Across(p.X), Down(p.Y)) : (PcbPoint?)null;
                    double x0 = own?.X ?? 0, y0 = own?.Y ?? 0, x = there?.X ?? 0, y = there?.Y ?? 0;
                    if (own == null && there == null || own != null && Same(x0, x) && Same(y0, y)) return;
                    Add("origin", text, x, y, () => set(there));
                }

                One("Üretim dosyalarının sıfır noktası değişti", _board.AuxOrigin, _layout.AuxOrigin, p => _board.AuxOrigin = p);
                One("Izgaranın sıfır noktası değişti", _board.GridOrigin, _layout.GridOrigin, p => _board.GridOrigin = p);
            }

            // ------------------------------------------------------------------ matching

            private sealed class Matched<T>
            {
                public List<T> Gone { get; } = new List<T>();
                public List<T> New { get; set; } = new List<T>();
            }

            /// <summary>Which of ours are in the layout as they are; the rest are gone, and the layout's rest are new.</summary>
            private Matched<T> Match<T>(IReadOnlyList<T> ours, IReadOnlyList<T> theirs, Func<T, T, bool> same, Func<T, string?> group, Action<T, string?> regroup)
            {
                var m = new Matched<T>();
                var taken = new bool[theirs.Count];
                int first = 0;   // everything before it is taken: a layout in the board's own order is gone through once
                foreach (var a in ours)
                {
                    while (first < taken.Length && taken[first]) first++;
                    int i = first;
                    while (i < taken.Length && (taken[i] || !same(a, theirs[i]))) i++;
                    if (i == taken.Length)
                    {
                        m.Gone.Add(a);
                        continue;
                    }

                    taken[i] = true;
                    Group(group(a), group(theirs[i]), g => regroup(a, g));
                }

                m.New = theirs.Where((_, i) => !taken[i]).ToList();
                return m;
            }

            private void Tell<T>(string what, Matched<T> m, List<T> ours, int theirs, Func<int, int, int, string> text, Func<T, PcbPoint> where, int? count = null)
            {
                if (m.Gone.Count + m.New.Count == 0) return;
                var at = where(m.New.Count > 0 ? m.New[0] : m.Gone[0]);
                Add(what, text(count ?? ours.Count, theirs, Math.Max(m.Gone.Count, m.New.Count)), at.X, at.Y, () => Replace(ours, m));
            }

            private static void Replace<T>(List<T> list, Matched<T> m)
            {
                var gone = new HashSet<object>(m.Gone.Cast<object>());
                list.RemoveAll(i => gone.Contains(i!));
                list.AddRange(m.New);
            }

            private List<PcbPoint> Moved(IEnumerable<PcbPoint> points) => points.Select(p => new PcbPoint(Across(p.X), Down(p.Y))).ToList();

            private static bool Same(double a, double b) => Math.Abs(a - b) <= Tolerance;

            /// <summary>The same closed ring, from whichever corner and whichever way round it is written.</summary>
            private static bool Ring(IReadOnlyList<PcbPoint> a, IReadOnlyList<PcbPoint> b)
            {
                int n = a.Count;
                if (n != b.Count) return false;
                for (int start = 0; start < n; start++)
                {
                    if (!Same(a[0].X, b[start].X) || !Same(a[0].Y, b[start].Y)) continue;
                    foreach (int way in new[] { 1, n - 1 })
                        if (Enumerable.Range(0, n).All(i => Same(a[i].X, b[(start + i * way) % n].X) && Same(a[i].Y, b[(start + i * way) % n].Y))) return true;
                }

                return n == 0;
            }
        }
    }
}
