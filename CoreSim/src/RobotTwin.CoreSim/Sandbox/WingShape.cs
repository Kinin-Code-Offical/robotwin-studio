using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kanat-govde] A wing object's solid as it is built: its section (NACA camber and thickness) lofted along the span with its
    /// taper, sweep and dihedral, in the object's frame (x forward, y left, z up; a fin's span along z). Its weight, its centre
    /// of mass and its inertia come from here. A wing with dihedral weighed as one convex hull was full between its panels: the
    /// ready glider's had 39 % less roll inertia than two panels have and its centre of mass 12 mm too high.
    /// </summary>
    public static class WingShape
    {
        private const int Stations = 24;

        /// <summary>Whether the wing is a pair of panels either side of its root (a fin is one panel, standing on it).</summary>
        public static bool IsPair(WorldObject o) => !o.Parameters.TryGetValue("symmetric", out var s) || !string.Equals(s, "false", StringComparison.OrdinalIgnoreCase);

        /// <summary>The wing's surface, closed (metres, object frame).</summary>
        public static MeshModel Mesh(WorldObject o)
        {
            var mesh = new MeshModel();
            var rings = Rings(o);
            int n = rings[0].Count;
            foreach (var ring in rings) foreach (var p in ring) mesh.AddVertex(p);
            // the rings run from the −y tip to the +y one (from a fin's root to its tip); seen from outside, the corners turn left
            bool pair = IsPair(o);
            void Face(int a, int b, int c) => mesh.AddTriangle(a, pair ? c : b, pair ? b : c);
            for (int r = 0; r + 1 < rings.Count; r++)
                for (int i = 0; i < n; i++)
                {
                    int a = r * n + i, b = r * n + (i + 1) % n, c = b + n, d = a + n;
                    Face(a, b, c);
                    Face(a, c, d);
                }

            int last = (rings.Count - 1) * n;
            for (int i = 1; i + 1 < n; i++)
            {
                Face(0, i + 1, i);
                Face(last, last + i, last + i + 1);
            }

            return mesh;
        }

        /// <summary>The panels' corners, each panel convex but for its camber: a pair's two (a flat pair is one), a fin's one.</summary>
        public static List<List<Vec3>> Panels(WorldObject o)
        {
            var rings = Rings(o);
            var panels = new List<List<Vec3>>();
            for (int r = 0; r + 1 < rings.Count; r++)
            {
                var panel = new List<Vec3>(rings[r]);
                panel.AddRange(rings[r + 1]);
                panels.Add(panel);
            }

            return panels;
        }

        /// <summary>Volume of the wing's material (m³): its section's area along the span, not its box's.</summary>
        public static double Volume(WorldObject o) => MassProperties.FromMesh(Mesh(o), 1).Volume;

        private static List<List<Vec3>> Rings(WorldObject o)
        {
            var plan = new Plan(o);
            var section = Section(plan.Thickness, plan.Camber);
            List<Vec3> Ring(int side, double s)
            {
                var ring = new List<Vec3>(section.Count);
                foreach (var (x, z) in section) ring.Add(plan.At(side, s, x, z));
                return ring;
            }

            if (!plan.Pair) return new List<List<Vec3>> { Ring(1, 0), Ring(1, plan.Half) };
            return plan.Straight ? new List<List<Vec3>> { Ring(-1, plan.Half), Ring(1, plan.Half) } : new List<List<Vec3>> { Ring(-1, plan.Half), Ring(1, 0), Ring(1, plan.Half) };
        }

        /// <summary>Where a point of the section lies on the wing.</summary>
        private readonly struct Plan
        {
            private readonly double _root, _tip, _thick, _sweep, _dihedral;

            public Plan(WorldObject o)
            {
                (_root, _thick) = (Math.Max(0.005, o.SizeX), Math.Max(0.0005, o.SizeZ));
                double span = Math.Max(0.01, o.SizeY);
                _tip = Math.Max(1e-4, WorldPhysics.Within(o, "tipchord", _root));   // (a panel that runs to a point has an edge there)
                (_sweep, _dihedral) = (Math.Tan(Param(o, "sweep", 0) * Math.PI / 180), Param(o, "dihedral", 0) * Math.PI / 180);
                Pair = IsPair(o);
                Half = Pair ? span / 2 : span;
                (Thickness, Camber) = (Math.Min(0.25, _thick / _root), CamberOf(o));
            }

            public bool Pair { get; }

            /// <summary>A panel's length along the span.</summary>
            public double Half { get; }

            public double Thickness { get; }

            public double Camber { get; }

            /// <summary>One block from tip to tip.</summary>
            public bool Straight => Math.Abs(_sweep) < 1e-9 && Math.Abs(_dihedral) < 1e-9 && Math.Abs(_tip - _root) < 1e-9;

            /// <summary>How far along the panel a place across the object is.</summary>
            public double Along(double y) => Math.Abs(y) / Math.Max(0.1, Math.Cos(_dihedral));

            /// <summary>The section's point (x from the nose, z up, of a unit chord) <paramref name="s"/> along the panel on a side.</summary>
            public Vec3 At(int side, double s, double x, double z)
            {
                double chord = _root + (_tip - _root) * (s / Half), nose = _root / 4 - s * _sweep + chord / 4;   // the quarter chord goes back with the sweep
                return Pair
                    ? new Vec3(nose - x * chord, side * s * Math.Cos(_dihedral), _thick / 2 + z * chord + s * Math.Sin(_dihedral))
                    : new Vec3(nose - x * chord, z * chord, s);
            }
        }

        // ------------------------------------------------------------------ as it is drawn

        /// <summary>The room a control surface has round it (m).</summary>
        private const double Play = 0.0006;

        /// <summary>
        /// [aero] A control surface: its own piece on its hinge. It turns about <see cref="Axis"/> by the wing's deflection
        /// (<see cref="WorldPhysics.WingDeflection"/>): a positive one takes its tail to the side the lift grows from; an aileron's left one turns the other way.
        /// </summary>
        public sealed class Flap
        {
            internal Flap(MeshBuilder mesh, Vec3 hinge, Vec3 axis) => (Mesh, Hinge, Axis) = (mesh, hinge, axis);

            /// <summary>Its faces in millimetres.</summary>
            public MeshBuilder Mesh { get; }

            /// <summary>A point of its hinge (m).</summary>
            public Vec3 Hinge { get; }

            public Vec3 Axis { get; }
        }

        /// <summary>[aero] The wing as it is drawn: its skin and its control surfaces, in millimetres in the object's frame.</summary>
        public static (MeshBuilder Skin, IReadOnlyList<Flap> Flaps) Drawn(WorldObject o)
        {
            double all = double.PositiveInfinity;
            return Cut(o, -all, all, Vec3.Zero);
        }

        /// <summary>
        /// [flex-wing] The wing between two places across it (the object's y), in the frame of a piece in the middle of them:
        /// what a flexible wing's piece draws as it bends.
        /// </summary>
        public static (MeshBuilder Skin, IReadOnlyList<Flap> Flaps) Slice(WorldObject o, double y0, double y1)
        {
            var middle = Mesh(o).Bounds.Center;   // (the pieces stand in the middle of the solid's box: swept back or raised, not over the root)
            return Cut(o, y0, y1, new Vec3(middle.X, (y0 + y1) / 2, middle.Z));
        }

        private static (MeshBuilder Skin, IReadOnlyList<Flap> Flaps) Cut(WorldObject o, double y0, double y1, Vec3 middle)
        {
            var plan = new Plan(o);
            string control = o.Parameters.TryGetValue("control", out var k) ? k.Trim().ToLowerInvariant() : "none";
            bool moves = control.Length > 0 && control != "none", aileron = control == "aileron";
            double hinge = moves ? 1 - Math.Max(0.1, Math.Min(0.5, Param(o, "control.chord", 0.3))) : 1;
            var skin = new MeshBuilder(new Frame());
            var flaps = new List<Flap>();

            void Panel(int side, double from, double to, int turns)
            {
                double inner = from;
                if (plan.Pair)
                {
                    from = Math.Max(from, side > 0 ? plan.Along(Math.Max(0, y0)) : plan.Along(Math.Min(0, y1)));
                    to = Math.Min(to, side > 0 ? (y1 > 0 ? plan.Along(y1) : 0) : y0 < 0 ? plan.Along(y0) : 0);
                }

                if (!(to - from > 1e-9)) return;
                if (turns == 0)
                {
                    Loft(skin, plan, side, from, to, new[] { Outline(plan, 1, 0, 1) }, middle);
                    return;
                }

                // the surface's nose is round about its hinge and lies in a hollow of the wing, a little free of it: turned, it neither opens nor meets it
                var (top, bottom) = Surfaces(plan.Thickness, plan.Camber, hinge);
                double mid = (top + bottom) / 2, r = (top - bottom) / 2, free = Math.Min(Play, 0.01 * o.SizeX) / Math.Max(0.005, o.SizeX);
                List<(double, double)> Round(double radius)
                {
                    var arc = new List<(double, double)>();
                    for (int i = 0; i <= 16; i++) arc.Add((hinge - radius * Math.Sin(Math.PI * i / 16), mid + radius * Math.Cos(Math.PI * i / 16)));
                    return arc;
                }

                Loft(skin, plan, side, from, to, new[] { Outline(plan, hinge, 0, hinge), Round(r) }, middle);
                var flap = new MeshBuilder(new Frame());
                List<(double, double)> over = Upper(plan, hinge + free, 1), under = Lower(plan, 1, hinge + free), nose = Round(Math.Max(0.5 * r, r - free / 2));
                nose.Reverse();
                nose.Insert(0, under[under.Count - 1]);
                nose.Add(over[0]);
                if (from == inner && from > 0) from += Math.Min(Play, 0.01 * plan.Half);
                Loft(flap, plan, side, from, to, new[] { over, under, nose }, middle);
                Vec3 a = plan.At(side, from, hinge, mid), b = plan.At(side, to, hinge, mid);
                var axis = (b - a).Normalized();
                // turned about +y the tail (at −x) rises, about +z it goes to −y; the lift is along x × span
                flaps.Add(new Flap(flap, a - middle, axis * (plan.Pair ? -side * turns : -turns)));
            }

            foreach (int side in plan.Pair ? new[] { -1, 1 } : new[] { 1 })
            {
                if (!moves) Panel(side, 0, plan.Half, 0);
                else if (!aileron || !plan.Pair) Panel(side, 0, plan.Half, 1);
                else
                {
                    Panel(side, 0, plan.Half / 2, 0);
                    Panel(side, plan.Half / 2, plan.Half, side < 0 ? 1 : -1);
                }
            }

            return (skin, flaps);
        }

        /// <summary>The section's upper side from <paramref name="x0"/> to <paramref name="x1"/> of the chord, its ends exactly there.</summary>
        private static List<(double X, double Z)> Upper(in Plan plan, double x0, double x1)
        {
            var line = new List<(double, double)>();
            foreach (double x in Places(x0, x1)) line.Add((x, Surfaces(plan.Thickness, plan.Camber, x).Top));
            return line;
        }

        /// <summary>The section's lower side, from its back (<paramref name="x1"/>) to its front.</summary>
        private static List<(double X, double Z)> Lower(in Plan plan, double x1, double x0)
        {
            var line = new List<(double, double)>();
            foreach (double x in Places(x0, x1)) line.Add((x, Surfaces(plan.Thickness, plan.Camber, x).Bottom));
            line.Reverse();
            return line;
        }

        /// <summary>From <paramref name="tail"/> under the section to its nose and over it to <paramref name="end"/>.</summary>
        private static List<(double X, double Z)> Outline(in Plan plan, double tail, double nose, double end)
        {
            var line = Lower(plan, tail, nose);
            line.RemoveAt(line.Count - 1);
            line.AddRange(Upper(plan, nose, end));
            return line;
        }

        private static IEnumerable<double> Places(double x0, double x1)
        {
            yield return x0;
            for (int i = 0; i <= Stations; i++)
                if (Station(i) is var x && x > x0 + 1e-4 && x < x1 - 1e-4) yield return x;
            yield return x1;
        }

        /// <summary>A closed outline's lines, each round along itself, drawn from one place of the panel to another, its two ends closed.</summary>
        private static void Loft(MeshBuilder mesh, in Plan plan, int side, double s0, double s1, IReadOnlyList<List<(double X, double Z)>> lines, Vec3 middle)
        {
            const double mm = 1000;
            static Point3D P(Vec3 v) => new Point3D(v.X * mm, v.Y * mm, v.Z * mm);
            static Vector3D V(Vec3 v) => new Vector3D(v.X, v.Y, v.Z);
            // the outline goes round the section the same way everywhere: outside is the span's direction across it, or against it
            double way = plan.Pair && side > 0 ? 1 : -1;
            var outline = new List<(double X, double Z)>();
            double height = 0;
            foreach (var line in lines)
            {
                int n = line.Count;
                Vec3[] near = new Vec3[n], far = new Vec3[n];
                for (int i = 0; i < n; i++) (near[i], far[i]) = (plan.At(side, s0, line[i].X, line[i].Z) - middle, plan.At(side, s1, line[i].X, line[i].Z) - middle);
                Vec3 Out(Vec3[] ring, int i)
                {
                    var t = ring[Math.Min(n - 1, i + 1)] - ring[Math.Max(0, i - 1)];
                    var across = (far[i] - near[i]).Cross(t) * way;
                    return across.Length > 1e-15 ? across.Normalized() : Vec3.Zero;
                }

                int first = mesh.Positions.Count;
                for (int i = 0; i < n; i++)
                {
                    Vec3 a = Out(near, i), b = Out(far, i);
                    if (b.LengthSquared < 0.5) b = a;   // (a panel that ends in a point)
                    mesh.V(P(near[i]), V(a), new Point((double)i / (n - 1), 0));
                    mesh.V(P(far[i]), V(b), new Point((double)i / (n - 1), 1));
                }

                for (int i = 0; i + 1 < n; i++)
                {
                    int a = first + 2 * i, b = a + 1, c = a + 3, d = a + 2;
                    if (way > 0) (b, d) = (d, b);
                    mesh.Tri(a, d, c);
                    mesh.Tri(a, c, b);
                }

                foreach (var p in line)
                {
                    if (outline.Count == 0 || Math.Abs(outline[outline.Count - 1].X - p.X) + Math.Abs(outline[outline.Count - 1].Z - p.Z) > 1e-9) outline.Add(p);
                    height = Math.Max(height, Math.Abs(p.Z));
                }
            }

            if (outline.Count > 1 && Math.Abs(outline[0].X - outline[outline.Count - 1].X) + Math.Abs(outline[0].Z - outline[outline.Count - 1].Z) < 1e-9) outline.RemoveAt(outline.Count - 1);
            var flat = new List<Point>(outline.Count);   // (turned the way the corners are cut off, and as tall as it is long)
            foreach (var (x, z) in outline) flat.Add(new Point(-x, z / Math.Max(1e-6, height)));
            double area = 0;
            for (int i = 0; i < flat.Count; i++)
            {
                Point p = flat[i], q = flat[(i + 1) % flat.Count];
                area += p.X * q.Y - q.X * p.Y;
            }

            if (area < 0)
            {
                flat.Reverse();
                outline.Reverse();
            }

            var corners = MeshBuilder.Triangulate(flat);
            foreach (var (s, outward) in new[] { (s0, -1.0), (s1, 1.0) })
            {
                var n = plan.Pair ? new Vector3D(0, side * outward, 0) : new Vector3D(0, 0, outward);
                int first = mesh.Positions.Count;
                foreach (var (x, z) in outline) mesh.V(P(plan.At(side, s, x, z) - middle), n, new Point(x, z));
                foreach (var (a, b, c) in corners)
                {
                    var cross = Vector3D.CrossProduct(mesh.Positions[first + b] - mesh.Positions[first + a], mesh.Positions[first + c] - mesh.Positions[first + a]);
                    if (Vector3D.DotProduct(cross, n) >= 0) mesh.Tri(first + a, first + b, first + c);
                    else mesh.Tri(first + a, first + c, first + b);
                }
            }
        }

        /// <summary>A unit chord's outline (x from the nose, z up): over the top to the tail and back under, each point once.</summary>
        private static List<(double X, double Z)> Section(double thickness, double camber)
        {
            var outline = new List<(double, double)>();
            for (int i = 0; i <= Stations; i++) outline.Add((Station(i), Surfaces(thickness, camber, Station(i)).Top));
            for (int i = Stations - 1; i >= 1; i--) outline.Add((Station(i), Surfaces(thickness, camber, Station(i)).Bottom));
            return outline;
        }

        private static double Station(int i) => 0.5 * (1 - Math.Cos(Math.PI * i / Stations));   // fine at the nose and the tail

        /// <summary>The section's upper and lower side at a place of a unit chord.</summary>
        private static (double Top, double Bottom) Surfaces(double thickness, double camber, double x)
        {
            const double at = 0.4;   // the camber's place
            double half = 5 * thickness * (0.2969 * Math.Sqrt(x) - 0.1260 * x - 0.3516 * x * x + 0.2843 * x * x * x - 0.1036 * x * x * x * x);
            double line = camber <= 0 ? 0 : x < at ? camber / (at * at) * (2 * at * x - x * x) : camber / ((1 - at) * (1 - at)) * (1 - 2 * at + 2 * at * x - x * x);
            return (line + half, line - half);
        }

        private static double CamberOf(WorldObject o) => (o.Parameters.TryGetValue("airfoil", out var a) ? a : "clarky").Trim().ToLowerInvariant() switch
        {
            "naca0012" or "flat" or "flatplate" => 0,
            "naca4412" => 0.04,
            _ => 0.02
        };

        private static double Param(WorldObject o, string key, double fallback) =>
            o.Parameters.TryGetValue(key, out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : fallback;
    }
}
