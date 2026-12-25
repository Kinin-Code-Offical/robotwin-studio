using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// [belge-goruntu-kalan] A board as a solid in 3D, each triangle with its colour: the laminate cut to its outline and
    /// as thick as its stack-up, solder mask over it, the tracks under the mask, the pads' bare copper (ENIG) with their
    /// holes, the vias, the silkscreen, and each part's body over its courtyard as tall as its footprint says, on its
    /// side of the board. Metres, the board's middle at the origin, x right, y up (the layout's y turned), z = 0 its bottom.
    /// </summary>
    public sealed class BoardMesh
    {
        public const uint Mask = 0x1E6B34, Laminate = 0xB9AE7E, Copper = 0x2F8445, Gold = 0xC9A646, Hole = 0x141414, Silk = 0xF2F2F2, Body = 0x27272A;

        public MeshModel Mesh { get; } = new MeshModel();

        /// <summary>Each triangle's colour (0xRRGGBB).</summary>
        public List<uint> Colours { get; } = new List<uint>();

        public double Thickness { get; private set; }

        /// <summary>The bodies drawn: reference, its box's corners (metres).</summary>
        public List<(string RefDes, Vec3 Min, Vec3 Max)> Bodies { get; } = new List<(string, Vec3, Vec3)>();

        private double _w, _h;

        /// <summary>A layout point (mm, y down) on the model (m).</summary>
        public (double X, double Y) At(double x, double y) => ((x - _w / 2) * 1e-3, (_h / 2 - y) * 1e-3);

        private void Tri(Vec3 a, Vec3 b, Vec3 c, uint colour)
        {
            int i = Mesh.AddVertex(a), j = Mesh.AddVertex(b), k = Mesh.AddVertex(c);
            Mesh.AddTriangle(i, j, k);
            Colours.Add(colour);
        }

        /// <summary>A flat polygon (layout mm) at height z (m), facing up or down.</summary>
        private void Flat(IReadOnlyList<(double X, double Y)> layout, double z, uint colour, bool up = true)
        {
            if (layout.Count < 3) return;
            var pts = layout.Select(p => At(p.X, p.Y)).Select(p => new Vec2(p.X, p.Y)).ToList();
            double area = 0;
            for (int i = 0; i < pts.Count; i++) area += pts[i].X * pts[(i + 1) % pts.Count].Y - pts[(i + 1) % pts.Count].X * pts[i].Y;
            if (Math.Abs(area) < 1e-14) return;
            if (area < 0) pts.Reverse();
            var tris = Triangulator.Triangulate(pts);
            for (int t = 0; t + 2 < tris.Count; t += 3)
            {
                Vec3 P(int k) => new Vec3(pts[tris[t + k]].X, pts[tris[t + k]].Y, z);
                if (up) Tri(P(0), P(1), P(2), colour);
                else Tri(P(0), P(2), P(1), colour);
            }
        }

        private static List<(double, double)> Circle(double cx, double cy, double r, int n = 24) =>
            Enumerable.Range(0, n).Select(i => (cx + r * Math.Cos(2 * Math.PI * i / n), cy + r * Math.Sin(2 * Math.PI * i / n))).ToList();

        /// <summary>A pad's shape in its footprint's frame (mm).</summary>
        internal static List<(double, double)> PadShapeOf(Pad p)
        {
            double w = p.Width, h = p.Height;
            switch (p.Shape)
            {
                case PadShape.Circle:
                    return Circle(p.X, p.Y, Math.Min(w, h) / 2);
                case PadShape.Oval:
                {
                    // a stadium: two half circles joined
                    var pts = new List<(double, double)>();
                    double r = Math.Min(w, h) / 2, half = (Math.Max(w, h) - 2 * r) / 2;
                    bool along = w >= h;
                    for (int i = 0; i <= 12; i++)
                    {
                        double a = -Math.PI / 2 + Math.PI * i / 12;
                        pts.Add(along ? (p.X + half + r * Math.Cos(a), p.Y + r * Math.Sin(a)) : (p.X + r * Math.Sin(a), p.Y + half + r * Math.Cos(a)));
                    }

                    for (int i = 0; i <= 12; i++)
                    {
                        double a = Math.PI / 2 + Math.PI * i / 12;
                        pts.Add(along ? (p.X - half + r * Math.Cos(a), p.Y + r * Math.Sin(a)) : (p.X + r * Math.Sin(a), p.Y - half + r * Math.Cos(a)));
                    }

                    return pts;
                }

                default:
                    return new List<(double, double)> { (p.X - w / 2, p.Y - h / 2), (p.X + w / 2, p.Y - h / 2), (p.X + w / 2, p.Y + h / 2), (p.X - w / 2, p.Y + h / 2) };
            }
        }

        /// <summary>A strip <paramref name="width"/> wide from one layout point to another, with round ends.</summary>
        private void Strip(double x1, double y1, double x2, double y2, double width, double z, uint colour, bool up)
        {
            double dx = x2 - x1, dy = y2 - y1, l = Math.Sqrt(dx * dx + dy * dy), r = width / 2;
            if (l > 1e-9)
            {
                double nx = -dy / l * r, ny = dx / l * r;
                Flat(new List<(double, double)> { (x1 + nx, y1 + ny), (x2 + nx, y2 + ny), (x2 - nx, y2 - ny), (x1 - nx, y1 - ny) }, z, colour, up);
            }

            Flat(Circle(x1, y1, r, 12), z, colour, up);
            Flat(Circle(x2, y2, r, 12), z, colour, up);
        }

        private void Box(Vec3 a, Vec3 b, uint colour)
        {
            var c = new Vec3[8];
            for (int i = 0; i < 8; i++) c[i] = new Vec3((i & 1) == 0 ? a.X : b.X, (i & 2) == 0 ? a.Y : b.Y, (i & 4) == 0 ? a.Z : b.Z);
            int[] q = { 0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5 };
            for (int f = 0; f < 6; f++)
            {
                Tri(c[q[4 * f]], c[q[4 * f + 1]], c[q[4 * f + 2]], colour);
                Tri(c[q[4 * f]], c[q[4 * f + 2]], c[q[4 * f + 3]], colour);
            }
        }

        /// <summary>
        /// A part's body in its footprint's frame (mm): its fabrication outline, or its courtyard a little inside; a side
        /// with a row of pads along it is drawn in past the pads, as a DIP's or a TO-220's body stands clear of its pins.
        /// </summary>
        public static (double X0, double Y0, double X1, double Y1) BodyOf(Footprint fp)
        {
            if (fp.FabLines.Count > 0)
                return (fp.FabLines.Min(s => Math.Min(s.X1, s.X2)), fp.FabLines.Min(s => Math.Min(s.Y1, s.Y2)), fp.FabLines.Max(s => Math.Max(s.X1, s.X2)), fp.FabLines.Max(s => Math.Max(s.Y1, s.Y2)));
            double x0 = fp.CourtyardMinX, y0 = fp.CourtyardMinY, x1 = fp.CourtyardMaxX, y1 = fp.CourtyardMaxY;
            double inset = Math.Min(0.25, Math.Min(x1 - x0, y1 - y0) / 4);
            x0 += inset;
            y0 += inset;
            x1 -= inset;
            y1 -= inset;
            if (fp.Pads.Count == 0) return (x0, y0, x1, y1);
            const double near = 1.5, clear = 0.3;
            double w = x1 - x0, h = y1 - y0;
            var left = fp.Pads.Where(p => p.X - x0 < near).ToList();
            var right = fp.Pads.Where(p => x1 - p.X < near).ToList();
            var low = fp.Pads.Where(p => p.Y - y0 < near).ToList();
            var high = fp.Pads.Where(p => y1 - p.Y < near).ToList();
            double nx0 = left.Count > 0 && left.Count < fp.Pads.Count ? left.Max(p => p.X + p.Width / 2) + clear : x0;
            double nx1 = right.Count > 0 && right.Count < fp.Pads.Count ? right.Min(p => p.X - p.Width / 2) - clear : x1;
            double ny0 = low.Count > 0 && low.Count < fp.Pads.Count ? low.Max(p => p.Y + p.Height / 2) + clear : y0;
            double ny1 = high.Count > 0 && high.Count < fp.Pads.Count ? high.Min(p => p.Y - p.Height / 2) - clear : y1;
            if (nx1 - nx0 >= 0.35 * w) (x0, x1) = (nx0, nx1);
            if (ny1 - ny0 >= 0.35 * h) (y0, y1) = (ny0, ny1);
            return (x0, y0, x1, y1);
        }

        /// <summary>The mesh with each triangle's colour at its corners (no two triangles share one).</summary>
        public MeshModel Coloured()
        {
            Mesh.VertexColors = new List<MeshColor>(Mesh.Vertices.Count);
            foreach (uint c in Colours)
                for (int k = 0; k < 3; k++) Mesh.VertexColors.Add(new MeshColor((byte)(c >> 16), (byte)(c >> 8), (byte)c));
            return Mesh;
        }

        /// <summary>[parca-kopma] A part off its board, where it was on it: its body and the leads or the solder under it.</summary>
        internal static BoardMesh Loose(PartMount on)
        {
            const uint tin = 0xC4C8CC;
            var m = new BoardMesh();
            m.Box(on.Low, on.High, Body);
            foreach (var j in on.Joints)
            {
                double r = j.Reach / 2, z = on.Foot.Z, to = z + (on.Under ? 1 : -1) * (j.Lead ? 3e-3 : 1e-4);
                if (!j.Lead) r = Math.Min(r, 6e-4);
                m.Box(new Vec3(j.At.X - r, j.At.Y - r, Math.Min(z, to)), new Vec3(j.At.X + r, j.At.Y + r, Math.Max(z, to)), tin);
            }

            return m;
        }

        /// <param name="off">Parts the chosen alternative leaves off the board: their pads stay bare.</param>
        public static BoardMesh Build(BoardDocument board, ICollection<string>? off = null) => Build(board, null, BoardCuts.Whole, null, off);

        /// <summary>[video-olay] With cuts: one piece of a broken board, its laminate as the break left it (the board's frame, m).</summary>
        internal static BoardMesh Build(BoardDocument board, BoardCuts? cuts, int piece, MeshModel? laminate, ICollection<string>? off = null)
        {
            bool Here(double x, double y) => cuts == null || cuts.PieceAt(x, y) == piece;
            var m = new BoardMesh { _w = board.Width, _h = board.Height, Thickness = (board.Stackup?.Thickness ?? 1.6) * 1e-3 };
            double t = m.Thickness, lift = 2e-5;
            if (!(t > 0)) m.Thickness = t = 1.6e-3;

            // the laminate: its outline's two faces in mask, its edge bare
            if (laminate != null)
            {
                double hi = laminate.Vertices.Max(v => v.Z) - 1e-6, lo = laminate.Vertices.Min(v => v.Z) + 1e-6;
                for (int k = 0; k < laminate.TriangleCount; k++)
                {
                    var (a, b, c) = laminate.Triangle(k);
                    m.Tri(a, b, c, Math.Min(a.Z, Math.Min(b.Z, c.Z)) > hi || Math.Max(a.Z, Math.Max(b.Z, c.Z)) < lo ? Mask : Laminate);
                }
            }

            var outline = board.OutlinePolygon(0.02).Select(p => (p.X, p.Y)).ToList();
            if (outline.Count < 3) outline = new List<(double, double)> { (0, 0), (board.Width, 0), (board.Width, board.Height), (0, board.Height) };
            if (laminate == null)
            {
                m.Flat(outline, t, Mask);
                m.Flat(outline, 0, Mask, false);
            }

            var ring = outline.Select(p => m.At(p.Item1, p.Item2)).ToList();
            double area = 0;
            for (int i = 0; i < ring.Count; i++) area += ring[i].X * ring[(i + 1) % ring.Count].Y - ring[(i + 1) % ring.Count].X * ring[i].Y;
            if (area < 0) ring.Reverse();
            for (int i = 0; i < ring.Count && laminate == null; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Count];
                m.Tri(new Vec3(a.X, a.Y, 0), new Vec3(b.X, b.Y, 0), new Vec3(b.X, b.Y, t), Laminate);
                m.Tri(new Vec3(a.X, a.Y, 0), new Vec3(b.X, b.Y, t), new Vec3(a.X, a.Y, t), Laminate);
            }

            double Top(int k) => t + k * lift;
            double Under(int k) => -k * lift;
            foreach (var tr in cuts == null ? board.Tracks : board.Tracks.SelectMany(cuts.Split).Where(x => x.Piece == piece).Select(x => x.Part))
            {
                if (tr.Layer == CopperLayer.Top) m.Strip(tr.X1, tr.Y1, tr.X2, tr.Y2, tr.Width, Top(1), Copper, true);
                else if (tr.Layer == CopperLayer.Bottom) m.Strip(tr.X1, tr.Y1, tr.X2, tr.Y2, tr.Width, Under(1), Copper, false);
            }

            foreach (var v in board.Vias.Where(v => Here(v.X, v.Y)))
            {
                foreach (bool up in new[] { true, false })
                {
                    m.Flat(Circle(v.X, v.Y, v.Diameter / 2), up ? Top(3) : Under(3), Gold, up);
                    m.Flat(Circle(v.X, v.Y, v.Drill / 2, 16), up ? Top(4) : Under(4), Hole, up);
                }
            }

            foreach (var h in board.MountingHoles.Where(h => Here(h.X, h.Y)))
            {
                m.Flat(Circle(h.X, h.Y, h.Drill / 2, 32), Top(4), Hole);
                m.Flat(Circle(h.X, h.Y, h.Drill / 2, 32), Under(4), Hole, false);
            }

            foreach (var comp in board.Components)
            {
                var fp = FootprintLibrary.Get(comp.FootprintId);
                if (fp == null) continue;
                bool bottom = comp.Side == CopperLayer.Bottom;
                List<(double, double)> On(IEnumerable<(double X, double Y)> local) => local.Select(p => comp.ToBoard(p.X, p.Y)).ToList();
                foreach (var pad in fp.Pads)
                {
                    if (cuts != null && comp.ToBoard(pad.X, pad.Y) is var place && !Here(place.X, place.Y)) continue;
                    var shape = On(PadShapeOf(pad));
                    bool onTop = pad.IsThroughHole || (pad.Layer == CopperLayer.Top) != bottom;
                    bool onBottom = pad.IsThroughHole || (pad.Layer == CopperLayer.Top) == bottom;
                    if (onTop) m.Flat(shape, Top(3), Gold);
                    if (onBottom) m.Flat(shape, Under(3), Gold, false);
                    if (pad.IsThroughHole)
                    {
                        var hole = On(Circle(pad.X, pad.Y, pad.Drill / 2, 16));
                        m.Flat(hole, Top(4), Hole);
                        m.Flat(hole, Under(4), Hole, false);
                    }
                }

                foreach (var s in fp.Silkscreen)
                {
                    var a = On(new[] { (s.X1, s.Y1), (s.X2, s.Y2) });
                    if (!Here((a[0].Item1 + a[1].Item1) / 2, (a[0].Item2 + a[1].Item2) / 2)) continue;
                    m.Strip(a[0].Item1, a[0].Item2, a[1].Item1, a[1].Item2, 0.15, bottom ? Under(2) : Top(2), Silk, !bottom);
                }

                if (cuts != null && cuts.PieceOf(comp) != piece || off?.Contains(comp.RefDes) == true) continue;
                var (fx0, fy0, fx1, fy1) = BodyOf(fp);
                var c0 = comp.ToBoard(fx0, fy0);
                var c1 = comp.ToBoard(fx1, fy1);
                var p0 = m.At(c0.X, c0.Y);
                var p1 = m.At(c1.X, c1.Y);
                double height = Math.Max(0.2, fp.Height) * 1e-3;
                var lo = new Vec3(Math.Min(p0.X, p1.X), Math.Min(p0.Y, p1.Y), bottom ? Under(5) - height : Top(5));
                var hi = new Vec3(Math.Max(p0.X, p1.X), Math.Max(p0.Y, p1.Y), bottom ? Under(5) : Top(5) + height);
                if (hi.X - lo.X > 1e-6 && hi.Y - lo.Y > 1e-6)
                {
                    m.Box(lo, hi, Body);
                    m.Bodies.Add((comp.RefDes, lo, hi));
                }
            }

            return m;
        }
    }
}
