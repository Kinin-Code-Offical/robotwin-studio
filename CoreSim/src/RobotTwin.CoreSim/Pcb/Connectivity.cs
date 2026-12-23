using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// Copper connectivity per net: pads, tracks, vias (on the layers they span),
    /// plated mounting holes and filled zone islands are joined when their copper
    /// touches on a shared layer. Gives the ratsnest of what is still unconnected and
    /// the unrouted-net list of the DRC.
    /// </summary>
    public sealed class BoardConnectivity
    {
        private readonly BoardDocument _board;
        private readonly Dictionary<string, NetGraph> _nets = new Dictionary<string, NetGraph>(StringComparer.OrdinalIgnoreCase);

        private sealed class NetGraph
        {
            public readonly List<PlacedPad> Pads = new List<PlacedPad>();
            public readonly List<Track> Tracks = new List<Track>();
            public readonly List<Via> Vias = new List<Via>();
            public readonly List<MountingHole> Holes = new List<MountingHole>();
            public readonly List<(Zone Zone, PolyRegion Region)> Islands = new List<(Zone, PolyRegion)>();
            public int[] Parent = Array.Empty<int>();

            public int PadBase => 0;
            public int TrackBase => Pads.Count;
            public int ViaBase => TrackBase + Tracks.Count;
            public int HoleBase => ViaBase + Vias.Count;
            public int IslandBase => HoleBase + Holes.Count;
            public int Count => IslandBase + Islands.Count;

            public int Find(int x)
            {
                while (Parent[x] != x) x = Parent[x] = Parent[Parent[x]];
                return x;
            }

            public void Union(int a, int b)
            {
                int ra = Find(a), rb = Find(b);
                if (ra != rb) Parent[ra] = rb;
            }
        }

        private BoardConnectivity(BoardDocument board)
        {
            _board = board;
        }

        public static BoardConnectivity Build(BoardDocument board, bool useZones = true) => Build(board, useZones, null);

        /// <summary>[hava-hatti] A number that changes with whatever <see cref="Build(BoardDocument, bool)"/> reads: parts, nets, tracks, vias, plated holes and filled copper.</summary>
        public static long Stamp(BoardDocument board)
        {
            unchecked
            {
                ulong h = 14695981039346656037;
                void N(long v) => h = (h ^ (ulong)v) * 1099511628211 ^ (h >> 29);
                void D(double v) => N(BitConverter.DoubleToInt64Bits(v));
                void S(string? s)
                {
                    N(s?.Length ?? -1);
                    if (s != null)
                        foreach (char c in s) N(c);
                }

                N(board.LayerCount);
                foreach (var c in board.Components)
                {
                    N(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c));   // the lines name the part itself
                    S(c.FootprintId);
                    N(FootprintLibrary.Get(c.FootprintId) is { } fp ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(fp) : 0);   // an edited footprint is another one
                    D(c.X);
                    D(c.Y);
                    D(c.Rotation);
                    N((long)c.Side);
                    foreach (var pad in c.PadNets)
                    {
                        S(pad.Key);
                        S(pad.Value);
                    }
                }

                N(board.Tracks.Count);
                foreach (var t in board.Tracks)
                {
                    S(t.Net);
                    N((long)t.Layer);
                    D(t.X1);
                    D(t.Y1);
                    D(t.X2);
                    D(t.Y2);
                    D(t.Width);
                }

                N(board.Vias.Count);
                foreach (var v in board.Vias)
                {
                    S(v.Net);
                    D(v.X);
                    D(v.Y);
                    D(v.Diameter);
                    N((long)v.StartLayer);
                    N((long)v.EndLayer);
                }

                N(board.MountingHoles.Count);
                foreach (var m in board.MountingHoles)
                {
                    S(m.Net);
                    D(m.X);
                    D(m.Y);
                    D(m.Drill);
                    D(m.PadDiameter);
                }

                foreach (var z in board.Zones)
                {
                    S(z.Net);
                    N((long)z.Layer);
                    N(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(z.Fill));   // a fill is replaced whole
                    N(z.Fill.Count);
                    foreach (var island in z.Fill)
                    {
                        N(island.Outline.Length);
                        D(island.Outline.Length > 1 ? island.Outline[0] + 3 * island.Outline[1] : 0);
                    }
                }

                return (long)h;
            }
        }

        /// <summary>[kirilma-kart] With a broken board's cuts each piece's copper is joined on its own (<see cref="BoardCuts.Net"/> names a net on a piece).</summary>
        internal static BoardConnectivity Build(BoardDocument board, bool useZones, BoardCuts? cuts) => Build(board, useZones, cuts, true);

        private static BoardConnectivity Build(BoardDocument board, bool useZones, BoardCuts? cuts, bool useVias)
        {
            var c = new BoardConnectivity(board);
            NetGraph G(string net)
            {
                if (!c._nets.TryGetValue(net, out var g)) c._nets[net] = g = new NetGraph();
                return g;
            }

            foreach (var p in board.Pads())
            {
                if (string.IsNullOrEmpty(p.Net)) continue;
                if (cuts == null) G(p.Net).Pads.Add(p);
                else if (cuts.PieceOf(p.Component) is var on && cuts.PieceAt(p.X, p.Y) == on) G(BoardCuts.Net(p.Net, on)).Pads.Add(p);   // a pad on the other side is torn off
            }

            foreach (var t in board.Tracks)
            {
                if (string.IsNullOrEmpty(t.Net)) continue;
                if (cuts == null) G(t.Net).Tracks.Add(t);
                else
                    foreach (var (piece, part) in cuts.Split(t)) G(BoardCuts.Net(t.Net, piece)).Tracks.Add(part);
            }

            foreach (var v in board.Vias)
            {
                if (useVias && !string.IsNullOrEmpty(v.Net)) G(cuts == null ? v.Net : BoardCuts.Net(v.Net, cuts.PieceAt(v.X, v.Y))).Vias.Add(v);
            }

            foreach (var h in board.MountingHoles)
            {
                if (h.Plated && !string.IsNullOrEmpty(h.Net)) G(cuts == null ? h.Net : BoardCuts.Net(h.Net, cuts.PieceAt(h.X, h.Y))).Holes.Add(h);
            }

            if (useZones)
            {
                foreach (var z in board.Zones)
                {
                    if (string.IsNullOrEmpty(z.Net) || !z.IsFilled) continue;
                    foreach (var r in z.FilledRegions)
                        if (cuts == null) G(z.Net).Islands.Add((z, r));
                        else
                            foreach (var (piece, part) in cuts.Split(r)) G(BoardCuts.Net(z.Net, piece)).Islands.Add((z, part));
                }
            }

            foreach (var g in c._nets.Values) c.Join(g);
            return c;
        }

        private void Join(NetGraph g)
        {
            int layers = _board.LayerCount;
            g.Parent = Enumerable.Range(0, g.Count).ToArray();
            var pads = g.Pads;

            // [drc-hiz] each piece of copper with what lies on it, in the lists' order; a net of thousands (a ground) was compared piece by piece
            var nearPads = new NearGrid(pads.Count, i => (pads[i].X - pads[i].Width / 2, pads[i].Y - pads[i].Height / 2, pads[i].X + pads[i].Width / 2, pads[i].Y + pads[i].Height / 2));
            var nearTracks = new NearGrid(g.Tracks.Count, i => (Math.Min(g.Tracks[i].X1, g.Tracks[i].X2), Math.Min(g.Tracks[i].Y1, g.Tracks[i].Y2), Math.Max(g.Tracks[i].X1, g.Tracks[i].X2), Math.Max(g.Tracks[i].Y1, g.Tracks[i].Y2)));
            var nearVias = new NearGrid(g.Vias.Count, i => (g.Vias[i].X - g.Vias[i].Diameter / 2, g.Vias[i].Y - g.Vias[i].Diameter / 2, g.Vias[i].X + g.Vias[i].Diameter / 2, g.Vias[i].Y + g.Vias[i].Diameter / 2));
            double widest = g.Tracks.Count == 0 ? 0 : g.Tracks.Max(t => t.Width);
            const double Slack = 1e-5;   // more than the tests' own allowances

            // Pads joined inside a part (two-pad buttons, multiple GND pins) and touching pads.
            var partPads = new Dictionary<BoardComponent, List<int>>();
            for (int p = 0; p < pads.Count; p++)
            {
                if (!partPads.TryGetValue(pads[p].Component, out var own)) partPads[pads[p].Component] = own = new List<int>();
                own.Add(p);
            }

            for (int p = 0; p < pads.Count; p++)
            {
                double hx = pads[p].Width / 2 + Slack, hy = pads[p].Height / 2 + Slack;
                foreach (int q in nearPads.Near(pads[p].X - hx, pads[p].Y - hy, pads[p].X + hx, pads[p].Y + hy, p)
                             .Concat(partPads[pads[p].Component].Where(q => q > p)).Distinct().OrderBy(q => q))
                {
                    if (ReferenceEquals(pads[p].Component, pads[q].Component) ||
                        SharesLayer(pads[p], pads[q], layers) &&
                        Geometry.RectRectDistance(pads[p].X, pads[p].Y, pads[p].Width / 2, pads[p].Height / 2, pads[q].X, pads[q].Y, pads[q].Width / 2, pads[q].Height / 2) <= 0)
                    {
                        g.Union(p, q);
                    }
                }
            }

            for (int i = 0; i < g.Tracks.Count; i++)
            {
                var t = g.Tracks[i];
                int ti = g.TrackBase + i;
                double x0 = Math.Min(t.X1, t.X2) - Slack, y0 = Math.Min(t.Y1, t.Y2) - Slack, x1 = Math.Max(t.X1, t.X2) + Slack, y1 = Math.Max(t.Y1, t.Y2) + Slack;
                double half = t.Width / 2, both = (t.Width + widest) / 2;
                foreach (int p in nearPads.Near(x0 - half, y0 - half, x1 + half, y1 + half))
                {
                    var pad = pads[p];
                    if (!pad.OnLayer(t.Layer)) continue;
                    if (Geometry.SegmentRectDistance(t.X1, t.Y1, t.X2, t.Y2, pad.X, pad.Y, pad.Width / 2, pad.Height / 2) <= t.Width / 2 + 1e-6) g.Union(ti, p);
                }

                foreach (int j in nearTracks.Near(x0 - both, y0 - both, x1 + both, y1 + both, i))
                {
                    var u = g.Tracks[j];
                    if (u.Layer != t.Layer) continue;
                    if (Geometry.SegmentSegmentDistance(t.X1, t.Y1, t.X2, t.Y2, u.X1, u.Y1, u.X2, u.Y2) <= (t.Width + u.Width) / 2 * 0.5 + 1e-6) g.Union(ti, g.TrackBase + j);
                }

                foreach (int k in nearVias.Near(x0, y0, x1, y1))
                {
                    var v = g.Vias[k];
                    if (!v.Spans(t.Layer, layers)) continue;
                    if (Geometry.PointSegmentDistance(v.X, v.Y, t.X1, t.Y1, t.X2, t.Y2) <= v.Diameter / 2 + 1e-6) g.Union(ti, g.ViaBase + k);
                }

                for (int k = 0; k < g.Holes.Count; k++)
                {
                    var h = g.Holes[k];
                    if (Geometry.PointSegmentDistance(h.X, h.Y, t.X1, t.Y1, t.X2, t.Y2) <= h.PadDiameter / 2 + t.Width / 2) g.Union(ti, g.HoleBase + k);
                }
            }

            for (int k = 0; k < g.Vias.Count; k++)
            {
                var v = g.Vias[k];
                double r = v.Diameter / 2 + Slack;
                foreach (int p in nearPads.Near(v.X - r, v.Y - r, v.X + r, v.Y + r))
                {
                    var pad = pads[p];
                    bool shared = _board.CopperLayers().Any(l => pad.OnLayer(l) && v.Spans(l, layers));
                    if (!shared) continue;
                    double dx = Math.Max(0, Math.Abs(v.X - pad.X) - pad.Width / 2), dy = Math.Max(0, Math.Abs(v.Y - pad.Y) - pad.Height / 2);
                    if (Math.Sqrt(dx * dx + dy * dy) <= v.Diameter / 2) g.Union(g.ViaBase + k, p);
                }

                foreach (int m in nearVias.Near(v.X - r, v.Y - r, v.X + r, v.Y + r, k))
                {
                    var w = g.Vias[m];
                    bool shared = _board.CopperLayers().Any(l => v.Spans(l, layers) && w.Spans(l, layers));
                    if (shared && Math.Sqrt((v.X - w.X) * (v.X - w.X) + (v.Y - w.Y) * (v.Y - w.Y)) <= (v.Diameter + w.Diameter) / 2) g.Union(g.ViaBase + k, g.ViaBase + m);
                }
            }

            for (int k = 0; k < g.Holes.Count; k++)
            {
                var h = g.Holes[k];
                for (int p = 0; p < pads.Count; p++)
                {
                    var pad = pads[p];
                    double dx = Math.Max(0, Math.Abs(h.X - pad.X) - pad.Width / 2), dy = Math.Max(0, Math.Abs(h.Y - pad.Y) - pad.Height / 2);
                    if (Math.Sqrt(dx * dx + dy * dy) <= h.PadDiameter / 2) g.Union(g.HoleBase + k, p);
                }
            }

            for (int z = 0; z < g.Islands.Count; z++)
            {
                var (zone, region) = g.Islands[z];
                int zi = g.IslandBase + z;
                var b = region.Bounds();
                bool Near(double x0, double y0, double x1, double y1, double grow) =>
                    x1 + grow >= b.MinX && x0 - grow <= b.MaxX && y1 + grow >= b.MinY && y0 - grow <= b.MaxY;

                for (int p = 0; p < pads.Count; p++)
                {
                    var pad = pads[p];
                    if (!pad.OnLayer(zone.Layer)) continue;
                    if (!Near(pad.X - pad.Width / 2, pad.Y - pad.Height / 2, pad.X + pad.Width / 2, pad.Y + pad.Height / 2, 0)) continue;
                    if (RegionTouchesRect(region, pad.X, pad.Y, pad.Width / 2, pad.Height / 2)) g.Union(zi, p);
                }

                for (int i = 0; i < g.Tracks.Count; i++)
                {
                    var t = g.Tracks[i];
                    if (t.Layer != zone.Layer) continue;
                    if (!Near(Math.Min(t.X1, t.X2), Math.Min(t.Y1, t.Y2), Math.Max(t.X1, t.X2), Math.Max(t.Y1, t.Y2), t.Width)) continue;
                    if (RegionTouchesSegment(region, t.X1, t.Y1, t.X2, t.Y2, t.Width / 2)) g.Union(zi, g.TrackBase + i);
                }

                for (int k = 0; k < g.Vias.Count; k++)
                {
                    var v = g.Vias[k];
                    if (!v.Spans(zone.Layer, layers)) continue;
                    if (!Near(v.X, v.Y, v.X, v.Y, v.Diameter)) continue;
                    if (RegionTouchesSegment(region, v.X, v.Y, v.X, v.Y, v.Diameter / 2)) g.Union(zi, g.ViaBase + k);
                }

                for (int k = 0; k < g.Holes.Count; k++)
                {
                    var h = g.Holes[k];
                    if (!Near(h.X, h.Y, h.X, h.Y, h.PadDiameter)) continue;
                    if (RegionTouchesSegment(region, h.X, h.Y, h.X, h.Y, h.PadDiameter / 2)) g.Union(zi, g.HoleBase + k);
                }
            }
        }

        /// <summary>[via-akim] The copper as it is joined without its vias: <see cref="Meeting"/> tells which pieces each via joins.</summary>
        internal static BoardConnectivity BuildWithoutVias(BoardDocument board) => Build(board, true, null, false);

        /// <summary>
        /// [via-akim] What a via meets on its layers: the piece of copper it belongs to, the conductor (one is met once, however
        /// many layers it is on) and the layer. A pour is a <see cref="PolyRegion"/>.
        /// </summary>
        internal IEnumerable<(int Piece, object Copper, CopperLayer Layer)> Meeting(Via v)
        {
            if (string.IsNullOrEmpty(v.Net) || !_nets.TryGetValue(v.Net, out var g)) yield break;
            int layers = _board.LayerCount;
            double r = v.Diameter / 2;
            foreach (var l in _board.CopperLayers())
            {
                if (!v.Spans(l, layers)) continue;
                for (int i = 0; i < g.Tracks.Count; i++)
                    if (g.Tracks[i] is var t && t.Layer == l && Geometry.PointSegmentDistance(v.X, v.Y, t.X1, t.Y1, t.X2, t.Y2) <= r + 1e-6) yield return (g.Find(g.TrackBase + i), t, l);
                for (int p = 0; p < g.Pads.Count; p++)
                {
                    if (!g.Pads[p].OnLayer(l)) continue;
                    double dx = Math.Max(0, Math.Abs(v.X - g.Pads[p].X) - g.Pads[p].Width / 2), dy = Math.Max(0, Math.Abs(v.Y - g.Pads[p].Y) - g.Pads[p].Height / 2);
                    if (Math.Sqrt(dx * dx + dy * dy) <= r) yield return (g.Find(p), g.Pads[p], l);
                }

                for (int k = 0; k < g.Holes.Count; k++)
                    if (g.Holes[k] is var h && Math.Sqrt((v.X - h.X) * (v.X - h.X) + (v.Y - h.Y) * (v.Y - h.Y)) <= r + h.PadDiameter / 2) yield return (g.Find(g.HoleBase + k), h, l);
                for (int z = 0; z < g.Islands.Count; z++)
                {
                    var (zone, region) = g.Islands[z];
                    if (zone.Layer != l) continue;
                    var b = region.Bounds();
                    if (v.X + r < b.MinX || v.X - r > b.MaxX || v.Y + r < b.MinY || v.Y - r > b.MaxY) continue;
                    if (RegionTouchesSegment(region, v.X, v.Y, v.X, v.Y, r)) yield return (g.Find(g.IslandBase + z), region, l);
                }
            }
        }

        private static bool SharesLayer(PlacedPad a, PlacedPad b, int layers) =>
            PcbLayers.Stack(layers).Any(l => a.OnLayer(l) && b.OnLayer(l));

        /// <summary>True when the filled region overlaps the axis-aligned rectangle.</summary>
        public static bool RegionTouchesRect(PolyRegion r, double cx, double cy, double hx, double hy)
        {
            if (r.Contains(cx, cy)) return true;
            foreach (var c in r.Contours())
            {
                for (int i = 0, n = c.Count; i < n; i++)
                {
                    var a = c[i];
                    var b = c[(i + 1) % n];
                    if (Geometry.SegmentRectDistance(a.X, a.Y, b.X, b.Y, cx, cy, hx, hy) <= 0) return true;
                }
            }

            return false;
        }

        /// <summary>True when the filled region overlaps a segment of half-width <paramref name="half"/>.</summary>
        public static bool RegionTouchesSegment(PolyRegion r, double x1, double y1, double x2, double y2, double half)
        {
            if (r.Contains(x1, y1) || r.Contains(x2, y2)) return true;
            foreach (var c in r.Contours())
            {
                for (int i = 0, n = c.Count; i < n; i++)
                {
                    var a = c[i];
                    var b = c[(i + 1) % n];
                    if (Geometry.SegmentSegmentDistance(a.X, a.Y, b.X, b.Y, x1, y1, x2, y2) < half) return true;
                }
            }

            return false;
        }

        /// <summary>Groups of pads per net that copper already joins (largest group first).</summary>
        public List<List<PlacedPad>> PadGroups(string net)
        {
            var result = new List<List<PlacedPad>>();
            if (!_nets.TryGetValue(net, out var g)) return result;
            var byRoot = new Dictionary<int, List<PlacedPad>>();
            for (int p = 0; p < g.Pads.Count; p++)
            {
                int r = g.Find(p);
                if (!byRoot.TryGetValue(r, out var list)) byRoot[r] = list = new List<PlacedPad>();
                list.Add(g.Pads[p]);
            }

            result.AddRange(byRoot.Values.OrderByDescending(l => l.Count));
            return result;
        }

        /// <summary>
        /// [kicad-drc] Copper of a net (tracks, vias) that reaches none of the net's pads: a piece left over, one entry per
        /// piece with a point on it. KiCad's DRC counts such a piece as an unconnected item.
        /// </summary>
        public List<(string Net, double X, double Y)> FloatingCopper()
        {
            var result = new List<(string, double, double)>();
            foreach (var kv in _nets)
            {
                var g = kv.Value;
                if (g.Pads.Count == 0) continue;
                var padRoots = new HashSet<int>();
                for (int p = 0; p < g.Pads.Count; p++) padRoots.Add(g.Find(p));
                var seen = new HashSet<int>();
                for (int i = 0; i < g.Tracks.Count; i++)
                {
                    int r = g.Find(g.TrackBase + i);
                    if (!padRoots.Contains(r) && seen.Add(r)) result.Add((kv.Key, (g.Tracks[i].X1 + g.Tracks[i].X2) / 2, (g.Tracks[i].Y1 + g.Tracks[i].Y2) / 2));
                }

                for (int k = 0; k < g.Vias.Count; k++)
                {
                    int r = g.Find(g.ViaBase + k);
                    if (!padRoots.Contains(r) && seen.Add(r)) result.Add((kv.Key, g.Vias[k].X, g.Vias[k].Y));
                }
            }

            return result;
        }

        public IEnumerable<string> Nets => _nets.Keys;

        /// <summary>Shortest connections joining the pad groups of each net (minimum spanning tree over groups).</summary>
        public List<(string Net, PlacedPad A, PlacedPad B)> Ratsnest()
        {
            var result = new List<(string, PlacedPad, PlacedPad)>();
            foreach (var net in _nets.Keys.OrderBy(n => n, StringComparer.Ordinal))
            {
                var groups = PadGroups(net);
                if (groups.Count < 2) continue;
                int n = groups.Count;
                var inTree = new bool[n];
                var best = new double[n];
                var from = new (int Group, PlacedPad A, PlacedPad B)[n];
                for (int i = 0; i < n; i++) best[i] = double.PositiveInfinity;
                best[0] = 0;
                for (int step = 0; step < n; step++)
                {
                    int u = -1;
                    for (int i = 0; i < n; i++)
                    {
                        if (!inTree[i] && (u < 0 || best[i] < best[u])) u = i;
                    }

                    inTree[u] = true;
                    if (step > 0) result.Add((net, from[u].A, from[u].B));
                    for (int i = 0; i < n; i++)
                    {
                        if (inTree[i]) continue;
                        foreach (var a in groups[u])
                        {
                            foreach (var b in groups[i])
                            {
                                double d = Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
                                if (d < best[i])
                                {
                                    best[i] = d;
                                    from[i] = (u, a, b);
                                }
                            }
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>Nets whose pads are not all joined by copper, with the position of one stray pad.</summary>
        public List<(string Net, double X, double Y)> Unrouted()
        {
            var result = new List<(string, double, double)>();
            foreach (var net in _nets.Keys)
            {
                var groups = PadGroups(net);
                if (groups.Count < 2) continue;
                var stray = groups[1][0];
                result.Add((net, stray.X, stray.Y));
            }

            return result;
        }

        /// <summary>True when the track end at (x, y) touches another copper item of its net.</summary>
        public bool EndConnected(Track t, double x, double y)
        {
            if (!_nets.TryGetValue(t.Net, out var g)) return false;
            int layers = _board.LayerCount;
            foreach (var p in g.Pads)
            {
                if (!p.OnLayer(t.Layer)) continue;
                double dx = Math.Max(0, Math.Abs(x - p.X) - p.Width / 2), dy = Math.Max(0, Math.Abs(y - p.Y) - p.Height / 2);
                if (Math.Sqrt(dx * dx + dy * dy) <= t.Width / 2 + 1e-6) return true;
            }

            foreach (var u in g.Tracks)
            {
                if (ReferenceEquals(u, t) || u.Layer != t.Layer) continue;
                if (Geometry.PointSegmentDistance(x, y, u.X1, u.Y1, u.X2, u.Y2) <= u.Width / 2 + 1e-6) return true;
            }

            foreach (var v in g.Vias)
            {
                if (v.Spans(t.Layer, layers) && Math.Sqrt((v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y)) <= v.Diameter / 2 + 1e-6) return true;
            }

            foreach (var h in g.Holes)
            {
                if (Math.Sqrt((h.X - x) * (h.X - x) + (h.Y - y) * (h.Y - y)) <= h.PadDiameter / 2 + 1e-6) return true;
            }

            foreach (var (zone, region) in g.Islands)
            {
                if (zone.Layer == t.Layer && RegionTouchesSegment(region, x, y, x, y, t.Width / 2)) return true;
            }

            return false;
        }
    }
}
