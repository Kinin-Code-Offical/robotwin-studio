using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// [kirilma-kart] Where a board has broken, and which parts its copper still joins. Each cut is a straight line across one piece
    /// (layout millimetres); a piece that breaks again is cut again. A track, a via or a pour belongs to the piece it is on, a track or
    /// a pour over the line to both, joined no more. A part stays with the piece under the middle of its body; its pads over the line
    /// are torn off. [parca-kopma] One that came off altogether is on none; its pads stay where they are, each joining what copper it did.
    /// </summary>
    public sealed class BoardCuts
    {
        private sealed class Cut
        {
            public double X, Y, Nx, Ny;
            public int Plus, Minus;
        }

        private readonly Dictionary<int, Cut> _cuts = new Dictionary<int, Cut>();   // a piece that is no more, by its number
        private readonly Dictionary<string, int> _on = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _lost = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _last;

        /// <summary>The whole board's number.</summary>
        public const int Whole = 0;

        /// <summary>[parca-kopma] Where a part is that came off.</summary>
        public const int Off = -1;

        /// <summary>[parca-kopma] A part comes off the board.</summary>
        public void Lose(string refDes) => _lost.Add(refDes);

        /// <summary>The piece a pad still conducts on; <see cref="Off"/> for one torn off with its part's lead.</summary>
        internal int PadOn(PlacedPad p) => PieceAt(p.X, p.Y) is var at && (_lost.Contains(p.Component.RefDes) || PieceOf(p.Component) == at) ? at : Off;

        /// <summary>A net's name on one piece.</summary>
        internal static string Net(string net, int piece) => net + "\u0001" + piece;

        /// <summary>Cuts a piece through a point across a direction; the piece on the direction's side, and the other.</summary>
        public (int Plus, int Minus) Add(int piece, double x, double y, double nx, double ny)
        {
            if (piece < 0 || piece > _last) throw new ArgumentException("no such piece", nameof(piece));
            if (_cuts.TryGetValue(piece, out var was)) return (was.Plus, was.Minus);
            double l = Math.Sqrt(nx * nx + ny * ny);
            if (!(l > 0)) throw new ArgumentException("no direction", nameof(nx));
            var cut = new Cut { X = x, Y = y, Nx = nx / l, Ny = ny / l, Plus = ++_last, Minus = ++_last };
            _cuts[piece] = cut;
            _on.Clear();
            return (cut.Plus, cut.Minus);
        }

        private static double Side(Cut c, double x, double y) => (x - c.X) * c.Nx + (y - c.Y) * c.Ny;

        /// <summary>The piece a point is on.</summary>
        public int PieceAt(double x, double y)
        {
            int at = Whole;
            while (_cuts.TryGetValue(at, out var c)) at = Side(c, x, y) >= 0 ? c.Plus : c.Minus;
            return at;
        }

        /// <summary>The piece a part stays on.</summary>
        public int PieceOf(BoardComponent part)
        {
            if (_lost.Contains(part.RefDes)) return Off;
            if (_on.TryGetValue(part.RefDes, out int known)) return known;
            double x = part.X, y = part.Y;
            if (FootprintLibrary.Get(part.FootprintId) is { } fp)
            {
                var (x0, y0, x1, y1) = BoardMesh.BodyOf(fp);
                (x, y) = part.ToBoard((x0 + x1) / 2, (y0 + y1) / 2);
            }

            return _on[part.RefDes] = PieceAt(x, y);
        }

        internal IEnumerable<(int Piece, Track Part)> Split(Track t)
        {
            var left = new Stack<(int Piece, double X1, double Y1, double X2, double Y2)>();
            left.Push((Whole, t.X1, t.Y1, t.X2, t.Y2));
            while (left.Count > 0)
            {
                var (piece, x1, y1, x2, y2) = left.Pop();
                if (!_cuts.TryGetValue(piece, out var c))
                {
                    yield return (piece, x1 == t.X1 && y1 == t.Y1 && x2 == t.X2 && y2 == t.Y2 ? t : new Track { Net = t.Net, Layer = t.Layer, Width = t.Width, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 });
                    continue;
                }

                double a = Side(c, x1, y1), b = Side(c, x2, y2);
                int at = a >= 0 ? c.Plus : c.Minus, to = b >= 0 ? c.Plus : c.Minus;
                if (at == to)
                {
                    left.Push((at, x1, y1, x2, y2));
                    continue;
                }

                double f = a / (a - b), x = x1 + f * (x2 - x1), y = y1 + f * (y2 - y1);
                left.Push((to, x, y, x2, y2));
                left.Push((at, x1, y1, x, y));
            }
        }

        internal IEnumerable<(int Piece, PolyRegion Part)> Split(PolyRegion r)
        {
            var left = new Stack<(int Piece, PolyRegion Region)>();
            left.Push((Whole, r));
            while (left.Count > 0)
            {
                var (piece, region) = left.Pop();
                if (!_cuts.TryGetValue(piece, out var c))
                {
                    yield return (piece, region);
                    continue;
                }

                var sides = region.Outer.Select(p => Side(c, p.X, p.Y)).ToList();
                if (sides.All(s => s >= 0)) left.Push((c.Plus, region));
                else if (sides.All(s => s < 0)) left.Push((c.Minus, region));
                else
                {
                    var (x0, y0, x1, y1) = region.Bounds();
                    double far = 2 * (Math.Abs(x1 - x0) + Math.Abs(y1 - y0)) + 2 * (Math.Abs(c.X - x0) + Math.Abs(c.Y - y0)) + 1;
                    foreach (double sign in new[] { 1.0, -1.0 })
                    {
                        // the side's half of the plane, a square that reaches well past the region
                        double nx = sign * c.Nx, ny = sign * c.Ny, tx = -ny, ty = nx;
                        PcbPoint P(double along, double off) => new PcbPoint(c.X + tx * along * far + nx * off * far, c.Y + ty * along * far + ny * off * far);
                        var half = Polygon.CounterClockwise(new[] { P(-1, 0), P(1, 0), P(1, 2), P(-1, 2) });
                        foreach (var part in PolyBool.Intersection(new[] { region }, new[] { half })) left.Push((sign > 0 ? c.Plus : c.Minus, part));
                    }
                }
            }
        }

        /// <summary>
        /// Each net's parts (designators) as the broken board's copper still joins them, the largest group first; nets still in one
        /// piece are left out. A part torn off a net altogether is a group of its own. What the layout had not routed yet is taken as
        /// joined, as the circuit took it, while both its ends are on one piece. [parca-kopma] A part that came off is a group of its own,
        /// and joins its pads no more.
        /// </summary>
        public Dictionary<string, List<List<string>>> Parted(BoardDocument board)
        {
            var result = new Dictionary<string, List<List<string>>>(StringComparer.OrdinalIgnoreCase);
            if (_cuts.Count == 0 && _lost.Count == 0) return result;
            var whole = BoardConnectivity.Build(board);
            var now = BoardConnectivity.Build(board, true, this);
            foreach (string net in board.NetNames())
            {
                var routed = whole.PadGroups(net);
                var root = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string Key(PlacedPad pad) => _lost.Contains(pad.Component.RefDes) ? Net(pad.Component.RefDes, 0) + pad.Pad.Name : pad.Component.RefDes;
                foreach (var pad in routed.SelectMany(g => g)) root[Key(pad)] = Key(pad);
                if (routed.SelectMany(g => g).Select(p => p.Component.RefDes).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2) continue;
                string Root(string x)
                {
                    while (root[x] != x) x = root[x];
                    return x;
                }

                for (int piece = Whole; piece <= _last; piece++)
                {
                    if (_cuts.ContainsKey(piece)) continue;
                    var here = now.PadGroups(Net(net, piece));
                    foreach (var g in here)
                        foreach (var pad in g) root[Root(Key(pad))] = Root(Key(g[0]));
                    // (an unrouted link: from each of the layout's pieces of copper, its largest part here)
                    var ends = new List<List<PlacedPad>>();
                    if (routed.Count > 1)
                        foreach (var g in routed)
                        {
                            var pads = new HashSet<(string, string)>(g.Select(x => (x.Component.RefDes, x.Pad.Name)));
                            if (here.FirstOrDefault(h => h.Any(x => pads.Contains((x.Component.RefDes, x.Pad.Name)))) is { } end) ends.Add(end);
                        }

                    for (int k = 1; k < ends.Count; k++) root[Root(Key(ends[k][0]))] = Root(Key(ends[0][0]));
                }

                var off = routed.SelectMany(g => g).Select(p => p.Component.RefDes).Where(_lost.Contains).Distinct(StringComparer.OrdinalIgnoreCase).Select(x => new List<string> { x });
                var groups = root.Keys.Where(k => k.IndexOf('\u0001') < 0).GroupBy(Root, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()).Concat(off)
                    .OrderByDescending(g => g.Count).ThenBy(g => g[0], StringComparer.OrdinalIgnoreCase).ToList();
                if (groups.Count > 1) result[net] = groups;
            }

            return result;
        }
    }
}
