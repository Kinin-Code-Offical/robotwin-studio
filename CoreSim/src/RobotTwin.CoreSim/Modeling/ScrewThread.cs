using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>[api-cad] A metric size's coarse pitch (ISO 261) and the standard parts made to it (mm).</summary>
    public sealed class ScrewSize
    {
        internal ScrewSize(double d, double pitch, double hexKey, double hexHeight, double capHead, double capKey, double capKeyDepth,
            double flatHead, double flatKey, double flatKeyDepth, double nutHeight, double washerHole, double washerOuter, double washerThick, double setKey, double setKeyDepth)
        {
            D = d;
            Pitch = pitch;
            HexKey = hexKey;
            HexHeight = hexHeight;
            CapHead = capHead;
            CapKey = capKey;
            CapKeyDepth = capKeyDepth;
            FlatHead = flatHead;
            FlatKey = flatKey;
            FlatKeyDepth = flatKeyDepth;
            NutHeight = nutHeight;
            WasherHole = washerHole;
            WasherOuter = washerOuter;
            WasherThick = washerThick;
            SetKey = setKey;
            SetKeyDepth = setKeyDepth;
        }

        /// <summary>The nominal (major) diameter.</summary>
        public double D { get; }

        /// <summary>The coarse pitch.</summary>
        public double Pitch { get; }

        /// <summary>Across the flats of the hexagon head and of the nut (ISO 4017, ISO 4032), and the head's height.</summary>
        public double HexKey { get; }

        public double HexHeight { get; }

        /// <summary>A socket head cap screw's head diameter (its height is D), its key and the socket's depth (ISO 4762).</summary>
        public double CapHead { get; }

        public double CapKey { get; }
        public double CapKeyDepth { get; }

        /// <summary>A countersunk socket screw's head diameter, 90° to a sharp edge, its key and the socket's depth (ISO 10642); 0: not made.</summary>
        public double FlatHead { get; }

        public double FlatKey { get; }
        public double FlatKeyDepth { get; }

        /// <summary>The nut's height (ISO 4032).</summary>
        public double NutHeight { get; }

        /// <summary>The plain washer (ISO 7089): hole, outside, thickness.</summary>
        public double WasherHole { get; }

        public double WasherOuter { get; }
        public double WasherThick { get; }

        /// <summary>A set screw's key and the socket's depth (ISO 4026).</summary>
        public double SetKey { get; }

        public double SetKeyDepth { get; }

        public string Name => "M" + D.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// [api-cad] ISO metric screw threads as solids: the 60° profile of ISO 68-1 wound on its helix. The surface is laid out
    /// directly (at each angle the profile's own corners, shifted up the helix), so a bolt, a nut and the tool that cuts a
    /// thread into a part are closed meshes made without a boolean, and a bolt fits its nut flank on flank.
    /// </summary>
    public static class ScrewThread
    {
        public static readonly IReadOnlyList<ScrewSize> Sizes = new[]
        {
            //            d    P     hex s,k     cap dk,s,t      flat dk,s,t        nut   washer          set s,t
            new ScrewSize(2, 0.4, 4, 1.4, 3.8, 1.5, 1, 0, 0, 0, 1.6, 2.2, 5, 0.3, 0.9, 0.8),
            new ScrewSize(2.5, 0.45, 5, 1.7, 4.5, 2, 1.1, 0, 0, 0, 2, 2.7, 6, 0.5, 1.3, 1.2),
            new ScrewSize(3, 0.5, 5.5, 2, 5.5, 2.5, 1.3, 6.72, 2, 1.1, 2.4, 3.2, 7, 0.5, 1.5, 1.2),
            new ScrewSize(4, 0.7, 7, 2.8, 7, 3, 2, 8.96, 2.5, 1.5, 3.2, 4.3, 9, 0.8, 2, 1.5),
            new ScrewSize(5, 0.8, 8, 3.5, 8.5, 4, 2.5, 11.2, 3, 1.9, 4.7, 5.3, 10, 1, 2.5, 2),
            new ScrewSize(6, 1, 10, 4, 10, 5, 3, 13.44, 4, 2.2, 5.2, 6.4, 12, 1.6, 3, 2),
            new ScrewSize(8, 1.25, 13, 5.3, 13, 6, 4, 17.92, 5, 3, 6.8, 8.4, 16, 1.6, 4, 3),
            new ScrewSize(10, 1.5, 16, 6.4, 16, 8, 5, 22.4, 6, 3.6, 8.4, 10.5, 20, 2, 5, 4),
            new ScrewSize(12, 1.75, 18, 7.5, 18, 10, 6, 26.88, 8, 4.3, 10.8, 13, 24, 2.5, 6, 4.8),
            new ScrewSize(16, 2, 24, 10, 24, 14, 8, 33.6, 10, 4.8, 14.8, 17, 30, 3, 8, 6.4),
            new ScrewSize(20, 2.5, 30, 12.5, 30, 17, 10, 40.32, 12, 5.6, 18, 21, 37, 3, 10, 8)
        };

        /// <summary>The size of a nominal diameter, or null when it is not one of the table's.</summary>
        public static ScrewSize? Find(double d) => Sizes.FirstOrDefault(s => Math.Abs(s.D - d) < 1e-6);

        /// <summary>The size by its name ("M6"), or null.</summary>
        public static ScrewSize? Find(string name) => Sizes.FirstOrDefault(s => string.Equals(s.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>The height of the profile's sharp triangle, √3/2 of the pitch.</summary>
        public static double Triangle(double pitch) => Math.Sqrt(3) / 2 * pitch;

        /// <summary>The pitch diameter d₂ = d − 3/4·H (ISO 724): a thread's volume is its cylinder's.</summary>
        public static double PitchDiameter(double d, double pitch) => d - 0.75 * Triangle(pitch);

        /// <summary>The nut's minor diameter D₁ = d − 5/4·H (ISO 724).</summary>
        public static double MinorDiameter(double d, double pitch) => d - 1.25 * Triangle(pitch);

        /// <summary>The screw's root diameter d₃ = d − 17/12·H (ISO 724).</summary>
        public static double RootDiameter(double d, double pitch) => d - 17.0 / 12 * Triangle(pitch);

        /// <summary>
        /// One turn of the profile up the axis: where the surface is (from 0 to the pitch) and how far from the axis. The crest is an
        /// eighth of the pitch wide at the nominal diameter and the flanks stand at 60° to each other; <paramref name="raise"/> runs the
        /// flanks on past it (a die's, whose crest must clear the bar it cuts), <paramref name="clearance"/> sets the whole surface in or out.
        /// </summary>
        private static (double W, double R)[] Profile(double d, double pitch, bool nut, double raise, double clearance)
        {
            double tan = Math.Tan(Math.PI / 6), major = d / 2 + raise, root = (nut ? MinorDiameter(d, pitch) : RootDiameter(d, pitch)) / 2;
            double crest = Math.Max(1e-3 * pitch, pitch / 8 - 2 * raise * tan), run = (major - root) * tan;   // a flank's run along the axis
            return new[]
            {
                (pitch / 2 - crest / 2 - run, root + clearance), (pitch / 2 - crest / 2, major + clearance), (pitch / 2 + crest / 2, major + clearance), (pitch / 2 + crest / 2 + run, root + clearance)
            };
        }

        /// <summary>
        /// The threaded surface between z0 and z1 as columns of vertices: at each angle the profile's corners, the ends, and where
        /// the chamfer cuts the profile. <paramref name="limit"/> gives the radius the surface may not pass at a height (a
        /// screw's chamfered end keeps it in, a nut's countersink keeps it out).
        /// </summary>
        private static List<(double Z, double R, double W)>[] Columns((double W, double R)[] profile, double pitch, double z0, double z1, int segments, bool inner, Func<double, double>? limit, params double[] limitCorners)
        {
            bool plain = pitch <= 0;   // a smooth bar or hole: one radius, no helix
            double Raw(double z, double angle)
            {
                if (plain) return profile[0].R;
                double w = z / pitch - angle / (2 * Math.PI);
                w = (w - Math.Floor(w)) * pitch;
                if (w <= profile[0].W || w >= profile[3].W) return profile[0].R;
                for (int i = 0; i < 3; i++)
                    if (w <= profile[i + 1].W) return profile[i].R + (profile[i + 1].R - profile[i].R) * (w - profile[i].W) / (profile[i + 1].W - profile[i].W);
                return profile[0].R;
            }

            double Bound(double z, double r) => limit == null ? r : inner ? Math.Max(r, limit(z)) : Math.Min(r, limit(z));
            var columns = new List<(double, double, double)>[segments];
            for (int s = 0; s < segments; s++)
            {
                double angle = 2 * Math.PI * s / segments, lift = pitch * s / segments;
                var zs = new List<double> { z0, z1 };
                zs.AddRange(limitCorners.Where(c => c > z0 && c < z1));
                int first = plain ? 1 : (int)Math.Floor((z0 - lift) / pitch) - 1, last = plain ? 0 : (int)Math.Ceiling((z1 - lift) / pitch) + 1;
                for (int k = first; k <= last; k++)
                    foreach (var p in profile)
                    {
                        double z = k * pitch + p.W + lift;
                        if (z > z0 + 1e-9 && z < z1 - 1e-9) zs.Add(z);
                    }

                zs.Sort();
                if (limit != null)
                {
                    // where the chamfer's line crosses the profile between two corners
                    var more = new List<double>();
                    for (int i = 0; i + 1 < zs.Count; i++)
                    {
                        double a = zs[i], b = zs[i + 1];
                        if (b - a < 1e-9) continue;
                        double fa = Raw(a + 1e-12, angle) - limit(a), fb = Raw(b - 1e-12, angle) - limit(b);
                        if (fa * fb < 0) more.Add(a + (b - a) * fa / (fa - fb));
                    }

                    zs.AddRange(more);
                    zs.Sort();
                }

                var column = new List<(double Z, double R, double W)>();
                foreach (double z in zs)
                {
                    // corners closer than a thousandth of the pitch are one: slivers help nobody
                    double least = 1e-3 * (plain ? z1 - z0 : pitch);
                    if (z < z1 && ((column.Count > 0 && z - column[column.Count - 1].Z < least) || z1 - z < least && z > z0)) continue;
                    if (column.Count > 0 && z <= column[column.Count - 1].Z) continue;
                    column.Add((z, Bound(z, Raw(z, angle)), z - lift));
                }

                columns[s] = column;
            }

            return columns;
        }

        /// <summary>The surface's triangles between neighbouring columns; returns each column's first (bottom) and last (top) vertex.</summary>
        private static (int[] Bottom, int[] Top) Weave(PolyMesh m, List<(double Z, double R, double W)>[] columns, double pitch, bool outward)
        {
            int n = columns.Length;
            var index = new int[n][];
            for (int s = 0; s < n; s++)
            {
                double a = 2 * Math.PI * s / n, c = Math.Cos(a), sn = Math.Sin(a);
                index[s] = columns[s].Select(p => m.AddVertex(new Vec3(p.R * c, p.R * sn, p.Z))).ToArray();
            }

            void Face(int a, int b, int c)
            {
                if (a == b || b == c || a == c) return;
                if (outward) m.AddFace(a, b, c);
                else m.AddFace(a, c, b);
            }

            for (int s = 0; s < n; s++)
            {
                int t = (s + 1) % n;
                var ca = columns[s];
                var cb = columns[t];
                double shift = t == 0 ? pitch : 0;   // once round, the helix is a pitch up
                int i = 0, j = 0;
                while (i + 1 < ca.Count || j + 1 < cb.Count)
                {
                    // step the column whose next corner comes first along the helix, so equal corners join up it
                    double wa = i + 1 < ca.Count ? ca[i + 1].W : double.PositiveInfinity, wb = j + 1 < cb.Count ? cb[j + 1].W - shift : double.PositiveInfinity;
                    if (wa <= wb)
                    {
                        Face(index[s][i], index[t][j], index[s][i + 1]);
                        i++;
                    }
                    else
                    {
                        Face(index[s][i], index[t][j], index[t][j + 1]);
                        j++;
                    }
                }
            }

            return (index.Select(x => x[0]).ToArray(), index.Select(x => x[x.Length - 1]).ToArray());
        }

        /// <summary>
        /// The screw's threaded surface put into <paramref name="m"/> from z0 to z1, its ends chamfered at 45° down to the root;
        /// returns the two end rings (circles at the root), for what it joins there. A pitch of zero: a plain bar of diameter
        /// <paramref name="d"/>, chamfered the same.
        /// </summary>
        internal static (int[] Bottom, int[] Top) Screw(PolyMesh m, double d, double pitch, double z0, double z1, int segments, double clearance = 0)
        {
            double root = pitch > 0 ? RootDiameter(d, pitch) / 2 - clearance / 2 : d / 2 * 0.9;
            double deep = Math.Min(d / 2 - root, (z1 - z0) * 0.45), start = d / 2 - deep;
            double Limit(double z) => start + Math.Min(z - z0, z1 - z);
            var profile = pitch > 0 ? Profile(d, pitch, false, 0, -clearance / 2) : new[] { (0.0, d / 2) };
            return Weave(m, Columns(profile, pitch, z0, z1, segments, false, Limit, (z0 + z1) / 2), pitch, true);
        }

        /// <summary>A threaded bar along Z from 0 to <paramref name="length"/>, its ends chamfered; <paramref name="clearance"/> off its diameter.</summary>
        public static PolyMesh Bar(double d, double pitch, double length, int segments = 32, double clearance = 0)
        {
            var m = new PolyMesh();
            var (bottom, top) = Screw(m, d, pitch, 0, length, segments, clearance);
            Cap(m, bottom, null, false);
            Cap(m, top, null, true);
            return m;
        }

        /// <summary>The tool that cuts a nut's thread into a part: the nut's own shape as a solid from z = 0 to <paramref name="length"/>, its core the minor diameter.</summary>
        public static PolyMesh Tap(double d, double pitch, double length, int segments = 32, double clearance = 0)
        {
            var m = new PolyMesh();
            var (bottom, top) = Weave(m, Columns(Profile(d, pitch, true, 0, clearance / 2), pitch, 0, length, segments, false, null), pitch, true);
            Cap(m, bottom, null, false);
            Cap(m, top, null, true);
            return m;
        }

        /// <summary>
        /// The tool that cuts a screw's thread into a round bar of diameter <paramref name="d"/>: a sleeve from z = 0 to
        /// <paramref name="length"/> with the screw's thread inside, its crests raised clear of the bar, so only the grooves are cut.
        /// </summary>
        public static PolyMesh Die(double d, double pitch, double length, int segments = 32, double clearance = 0)
        {
            double raise = Math.Min(0.1 * pitch, d / 2 * (1 / Math.Cos(Math.PI / segments) - 1) + 0.02 * pitch);
            var m = new PolyMesh();
            var (bottom, top) = Weave(m, Columns(Profile(d, pitch, false, raise, -clearance / 2), pitch, 0, length, segments, true, null), pitch, false);
            int n = Math.Max(24, segments);
            var low = Ring(m, d / 2 + pitch, 0, n);
            var high = Ring(m, d / 2 + pitch, length, n);
            Wall(m, low, high);
            Cap(m, low, bottom, false);
            Cap(m, high, top, true);
            return m;
        }

        /// <summary>
        /// A nut's threaded hole put into <paramref name="m"/> from z0 to z1, its mouths countersunk at 45° to a little over the major
        /// diameter; returns the two mouths (circles), for the faces round them. A pitch of zero: a plain hole of diameter d.
        /// </summary>
        internal static (int[] Bottom, int[] Top) Hole(PolyMesh m, double d, double pitch, double z0, double z1, int segments, double clearance = 0)
        {
            double minor = (pitch > 0 ? MinorDiameter(d, pitch) : d) / 2 + clearance / 2;
            double mouth = Math.Min(d / 2 + clearance / 2 + 0.04 * d, minor + (z1 - z0) * 0.45);
            double Limit(double z) => mouth - Math.Min(z - z0, z1 - z);
            var profile = pitch > 0 ? Profile(d, pitch, true, 0, clearance / 2) : new[] { (0.0, minor) };
            return Weave(m, Columns(profile, pitch, z0, z1, segments, true, Limit, (z0 + z1) / 2), pitch, false);
        }

        /// <summary>A ring of <paramref name="n"/> vertices round Z, counter-clockwise.</summary>
        internal static int[] Ring(PolyMesh m, double r, double z, int n) => Ring(m, _ => r, _ => z, n);

        internal static int[] Ring(PolyMesh m, Func<double, double> r, Func<double, double> z, int n) => Enumerable.Range(0, n).Select(i =>
        {
            double a = 2 * Math.PI * i / n;
            return m.AddVertex(new Vec3(r(a) * Math.Cos(a), r(a) * Math.Sin(a), z(a)));
        }).ToArray();

        /// <summary>The wall between two rings of as many vertices, the second above (or inside) the first; <paramref name="inward"/> for a hole's.</summary>
        internal static void Wall(PolyMesh m, int[] low, int[] high, bool inward = false)
        {
            for (int i = 0; i < low.Length; i++)
            {
                int j = (i + 1) % low.Length;
                var f = new[] { low[i], low[j], high[j], high[i] };
                if (inward) Array.Reverse(f);
                // a wall that is not flat (a chamfer across a hexagon's corners) as two triangles
                var n = PolyMesh.NewellNormal(f, m.Vertices).Normalized();
                if (Math.Abs((m.Vertices[f[2]] - m.Vertices[f[0]]).Dot(n)) + Math.Abs((m.Vertices[f[1]] - m.Vertices[f[0]]).Dot(n)) < 1e-9) m.AddFace(f);
                else
                {
                    m.AddFace(f[0], f[1], f[2]);
                    m.AddFace(f[0], f[2], f[3]);
                }
            }
        }

        /// <summary>A flat end: a ring of vertices filled, or the ground between an outer ring and a hole's.</summary>
        internal static void Cap(PolyMesh m, int[] outer, int[]? hole, bool up)
        {
            Vec2 P(int v) => new Vec2(m.Vertices[v].X, m.Vertices[v].Y);
            var all = hole == null ? outer : outer.Concat(hole).ToArray();
            var tri = Triangulator.Triangulate(outer.Select(P).ToList(), hole == null ? null : new List<IReadOnlyList<Vec2>> { hole.Select(P).ToList() });
            for (int i = 0; i + 2 < tri.Count; i += 3)
            {
                if (up) m.AddFace(all[tri[i]], all[tri[i + 1]], all[tri[i + 2]]);
                else m.AddFace(all[tri[i]], all[tri[i + 2]], all[tri[i + 1]]);
            }
        }
    }
}
