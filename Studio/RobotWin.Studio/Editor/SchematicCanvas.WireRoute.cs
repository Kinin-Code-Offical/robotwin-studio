using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;

namespace RobotWin.Studio.Editor
{
    public partial class SchematicCanvas
    {
        // ================================================================ [kablo-yol] a wire's last leg that touches nothing else

        /// <summary>
        /// [kablo-yol] The path of a wire's leg to the point clicked. The plain L route is kept when it is clean. A route that
        /// would pass over another connection point is replaced: another part's pin tip, another wire, a label (the netlist
        /// joins any point lying on a wire). So is one that runs through a part's box (its body with its pins). The
        /// replacement is the shortest orthogonal path on a half-step lattice from the leg's start that keeps off all of
        /// these, with as few bends as it can. Wires drawn from one board to a row of servo pins had their legs on the
        /// pins' column: they ran over the other pins and shorted 5 V, GND and the signals into one net. Wires from the
        /// board's far side ran through its body.
        /// </summary>
        private List<GridPoint> RouteLeg(GridPoint from, GridPoint to)
        {
            var plain = SchematicEditing.Route(from, to, _wireMode, _alternatePosture);
            if (_wireMode == WireMode.Free) return plain;
            var lattice = new Lattice(from, RouteObstacles(from, to));
            if (lattice.Clean(plain)) return plain;
            return lattice.Find(to) ?? plain;
        }

        /// <summary>The obstacles: points no new wire may touch, and boxes it may not enter.</summary>
        private sealed class Obstacles
        {
            public readonly List<GridPoint> Points = new List<GridPoint>();

            /// <summary>Each other pin's tip and the way out of its part (a unit step), to keep its way in clear.</summary>
            public readonly List<(GridPoint Tip, double Dx, double Dy)> Pins = new List<(GridPoint, double, double)>();
            public readonly List<(GridPoint A, GridPoint B)> Wires = new List<(GridPoint, GridPoint)>();
            public readonly List<(double L, double T, double R, double B)> Boxes = new List<(double, double, double, double)>();
        }

        /// <summary>Every connection point and wire on this sheet, and the parts' boxes; the leg's own ends excepted.</summary>
        private Obstacles RouteObstacles(GridPoint from, GridPoint to)
        {
            var o = new Obstacles();
            bool End(GridPoint p) => Near(p, from) || Near(p, to);
            foreach (var (part, _, pos) in Doc.PinPositions(Lib))
            {
                if (!Schematic.SameSheet(part.Sheet, CurrentSheet) || End(pos)) continue;
                o.Points.Add(pos);
                // the way out: from the part's middle towards the tip, along the axis it sticks out on
                var box = PartBounds(part);
                double cx = (box.Left + box.Right) / 2, cy = (box.Top + box.Bottom) / 2;
                double ox = pos.X - cx, oy = pos.Y - cy;
                bool sideways = Math.Abs(pos.X - box.Left) < 0.01 || Math.Abs(pos.X - box.Right) < 0.01;
                o.Pins.Add(sideways ? (pos, Math.Sign(ox), 0) : (pos, 0, Math.Sign(oy)));
            }
            foreach (var label in Doc.Labels)
                if (Schematic.SameSheet(label.Sheet, CurrentSheet) && !End(label.Position)) o.Points.Add(label.Position);
            // the wires already on the leg's own nets (a second wire from the same pin) are no obstacle: running along them
            // joins nothing new, and a pin's first wire would otherwise shut its only way out
            var sheetWires = Doc.Wires.Where(w => Schematic.SameSheet(w.Sheet, CurrentSheet)).ToList();
            var own = new HashSet<SchematicWire>();
            var reach = new List<GridPoint> { from, to };
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var w in sheetWires)
                {
                    if (own.Contains(w) || !Touches(w, reach)) continue;
                    own.Add(w);
                    reach.AddRange(w.Points);
                    grew = true;
                }
            }

            foreach (var w in sheetWires)
            {
                if (own.Contains(w)) continue;
                for (int i = 0; i + 1 < w.Points.Count; i++) o.Wires.Add((w.Points[i], w.Points[i + 1]));
            }

            foreach (var part in Doc.Parts)
            {
                if (!Schematic.SameSheet(part.Sheet, CurrentSheet)) continue;
                var r = PartBounds(part);   // the body with its pins
                o.Boxes.Add((r.Left, r.Top, r.Right, r.Bottom));
            }

            return o;
        }

        private static bool Near(GridPoint a, GridPoint b) => Math.Abs(a.X - b.X) < 0.26 && Math.Abs(a.Y - b.Y) < 0.26;

        /// <summary>Whether one of the points lies on the wire (on a point of it or along a segment).</summary>
        private static bool Touches(SchematicWire w, List<GridPoint> points)
        {
            foreach (var p in points)
                for (int i = 0; i + 1 < w.Points.Count; i++)
                {
                    var a = w.Points[i];
                    var b = w.Points[i + 1];
                    double cross = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
                    if (Math.Abs(cross) > 1e-6) continue;
                    if (p.X >= Math.Min(a.X, b.X) - 1e-6 && p.X <= Math.Max(a.X, b.X) + 1e-6 && p.Y >= Math.Min(a.Y, b.Y) - 1e-6 && p.Y <= Math.Max(a.Y, b.Y) + 1e-6) return true;
                }

            return false;
        }

        /// <summary>A half-step lattice laid from the leg's start, and what blocks it.</summary>
        private sealed class Lattice
        {
            private const int K = 2;
            private readonly GridPoint _origin;
            private readonly Obstacles _o;
            private readonly HashSet<(int, int)> _blocked = new HashSet<(int, int)>();
            private readonly HashSet<(int, int)> _wireH = new HashSet<(int, int)>(), _wireV = new HashSet<(int, int)>();

            public Lattice(GridPoint origin, Obstacles o)
            {
                _origin = origin;
                _o = o;
                foreach (var p in o.Points) _blocked.Add(Cell(p));
                // another pin's way in (a grid step out of it) stays clear: a wire hugging a row of pins shut the others
                foreach (var (tip, ux, uy) in o.Pins)
                    for (int i = 1; i <= K; i++) _blocked.Add(Cell(new GridPoint(tip.X + ux * i / (double)K, tip.Y + uy * i / (double)K)));
                foreach (var (a, b) in o.Wires)
                {
                    _blocked.Add(Cell(a));   // a wire's ends and corners: touching one joins it
                    _blocked.Add(Cell(b));
                    bool horizontal = Math.Abs(a.Y - b.Y) < 1e-9, vertical = Math.Abs(a.X - b.X) < 1e-9;
                    foreach (var c in CellsAlong(a, b))
                    {
                        if (horizontal) _wireH.Add(c);
                        else if (vertical) _wireV.Add(c);
                        else _blocked.Add(c);
                    }
                }

                _blocked.Remove((0, 0));
            }

            private (int, int) Cell(GridPoint p) => ((int)Math.Round((p.X - _origin.X) * K), (int)Math.Round((p.Y - _origin.Y) * K));

            private GridPoint Point(int x, int y) => new GridPoint(_origin.X + x / (double)K, _origin.Y + y / (double)K);

            /// <summary>The lattice cells a straight segment passes (its ends included).</summary>
            private IEnumerable<(int, int)> CellsAlong(GridPoint a, GridPoint b)
            {
                double len = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                int n = Math.Max(1, (int)Math.Ceiling(len * K * 2));
                for (int i = 0; i <= n; i++)
                {
                    double f = i / (double)n;
                    yield return Cell(new GridPoint(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f));
                }
            }

            private bool InBox(int x, int y)
            {
                var p = Point(x, y);
                foreach (var (l, t, r, b) in _o.Boxes)
                    if (p.X >= l - 0.01 && p.X <= r + 0.01 && p.Y >= t - 0.01 && p.Y <= b + 0.01) return true;
                return false;
            }

            private bool Blocks(int x, int y) => _blocked.Contains((x, y)) || InBox(x, y);

            /// <summary>Whether a route from the start touches nothing it must not (its own two ends apart).</summary>
            public bool Clean(List<GridPoint> route)
            {
                if (route.Count == 0) return true;
                var target = Cell(route[^1]);
                var prev = _origin;
                for (int i = 0; i < route.Count; i++)
                {
                    var q = route[i];
                    bool horizontal = Math.Abs(prev.Y - q.Y) < 1e-9;
                    foreach (var c in CellsAlong(prev, q))
                    {
                        if (c == (0, 0) || c == target) continue;
                        if (Blocks(c.Item1, c.Item2)) return false;
                        if (horizontal ? _wireH.Contains(c) : _wireV.Contains(c)) return false;   // along another wire
                    }

                    // a bend lying on another wire joins it
                    var corner = Cell(q);
                    if (i < route.Count - 1 && corner != target && (_wireH.Contains(corner) || _wireV.Contains(corner))) return false;
                    prev = q;
                }

                return true;
            }

            /// <summary>The shortest orthogonal path to the target that keeps off the obstacles, bends costing more; null when none.</summary>
            public List<GridPoint>? Find(GridPoint to)
            {
                var (tx, ty) = Cell(to);
                int pad = 14 * K;
                int minX = Math.Min(0, tx) - pad, maxX = Math.Max(0, tx) + pad, minY = Math.Min(0, ty) - pad, maxY = Math.Max(0, ty) + pad;
                int[] dx = { 1, -1, 0, 0 }, dy = { 0, 0, 1, -1 };
                int bend = 4 * K;
                var best = new Dictionary<(int, int, int), int>();
                var came = new Dictionary<(int, int, int), (int, int, int)>();
                var open = new PriorityQueue<(int X, int Y, int D), int>();
                for (int d = 0; d < 4; d++)
                {
                    best[(0, 0, d)] = 0;
                    open.Enqueue((0, 0, d), Math.Abs(tx) + Math.Abs(ty));
                }

                (int, int, int)? goal = null;
                int expanded = 0;
                while (open.Count > 0 && expanded++ < 400000)
                {
                    var cur = open.Dequeue();
                    if (cur.X == tx && cur.Y == ty)
                    {
                        goal = cur;
                        break;
                    }

                    int g = best[(cur.X, cur.Y, cur.D)];
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = cur.X + dx[d], ny = cur.Y + dy[d];
                        if (nx < minX || nx > maxX || ny < minY || ny > maxY) continue;
                        bool goalCell = nx == tx && ny == ty;
                        if (!goalCell && Blocks(nx, ny)) continue;
                        // another wire is crossed squarely, never followed nor turned on
                        if (!goalCell && (d < 2 ? _wireH.Contains((nx, ny)) : _wireV.Contains((nx, ny)))) continue;
                        bool onWire = _wireH.Contains((cur.X, cur.Y)) || _wireV.Contains((cur.X, cur.Y));
                        if (d != cur.D && onWire && !(cur.X == 0 && cur.Y == 0)) continue;
                        var next = (nx, ny, d);
                        int cost = g + 1 + (d != cur.D && !(cur.X == 0 && cur.Y == 0) ? bend : 0);
                        if (best.TryGetValue(next, out int old) && old <= cost) continue;
                        best[next] = cost;
                        came[next] = (cur.X, cur.Y, cur.D);
                        open.Enqueue(next, cost + Math.Abs(tx - nx) + Math.Abs(ty - ny));
                    }
                }

                if (goal == null) return null;
                var cells = new List<(int, int)>();
                for (var c = goal.Value; ; c = came[c])
                {
                    cells.Add((c.Item1, c.Item2));
                    if (!came.ContainsKey(c)) break;
                }

                cells.Reverse();
                var pts = new List<GridPoint> { _origin };
                pts.AddRange(cells.Skip(1).Select(c => Point(c.Item1, c.Item2)));
                // the lattice's last point lies within a quarter step of the target: the wire ends on the target, squarely
                var last = pts[^1];
                if (Math.Abs(last.X - to.X) > 1e-9 || Math.Abs(last.Y - to.Y) > 1e-9)
                {
                    pts.RemoveAt(pts.Count - 1);
                    var before = pts[^1];
                    if (Math.Abs(before.Y - last.Y) < 1e-9) pts.Add(new GridPoint(to.X, before.Y));
                    else pts.Add(new GridPoint(before.X, to.Y));
                    pts.Add(to);
                }

                return SchematicEditing.CleanPolyline(pts).Skip(1).ToList();
            }
        }
    }
}
