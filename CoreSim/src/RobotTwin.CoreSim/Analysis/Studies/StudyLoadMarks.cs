using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>
    /// [yuk-oklari] A study's load as it is drawn on the part (mm, the part's frame): an arrow, a ring about an axis (a torque,
    /// a spin), two arrows against each other (a bolt) or a spread of small ones (a pressure).
    /// </summary>
    public sealed class StudyLoadMark
    {
        /// <summary>The load's place in the study.</summary>
        public int Load { get; set; }

        public string Kind { get; set; } = string.Empty;

        /// <summary>Where it acts: the faces' middle, the point of a point load or a remote one, the hole's, the part's middle.</summary>
        public Vec3 At { get; set; }

        /// <summary>Its direction, or its axis.</summary>
        public Vec3 Direction { get; set; }

        /// <summary>The arrow ends at <see cref="At"/> (it pushes on the part) rather than starting there.</summary>
        public bool Pushes { get; set; }

        /// <summary>It turns about <see cref="Direction"/>, right-handed.</summary>
        public bool Turns { get; set; }

        /// <summary>It has a direction of its own to steer.</summary>
        public bool Steers { get; set; }

        /// <summary>A bolt's other end; a remote load's faces' middle.</summary>
        public Vec3? Other { get; set; }

        /// <summary>A pressure's arrows: where each ends and the way it pushes.</summary>
        public List<(Vec3 At, Vec3 Way)> Spread { get; } = new List<(Vec3, Vec3)>();

        /// <summary>How long it is drawn against the largest of its kind (0.4–1).</summary>
        public double Share { get; set; } = 1;

        /// <summary>The faces' own directions at the mark (their normal, a hole's axis): what a steered arrow settles on besides the axes.</summary>
        public List<Vec3> Ways { get; } = new List<Vec3>();
    }

    public static class StudyLoadMarks
    {
        /// <summary>The most arrows a pressure is drawn with.</summary>
        public const int MostArrows = 28;

        /// <summary>How near to an axis or a face's normal a steered arrow settles on it (°).</summary>
        public const double Settles = 5;

        /// <summary>The marks of a study's loads; a load whose faces the part no longer has, and one from a simulation, have none.</summary>
        public static List<StudyLoadMark> Of(PolyMesh part, PartStudy study)
        {
            var list = new List<StudyLoadMark>();
            for (int k = 0; k < study.Loads.Count; k++)
                if (One(part, study.Loads[k]) is { } mark)
                {
                    mark.Load = k;
                    list.Add(mark);
                }

            foreach (var family in list.GroupBy(m => Family(m.Kind)))
            {
                double most = family.Max(m => Math.Abs(study.Loads[m.Load].Magnitude));
                foreach (var m in family) m.Share = most > 0 ? Math.Max(0.4, Math.Pow(Math.Abs(study.Loads[m.Load].Magnitude) / most, 1.0 / 3)) : 0.4;
            }

            return list;
        }

        // the kinds measured in newtons are drawn to one scale
        private static string Family(string kind) => kind is StudyLoad.Remote or StudyLoad.Point or StudyLoad.Bearing or StudyLoad.Bolt ? StudyLoad.Force : kind;

        private static StudyLoadMark? One(PolyMesh part, StudyLoad l)
        {
            if (l.Kind == StudyLoad.World || part.Faces.Count == 0) return null;
            var faces = l.Faces.Distinct().Where(f => f >= 0 && f < part.Faces.Count).ToList();
            if (!l.Whole && faces.Count == 0 && !(l.Kind == StudyLoad.Point && l.At != null)) return null;
            var mark = new StudyLoadMark { Kind = l.Kind, Direction = l.Direction, Steers = l.Directed, Turns = l.Kind is StudyLoad.Torque or StudyLoad.Spin };
            double area = 0;
            Vec3 middle = Vec3.Zero, normal = Vec3.Zero;
            foreach (int f in faces)
            {
                double a = part.FaceArea(f);
                area += a;
                middle += part.FaceCenter(f) * a;
                normal += part.FaceNormal(f) * a;
            }

            middle = area > 0 ? middle / area : (part.Bounds.Min + part.Bounds.Max) / 2;
            var wall = faces.Count > 2 ? RoundWall.Of(part, faces) : null;
            if (wall is { } round) mark.Ways.Add(round.Axis);
            if (normal.Length > 0.5 * area && area > 0) mark.Ways.Add(normal.Normalized());
            var place = l.At is { Length: 3 } at ? new Vec3(at[0], at[1], at[2]) : (Vec3?)null;
            mark.At = l.Kind switch
            {
                StudyLoad.Remote or StudyLoad.Point or StudyLoad.Spin => place ?? middle,
                StudyLoad.Bearing => wall?.Centre ?? middle,
                _ => middle
            };
            if (l.Kind == StudyLoad.Remote) mark.Other = middle;
            mark.Pushes = l.Kind is StudyLoad.Remote || l.Kind is StudyLoad.Force or StudyLoad.Point && mark.Direction.Dot(normal) < 0;
            if (l.Kind == StudyLoad.Bolt)
            {
                if (!(wall is { } hole)) return null;
                double low = double.MaxValue, high = double.MinValue;
                foreach (int f in faces)
                    foreach (var v in part.FacePoints(f))
                    {
                        double t = (v - hole.Centre).Dot(hole.Axis);
                        (low, high) = (Math.Min(low, t), Math.Max(high, t));
                    }

                (mark.At, mark.Other, mark.Direction, mark.Pushes) = (hole.Centre + hole.Axis * high, hole.Centre + hole.Axis * low, -hole.Axis, true);
            }

            if (l.Kind == StudyLoad.Pressure)
            {
                Cover(part, faces, area, mark);
                if (mark.Spread.Count == 0) return null;
                (mark.At, mark.Direction) = mark.Spread[mark.Spread.Count / 2];
                mark.Pushes = true;
            }

            return mark;
        }

        /// <summary>A pressure's arrows: a square grid over each large face, one on each small one, thinned to <see cref="MostArrows"/>.</summary>
        private static void Cover(PolyMesh part, List<int> faces, double area, StudyLoadMark mark)
        {
            double step = Math.Sqrt(area / 14);
            var all = new List<(Vec3, Vec3)>();
            foreach (int f in faces)
            {
                var n = part.FaceNormal(f);
                var pts = part.FacePoints(f);
                if (part.FaceArea(f) < 1.5 * step * step)
                {
                    all.Add((part.FaceCenter(f), -n));
                    continue;
                }

                // along the longest edge and across it
                var u = Vec3.Zero;
                for (int i = 0; i < pts.Length; i++)
                    if ((pts[(i + 1) % pts.Length] - pts[i]) is var e && e.Length > u.Length) u = e;
                u = u.Normalized();
                var v = n.Cross(u);
                var flat = pts.Select(p => new Vec2((p - pts[0]).Dot(u), (p - pts[0]).Dot(v))).ToArray();
                double x0 = flat.Min(p => p.X), x1 = flat.Max(p => p.X), y0 = flat.Min(p => p.Y), y1 = flat.Max(p => p.Y);
                int nx = Math.Max(1, (int)Math.Round((x1 - x0) / step)), ny = Math.Max(1, (int)Math.Round((y1 - y0) / step));
                for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    double x = x0 + (x1 - x0) * (i + 0.5) / nx, y = y0 + (y1 - y0) * (j + 0.5) / ny;
                    if (Inside(flat, x, y)) all.Add((pts[0] + u * x + v * y, -n));
                }
            }

            int skip = (all.Count + MostArrows - 1) / MostArrows;
            for (int i = 0; i < all.Count; i += Math.Max(1, skip)) mark.Spread.Add(all[i]);
        }

        private static bool Inside(Vec2[] loop, double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = loop.Length - 1; i < loop.Length; j = i++)
                if (loop[i].Y > y != loop[j].Y > y && x < (loop[j].X - loop[i].X) * (y - loop[i].Y) / (loop[j].Y - loop[i].Y) + loop[i].X) inside = !inside;
            return inside;
        }

        /// <summary>A load's size after its arrow was dragged <paramref name="pixels"/> longer (or shorter): twice for every 60, to two figures.</summary>
        public static double Sized(double size, double pixels)
        {
            double v = size * Math.Pow(2, pixels / 60);
            if (!(v > 0) || double.IsInfinity(v)) return size;
            double unit = Math.Pow(10, Math.Floor(Math.Log10(v)) - 1);
            return Math.Round(Math.Round(v / unit) * unit, 12);
        }

        /// <summary>A steered direction: on an axis or one of <paramref name="ways"/> (either sense) when within <see cref="Settles"/> degrees, else as it points.</summary>
        public static Vec3 Steered(Vec3 direction, IEnumerable<Vec3> ways)
        {
            var d = direction.Normalized();
            var best = d;
            double near = Math.Cos(Settles * Math.PI / 180);
            foreach (var w in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }.Concat(ways))
            {
                double c = d.Dot(w);
                if (Math.Abs(c) <= near) continue;
                near = Math.Abs(c);
                best = c < 0 ? -w : w;
            }

            return new Vec3(Math.Round(best.X, 4) + 0.0, Math.Round(best.Y, 4) + 0.0, Math.Round(best.Z, 4) + 0.0);
        }
    }
}
