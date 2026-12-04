using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [d4-11] Radiation between parts. Two box-shaped parts whose faces look at each other (antiparallel, a gap between them
    /// of 1 mm … 0.3 m) exchange heat across the part of the faces that overlaps: the view factor of two aligned parallel
    /// rectangles of that overlap (Hottel's closed form), the two-surface grey exchange
    /// q = σA(T₁⁴ − T₂⁴) / [(1 − ε₁)/ε₁ + 1/F + (1 − ε₂)/ε₂], leaving one part and entering the other as heat over the
    /// step (a part with a temperature field takes it over its cells by their shares); the share of each face that sees
    /// the other part no longer radiates to the room. Recomputed every heat step, so parts that move see each other as they
    /// now stand. Limits: box
    /// faces only (round and meshed parts radiate to the room alone), faces at an angle to each other do not exchange, and
    /// the overlap stands for the faces' offset parts.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private const double RadiationReach = 0.3, RadiationNearest = 1e-3, Sigma = 5.670374419e-8;

        private sealed class RadiationPair
        {
            public ThermalNode A = null!, B = null!;
            public double AreaOverF;   // Σ A·F over the facing face pairs this step (m²), each over its grey resistance
            public double Watts;       // what passed from A to B in the last step
        }

        private readonly List<RadiationPair> _radiation = new List<RadiationPair>();

        /// <summary>Every pair of box-shaped parts near enough to see each other (their exchange is found each step).</summary>
        private void BuildRadiation()
        {
            _radiation.Clear();
            var boxes = new List<ThermalNode>();
            foreach (var n in _thermalNodes)
                if (!n.Inner && n.Item.Body?.Shape.Kind == ShapeKind.Box && n.Item.Flex == null && n.Item.Walls == null && n.Item.Pieces == null && n.Material.Emissivity > 0)
                    boxes.Add(n);
            for (int i = 0; i < boxes.Count; i++)
                for (int j = i + 1; j < boxes.Count; j++)
                {
                    var a = boxes[i].Item.Body;
                    var b = boxes[j].Item.Body;
                    double reach = a.Shape.BoundingRadius + b.Shape.BoundingRadius + RadiationReach;
                    if ((a.Position - b.Position).LengthSquared > 4 * reach * reach) continue;   // they may move, but not that far
                    _radiation.Add(new RadiationPair { A = boxes[i], B = boxes[j] });
                }
        }

        /// <summary>
        /// The view factor between two aligned parallel rectangles a × b, a distance c apart (Hottel; Incropera, table 13.2).
        /// </summary>
        public static double ParallelViewFactor(double a, double b, double c)
        {
            if (!(a > 0 && b > 0 && c > 0)) return 0;
            double x = a / c, y = b / c, x2 = x * x, y2 = y * y;
            double s = Math.Log(Math.Sqrt((1 + x2) * (1 + y2) / (1 + x2 + y2)))
                       + x * Math.Sqrt(1 + y2) * Math.Atan(x / Math.Sqrt(1 + y2))
                       + y * Math.Sqrt(1 + x2) * Math.Atan(y / Math.Sqrt(1 + x2))
                       - x * Math.Atan(x) - y * Math.Atan(y);
            return Math.Max(0, Math.Min(1, 2 / (Math.PI * x * y) * s));
        }

        /// <summary>A box body's six faces: centre, outward normal, its two in-plane axes and half sizes.</summary>
        private static IEnumerable<(Vec3 C, Vec3 N, Vec3 U, Vec3 V, double Hu, double Hv)> Faces(SceneBody b)
        {
            var h = b.Shape.HalfExtents;
            var ex = b.Orientation.Rotate(new Vec3(1, 0, 0));
            var ey = b.Orientation.Rotate(new Vec3(0, 1, 0));
            var ez = b.Orientation.Rotate(new Vec3(0, 0, 1));
            foreach (int s in new[] { 1, -1 })
            {
                yield return (b.Position + ex * (s * h.X), ex * s, ey, ez, h.Y, h.Z);
                yield return (b.Position + ey * (s * h.Y), ey * s, ez, ex, h.Z, h.X);
                yield return (b.Position + ez * (s * h.Z), ez * s, ex, ey, h.X, h.Y);
            }
        }

        /// <summary>
        /// Each pair's faces as they now stand: the overlap of every two that face each other, its view factor, and the heat
        /// that passes at the parts' present temperatures (out of one's power, into the other's); each node's share of surface
        /// that sees a part, not the room.
        /// </summary>
        private void UpdateRadiation()
        {
            foreach (var n in _thermalNodes) n.Shaded = 0;
            foreach (var p in _radiation)
            {
                double ea = Math.Max(0.01, p.A.Material.Emissivity), eb = Math.Max(0.01, p.B.Material.Emissivity);
                double sum = 0, seen = 0;
                foreach (var fa in Faces(p.A.Item.Body))
                    foreach (var fb in Faces(p.B.Item.Body))
                    {
                        if (fa.N.Dot(fb.N) > -0.98) continue;   // facing faces are antiparallel
                        double gap = (fb.C - fa.C).Dot(fa.N);
                        if (gap < RadiationNearest || gap > RadiationReach) continue;
                        // b's face in a's face coordinates: the overlap of the two rectangles
                        var d = fb.C - fa.C;
                        double cu = d.Dot(fa.U), cv = d.Dot(fa.V);
                        double bu = Math.Abs(fb.U.Dot(fa.U)) * fb.Hu + Math.Abs(fb.V.Dot(fa.U)) * fb.Hv;
                        double bv = Math.Abs(fb.U.Dot(fa.V)) * fb.Hu + Math.Abs(fb.V.Dot(fa.V)) * fb.Hv;
                        double w = Math.Min(fa.Hu, cu + bu) - Math.Max(-fa.Hu, cu - bu);
                        double l = Math.Min(fa.Hv, cv + bv) - Math.Max(-fa.Hv, cv - bv);
                        if (w <= 0 || l <= 0) continue;
                        double f = ParallelViewFactor(w, l, gap), area = w * l;
                        if (!(f > 0)) continue;
                        sum += area / ((1 - ea) / ea + 1 / f + (1 - eb) / eb);
                        seen += area * f;
                    }

                p.AreaOverF = sum;
                double ta = p.A.T + 273.15, tb = p.B.T + 273.15;
                p.Watts = Sigma * (ta * ta * ta * ta - tb * tb * tb * tb) * sum;
                p.A.Power -= p.Watts;
                p.B.Power += p.Watts;
                p.A.Shaded += seen;
                p.B.Shaded += seen;
            }
        }

        /// <summary>[d4-11] The heat radiating now from one part to another (W; negative: the other way), 0 when they do not see each other.</summary>
        public double RadiationBetween(string fromId, string toId)
        {
            foreach (var p in _radiation)
            {
                if (string.Equals(p.A.Item.Object.Id, fromId, StringComparison.OrdinalIgnoreCase) && string.Equals(p.B.Item.Object.Id, toId, StringComparison.OrdinalIgnoreCase)) return p.Watts;
                if (string.Equals(p.B.Item.Object.Id, fromId, StringComparison.OrdinalIgnoreCase) && string.Equals(p.A.Item.Object.Id, toId, StringComparison.OrdinalIgnoreCase)) return -p.Watts;
            }

            return 0;
        }
    }
}
