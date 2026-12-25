using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [gercek-yuzey] A part as the closed surface it has, where it stands: its own mesh, a box's floor and walls when it is
    /// hollow, a tube's ring, a board's laminate and parts, else the round or square body the physics gives it. The checks for
    /// overlaps and gaps take their parts from here. As convex hulls and boxes, a shaft in its hole, a battery in its box and a
    /// block in a bracket's corner all shared space with what they stood in.
    /// </summary>
    internal sealed partial class PartSolid
    {
        /// <summary>Corners around a round part.</summary>
        private const int Around = 128;

        public string Id { get; }

        /// <summary>The corners (world metres), three indices a triangle.</summary>
        public Vec3[] At { get; }

        public int[] Faces { get; }

        public Vec3 Min { get; }

        public Vec3 Max { get; }

        public PartSolid(string id, MeshModel local, WorldPose pose) : this(id, local, pose.Position, pose.Orientation)
        {
        }

        public PartSolid(string id, MeshModel local, Vec3 place, Quat turn)
        {
            Id = id;
            At = new Vec3[local.Vertices.Count];
            Faces = local.Indices.ToArray();
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            for (int i = 0; i < At.Length; i++)
            {
                var p = At[i] = place + turn.Rotate(local.Vertices[i]);
                x0 = Math.Min(x0, p.X);
                y0 = Math.Min(y0, p.Y);
                z0 = Math.Min(z0, p.Z);
                x1 = Math.Max(x1, p.X);
                y1 = Math.Max(y1, p.Y);
                z1 = Math.Max(z1, p.Z);
            }

            Min = new Vec3(x0, y0, z0);
            Max = new Vec3(x1, y1, z1);
        }

        /// <summary>
        /// What <paramref name="look"/> says of every pair whose boxes are nearer than <paramref name="near"/> (m), in the parts' order;
        /// the pairs are looked at side by side. Pairs that are <paramref name="tied"/> only when <paramref name="tiedToo"/>.
        /// </summary>
        public static List<T> OfPairs<T>(List<PartSolid> solids, ICollection<string>? only, double near, Func<string, string, bool> tied, bool tiedToo, Func<PartSolid, PartSolid, bool, T?> look) where T : class
        {
            var pairs = new List<(PartSolid A, PartSolid B, bool Tied)>();
            for (int i = 0; i < solids.Count; i++)
                for (int k = i + 1; k < solids.Count; k++)
                {
                    PartSolid a = solids[i], b = solids[k];
                    if (only != null && !only.Contains(a.Id) && !only.Contains(b.Id)) continue;
                    if (!(BoxGap(a, b) < near)) continue;
                    bool one = tied(a.Id, b.Id);
                    if (!one || tiedToo) pairs.Add((a, b, one));
                }

            var said = new T?[pairs.Count];
            Parallel.For(0, pairs.Count, i => said[i] = look(pairs[i].A, pairs[i].B, pairs[i].Tied));
            return said.OfType<T>().ToList();
        }

        /// <summary>Every part of the world that is a solid, where it stands (<paramref name="at"/>, else where the document places it).</summary>
        public static List<PartSolid> AllOf(WorldDocument world, IWorldGeometry geometry, Func<WorldObject, (Vec3 Position, Quat Orientation)?>? at = null)
        {
            var all = new List<PartSolid>();
            foreach (var o in world.Objects)
            {
                if (Surface(world, o, geometry) is not { TriangleCount: >= 4 } mesh) continue;
                var (place, turn) = at?.Invoke(o) ?? (o.Pose.Position, o.Pose.Orientation);
                all.Add(new PartSolid(o.Id, mesh, place, turn));
            }

            return all;
        }

        /// <summary>A part's closed surface in its own frame (metres); null for what is no solid: an empty, a liquid, a trigger's zone, a cloth.</summary>
        public static MeshModel? Surface(WorldDocument world, WorldObject o, IWorldGeometry geometry)
        {
            if (o.Kind == WorldObjectKind.Empty || WorldPhysics.IsLiquid(o) || WorldPhysics.IsOpenWater(o) || WorldPhysics.IsTrigger(o) || WorldPhysics.IsCloth(o)) return null;
            if (WorldPhysics.IsWing(o)) return WingShape.Mesh(o);
            if (WorldPhysics.IsShell(o)) return Shell(o);
            if (o.Kind == WorldObjectKind.Board && world.FindDesign(o.DesignId)?.Package.Schematic is { Board: { Width: > 0, Height: > 0 } board } design)
                return BoardBody.Solid(board, Design.Variants.LeftOff(design));
            var g = geometry.GeometryOf(o);
            if ((g.Mesh ?? geometry.MeshOf(o)) is { TriangleCount: >= 4 } mesh) return mesh;
            if (g.Hull is { Count: >= 4 } points)
            {
                var hull = ConvexHull.Compute(points);
                if (hull.IsDegenerate) return null;
                var m = new MeshModel();
                m.Vertices.AddRange(hull.Vertices);
                m.Indices.AddRange(hull.Indices);
                return m;
            }

            var size = g.Max - g.Min;
            if (!(size.X > 0 && size.Y > 0 && size.Z > 0)) return null;
            double wall = o.Kind == WorldObjectKind.Body ? WorldPhysics.TubeWall(o) : 0, bottom = wall > 0 ? WorldPhysics.TubeBottom(o) : 0;
            switch (g.Shape)
            {
                case "sphere": return WorldDrawing.Sphere(g.Min, g.Max, Around, Around / 2);
                case "cylinder-x": return Round(g.Min, g.Max, 0, wall, bottom);
                case "cylinder-y" or "omni-y" or "mecanum-y": return Round(g.Min, g.Max, 1, wall, bottom);
                case "cylinder-z" or "cylinder" or "prop-z" or "caster": return Round(g.Min, g.Max, 2, wall, bottom);
                default: return WorldDrawing.Box(g.Min, g.Max);
            }
        }

        /// <summary>A hollow box: its floor and its walls, their cable holes open (<see cref="WorldPhysics.WallBoxes"/>).</summary>
        private static MeshModel Shell(WorldObject o)
        {
            var size = new Vec3(o.SizeX, o.SizeY, o.SizeZ);
            double t = Math.Min(Math.Min(WorldPhysics.WallOf(o), Math.Min(size.X, size.Y) / 2), size.Z);
            var m = WorldDrawing.Box(new Vec3(-size.X / 2, -size.Y / 2, 0), new Vec3(size.X / 2, size.Y / 2, t));
            foreach (var (_, c, s) in WorldPhysics.WallBoxes(o, size)) m.Append(WorldDrawing.Box(c - s / 2, c + s / 2));
            return m;
        }

        /// <summary>
        /// A cylinder filling the box, along the axis given; with a wall, a tube, its lower end closed when it has a bottom. The
        /// bore's flats lie outside its circle and the outside's inside theirs, so a shaft as wide as its bore stays clear of it
        /// however the two are turned.
        /// </summary>
        private static MeshModel Round(Vec3 lo, Vec3 hi, int axis, double wall, double bottom)
        {
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            double cu = (Of(lo, u) + Of(hi, u)) / 2, cv = (Of(lo, v) + Of(hi, v)) / 2, ru = (Of(hi, u) - Of(lo, u)) / 2, rv = (Of(hi, v) - Of(lo, v)) / 2;
            double a = Of(lo, axis), b = Of(hi, axis);
            var m = new MeshModel();
            int Ring(double r1, double r2, double h)
            {
                int first = m.Vertices.Count;
                for (int i = 0; i < Around; i++)
                {
                    double t = 2 * Math.PI * i / Around;
                    m.Vertices.Add(Put(axis, h, cu + r1 * Math.Cos(t), cv + r2 * Math.Sin(t)));
                }

                return first;
            }

            // a band between two rings, facing left of the way from the first to the second as the ring runs
            void Band(int p, int q)
            {
                for (int i = 0; i < Around; i++)
                {
                    int j = (i + 1) % Around;
                    m.AddTriangle(p + i, p + j, q + j);
                    m.AddTriangle(p + i, q + j, q + i);
                }
            }

            void Lid(int ring, double h, bool up)
            {
                int c = m.AddVertex(Put(axis, h, cu, cv));
                for (int i = 0; i < Around; i++)
                {
                    int j = (i + 1) % Around;
                    if (up) m.AddTriangle(c, ring + i, ring + j);
                    else m.AddTriangle(c, ring + j, ring + i);
                }
            }

            int low = Ring(ru, rv, a), high = Ring(ru, rv, b);
            Band(low, high);
            double r = Math.Min(ru, rv), inner = (r - wall) / r;
            if (!(wall > 0) || inner <= 0)
            {
                Lid(low, a, false);
                Lid(high, b, true);
                return m;
            }

            double wide = Math.Min(inner / Math.Cos(Math.PI / Around), (1 + inner) / 2), floor = a + Math.Min(bottom, b - a);
            bool closed = bottom > 0;
            int innerLow = Ring(ru * wide, rv * wide, closed ? floor : a), innerHigh = Ring(ru * wide, rv * wide, b);
            Band(innerHigh, innerLow);
            Band(high, innerHigh);
            if (closed)
            {
                Lid(innerLow, floor, true);
                Lid(low, a, false);
            }
            else
            {
                Band(innerLow, low);
            }

            return m;
        }

        private static double Of(Vec3 p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;

        private static Vec3 Put(int axis, double along, double u, double v) =>
            axis == 0 ? new Vec3(along, u, v) : axis == 1 ? new Vec3(v, along, u) : new Vec3(u, v, along);
    }
}
