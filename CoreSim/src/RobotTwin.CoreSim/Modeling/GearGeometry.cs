using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>[api-cad] An involute gear's figures: module, teeth, pressure angle, profile shift, backlash and helix angle.</summary>
    public sealed class GearSpec
    {
        /// <summary>The module (mm), measured square to the tooth (the cutter's own).</summary>
        public double Module { get; set; } = 1;

        public int Teeth { get; set; } = 20;

        /// <summary>The pressure angle (degrees), square to the tooth.</summary>
        public double Pressure { get; set; } = 20;

        /// <summary>The profile shift, in modules: the cutter drawn out by x·m (a stronger root on a gear of few teeth).</summary>
        public double Shift { get; set; }

        /// <summary>The play (mm, along the pitch circle) of a pair of gears cut alike: each gives up half of it, off its teeth's thickness.</summary>
        public double Backlash { get; set; }

        /// <summary>The helix angle at the pitch circle (degrees, + right-handed); 0: a spur gear.</summary>
        public double Helix { get; set; }

        private double Beta => Helix * Math.PI / 180;

        /// <summary>The module across the axis (what the pitch circle is made of).</summary>
        public double TransverseModule => Module / Math.Cos(Beta);

        /// <summary>The pressure angle across the axis (radians).</summary>
        public double TransversePressure => Math.Atan(Math.Tan(Pressure * Math.PI / 180) / Math.Cos(Beta));

        public double PitchRadius => TransverseModule * Teeth / 2;
        public double BaseRadius => PitchRadius * Math.Cos(TransversePressure);

        /// <summary>The tip circle: one module out from the pitch circle, and the shift.</summary>
        public double TipRadius => PitchRadius + Module * (1 + Shift);

        /// <summary>The root circle: 1.25 modules in from the pitch circle, less the shift.</summary>
        public double RootRadius => PitchRadius - Module * (GearGeometry.Dedendum - Shift);

        /// <summary>The tooth's thickness along the pitch circle.</summary>
        public double ToothThickness => TransverseModule * Math.PI / 2 + 2 * Shift * Module * Math.Tan(TransversePressure) - Backlash / 2;
    }

    /// <summary>
    /// [api-cad] Gear teeth as a cutter makes them. The flanks are involutes; the root is the curve the rounded corner of a
    /// rack cutter leaves as it rolls on the pitch circle (a trochoid), so a gear of few teeth comes out undercut as a hobbed
    /// one does and its mate's tips run clear of its roots. External, internal (a ring) and straight (a rack), and the solid
    /// twisted along its axis for a helix.
    /// </summary>
    public static class GearGeometry
    {
        /// <summary>The cutter's depth below the pitch line, in modules (ISO 53: a tip clearance of a quarter of a module).</summary>
        public const double Dedendum = 1.25;

        /// <summary>The cutter's corner radius, in modules (ISO 53 profile A), less where the cutter's tooth has no room for it.</summary>
        public const double CornerRadius = 0.38;

        /// <summary>The involute function, tan x − x.</summary>
        public static double Inv(double x) => Math.Tan(x) - x;

        /// <summary>Half of the angle a tooth takes up at a radius of its involute flank (from the base circle out).</summary>
        public static double HalfAngle(GearSpec g, double r)
        {
            double at = g.TransversePressure, rb = g.BaseRadius;
            return g.ToothThickness / (2 * g.PitchRadius) + Inv(at) - (r <= rb ? 0 : Inv(Math.Acos(Math.Min(1, rb / r))));
        }

        /// <summary>The chordal measure over <paramref name="k"/> teeth, its jaws on the flanks (W = the base pitches and one base thickness), across the axis.</summary>
        public static double OverTeeth(GearSpec g, int k) =>
            2 * g.BaseRadius * (Math.PI * (k - 1) / g.Teeth + g.ToothThickness / (2 * g.PitchRadius) + Inv(g.TransversePressure));

        /// <summary>The tip circle kept in from where the two flanks would meet in a point.</summary>
        public static double TipRadius(GearSpec g)
        {
            double ra = g.TipRadius, least = 0.1 * g.Module;   // the tip land: a tenth of a module at least
            if (2 * ra * HalfAngle(g, ra) >= least) return ra;
            double lo = Math.Max(g.BaseRadius, g.PitchRadius * 0.5), hi = ra;
            for (int i = 0; i < 60; i++)
            {
                double mid = (lo + hi) / 2;
                if (2 * mid * HalfAngle(g, mid) >= least) lo = mid;
                else hi = mid;
            }

            return lo;
        }

        /// <summary>One flank from the root circle out to the tip: radius and the tooth's half angle there.</summary>
        internal static List<(double R, double Half)> Flank(GearSpec g, int flankPoints, int rootPoints)
        {
            double m = g.Module, at = g.TransversePressure, rp = g.PitchRadius, rb = g.BaseRadius, ra = TipRadius(g);
            double tan = Math.Tan(at), cos = Math.Cos(at), sin = Math.Sin(at);
            // the cutter's tooth: half as wide at the pitch line as its gap leaves, wider by the backlash it cuts in
            double halfWidth = g.TransverseModule * Math.PI / 4 + g.Backlash / 4, deep = Dedendum * m;
            double rho = Math.Max(0, Math.Min(CornerRadius * m, (halfWidth - deep * tan) / (1 / cos - tan)));
            double centreDepth = deep - rho;
            double a = halfWidth - centreDepth * tan - rho / cos;   // the corner's centre off the cutter tooth's middle
            double below = centreDepth - g.Shift * m;                // and under the pitch point, the shift drawn out (above it when that is large)
            if (Math.Abs(below) < 1e-6 * m) below = 1e-6 * m;
            double z = g.Teeth;

            // where the cutter's corner touches the gear, its centre w to the side of the pitch point
            (double R, double Half) Corner(double w)
            {
                // the normal at the touch runs through the pitch point, towards the gear
                double len = Math.Sqrt(w * w + below * below), down = Math.Sign(below) / len;
                double qx = w + rho * w * down, qy = rp - below - rho * below * down;
                double space = Math.Atan2(qx, qy) - (w - a) / rp;
                return (Math.Sqrt(qx * qx + qy * qy), Math.PI / z - space);
            }

            var pts = new List<(double R, double Half)>();
            double end = below / tan;   // where the corner hands over to the cutter's straight flank
            double stop = end;
            if (below / sin + rho > rp * sin * (1 + 1e-12))
            {
                // undercut: the corner's curve crosses the involute, at the first place above the base circle where it leaves the tooth
                double reach = end + 4 * m, before = 0;
                for (int i = 1; i <= 4000; i++)
                {
                    double w = reach * i / 4000;
                    var c = Corner(w);
                    if (c.R <= rb || c.Half < HalfAngle(g, c.R))
                    {
                        before = w;
                        continue;
                    }

                    double lo = before, hi = w;
                    for (int k = 0; k < 60; k++)
                    {
                        double mid = (lo + hi) / 2;
                        var q = Corner(mid);
                        if (q.R > rb && q.Half >= HalfAngle(g, q.R)) hi = mid;
                        else lo = mid;
                    }

                    stop = hi;
                    break;
                }
            }

            for (int i = 0; i <= rootPoints; i++) pts.Add(Corner(stop * i / rootPoints));
            double join = pts[pts.Count - 1].R;   // the radius the involute takes over at
            if (join < ra)
            {
                // even steps of the rolling angle: the involute turns most by its foot
                double u0 = Math.Sqrt(Math.Max(0, join * join / (rb * rb) - 1)), u1 = Math.Sqrt(Math.Max(0, ra * ra / (rb * rb) - 1));
                for (int i = join > rb ? 1 : 0; i <= flankPoints; i++)
                {
                    double u = u0 + (u1 - u0) * i / flankPoints, r = rb * Math.Sqrt(1 + u * u);
                    if (r <= pts[pts.Count - 1].R + 1e-12) continue;
                    pts.Add((r, HalfAngle(g, r)));
                }
            }
            else pts.RemoveAll(p => p.R > ra);

            return pts;
        }

        /// <summary>The gear's outline, counter-clockwise, its first tooth about +X: <paramref name="flankPoints"/> along each involute.</summary>
        public static List<Vec2> Outline(GearSpec g, int flankPoints = 8, int rootPoints = 5)
        {
            var flank = Flank(g, flankPoints, rootPoints);
            var pts = new List<Vec2>();
            int z = g.Teeth;
            for (int i = 0; i < z; i++)
            {
                double c = 2 * Math.PI * i / z;
                void At(double r, double angle) => pts.Add(new Vec2(r * Math.Cos(angle), r * Math.Sin(angle)));
                foreach (var (r, h) in flank) At(r, c - h);
                var tip = flank[flank.Count - 1];
                for (int k = 1; k < 3; k++) At(tip.R, c - tip.Half + 2 * tip.Half * k / 3);   // the tip land
                for (int k = flank.Count - 1; k >= 0; k--) At(flank[k].R, c + flank[k].Half);
                // the root between this tooth and the next: an arc on the root circle
                double from = c + flank[0].Half, to = c + 2 * Math.PI / z - flank[0].Half;
                if ((to - from) * flank[0].R > 1e-6) At(flank[0].R, (from + to) / 2);
            }

            return pts;
        }

        /// <summary>
        /// A ring gear's hole, counter-clockwise: the space between its teeth is a tooth of the gear it takes (as thick as that
        /// one's, and the backlash), its roots 1.25 modules out from the pitch circle. Its tips stand in by nearly a module: as far as the
        /// involute of a gear cut like it reaches, so they do not dig into that gear's rounded roots (a ring's teeth reach further
        /// down its mate's flank than a rack's would: the tip circle comes out about 15·m/z wider than m·(z − 2)).
        /// </summary>
        public static List<Vec2> InternalOutline(GearSpec g, int flankPoints = 8)
        {
            double m = g.Module, rb = g.BaseRadius;
            double sin = Math.Sin(g.TransversePressure), flat = (Dedendum - CornerRadius * (1 - sin) - g.Shift) * m;   // how deep the cutter's straight flank goes
            double along = Math.Max(0, g.PitchRadius * sin - flat / sin);   // the tip's place on the line the teeth touch along
            double tip = Math.Max(Math.Sqrt(rb * rb + along * along), g.PitchRadius - m * (1 - g.Shift)), root = g.PitchRadius + m * (Dedendum + g.Shift);
            double Half(double r) => HalfAngle(g, r) + g.Backlash / (2 * g.PitchRadius);   // HalfAngle is the thinned tooth: the space is thicker by as much again
            double u0 = Math.Sqrt(Math.Max(0, tip * tip / (rb * rb) - 1)), u1 = Math.Sqrt(root * root / (rb * rb) - 1);
            var flank = Enumerable.Range(0, flankPoints + 1).Select(i =>
            {
                double u = u0 + (u1 - u0) * i / flankPoints, r = rb * Math.Sqrt(1 + u * u);
                return (R: r, Half: Math.Max(1e-4, Half(r)));
            }).ToList();
            var pts = new List<Vec2>();
            for (int i = 0; i < g.Teeth; i++)
            {
                double c = 2 * Math.PI * i / g.Teeth;
                void At(double r, double angle) => pts.Add(new Vec2(r * Math.Cos(angle), r * Math.Sin(angle)));
                foreach (var (r, h) in flank) At(r, c - h);
                At(root, c);
                for (int k = flank.Count - 1; k >= 0; k--) At(flank[k].R, c + flank[k].Half);
                At(flank[0].R, c + Math.PI / g.Teeth);   // the next tooth's tip
            }

            return pts;
        }

        /// <summary>
        /// A rack's outline: <paramref name="g"/>'s teeth along X about the middle one, its pitch line on y = 0, the teeth up, the
        /// back at −<paramref name="back"/>; the flanks straight, at the pressure angle.
        /// </summary>
        public static List<Vec2> RackOutline(GearSpec g, double back)
        {
            double m = g.Module, pitch = Math.PI * g.TransverseModule, tan = Math.Tan(g.TransversePressure);
            double half = pitch / 4 - g.Backlash / 4, up = m, down = Dedendum * m;
            var pts = new List<Vec2>();
            double x0 = -(g.Teeth - 1) / 2.0 * pitch, left = x0 - pitch / 2, right = -left;
            pts.Add(new Vec2(left, -back));
            pts.Add(new Vec2(right, -back));
            pts.Add(new Vec2(right, -down));
            for (int i = g.Teeth - 1; i >= 0; i--)
            {
                double c = x0 + i * pitch;
                pts.Add(new Vec2(c + half + down * tan, -down));
                pts.Add(new Vec2(c + Math.Max(0.02 * m, half - up * tan), up));
                pts.Add(new Vec2(c - Math.Max(0.02 * m, half - up * tan), up));
                pts.Add(new Vec2(c - half - down * tan, -down));
            }

            pts.Add(new Vec2(left, -down));
            return pts.Where((p, i) => i == 0 || (p - pts[i - 1]).Length > 1e-9).ToList();
        }

        /// <summary>
        /// A profile drawn up along Z from 0 to <paramref name="height"/> while it turns by <paramref name="twist"/> radians (a
        /// helical gear), in steps of at most 3°; the same as an extrusion without a twist.
        /// </summary>
        public static PolyMesh Twisted(List<Vec2> outer, List<List<Vec2>> holes, double height, double twist) =>
            Math.Abs(twist) < 1e-9 ? PrimitiveBuilder.Extrude(outer, holes, height).Translate(new Vec3(0, 0, height / 2)) : Twist(outer, holes, height, twist, false);

        /// <summary>A ring whose hole turns as it goes up (a helical ring gear) and whose outside does not.</summary>
        public static PolyMesh TwistedRing(List<Vec2> outer, List<Vec2> hole, double height, double twist) => Twist(outer, new List<List<Vec2>> { hole }, height, twist, true);

        private static PolyMesh Twist(List<Vec2> outer, List<List<Vec2>> holes, double height, double twist, bool holeTurns)
        {
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(twist) / (3 * Math.PI / 180)));
            var o = new List<Vec2>(outer);
            if (Triangulator.SignedArea(o) < 0) o.Reverse();
            var loops = new List<List<Vec2>> { o };
            foreach (var h in holes.Where(h => h.Count >= 3))
            {
                var c = new List<Vec2>(h);
                if (Triangulator.SignedArea(c) > 0) c.Reverse();
                loops.Add(c);
            }

            bool Turns(int loop) => holeTurns ? loop > 0 : loop == 0;
            var m = new PolyMesh();
            int total = loops.Sum(l => l.Count);
            for (int s = 0; s <= steps; s++)
            {
                double turn = twist * s / steps, zs = height * s / steps;
                for (int l = 0; l < loops.Count; l++)
                    foreach (var p in loops[l])
                    {
                        var q = Turns(l) ? p.Rotated(turn) : p;   // what is round does not turn with the teeth
                        m.AddVertex(new Vec3(q.X, q.Y, zs));
                    }
            }

            for (int s = 0; s < steps; s++)
            {
                int at = 0;
                for (int l = 0; l < loops.Count; l++)
                {
                    var loop = loops[l];
                    for (int i = 0; i < loop.Count; i++)
                    {
                        int j = (i + 1) % loop.Count;
                        int a = s * total + at + i, b = s * total + at + j, c = a + total, d = b + total;
                        if (!Turns(l)) m.AddFace(a, b, d, c);
                        else if (twist > 0 == (l == 0))
                        {
                            m.AddFace(a, b, d);
                            m.AddFace(a, d, c);
                        }
                        else
                        {
                            m.AddFace(a, b, c);
                            m.AddFace(b, d, c);
                        }
                    }

                    at += loop.Count;
                }
            }

            void Cap(int offset, double turn, bool up)
            {
                // the cap's triangles from the profile as it lies there
                var tri = Triangulator.Triangulate(Placed(0), Enumerable.Range(1, loops.Count - 1).Select(l => (IReadOnlyList<Vec2>)Placed(l)).ToList());
                List<Vec2> Placed(int l) => Turns(l) ? loops[l].Select(p => p.Rotated(turn)).ToList() : loops[l];
                for (int i = 0; i + 2 < tri.Count; i += 3)
                {
                    if (up) m.AddFace(offset + tri[i], offset + tri[i + 1], offset + tri[i + 2]);
                    else m.AddFace(offset + tri[i], offset + tri[i + 2], offset + tri[i + 1]);
                }
            }

            Cap(0, 0, false);
            Cap(steps * total, twist, true);
            return m;
        }

        /// <summary>The turn a helical gear's profile makes over its width (radians).</summary>
        public static double Twist(GearSpec g, double width) => width * Math.Tan(g.Helix * Math.PI / 180) / g.PitchRadius;
    }
}
