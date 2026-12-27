using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RobotTwin.CoreSim.Pcb
{
    public sealed class PlacementResult
    {
        public int Placed { get; internal set; }
        public bool BoardResized { get; internal set; }
        public List<string> Unplaced { get; } = new List<string>();
    }

    /// <summary>
    /// Greedy connectivity-driven placer: big parts first, connectors to the board
    /// edge, every part at the free spot (and rotation) closest to what it connects to.
    /// </summary>
    public static class AutoPlacer
    {
        private const double Grid = 1.27;
        private const double Spacing = 1.0;

        /// <summary>What is left bare between two legends (mm).</summary>
        private const double Between = 0.2;

        /// <param name="legend">[yerlesim-baski] Whether the legend (outline and reference) has its room too: none is printed over another's or cut by the board's edge.</param>
        public static PlacementResult Place(BoardDocument board, bool allowResize = true, bool keepLocked = true, bool legend = true)
        {
            var result = new PlacementResult();
            for (int attempt = 0; attempt < 6; attempt++)
            {
                result.Unplaced.Clear();
                if (TryPlace(board, keepLocked, legend, result)) return result;
                if (!allowResize) return result;
                board.Width = Math.Ceiling(board.Width * 1.2);
                board.Height = Math.Ceiling(board.Height * 1.2);
                result.BoardResized = true;
            }

            return result;
        }

        private static bool IsConnector(BoardComponent c) =>
            c.FootprintId.StartsWith("HDR", StringComparison.OrdinalIgnoreCase) && !FootprintLibrary.IsModule(c.FootprintId) ||
            c.FootprintId.StartsWith("TERM", StringComparison.OrdinalIgnoreCase) ||
            c.FootprintId.StartsWith("WIRE", StringComparison.OrdinalIgnoreCase);

        /// <summary>The room a part takes: its courtyard, and its legend as near to another's as two may be printed beside the space between courtyards.</summary>
        private static (double MinX, double MinY, double MaxX, double MaxY) Room(BoardDocument board, BoardComponent comp, Footprint fp, bool legend)
        {
            var (x0, y0, x1, y1) = comp.Courtyard(fp);
            if (!legend) return (x0, y0, x1, y1);
            double within = (Spacing - Between - board.Rules.SilkWidth) / 2;
            foreach (var s in Silk.FootprintStrokes(comp, fp).Concat(Silk.RefDesStrokes(comp, fp)))
            {
                x0 = Math.Min(x0, Math.Min(s.X1, s.X2) + within);
                y0 = Math.Min(y0, Math.Min(s.Y1, s.Y2) + within);
                x1 = Math.Max(x1, Math.Max(s.X1, s.X2) - within);
                y1 = Math.Max(y1, Math.Max(s.Y1, s.Y2) - within);
            }

            return (x0, y0, x1, y1);
        }

        private static bool TryPlace(BoardDocument board, bool keepLocked, bool legend, PlacementResult result)
        {
            var placed = new List<(BoardComponent Comp, (double MinX, double MinY, double MaxX, double MaxY) Box)>();
            var todo = new List<BoardComponent>();
            var netPads = new Dictionary<string, NetPads>(StringComparer.OrdinalIgnoreCase);

            // Mounting holes are keep-outs; a polygon outline restricts where courtyards may go.
            foreach (var h in board.MountingHoles)
            {
                double r = Math.Max(h.Drill, h.PadDiameter) / 2 + board.Rules.HoleClearance;
                placed.Add((new BoardComponent { RefDes = "#H" }, (h.X - r, h.Y - r, h.X + r, h.Y + r)));
            }

            List<PolyRegion>? inside = null;
            if (board.Outline != null && board.Outline.Count >= 3)
            {
                inside = PolyOffset.Offset(PolyBool.Union(new[] { board.OutlinePolygon(0.02) }), -(board.Rules.EdgeClearance + 0.5), 0.02);
            }

            bool InOutline((double MinX, double MinY, double MaxX, double MaxY) b) =>
                inside == null ||
                Polygon.AnyContains(inside, b.MinX, b.MinY) && Polygon.AnyContains(inside, b.MaxX, b.MinY) &&
                Polygon.AnyContains(inside, b.MaxX, b.MaxY) && Polygon.AnyContains(inside, b.MinX, b.MaxY) &&
                Polygon.AnyContains(inside, (b.MinX + b.MaxX) / 2, (b.MinY + b.MaxY) / 2);
            foreach (var comp in board.Components)
            {
                var fp = FootprintLibrary.Get(comp.FootprintId);
                if (fp == null) continue;
                if (keepLocked && comp.Locked)
                {
                    placed.Add((comp, Room(board, comp, fp, legend)));
                    Join(netPads, comp, fp);
                }
                else todo.Add(comp);
            }

            // Large parts and connectors first, then by connection count.
            todo = todo
                .OrderByDescending(c => Area(c))
                .ThenByDescending(c => c.PadNets.Count)
                .ThenBy(c => c.RefDes, StringComparer.Ordinal)
                .ToList();

            double edge = board.Rules.EdgeClearance + 0.5;
            result.Placed = 0;
            foreach (var comp in todo)
            {
                var fp = FootprintLibrary.Get(comp.FootprintId)!;
                bool connector = IsConnector(comp);
                double bestScore = double.PositiveInfinity;
                double bestX = 0, bestY = 0;
                int bestRot = 0;

                // [yerlesim-hiz] Its pads that go to a net of the parts placed so far, with those parts' pads in x order.
                var pulls = new List<(double X, double Y, NetPads To)>();
                foreach (var pad in fp.Pads)
                    if (comp.PadNets.TryGetValue(pad.Name, out var net) && netPads.TryGetValue(net, out var to)) pulls.Add((pad.X, pad.Y, to));
                var at = new (double X, double Y)[pulls.Count];

                foreach (int rot in new[] { 0, 90, 180, 270 })
                {
                    comp.Rotation = rot;
                    comp.X = 0;
                    comp.Y = 0;
                    var box0 = Room(board, comp, fp, legend);
                    double w = box0.MaxX - box0.MinX, h = box0.MaxY - box0.MinY;
                    for (int k = 0; k < at.Length; k++) at[k] = comp.ToBoard(pulls[k].X, pulls[k].Y);
                    var xs = Steps(edge, w, board.Width - edge + 1e-9);
                    var ys = Steps(edge, h, board.Height - edge + 1e-9);
                    if (xs.Count == 0 || ys.Count == 0) continue;
                    var taken = Taken(xs, ys, w, h, placed);
                    double limit = bestScore - 1e-9;
                    for (int iy = 0; iy < ys.Count; iy++)
                    {
                        double y = ys[iy];
                        for (int ix = 0; ix < xs.Count; ix++)
                        {
                            if (taken[iy * xs.Count + ix]) continue;
                            double x = xs[ix];
                            double place;   // what its place on the board costs
                            if (connector)
                            {
                                // Connectors hug an edge.
                                double toEdge = Math.Min(Math.Min(x, y), Math.Min(board.Width - (x + w), board.Height - (y + h)));
                                place = toEdge * 4.0;
                            }
                            else
                            {
                                double cx = x + w / 2, cy = y + h / 2;
                                place = 0.15 * (Math.Abs(cx - board.Width / 2) + Math.Abs(cy - board.Height / 2));
                            }

                            // Every part of the score is positive: past the best one so far it cannot come back under it.
                            if (place >= limit) continue;
                            if (inside != null && !InOutline((x, y, x + w, y + h))) continue;

                            // Translate so that the corner of its room lands on (x, y).
                            double ox = x - box0.MinX, oy = y - box0.MinY;
                            double score = 0;
                            for (int k = 0; k < at.Length && score < limit; k++) score += pulls[k].To.Nearest(ox + at[k].X, oy + at[k].Y);
                            if (score >= limit) continue;
                            score += place;
                            if (rot != 0) score += 0.5;
                            if (score < limit)
                            {
                                bestScore = score;
                                limit = bestScore - 1e-9;
                                bestX = ox;
                                bestY = oy;
                                bestRot = rot;
                            }
                        }
                    }
                }

                if (double.IsPositiveInfinity(bestScore))
                {
                    result.Unplaced.Add(comp.RefDes);
                    return false;
                }

                comp.Rotation = bestRot;
                comp.X = Math.Round(bestX, 4);
                comp.Y = Math.Round(bestY, 4);
                placed.Add((comp, Room(board, comp, fp, legend)));
                Join(netPads, comp, fp);
                result.Placed++;
            }

            return true;
        }

        private static double Area(BoardComponent c)
        {
            var fp = FootprintLibrary.Get(c.FootprintId);
            if (fp == null) return 0;
            return (fp.CourtyardMaxX - fp.CourtyardMinX) * (fp.CourtyardMaxY - fp.CourtyardMinY);
        }

        /// <summary>The pads of a net on the parts placed so far, in x order.</summary>
        private sealed class NetPads
        {
            private readonly List<double> _x = new List<double>();
            private readonly List<double> _y = new List<double>();

            public void Add(double x, double y)
            {
                int k = _x.BinarySearch(x);
                if (k < 0) k = ~k;
                _x.Insert(k, x);
                _y.Insert(k, y);
            }

            /// <summary>Along the axes to the nearest of them: outwards from its x, until x alone is farther.</summary>
            public double Nearest(double x, double y)
            {
                int k = _x.BinarySearch(x);
                if (k < 0) k = ~k;
                double nearest = double.PositiveInfinity;
                for (int i = k; i < _x.Count; i++)
                {
                    double dx = Math.Abs(_x[i] - x);
                    if (dx >= nearest) break;
                    nearest = Math.Min(nearest, dx + Math.Abs(_y[i] - y));
                }

                for (int i = k - 1; i >= 0; i--)
                {
                    double dx = Math.Abs(_x[i] - x);
                    if (dx >= nearest) break;
                    nearest = Math.Min(nearest, dx + Math.Abs(_y[i] - y));
                }

                return nearest;
            }
        }

        private static void Join(Dictionary<string, NetPads> nets, BoardComponent comp, Footprint fp)
        {
            foreach (var pad in fp.Pads)
            {
                if (!comp.PadNets.TryGetValue(pad.Name, out var net)) continue;
                if (!nets.TryGetValue(net, out var list)) nets[net] = list = new NetPads();
                var p = comp.ToBoard(pad.X, pad.Y);
                list.Add(p.X, p.Y);
            }
        }

        /// <summary>The grid's places along one side for a part of this size.</summary>
        private static List<double> Steps(double from, double size, double to)
        {
            var steps = new List<double>();
            for (double x = from; x + size <= to; x += Grid) steps.Add(x);
            return steps;
        }

        /// <summary>
        /// Which of the grid's places (row by row) would put the part on another one or too near it: each placed part marks
        /// the places it forbids, where each place asked every placed part.
        /// </summary>
        private static bool[] Taken(List<double> xs, List<double> ys, double w, double h,
            List<(BoardComponent Comp, (double MinX, double MinY, double MaxX, double MaxY) Box)> placed)
        {
            var taken = new bool[xs.Count * ys.Count];
            foreach (var (_, b) in placed)
            {
                var (x0, x1) = Span(xs, w, b.MinX, b.MaxX);
                var (y0, y1) = Span(ys, h, b.MinY, b.MaxY);
                if (x1 <= x0) continue;
                for (int y = y0; y < y1; y++) Array.Fill(taken, true, y * xs.Count + x0, x1 - x0);
            }

            return taken;

            // the steps s with s < max + Spacing and s + size + Spacing > min
            static (int From, int To) Span(List<double> steps, double size, double min, double max)
            {
                int lo = 0, hi = steps.Count;
                while (lo < hi)
                {
                    int m = (lo + hi) / 2;
                    if (steps[m] + size + Spacing > min) hi = m;
                    else lo = m + 1;
                }

                int from = lo;
                hi = steps.Count;
                while (lo < hi)
                {
                    int m = (lo + hi) / 2;
                    if (steps[m] < max + Spacing) lo = m + 1;
                    else hi = m;
                }

                return (from, lo);
            }
        }
    }

    public sealed class RoutingResult
    {
        public int Connections { get; internal set; }
        public int Routed { get; internal set; }
        public int ViasAdded { get; internal set; }
        public double TotalLength { get; internal set; }

        /// <summary>SMD pads of plane nets joined to their inner-layer plane with a via.</summary>
        public int PlaneConnections { get; internal set; }

        public List<string> Failed { get; } = new List<string>();
        public bool Complete => Failed.Count == 0;

        /// <summary>[b52-rota-en-iyi] The attempt the board has now, from 1; the connections it did not get to count as failed.</summary>
        public int Attempt { get; internal set; }

        /// <summary>[b52-rota-en-iyi] It was stopped (<see cref="AutoRouter.Stop"/>) before it was through.</summary>
        public bool Stopped { get; internal set; }
    }

    /// <summary>[b52-rota-en-iyi] How far the autorouter is: the attempt it is on, how many connections of it are drawn.</summary>
    public sealed record RoutingProgress(int Attempt, int Attempts, int Routed, int Connections);

    /// <summary>
    /// Multi-layer grid maze router (A* with 45-degree moves and through vias). Pads,
    /// existing copper, mounting holes and the board outline are rasterised as keep-outs
    /// inflated by their net class clearance plus half the narrowest track; nets with
    /// wider tracks or larger clearances check extra cells, so routed tracks are DRC-clean
    /// by construction. Inner layers that carry a whole-board zone are treated as planes:
    /// they are not routed on, through-hole pads of the plane's net reach it directly and
    /// SMD pads get a via down to it. Failed connections are moved to the front and
    /// everything is rerouted (rip-up and retry); the board keeps the best attempt.
    /// </summary>
    public sealed class AutoRouter
    {
        private const int Free = -1;
        private const int Blocked = -2;

        private readonly BoardDocument _board;
        private readonly double _grid;
        private readonly int _nx, _ny;
        private readonly List<CopperLayer> _layers;
        private readonly HashSet<string> _planeNets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly double _baseHalf, _minClearance;
        private int[][] _owner = Array.Empty<int[]>();
        private int[][] _core = Array.Empty<int[]>();
        private double[] _viaRoom = Array.Empty<double>();   // the widest hole (radius) a via at the cell may have beside the holes there are
        private int[] _joined = Array.Empty<int>();          // the net whose plated hole is at the cell: its layers are joined there already
        private readonly Dictionary<string, int> _netIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _netNames = new List<string>();

        public AutoRouter(BoardDocument board)
        {
            _board = board;
            _grid = Math.Max(0.1, board.Rules.RoutingGrid);
            _nx = (int)Math.Ceiling(board.Width / _grid) + 1;
            _ny = (int)Math.Ceiling(board.Height / _grid) + 1;
            _baseHalf = board.NetClasses.Min(c => c.TrackWidth) / 2;
            _minClearance = board.NetClasses.Min(c => c.Clearance);

            // Inner layers carrying a whole-board zone are planes.
            _layers = new List<CopperLayer>();
            foreach (var l in board.CopperLayers())
            {
                var plane = PcbLayers.IsOuter(l) ? null : board.Zones.FirstOrDefault(z => z.Layer == l && z.IsWholeBoard && !string.IsNullOrEmpty(z.Net));
                if (plane != null) _planeNets.Add(plane.Net);
                else _layers.Add(l);
            }

            if (_layers.Count == 0) _layers.Add(CopperLayer.Top);
        }

        public double ViaCost { get; set; } = 12.0;
        public double BendCost { get; set; } = 0.4;
        public int Passes { get; set; } = 4;

        /// <summary>[b52-rota-en-iyi] Told after each connection, on the thread that routes.</summary>
        public Action<RoutingProgress>? Progress { get; set; }

        /// <summary>[b52-rota-en-iyi] Stops the routing within a moment; the board keeps the best attempt so far, the one under way included.</summary>
        public CancellationToken Stop { get; set; }

        /// <summary>Layers the router puts tracks on (planes excluded).</summary>
        public IReadOnlyList<CopperLayer> RoutingLayers => _layers;

        public IReadOnlyCollection<string> PlaneNets => _planeNets;

        private int L => _layers.Count;

        private int LayerIndex(CopperLayer l) => _layers.IndexOf(l);

        /// <summary>
        /// [problems] Only <paramref name="nets"/> drawn again (the DRC fix "Hattı yeniden çiz"): their tracks and vias are
        /// taken up, every other net's copper stays where it is as an obstacle, and their connections are routed among it.
        /// </summary>
        public RoutingResult RouteNets(IEnumerable<string> nets)
        {
            var only = new HashSet<string>(nets.Where(n => !string.IsNullOrEmpty(n)), StringComparer.OrdinalIgnoreCase);
            _board.Tracks.RemoveAll(t => only.Contains(t.Net));
            _board.Vias.RemoveAll(v => only.Contains(v.Net));
            return Route(false, only);
        }

        public RoutingResult Route(bool clearExisting = true) => Route(clearExisting, null);

        private RoutingResult Route(bool clearExisting, HashSet<string>? only)
        {
            if (clearExisting)
            {
                _board.Tracks.Clear();
                _board.Vias.Clear();
            }

            // Pad-to-pad connections; plane nets: only SMD pads, each to the plane.
            var connections = _board.PadConnections().Where(c => !_planeNets.Contains(c.Net)).Select(c => (c.Net, c.A, (PlacedPad?)c.B)).ToList();
            foreach (var pad in _board.Pads())
            {
                if (_planeNets.Contains(pad.Net) && !pad.Pad.IsThroughHole) connections.Add((pad.Net, pad, null));
            }

            if (only != null) connections = connections.Where(c => only.Contains(c.Net)).ToList();

            var order = connections
                .OrderByDescending(c => _board.ClassFor(c.Net).TrackWidth)
                .ThenBy(c => c.Item3 == null ? 0 : Math.Abs(c.A.X - c.Item3.Value.X) + Math.Abs(c.A.Y - c.Item3.Value.Y))
                .ToList();

            // [b52-rota-en-iyi] the best attempt is kept, not the last: moving the failed connections to the front often loses more
            // than it wins on a dense board
            RoutingResult? best = null;
            var bestTracks = new List<Track>();
            var bestVias = new List<Via>();
            var baseTracks = _board.Tracks.ToList();
            var baseVias = _board.Vias.ToList();
            int passes = Math.Max(1, Passes);
            for (int pass = 0; pass < passes && (pass == 0 || !Stop.IsCancellationRequested); pass++)
            {
                _board.Tracks.Clear();
                _board.Tracks.AddRange(baseTracks);
                _board.Vias.Clear();
                _board.Vias.AddRange(baseVias);
                BuildObstacles();

                var result = new RoutingResult { Connections = order.Count, Attempt = pass + 1 };
                var failed = new List<(string Net, PlacedPad A, PlacedPad? B)>();
                foreach (var conn in order)
                {
                    if (RouteConnection(conn.Net, conn.A, conn.Item3, result))
                    {
                        result.Routed++;
                        if (conn.Item3 == null) result.PlaneConnections++;
                    }
                    else
                    {
                        failed.Add(conn);
                    }

                    if (!Stop.IsCancellationRequested) Progress?.Invoke(new RoutingProgress(pass + 1, passes, result.Routed, order.Count));
                }

                foreach (var f in failed)
                {
                    result.Failed.Add(f.B == null
                        ? $"{f.Net}: {f.A.Component.RefDes}.{f.A.Pad.Name} → düzlem"
                        : $"{f.Net}: {f.A.Component.RefDes}.{f.A.Pad.Name} → {f.B.Value.Component.RefDes}.{f.B.Value.Pad.Name}");
                }

                result.TotalLength = _board.Tracks.Sum(t => t.Length);
                result.ViasAdded = _board.Vias.Count;
                if (best == null || result.Failed.Count < best.Failed.Count || result.Failed.Count == best.Failed.Count && Cost(result) < Cost(best))
                {
                    best = result;
                    bestTracks = _board.Tracks.ToList();
                    bestVias = _board.Vias.ToList();
                }

                if (failed.Count == 0) break;
                order = failed.Concat(order.Except(failed)).ToList();
            }

            _board.Tracks.Clear();
            _board.Tracks.AddRange(bestTracks);
            _board.Vias.Clear();
            _board.Vias.AddRange(bestVias);
            best!.Stopped = Stop.IsCancellationRequested && best.Failed.Count > 0;
            return best;

            double Cost(RoutingResult r) => r.TotalLength + r.ViasAdded * ViaCost * _grid;
        }

        private int NetId(string net)
        {
            if (!_netIndex.TryGetValue(net, out int id))
            {
                id = _netNames.Count;
                _netNames.Add(net);
                _netIndex[net] = id;
            }

            return id;
        }

        private double ClearanceOf(string? net) => _board.ClassFor(net).Clearance;

        private void BuildObstacles()
        {
            _owner = new int[L][];
            _core = new int[L][];
            for (int l = 0; l < L; l++)
            {
                _owner[l] = new int[_nx * _ny];
                _core[l] = new int[_nx * _ny];
                Array.Fill(_owner[l], Free);
                Array.Fill(_core[l], Free);
            }

            var rules = _board.Rules;
            _viaRoom = new double[_nx * _ny];
            _joined = new int[_nx * _ny];
            Array.Fill(_viaRoom, double.PositiveInfinity);
            Array.Fill(_joined, Free);
            double widest = _board.NetClasses.Max(c => c.ViaDrill) / 2;

            // Board outline (inset by the edge clearance and half the narrowest track).
            var inset = PolyOffset.Offset(PolyBool.Union(new[] { _board.OutlinePolygon(0.01) }), -(rules.EdgeClearance + _baseHalf), 0.01);
            var edges = inset.SelectMany(r => r.Contours()).ToList();
            var xs = new List<double>();
            for (int j = 0; j < _ny; j++)
            {
                double y = j * _grid;
                xs.Clear();
                foreach (var c in edges)
                {
                    for (int k = 0, n = c.Count; k < n; k++)
                    {
                        var a = c[k];
                        var b = c[(k + 1) % n];
                        if ((a.Y > y) == (b.Y > y)) continue;
                        xs.Add(a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y));
                    }
                }

                xs.Sort();
                int p = 0;
                for (int i = 0; i < _nx; i++)
                {
                    double x = i * _grid;
                    while (p < xs.Count && xs[p] <= x) p++;
                    if ((p & 1) == 0)
                    {
                        for (int l = 0; l < L; l++) _owner[l][j * _nx + i] = Blocked;
                    }
                }
            }

            foreach (var pad in _board.Pads())
            {
                int net = string.IsNullOrEmpty(pad.Net) ? Blocked : NetId(pad.Net);
                double halo = ClearanceOf(pad.Net) + _baseHalf;
                if (pad.Pad.IsThroughHole) MarkHole(pad.X, pad.Y, pad.Pad.Drill / 2, rules.MinHoleToHole, widest, pad.Pad.NonPlated ? Blocked : net);
                if (pad.Pad.IsThroughHole && pad.Pad.NonPlated)
                {
                    for (int l = 0; l < L; l++) MarkRect(l, pad.X, pad.Y, pad.Pad.Drill / 2, pad.Pad.Drill / 2, rules.HoleClearance + _baseHalf, Blocked, false);
                    continue;
                }

                for (int l = 0; l < L; l++)
                {
                    if (!pad.OnLayer(_layers[l])) continue;
                    MarkRect(l, pad.X, pad.Y, pad.Width / 2, pad.Height / 2, halo, net);
                }

                if (pad.Pad.IsThroughHole)
                {
                    // Drilled holes also keep vias away (vias must pass on every layer).
                    MarkRect(0, pad.X, pad.Y, pad.Pad.Drill / 2, pad.Pad.Drill / 2, ClearanceOf(pad.Net), net, coreToo: false);
                }
            }

            foreach (var h in _board.MountingHoles)
            {
                double r = h.Plated ? h.PadDiameter / 2 : h.Drill / 2;
                double c = h.Plated ? ClearanceOf(h.Net) : rules.HoleClearance;
                int net = h.Plated && !string.IsNullOrEmpty(h.Net) ? NetId(h.Net) : Blocked;
                for (int l = 0; l < L; l++) MarkSegment(l, h.X, h.Y, h.X, h.Y, r, net, c);
                MarkHole(h.X, h.Y, h.Drill / 2, rules.MinHoleToHole, widest, h.Plated ? net : Blocked);
            }

            // [keepout] rule areas: their sides block every layer they hold on
            foreach (var a in _board.RuleAreas.Where(a => a.NoTracks && a.Outline.Count >= 3))
            {
                for (int l = 0; l < L; l++)
                {
                    if (!a.OnLayer(_layers[l])) continue;
                    foreach (var (p, q) in a.Edges()) MarkSegment(l, p.X, p.Y, q.X, q.Y, 0, Blocked, 0.05);
                }
            }

            foreach (var t in _board.Tracks) MarkTrack(t);
            foreach (var v in _board.Vias) MarkVia(v);
        }

        /// <summary>A hole there is: no via's hole within <paramref name="gap"/> of it, its own net's either, and no need of one where it is plated.</summary>
        private void MarkHole(double x, double y, double radius, double gap, double widest, int net)
        {
            double reach = radius + gap + widest;
            int i0 = Math.Max(0, (int)Math.Floor((x - reach) / _grid)), i1 = Math.Min(_nx - 1, (int)Math.Ceiling((x + reach) / _grid));
            int j0 = Math.Max(0, (int)Math.Floor((y - reach) / _grid)), j1 = Math.Min(_ny - 1, (int)Math.Ceiling((y + reach) / _grid));
            for (int j = j0; j <= j1; j++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    double dx = i * _grid - x, dy = j * _grid - y;
                    double room = Math.Sqrt(dx * dx + dy * dy) - radius - gap;
                    if (room < _viaRoom[j * _nx + i]) _viaRoom[j * _nx + i] = room;
                }
            }

            int ci = (int)Math.Round(x / _grid), cj = (int)Math.Round(y / _grid);
            if (net >= 0 && ci >= 0 && cj >= 0 && ci < _nx && cj < _ny) _joined[cj * _nx + ci] = net;
        }

        private void MarkRect(int layer, double cx, double cy, double hx, double hy, double halo, int net, bool coreToo = true)
        {
            int i0 = Math.Max(0, (int)Math.Floor((cx - hx - halo) / _grid));
            int i1 = Math.Min(_nx - 1, (int)Math.Ceiling((cx + hx + halo) / _grid));
            int j0 = Math.Max(0, (int)Math.Floor((cy - hy - halo) / _grid));
            int j1 = Math.Min(_ny - 1, (int)Math.Ceiling((cy + hy + halo) / _grid));
            for (int j = j0; j <= j1; j++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    double x = i * _grid, y = j * _grid;
                    double dx = Math.Max(0, Math.Abs(x - cx) - hx), dy = Math.Max(0, Math.Abs(y - cy) - hy);
                    double d = Math.Sqrt(dx * dx + dy * dy);
                    int k = j * _nx + i;
                    if (d <= 1e-9 && coreToo && net >= 0) _core[layer][k] = net;
                    if (d < halo + Sagitta(halo)) Claim(layer, k, net);
                }
            }
        }

        /// <summary>
        /// Keep-outs are tested at cell centres only; a straight or diagonal step between two
        /// free cells can pass closer to a corner by up to this much, so it is added to the halo.
        /// </summary>
        private double Sagitta(double halo) => halo <= 0 ? 0 : halo - Math.Sqrt(Math.Max(0, halo * halo - _grid * _grid / 2));

        private void Claim(int layer, int k, int net)
        {
            int cur = _owner[layer][k];
            if (cur == Free) _owner[layer][k] = net;
            else if (cur != net) _owner[layer][k] = Blocked;
        }

        private void MarkSegment(int layer, double x1, double y1, double x2, double y2, double half, int net, double clearance)
        {
            double halo = half + clearance + _baseHalf;
            int i0 = Math.Max(0, (int)Math.Floor((Math.Min(x1, x2) - halo) / _grid));
            int i1 = Math.Min(_nx - 1, (int)Math.Ceiling((Math.Max(x1, x2) + halo) / _grid));
            int j0 = Math.Max(0, (int)Math.Floor((Math.Min(y1, y2) - halo) / _grid));
            int j1 = Math.Min(_ny - 1, (int)Math.Ceiling((Math.Max(y1, y2) + halo) / _grid));
            for (int j = j0; j <= j1; j++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    double d = Geometry.PointSegmentDistance(i * _grid, j * _grid, x1, y1, x2, y2);
                    int k = j * _nx + i;
                    if (d <= half && net >= 0) _core[layer][k] = net;
                    if (d < halo + Sagitta(halo)) Claim(layer, k, net);
                }
            }
        }

        private void MarkTrack(Track t)
        {
            int l = LayerIndex(t.Layer);
            if (l < 0) return;
            MarkSegment(l, t.X1, t.Y1, t.X2, t.Y2, t.Width / 2, NetId(t.Net), ClearanceOf(t.Net));
        }

        private void MarkVia(Via v)
        {
            int net = NetId(v.Net);
            bool through = _layers.All(l => v.Spans(l, _board.LayerCount));
            MarkHole(v.X, v.Y, v.Drill / 2, _board.Rules.ViaHoleToHole, _board.NetClasses.Max(c => c.ViaDrill) / 2, through ? net : Blocked);
            for (int l = 0; l < L; l++)
            {
                if (v.Spans(_layers[l], _board.LayerCount)) MarkSegment(l, v.X, v.Y, v.X, v.Y, v.Diameter / 2, net, ClearanceOf(v.Net));
            }
        }

        private bool Passable(int layer, int i, int j, int net, int extra)
        {
            if (i < 0 || j < 0 || i >= _nx || j >= _ny) return false;
            int k = j * _nx + i;
            if (_core[layer][k] != net)
            {
                int o = _owner[layer][k];
                if (o != Free && o != net) return false;
            }

            // Wide tracks and vias need their whole footprint clear, even when centred in their own pad.
            if (extra <= 0) return true;
            for (int dj = -extra; dj <= extra; dj++)
            {
                for (int di = -extra; di <= extra; di++)
                {
                    int ii = i + di, jj = j + dj;
                    if (ii < 0 || jj < 0 || ii >= _nx || jj >= _ny) return false;
                    int kk = jj * _nx + ii;
                    if (_core[layer][kk] == net) continue;
                    int oo = _owner[layer][kk];
                    if (oo != Free && oo != net) return false;
                }
            }

            return true;
        }

        private bool ViaPassable(int i, int j, int net, int extra, double drill)
        {
            if (_joined[j * _nx + i] != net && _viaRoom[j * _nx + i] < drill / 2 - 1e-9) return false;
            for (int l = 0; l < L; l++)
            {
                if (!Passable(l, i, j, net, extra)) return false;
            }

            return true;
        }

        private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] Dy = { 0, 0, 1, -1, 1, -1, 1, -1 };

        /// <summary>Routes pad a to pad b, or (b null) pad a to a via onto its net's plane.</summary>
        private bool RouteConnection(string netName, PlacedPad a, PlacedPad? b, RoutingResult result)
        {
            if (Stop.IsCancellationRequested) return false;
            int net = NetId(netName);
            var cls = _board.ClassFor(netName);
            double width = cls.TrackWidth;
            double extraClear = Math.Max(0, cls.Clearance - _minClearance);
            int extra = (int)Math.Ceiling(Math.Max(0, width / 2 - _baseHalf + extraClear) / _grid - 1e-9);
            double viaHalf = cls.ViaDiameter / 2 - _baseHalf + extraClear;
            int viaExtra = (int)Math.Ceiling(Math.Max(0, viaHalf) / _grid - 1e-9);
            bool toPlane = b == null;

            int si = (int)Math.Round(a.X / _grid), sj = (int)Math.Round(a.Y / _grid);
            int ti = toPlane ? si : (int)Math.Round(b!.Value.X / _grid), tj = toPlane ? sj : (int)Math.Round(b!.Value.Y / _grid);

            int n = _nx * _ny;
            NewSearch(L * n);
            var (gScore, came, dirOf, seen, open) = (_gScore, _came, _dirOf, _seen, _open);
            int stamp = _stamp;

            bool targetOn(int layer) => !toPlane && b!.Value.OnLayer(_layers[layer]);
            double H(int i, int j) => toPlane ? 0 : Heuristic(i, j, ti, tj);
            for (int l = 0; l < L; l++)
            {
                if (!a.OnLayer(_layers[l])) continue;
                int s = l * n + sj * _nx + si;
                seen[s] = stamp;
                gScore[s] = 0;
                came[s] = -1;
                dirOf[s] = -1;
                open.Push(s, H(si, sj));
            }

            int goal = -1;
            int expanded = 0;
            int maxExpand = toPlane ? 200_000 : 4_000_000;
            while (open.Count > 0)
            {
                int cur = open.Pop(out double f);
                int layer = cur / n, cell = cur % n, ci = cell % _nx, cj = cell / _nx;
                if (f - H(ci, cj) > gScore[cur] + 1e-9) continue;
                if (!toPlane && ci == ti && cj == tj && targetOn(layer))
                {
                    goal = cur;
                    break;
                }

                // Plane connection: a via can drop here (not inside the pad itself).
                if (toPlane && (Math.Abs(ci - si) + Math.Abs(cj - sj)) * _grid > Math.Max(a.Width, a.Height) / 2 + cls.ViaDiameter / 2 + cls.Clearance &&
                    ViaPassable(ci, cj, net, viaExtra, cls.ViaDrill))
                {
                    goal = cur;
                    break;
                }

                if (++expanded > maxExpand) break;
                if ((expanded & 0xFFF) == 0 && Stop.IsCancellationRequested) return false;
                // a search that is taking long: is there a way at all? A target shut in by other nets' copper is found out from
                // its side in a moment, where the search would fill the whole board first
                if (expanded == LongSearch && !toPlane && !Reachable(b!.Value, ti, tj, net, extra, viaExtra, cls.ViaDrill)) return false;
                double g = gScore[cur];
                int prevDir = dirOf[cur];

                for (int d = 0; d < 8; d++)
                {
                    int ni = ci + Dx[d], nj = cj + Dy[d];
                    if (!Passable(layer, ni, nj, net, extra)) continue;
                    if (d >= 4 && (!Passable(layer, ci + Dx[d], cj, net, extra) || !Passable(layer, ci, cj + Dy[d], net, extra))) continue;
                    double step = d >= 4 ? 1.41421356 : 1.0;
                    if (prevDir >= 0 && prevDir != d) step += BendCost;
                    int next = layer * n + nj * _nx + ni;
                    double ng = g + step;
                    if (seen[next] != stamp || ng < gScore[next] - 1e-12)
                    {
                        seen[next] = stamp;
                        gScore[next] = ng;
                        came[next] = cur;
                        dirOf[next] = (sbyte)d;
                        open.Push(next, ng + H(ni, nj));
                    }
                }

                // Through via to any other routing layer; none is needed where the net has a plated hole.
                if (L > 1 && ViaPassable(ci, cj, net, viaExtra, cls.ViaDrill))
                {
                    for (int other = 0; other < L; other++)
                    {
                        if (other == layer) continue;
                        int next = other * n + cell;
                        double ng = _joined[cell] == net ? g : g + ViaCost;
                        if (seen[next] != stamp || ng < gScore[next] - 1e-12)
                        {
                            seen[next] = stamp;
                            gScore[next] = ng;
                            came[next] = cur;
                            dirOf[next] = -1;
                            open.Push(next, ng + H(ci, cj));
                        }
                    }
                }
            }

            if (goal < 0) return false;

            // Walk back and emit straight segments.
            var path = new List<int>();
            for (int s = goal; s >= 0; s = came[s]) path.Add(s);
            path.Reverse();

            int startIdx = 0;
            for (int idx = 1; idx <= path.Count; idx++)
            {
                bool end = idx == path.Count;
                bool layerChange = !end && path[idx] / n != path[idx - 1] / n;
                bool bend = !end && !layerChange && idx >= 2 && path[idx - 1] / n == path[idx - 2] / n &&
                            Direction(path[idx - 2], path[idx - 1], n) != Direction(path[idx - 1], path[idx], n);
                if (end || layerChange || bend)
                {
                    int p0 = path[startIdx], p1 = path[idx - 1];
                    if (p0 % n != p1 % n)
                    {
                        var t = new Track
                        {
                            Net = netName,
                            Layer = _layers[p0 / n],
                            X1 = (p0 % n % _nx) * _grid,
                            Y1 = (p0 % n / _nx) * _grid,
                            X2 = (p1 % n % _nx) * _grid,
                            Y2 = (p1 % n / _nx) * _grid,
                            Width = width
                        };
                        _board.Tracks.Add(t);
                        MarkTrack(t);
                    }

                    if (layerChange) AddVia(netName, p1, n, cls);
                    startIdx = idx - 1;
                    if (layerChange) startIdx = idx;
                }
            }

            // Short stubs from the grid points to the true pad centres (pads are not always on the grid).
            AddStub(netName, path[0], n, a, width);
            if (toPlane) AddVia(netName, path[path.Count - 1], n, cls);
            else AddStub(netName, path[path.Count - 1], n, b!.Value, width);
            return true;
        }

        /// <summary>Cells a search looks at before it is asked whether its target can be reached at all.</summary>
        private const int LongSearch = 4096;

        // the search's arrays, kept from connection to connection: a cell belongs to this search when its stamp is the search's
        private double[] _gScore = Array.Empty<double>();
        private int[] _came = Array.Empty<int>();
        private sbyte[] _dirOf = Array.Empty<sbyte>();
        private int[] _seen = Array.Empty<int>();
        private int[] _back = Array.Empty<int>();
        private int[] _queue = Array.Empty<int>();
        private int _stamp;
        private readonly PriorityQueue _open = new PriorityQueue();

        private void NewSearch(int states)
        {
            _open.Clear();
            _stamp++;
            if (_seen.Length == states) return;
            _gScore = new double[states];
            _came = new int[states];
            _dirOf = new sbyte[states];
            _seen = new int[states];
            _back = new int[states];
            _queue = new int[states];
            _stamp = 1;
        }

        /// <summary>
        /// Whether any way leads from what the search has seen to the target: the search's own moves taken backwards from the
        /// target, until they meet a cell it has seen or there are no more. Its answer is the search's, sooner when it is no.
        /// </summary>
        private bool Reachable(PlacedPad target, int ti, int tj, int net, int extra, int viaExtra, double drill)
        {
            int n = _nx * _ny, head = 0, tail = 0;
            for (int l = 0; l < L; l++)
            {
                if (!target.OnLayer(_layers[l])) continue;
                int s = l * n + tj * _nx + ti;
                if (_seen[s] == _stamp) return true;
                if (!Passable(l, ti, tj, net, extra)) continue;
                _back[s] = _stamp;
                _queue[tail++] = s;
            }

            while (head < tail)
            {
                int cur = _queue[head++];
                int layer = cur / n, cell = cur % n, ci = cell % _nx, cj = cell / _nx;
                for (int d = 0; d < 8; d++)
                {
                    int ni = ci + Dx[d], nj = cj + Dy[d];
                    if (ni < 0 || nj < 0 || ni >= _nx || nj >= _ny) continue;
                    int next = layer * n + nj * _nx + ni;
                    if (_back[next] == _stamp) continue;
                    bool met = _seen[next] == _stamp;
                    if (!met && !Passable(layer, ni, nj, net, extra)) continue;
                    if (d >= 4 && (!Passable(layer, ni, cj, net, extra) || !Passable(layer, ci, nj, net, extra))) continue;
                    if (met) return true;
                    _back[next] = _stamp;
                    _queue[tail++] = next;
                }

                if (L < 2 || !ViaPassable(ci, cj, net, viaExtra, drill)) continue;
                for (int other = 0; other < L; other++)
                {
                    int next = other * n + cell;
                    if (other == layer || _back[next] == _stamp) continue;
                    if (_seen[next] == _stamp) return true;
                    if (!Passable(other, ci, cj, net, extra)) continue;
                    _back[next] = _stamp;
                    _queue[tail++] = next;
                }
            }

            return false;
        }

        private void AddVia(string net, int state, int n, NetClass cls)
        {
            if (_joined[state % n] == NetId(net)) return;   // a plated hole of the net is there
            var v = new Via
            {
                Net = net,
                X = (state % n % _nx) * _grid,
                Y = (state % n / _nx) * _grid,
                Diameter = cls.ViaDiameter,
                Drill = cls.ViaDrill
            };
            _board.Vias.Add(v);
            MarkVia(v);
        }

        private void AddStub(string net, int state, int n, PlacedPad pad, double width)
        {
            double gx = (state % n % _nx) * _grid, gy = (state % n / _nx) * _grid;
            if (Math.Abs(gx - pad.X) < 1e-6 && Math.Abs(gy - pad.Y) < 1e-6) return;
            var t = new Track { Net = net, Layer = _layers[state / n], X1 = pad.X, Y1 = pad.Y, X2 = gx, Y2 = gy, Width = width };
            _board.Tracks.Add(t);
            MarkTrack(t);
        }

        private int Direction(int from, int to, int n)
        {
            int a = from % n, b = to % n;
            int dx = b % _nx - a % _nx, dy = b / _nx - a / _nx;
            return (Math.Sign(dx) + 1) * 3 + Math.Sign(dy) + 1;
        }

        private static double Heuristic(int i, int j, int ti, int tj)
        {
            int dx = Math.Abs(i - ti), dy = Math.Abs(j - tj);
            return Math.Max(dx, dy) + 0.41421356 * Math.Min(dx, dy);
        }

        /// <summary>Binary min-heap of (state, priority); deterministic tie-breaking by insertion order.</summary>
        internal sealed class PriorityQueue
        {
            private readonly List<(double P, long Seq, int S)> _heap = new List<(double, long, int)>();
            private long _seq;

            public int Count => _heap.Count;

            public void Clear()
            {
                _heap.Clear();
                _seq = 0;
            }

            public void Push(int state, double priority)
            {
                _heap.Add((priority, _seq++, state));
                int i = _heap.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (Less(_heap[i], _heap[p]))
                    {
                        (_heap[i], _heap[p]) = (_heap[p], _heap[i]);
                        i = p;
                    }
                    else break;
                }
            }

            public int Pop(out double priority)
            {
                var top = _heap[0];
                var last = _heap[_heap.Count - 1];
                _heap.RemoveAt(_heap.Count - 1);
                if (_heap.Count > 0)
                {
                    _heap[0] = last;
                    int i = 0;
                    while (true)
                    {
                        int l = 2 * i + 1, r = l + 1, m = i;
                        if (l < _heap.Count && Less(_heap[l], _heap[m])) m = l;
                        if (r < _heap.Count && Less(_heap[r], _heap[m])) m = r;
                        if (m == i) break;
                        (_heap[i], _heap[m]) = (_heap[m], _heap[i]);
                        i = m;
                    }
                }

                priority = top.P;
                return top.S;
            }

            private static bool Less((double P, long Seq, int S) a, (double P, long Seq, int S) b) =>
                a.P < b.P || (a.P == b.P && a.Seq < b.Seq);
        }
    }

    public static class Geometry
    {
        public static double PointSegmentDistance(double px, double py, double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1, dy = y2 - y1;
            double len2 = dx * dx + dy * dy;
            double t = len2 > 0 ? ((px - x1) * dx + (py - y1) * dy) / len2 : 0;
            t = t < 0 ? 0 : (t > 1 ? 1 : t);
            double cx = x1 + t * dx - px, cy = y1 + t * dy - py;
            return Math.Sqrt(cx * cx + cy * cy);
        }

        public static double SegmentSegmentDistance(double ax1, double ay1, double ax2, double ay2,
            double bx1, double by1, double bx2, double by2)
        {
            if (SegmentsIntersect(ax1, ay1, ax2, ay2, bx1, by1, bx2, by2)) return 0;
            return Math.Min(
                Math.Min(PointSegmentDistance(ax1, ay1, bx1, by1, bx2, by2), PointSegmentDistance(ax2, ay2, bx1, by1, bx2, by2)),
                Math.Min(PointSegmentDistance(bx1, by1, ax1, ay1, ax2, ay2), PointSegmentDistance(bx2, by2, ax1, ay1, ax2, ay2)));
        }

        private static bool SegmentsIntersect(double ax1, double ay1, double ax2, double ay2,
            double bx1, double by1, double bx2, double by2)
        {
            double d1 = Cross(bx2 - bx1, by2 - by1, ax1 - bx1, ay1 - by1);
            double d2 = Cross(bx2 - bx1, by2 - by1, ax2 - bx1, ay2 - by1);
            double d3 = Cross(ax2 - ax1, ay2 - ay1, bx1 - ax1, by1 - ay1);
            double d4 = Cross(ax2 - ax1, ay2 - ay1, bx2 - ax1, by2 - ay1);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        private static double Cross(double ax, double ay, double bx, double by) => ax * by - ay * bx;

        /// <summary>Distance from a segment to an axis-aligned rectangle (0 when they touch).</summary>
        public static double SegmentRectDistance(double x1, double y1, double x2, double y2,
            double cx, double cy, double hx, double hy)
        {
            double minX = cx - hx, maxX = cx + hx, minY = cy - hy, maxY = cy + hy;
            if (InRect(x1, y1) || InRect(x2, y2)) return 0;
            double best = Math.Min(
                Math.Min(SegmentSegmentDistance(x1, y1, x2, y2, minX, minY, maxX, minY), SegmentSegmentDistance(x1, y1, x2, y2, maxX, minY, maxX, maxY)),
                Math.Min(SegmentSegmentDistance(x1, y1, x2, y2, maxX, maxY, minX, maxY), SegmentSegmentDistance(x1, y1, x2, y2, minX, maxY, minX, minY)));
            return best;

            bool InRect(double x, double y) => x >= minX && x <= maxX && y >= minY && y <= maxY;
        }

        public static double RectRectDistance(double ax, double ay, double ahx, double ahy, double bx, double by, double bhx, double bhy)
        {
            double dx = Math.Max(0, Math.Abs(ax - bx) - ahx - bhx);
            double dy = Math.Max(0, Math.Abs(ay - by) - ahy - bhy);
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
