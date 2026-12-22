using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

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
            double root = Math.Max(0.005, o.SizeX), span = Math.Max(0.01, o.SizeY), thick = Math.Max(0.0005, o.SizeZ);
            double tip = Math.Max(1e-4, WorldPhysics.Within(o, "tipchord", root));   // (a panel that runs to a point has an edge there)
            double sweep = Math.Tan(Param(o, "sweep", 0) * Math.PI / 180), dihedral = Param(o, "dihedral", 0) * Math.PI / 180;
            bool pair = IsPair(o);
            double half = pair ? span / 2 : span;
            var section = Section(Math.Min(0.25, thick / root), Camber(o));
            List<Vec3> Ring(int side, double s)
            {
                double chord = root + (tip - root) * (s / half), nose = root / 4 - s * sweep + chord / 4;   // the quarter chord goes back with the sweep
                var ring = new List<Vec3>(section.Count);
                foreach (var (x, z) in section)
                    ring.Add(pair
                        ? new Vec3(nose - x * chord, side * s * Math.Cos(dihedral), thick / 2 + z * chord + s * Math.Sin(dihedral))
                        : new Vec3(nose - x * chord, z * chord, s));
                return ring;
            }

            if (!pair) return new List<List<Vec3>> { Ring(1, 0), Ring(1, half) };
            bool straight = Math.Abs(sweep) < 1e-9 && Math.Abs(dihedral) < 1e-9 && Math.Abs(tip - root) < 1e-9;
            return straight ? new List<List<Vec3>> { Ring(-1, half), Ring(1, half) } : new List<List<Vec3>> { Ring(-1, half), Ring(1, 0), Ring(1, half) };
        }

        /// <summary>A unit chord's outline (x from the nose, z up): over the top to the tail and back under, each point once.</summary>
        private static List<(double X, double Z)> Section(double thickness, double camber)
        {
            const double at = 0.4;   // the camber's place
            (double Top, double Bottom) Point(double x)
            {
                double half = 5 * thickness * (0.2969 * Math.Sqrt(x) - 0.1260 * x - 0.3516 * x * x + 0.2843 * x * x * x - 0.1036 * x * x * x * x);
                double line = camber <= 0 ? 0 : x < at ? camber / (at * at) * (2 * at * x - x * x) : camber / ((1 - at) * (1 - at)) * (1 - 2 * at + 2 * at * x - x * x);
                return (line + half, line - half);
            }

            double X(int i) => 0.5 * (1 - Math.Cos(Math.PI * i / Stations));   // fine at the nose and the tail
            var outline = new List<(double, double)>();
            for (int i = 0; i <= Stations; i++) outline.Add((X(i), Point(X(i)).Top));
            for (int i = Stations - 1; i >= 1; i--) outline.Add((X(i), Point(X(i)).Bottom));
            return outline;
        }

        private static double Camber(WorldObject o) => (o.Parameters.TryGetValue("airfoil", out var a) ? a : "clarky").Trim().ToLowerInvariant() switch
        {
            "naca0012" or "flat" or "flatplate" => 0,
            "naca4412" => 0.04,
            _ => 0.02
        };

        private static double Param(WorldObject o, string key, double fallback) =>
            o.Parameters.TryGetValue(key, out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : fallback;
    }
}
