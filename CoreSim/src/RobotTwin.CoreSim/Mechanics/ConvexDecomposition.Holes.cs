using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [carpisma-denetim] The round holes of a part stay open. A hole is little of its part's volume: by volume alone a 60 × 40 × 30 mm
    /// block bored Ø10 down and Ø6 across came out as two solid pieces, and no shaft went through either. So before the rest is
    /// split, each hole is taken out with the square column of material round it, and the column is eight convex pieces whose inner
    /// faces touch the hole's circle: a pin of the hole's own size goes in, and meets a flat where it meets the round wall.
    /// </summary>
    public static partial class ConvexDecomposition
    {
        /// <summary>The most holes of a part kept open, the widest first: each costs some twelve pieces.</summary>
        private const int MaxOpenHoles = 24;

        private const int BoreSides = 8;

        /// <summary>Takes the holes out of a solid: their columns' pieces and what is left beside them; false when there is none to take.</summary>
        private static bool OpenHoles(MeshModel mesh, List<Piece> pieces)
        {
            bool any = false;
            var holes = HoleFinder.Find(mesh).Where(h => h.Radius > 0 && h.Depth > 0.1 * h.Radius).OrderByDescending(h => h.Radius).Take(MaxOpenHoles).ToList();
            foreach (var hole in holes)
            {
                var across = Across(mesh, hole.Axis);
                // the widest column that is whole: near an edge, a step or another hole a narrow one still may be
                foreach (double wide in new[] { 1.5, 1.25, 1.12 })
                    if (TakeOut(hole, across, wide * hole.Radius, pieces, holes))
                    {
                        any = true;
                        break;
                    }
            }

            return any;
        }

        /// <summary>The direction across an axis that most of the part's faces look along: its columns lie with its sides.</summary>
        private static Vec3 Across(MeshModel mesh, Vec3 axis)
        {
            var best = Vec3.Zero;
            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                var a = mesh.Vertices[mesh.Indices[t]];
                var n = (mesh.Vertices[mesh.Indices[t + 1]] - a).Cross(mesh.Vertices[mesh.Indices[t + 2]] - a);
                if (n.LengthSquared > best.LengthSquared && Math.Abs(n.Dot(axis)) < 1e-4 * n.Length) best = n;
            }

            if (best.LengthSquared == 0) best = (Math.Abs(axis.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY).Cross(axis);
            return best.Normalized();
        }

        private static bool TakeOut(MeshHole hole, Vec3 u, double half, List<Piece> pieces, List<MeshHole> holes)
        {
            var axis = hole.Axis;
            var w = axis.Cross(u);
            var planes = new[]
            {
                (hole.Center + u * half, u), (hole.Center - u * half, -u), (hole.Center + w * half, w), (hole.Center - w * half, -w),
                (hole.EndB, axis), (hole.EndA, -axis),
            }
            // a plane through another hole parts it for good, unless a cut before it left that hole on the other side: those come last. Which
            // direction came first hung on the mesh's largest triangle, and another triangulation of the same block closed its second hole.
            .OrderBy(plane => holes.Count(h => h != hole && Parts(h, plane.Item1, plane.Item2))).ToArray();
            double section = 4 * half * half - Math.PI * hole.Radius * hole.Radius, size = 2 * half + hole.Depth;
            foreach (var piece in pieces)
            {
                if (piece.Final) continue;
                var core = piece;
                var rest = new List<Piece>();
                foreach (var (point, normal) in planes)
                {
                    // nothing of it beyond this plane: the column ends where the part does
                    if (core.Mesh.Vertices.Max(v => (v - point).Dot(normal)) <= 1e-6 * size) continue;
                    if (Split(core, point, normal) is not { } cut)
                    {
                        core = null;
                        break;
                    }

                    core = null;
                    foreach (var part in cut)
                    {
                        bool inside = part.Mesh.Vertices.Max(v => (v - point).Dot(normal)) <= 1e-6 * size;
                        if (inside && core == null && Holds(part, hole, half)) core = part;
                        else rest.Add(part);
                    }

                    if (core == null) break;
                }

                // the column whole, with nothing but the hole out of it
                if (core == null || Math.Abs(core.Volume - section * hole.Depth) > 0.03 * section * hole.Depth) continue;
                pieces.Remove(piece);
                pieces.AddRange(rest);
                for (int i = 0; i < BoreSides; i++) pieces.Add(Wedge(hole, u, w, half, i));
                return true;
            }

            return false;
        }

        /// <summary>Whether a plane goes through a hole.</summary>
        private static bool Parts(MeshHole h, Vec3 point, Vec3 normal)
        {
            double along = h.Axis.Dot(normal), wide = h.Radius * Math.Sqrt(Math.Max(0, 1 - along * along));
            double a = (h.EndA - point).Dot(normal), b = (h.EndB - point).Dot(normal);
            return Math.Min(a, b) - wide < 0 && Math.Max(a, b) + wide > 0;
        }

        /// <summary>A part reaches as far as the hole's column does on every side of it.</summary>
        private static bool Holds(Piece part, MeshHole hole, double half)
        {
            var b = part.Mesh.Bounds;
            double near = 0.5 * half;
            foreach (var end in new[] { hole.EndA, hole.EndB })
                if (end.X < b.Min.X - near || end.Y < b.Min.Y - near || end.Z < b.Min.Z - near || end.X > b.Max.X + near || end.Y > b.Max.Y + near || end.Z > b.Max.Z + near) return false;
            return true;
        }

        private static List<Piece>? Split(Piece piece, Vec3 point, Vec3 normal)
        {
            PolyMesh a, b;
            try
            {
                (a, b) = MeshCut.Slice(piece.Mesh, point, normal);
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is IndexOutOfRangeException)
            {
                return null;
            }

            if (a.IsEmpty || b.IsEmpty || !Watertight(a) || !Watertight(b) || Math.Abs(a.Volume() + b.Volume() - piece.Volume) > 1e-6 * piece.Volume) return null;
            return Parts(a).Concat(Parts(b)).Where(p => p.Volume > 1e-9 * piece.Volume).ToList();
        }

        /// <summary>One eighth of the column: its inner face touches the hole's circle at its middle, its outer ones are the column's.</summary>
        private static Piece Wedge(MeshHole hole, Vec3 u, Vec3 w, double half, int i)
        {
            double step = 2 * Math.PI / BoreSides, from = (i - 0.5) * step, to = (i + 0.5) * step;
            (double X, double Y) Out(double a)
            {
                double c = Math.Cos(a), s = Math.Sin(a), reach = half / Math.Max(Math.Abs(c), Math.Abs(s));
                return (c * reach, s * reach);
            }

            double inner = hole.Radius / Math.Cos(step / 2);
            var ring = new List<(double X, double Y)> { (inner * Math.Cos(from), inner * Math.Sin(from)), (inner * Math.Cos(to), inner * Math.Sin(to)), Out(to) };
            if (i % 2 == 1) ring.Add(Out(i * step));   // the column's own corner
            ring.Add(Out(from));
            var mesh = new PolyMesh();
            foreach (var end in new[] { hole.EndA, hole.EndB })
                foreach (var (x, y) in ring) mesh.AddVertex(end + u * x + w * y);
            return new Piece { Mesh = mesh, Final = true };
        }
    }
}
