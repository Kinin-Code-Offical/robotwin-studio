using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [bas-isik] A world's cable as a picture shows it: a tube along its rope, in its insulation's colour or what heat has left of
    /// it, its plugs at its ends. One without a rope in the run hangs between its two pins.
    /// </summary>
    internal static class CableLook
    {
        private static readonly (double R, double G, double B) Charred = LookMaterial.Share(Color.FromRgb(0x2E, 0x22, 0x1A)), OxidisedCopper = LookMaterial.Share(Color.FromRgb(0x7A, 0x42, 0x2C));
        private static readonly LookMaterial Plug = new LookMaterial { Colour = LookMaterial.Share(Color.FromRgb(0x1A, 0x1A, 0x1D)), Rough = 0.6 };

        /// <summary>A slack line between two points: a curve that sags by the way it spans, never under the floor.</summary>
        public static List<Vec3> Hanging(Vec3 a, Vec3 b)
        {
            var mid = new Vec3((a.X + b.X) / 2, (a.Y + b.Y) / 2, Math.Max(0.003, Math.Min(a.Z, b.Z) - 0.18 * (b - a).Length));
            var path = new List<Vec3>();
            const int n = 18;
            for (int i = 0; i <= n; i++)
            {
                double t = i / (double)n, u = 1 - t;
                var p = a * (u * u) + mid * (2 * u * t) + b * (t * t);
                path.Add(new Vec3(p.X, p.Y, Math.Max(0.0015, p.Z)));
            }

            return path;
        }

        /// <summary>The rope's points with one more between each two, on the curve through them (Catmull and Rom).</summary>
        public static List<Vec3> Smooth(IReadOnlyList<Vec3> p)
        {
            var path = new List<Vec3>(2 * p.Count);
            for (int i = 0; i + 1 < p.Count; i++)
            {
                path.Add(p[i]);
                if (p.Count > 2) path.Add(((p[i] + p[i + 1]) * 9 - p[Math.Max(0, i - 1)] - p[Math.Min(p.Count - 1, i + 2)]) / 16);
            }

            path.Add(p[p.Count - 1]);
            return path;
        }

        /// <summary>What its insulation looks like: its own colour, browned while it softens and smokes, bare oxidised copper once it is gone; and its glow.</summary>
        public static LookMaterial Covering((double R, double G, double B) colour, HeatedWire? wire, bool burnt)
        {
            int state = wire?.InsulationState ?? (burnt ? 3 : 0);
            double brown = state == 2 ? 0.55 : state == 1 ? 0.15 : 0;
            var c = state >= 3 ? OxidisedCopper : (colour.R + (Charred.R - colour.R) * brown, colour.G + (Charred.G - colour.G) * brown, colour.B + (Charred.B - colour.B) * brown);
            var glow = wire is { IsFailed: false } ? Incandescence.Glow(wire.TemperatureC) : default;
            double s = glow.Strength > 0 ? 0.25 + 0.75 * glow.Strength : 0;
            return new LookMaterial { Colour = c, Rough = state >= 3 ? 0.6 : 0.4, Metal = state >= 3 ? 1 : 0, Glow = (glow.R * s, glow.G * s, glow.B * s) };
        }

        public static double Radius(double awg) => Math.Max(0.0006, Math.Sqrt(WorldCable.CrossSection(awg) / Math.PI) + 0.0003);

        /// <summary>The tube and its two plugs, in the world's place.</summary>
        public static LookMesh Of(IReadOnlyList<Vec3> path, double radius, LookMaterial covering) => Of(path, radius, covering, new Vec3(2.6, 2.6, 4));

        /// <summary>The same with plugs of another size (mm).</summary>
        public static LookMesh Of(IReadOnlyList<Vec3> path, double radius, LookMaterial covering, Vec3 plug)
        {
            var tube = new Models3D.MeshBuilder(new Models3D.Frame());
            const int around = 8;
            var side = (path[1] - path[0]).AnyPerpendicular();
            for (int i = 0; i < path.Count; i++)
            {
                // (each ring is the last one's, turned no more than the way turns: the tube does not twist)
                var along = path[Math.Min(path.Count - 1, i + 1)] - path[Math.Max(0, i - 1)];
                double l = along.Length;
                if (l > 1e-12)
                {
                    along /= l;
                    var flat = side - along * side.Dot(along);
                    side = flat.Length > 1e-6 ? flat.Normalized() : along.AnyPerpendicular();
                }

                var across = along.Cross(side);
                for (int k = 0; k < around; k++)
                {
                    double at = 2 * Math.PI * k / around;
                    var n = side * Math.Cos(at) + across * Math.Sin(at);
                    var p = (path[i] + n * radius) * 1000;
                    tube.V(new Point3D(p.X, p.Y, p.Z), new Vector3D(n.X, n.Y, n.Z), new Point(0, 0));
                    if (i == 0) continue;
                    int a = (i - 1) * around + k, b = (i - 1) * around + (k + 1) % around;
                    tube.Tri(a, b, b + around);
                    tube.Tri(a, b + around, a + around);
                }
            }

            var look = new LookMesh.Builder();
            look.Add(tube, covering, Matrix3D.Identity);
            var plugs = new Models3D.MeshBuilder(new Models3D.Frame());
            foreach (var end in new[] { path[0], path[path.Count - 1] }) plugs.Box(end.X * 1000, end.Y * 1000, end.Z * 1000, plug.X, plug.Y, plug.Z);
            look.Add(plugs, Plug, Matrix3D.Identity);
            return look.Build();
        }
    }
}
