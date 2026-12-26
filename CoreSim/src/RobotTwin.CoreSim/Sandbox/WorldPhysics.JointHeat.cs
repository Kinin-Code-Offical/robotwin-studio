using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [bag-isisi] The heat a joint carries. Two parts fixed to each other pass it through the faces that really meet (those the glue holds,
    /// <see cref="MeetingFaces"/>): the fastening's conductance over that area, each bit of it into the cells it lies on, in series with the way from
    /// the face into each part. The face was taken as the smaller of the two parts' largest sides and the place as the joint's point: a steel bar
    /// soldered by its ends between a block at 80 °C and one at 20 °C took both in its middle, through ten times its end's area.
    /// Parts drawn apart, and hinges and slides, keep that rule. A joint that has let go carries nothing.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>Two parts no glue is between meet where they are drawn this close (m).</summary>
        private const double JointFills = 0.1e-3;

        private readonly HashSet<string> _heatLetGo = new HashSet<string>();

        /// <summary>The joint's paths over the faces that meet; false where none do.</summary>
        private bool LinkFaces(string joint, ThermalNode a, ThermalNode b, double fills, Func<double, double> conductance)
        {
            var bits = new List<(Vec3 At, double Area)>();
            Vec3 across = Vec3.Zero, middle = Vec3.Zero;
            int sub = a.Field != null || b.Field != null ? 3 : 1;
            foreach (var one in SolidsOf(a.Item))
                foreach (var two in SolidsOf(b.Item))
                    foreach (var m in MeetingFaces(one, two, fills))
                    {
                        across += one.Orientation.Rotate(m.Normal) * m.Area;
                        middle += one.ToWorld(m.At) * m.Area;
                        for (int i = 0; i < sub; i++)
                            for (int k = 0; k < sub; k++)
                                bits.Add((one.ToWorld(sub == 1 ? m.At : m.At + m.Corner + m.Wide * ((i + 0.5) / sub) + m.Tall * ((k + 0.5) / sub)), m.Area / (sub * sub)));
                    }

            double area = bits.Sum(x => x.Area);
            if (!(area > 0)) return false;
            // (faces all round, a peg in its hole: no one way across)
            var normal = across.Length > 0.5 * area ? across.Normalized() : Vec3.Zero;
            double each = area / conductance(area) + Spreading(a) + Spreading(b), halfA = Half(a), halfB = Half(b);   // m²·K/W, m
            if (!(each > 0) || !double.IsFinite(each)) return false;

            var shares = new Dictionary<(int, int), double>();
            foreach (var (at, s) in bits)
            {
                var key = (CellOf(a, a.Item.Body, at), CellOf(b, b.Item.Body, at));
                shares[key] = (shares.TryGetValue(key, out double was) ? was : 0) + s;
            }

            foreach (var ((ca, cb), s) in shares)
            {
                var link = new ThermalLink { A = a, B = b, Joint = joint, CellA = ca, CellB = cb, Covers = s, Face = s, Fixed = each, HalfA = halfA, HalfB = halfB };
                link.G = FaceConductance(link);
                (link.OutA, link.SixthA) = OutOf(a, normal, middle / area);
                (link.OutB, link.SixthB) = OutOf(b, normal, middle / area);
                _thermalLinks.Add(link);
            }

            return true;

            // from the face on into a part: spreading into a solid of one temperature, or to its cells' middles
            double Spreading(ThermalNode n) => n.Field == null && Conducts(n, normal) ? SpreadInto(n.Item.Body, normal, Math.Sqrt(area / Math.PI), n.Material.Conductivity) * area : 0;
            double Half(ThermalNode n) => n.Field != null && Conducts(n, normal) ? CellAcross(n, normal) / 2 : 0;
        }

        /// <summary>
        /// A part heat is known to go through as a solid's: no flexible one, no stand-in, none with a datasheet's own thermal resistance. [peltier-yuz] Nor a
        /// thermoelectric module's cold face, whose module is counted between its two faces: glued to a block it was another 3.9 mm of plastic away from it.
        /// </summary>
        private static bool Conducts(ThermalNode n, Vec3 normal) =>
            n.Material.Conductivity > 0 && normal.Length > 0 && n.Item.Flex == null && !n.Item.StandIn && !n.Inner && n.Devices.Count == 0;

        /// <summary>The way out of a part of one temperature at a face (its own frame), and a sixth of the resistance of its depth that way (K/W).</summary>
        private static (Vec3 Out, double Sixth) OutOf(ThermalNode n, Vec3 normal, Vec3 at)
        {
            if (n.Field != null || !Conducts(n, normal)) return (Vec3.Zero, 0);
            var body = n.Item.Body;
            var size = SizeOf(body);
            var o = body.Orientation.InverseRotate((at - body.Position).Dot(normal) < 0 ? -normal : normal);
            double deep = Math.Abs(o.X) * size.X + Math.Abs(o.Y) * size.Y + Math.Abs(o.Z) * size.Z;
            return (o, deep * deep / (6 * n.Material.Conductivity * Math.Max(1e-12, size.X * size.Y * size.Z)));
        }

        /// <summary>
        /// Heat going on through a part of one temperature: a face taking q₁ stands q₁·L/3kA over the part's mean, and q₂·L/6kA under it by what comes in at
        /// the far side, so what goes in at one face and out at the other meets the whole L/kA. A 20 mm steel block soldered between two others let half as much
        /// again through. The far side feels it as heat comes through, over L²/π²α (three seconds in that block, a tenth in one of copper). Its flow is the
        /// last step's (it counts for at most half of this one's: it settles in a few steps).
        /// </summary>
        private void CrossParts(double h)
        {
            foreach (var n in _thermalNodes)
                if (n.Entering != null) Array.Clear(n.Entering, 0, 6);
            foreach (var l in _thermalLinks)
            {
                if (!(l.SixthA > 0) && !(l.SixthB > 0)) continue;
                double q = FlowOf(l);
                if (l.SixthA > 0) Take(l.A, l.OutA, -q);
                if (l.SixthB > 0) Take(l.B, l.OutB, q);
            }

            foreach (var n in _thermalNodes)
            {
                if (n.Entering == null) continue;
                n.Crossing ??= new double[6];
                var size = SizeOf(n.Item.Body);
                double spreads = Math.PI * Math.PI * n.Material.Conductivity / Math.Max(1, n.Material.Density * n.Material.SpecificHeat);
                for (int i = 0; i < 6; i++)
                {
                    double deep = i < 2 ? size.X : i < 4 ? size.Y : size.Z;
                    n.Crossing[i] += (n.Entering[i] - n.Crossing[i]) * (1 - Math.Exp(-h * spreads / Math.Max(1e-12, deep * deep)));
                }
            }

            foreach (var l in _thermalLinks) l.Through = Over(l.A, l.OutA, l.SixthA) - Over(l.B, l.OutB, l.SixthB);

            static void Take(ThermalNode n, Vec3 o, double q)
            {
                var f = n.Entering ??= new double[6];
                f[o.X < 0 ? 0 : 1] += q * o.X * o.X;
                f[o.Y < 0 ? 2 : 3] += q * o.Y * o.Y;
                f[o.Z < 0 ? 4 : 5] += q * o.Z * o.Z;
            }

            static double Over(ThermalNode n, Vec3 o, double sixth)
            {
                if (!(sixth > 0) || n.Crossing == null) return 0;
                var f = n.Crossing;
                return -sixth * (f[o.X < 0 ? 1 : 0] * o.X * o.X + f[o.Y < 0 ? 3 : 2] * o.Y * o.Y + f[o.Z < 0 ? 5 : 4] * o.Z * o.Z);
            }
        }

        private static double FaceConductance(ThermalLink l) =>
            l.Covers / (l.Fixed + (l.HalfA > 0 ? Reached(l.A, l.HalfA, l.For) / l.A.Material.Conductivity : 0) + (l.HalfB > 0 ? Reached(l.B, l.HalfB, l.For) / l.B.Material.Conductivity : 0));

        /// <summary>
        /// How deep heat has come into a part's cell from a face it has carried for <paramref name="age"/> seconds: √(π·α·t) from what the face was at, what a deep
        /// body takes, and less by as much as the cell has warmed on the whole since, until it is at the cell's middle. A post of PLA set on a hot plate warms a
        /// millimetre deep in half a minute, not to the middle of a cell of fifteen.
        /// </summary>
        private static double Reached(ThermalNode n, double half, double age)
        {
            var m = n.Material;
            double spreads = m.Conductivity / Math.Max(1, m.Density * m.SpecificHeat);
            double x = Math.Sqrt(spreads * Math.Max(0, age)) / (2 * half);
            return Math.Min(half, 2 * half * Math.Sqrt(Math.PI) * x * Math.Max(0.5, 1 - 2 * x / Math.Sqrt(Math.PI)));
        }

        /// <summary>
        /// How warm a part is at the face a path goes through (°C): the cell under it, and what the heat coming in falls by from the face to there. A plastic bar's
        /// end on a hot block softens at its skin while the cell behind it, millimetres deep, is still cool.
        /// </summary>
        private static double FaceTemp(ThermalLink l, bool left)
        {
            var n = left ? l.A : l.B;
            double t = TempOf(n, left ? l.CellA : l.CellB), half = left ? l.HalfA : l.HalfB;
            if (n.Field == null || !(half > 0) || !(l.Face > 0)) return t;
            double other = left ? TempOf(l.B, l.CellB) : TempOf(l.A, l.CellA);
            return t + l.G * (other - t + (left ? -l.Through : l.Through)) / l.Face * Reached(n, half, l.For) / n.Material.Conductivity;
        }

        /// <summary>A part's hottest place (°C): its one temperature, or its field's hottest cell or face.</summary>
        private static double HottestWithFaces(ThermalNode n)
        {
            if (n.Field == null) return n.T;
            double hot = n.Field.Hottest;
            foreach (var (l, left) in n.Links) hot = Math.Max(hot, FaceTemp(l, left));
            return hot;
        }

        /// <summary>How long a part's cells are along a direction of the world (m).</summary>
        private static double CellAcross(ThermalNode n, Vec3 normal)
        {
            var grid = n.Field!.Grid;
            var way = n.Item.Body.Orientation.InverseRotate(normal);
            var size = grid.Max - grid.Min;
            return Math.Abs(way.X) * size.X / grid.Nx + Math.Abs(way.Y) * size.Y / grid.Ny + Math.Abs(way.Z) * size.Z / grid.Nz;
        }

        /// <summary>
        /// The resistance (K/W) from a round face of radius <paramref name="patch"/> on into a body of one temperature: (1 − b/B)^1.5/(4kb) from the spot into
        /// a face of radius B, and a third of the depth behind it.
        /// </summary>
        private static double SpreadInto(SceneBody body, Vec3 normal, double patch, double k)
        {
            var size = SizeOf(body);
            var n = body.Orientation.InverseRotate(normal);
            double deep = Math.Abs(n.X) * size.X + Math.Abs(n.Y) * size.Y + Math.Abs(n.Z) * size.Z, wide = size.X * size.Y * size.Z / Math.Max(1e-6, deep);
            double ring = Math.Max(patch, Math.Sqrt(wide / Math.PI));
            return Math.Pow(1 - patch / ring, 1.5) / (4 * k * patch) + deep / 3 / (k * Math.PI * ring * ring);
        }

        /// <summary>Takes away the paths of the joints that have let go; what the parts touch is found as any other's from there.</summary>
        private void DropLetGo()
        {
            List<ThermalLink>? gone = null;
            foreach (var j in Scene.Joints)
            {
                if (!j.Broken || !_heatLetGo.Add(j.Id)) continue;
                foreach (var l in _thermalLinks)
                    if (l.Joint == j.Id) (gone ??= new List<ThermalLink>()).Add(l);
            }

            if (gone == null) return;
            foreach (var l in gone) Detach(l);
            FindJoined();
        }
    }
}
