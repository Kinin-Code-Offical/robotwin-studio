using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [tel-isinma] A cable as the circuit heats it (CoreSim Analog/Devices/HeatedWire.cs): it glows in its black body's
    /// colour at its temperature (dull red from Draper's point, then orange, yellow, a lamp's white) and lights what is
    /// around it; its insulation darkens as it smokes and is gone once burnt off (oxidised copper left); melted through, it
    /// lies parted at its middle, the gap as wide as the arc burnt it, and while an arc burns a flickering blue-white bolt
    /// joins the ends and lights the scene.
    /// </summary>
    public sealed partial class WorldScene
    {
        private static readonly Color OxidisedCopper = Color.FromRgb(0x7A, 0x42, 0x2C);
        private readonly ModelVisual3D _arcVisual = new ModelVisual3D();
        private readonly Random _arcFlicker = new Random(17);
        private readonly List<(Point3D At, Color Light, double Strength)> _hotSpots = new List<(Point3D, Color, double)>();

        private DateTime _smokeAt;

        /// <summary>Seconds since the cables' last frame (at most a tenth), for the smoke's rate.</summary>
        private double SmokeStep()
        {
            var now = DateTime.UtcNow;
            double dt = _smokeAt == default ? 0 : Math.Min(0.1, (now - _smokeAt).TotalSeconds);
            _smokeAt = now;
            return dt;
        }

        /// <summary>
        /// Smoke off a cable whose insulation smokes (from 200 °C: light, along it) or chars on while the copper is still above
        /// 300 °C once it has burnt off (dark, thinning as it cools).
        /// </summary>
        private void CableSmoke(List<Point3D> path, int insulation, double tempC, double dt)
        {
            if (dt <= 0 || path.Count < 2 || !Shell.AppSettings.Current.Effects) return;
            bool smoking = insulation == 2, charring = insulation >= 3 && tempC > 300;
            if (!smoking && !charring) return;
            double rate = smoking ? 5 : 3 * Math.Min(1, (tempC - 300) / 300);
            for (int k = 1; k <= 3; k++) _effects.EmitSmoke(path[k * (path.Count - 1) / 4], rate, dt, dark: charring);
        }

        /// <summary>The cable's own colour as its insulation goes: darker as it smokes, oxidised copper once burnt off.</summary>
        private static Color InsulationColour(Color colour, int insulation) => insulation switch
        {
            >= 3 => OxidisedCopper,
            2 => Blend(colour, Color.FromRgb(0x2E, 0x22, 0x1A), 0.55),
            1 => Blend(colour, Color.FromRgb(0x2E, 0x22, 0x1A), 0.15),
            _ => colour
        };

        private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

        /// <summary>The glow's emissive colour at a temperature (rounded to 25 °C so materials can be shared); black when cold.</summary>
        private static Color GlowColour(int tempC)
        {
            var g = Incandescence.Glow(tempC);
            if (g.Strength <= 0) return Colors.Black;
            double s = 0.25 + 0.75 * g.Strength;
            return Color.FromRgb((byte)Math.Round(255 * g.R * s), (byte)Math.Round(255 * g.G * s), (byte)Math.Round(255 * g.B * s));
        }

        /// <summary>A path parted at its middle (by length), the gap between the two halves.</summary>
        private static (List<Point3D> First, List<Point3D> Second) PartAtMiddle(List<Point3D> path, double gap)
        {
            double total = 0;
            for (int i = 1; i < path.Count; i++) total += (path[i] - path[i - 1]).Length;
            double cutA = Math.Max(0, total / 2 - gap / 2), cutB = Math.Min(total, total / 2 + gap / 2);
            var first = new List<Point3D> { path[0] };
            var second = new List<Point3D>();
            double run = 0;
            for (int i = 1; i < path.Count; i++)
            {
                var p0 = path[i - 1];
                var p1 = path[i];
                double len = (p1 - p0).Length, r0 = run, r1 = run + len;
                if (len > 0 && r0 < cutA && r1 >= cutA) first.Add(p0 + (p1 - p0) * ((cutA - r0) / len));
                else if (r1 < cutA) first.Add(p1);
                if (len > 0 && r0 <= cutB && r1 > cutB) second.Add(p0 + (p1 - p0) * ((cutB - r0) / len));
                if (r0 >= cutB) second.Add(p0);
                run = r1;
            }

            second.Add(path[path.Count - 1]);
            if (first.Count < 2) first.Add(first[0]);
            if (second.Count < 2) second.Insert(0, second[0]);
            return (first, second);
        }

        /// <summary>
        /// After the cables are built: a bolt across each burning arc, and the lights of the brightest hot wires and arcs
        /// (WPF lights every vertex with every light: four at most).
        /// </summary>
        private void WireHeatFrame(List<(Point3D A, Point3D B, double Amps)> arcs)
        {
            var group = new Model3DGroup();
            foreach (var (a, b, amps) in arcs)
            {
                // a jagged bolt of a few kinks, new each frame: a bright core in a blue-white sheath
                var d = b - a;
                double len = Math.Max(1e-4, d.Length);
                var side = Vector3D.CrossProduct(d, Math.Abs(d.Z) < 0.9 * len ? new Vector3D(0, 0, 1) : new Vector3D(1, 0, 0));
                side.Normalize();
                var up = Vector3D.CrossProduct(d, side);
                up.Normalize();
                var pts = new List<Point3D> { a };
                const int kinks = 7;
                for (int k = 1; k < kinks; k++)
                {
                    double jitter = 0.35 * len * Math.Sin(Math.PI * k / kinks);
                    pts.Add(a + d * ((double)k / kinks) + side * jitter * (_arcFlicker.NextDouble() - 0.5) + up * jitter * (_arcFlicker.NextDouble() - 0.5));
                }

                pts.Add(b);
                double core = Math.Max(0.0002, Math.Min(0.0008, 0.0001 * Math.Sqrt(Math.Abs(amps))));
                var coreMesh = new MeshGeometry3D();
                FillTube(coreMesh, pts, core, 6);
                coreMesh.Freeze();
                var sheath = new MeshGeometry3D();
                FillTube(sheath, pts, core * 2.6, 6);
                sheath.Freeze();
                group.Children.Add(new GeometryModel3D(coreMesh, ArcCore));
                group.Children.Add(new GeometryModel3D(sheath, ArcSheath) { BackMaterial = ArcSheath });
                double flicker = 0.7 + 0.3 * _arcFlicker.NextDouble();
                _hotSpots.Add((a + d / 2, Color.FromRgb(0xB8, 0xD4, 0xFF), Math.Min(1, 0.25 + 0.05 * Math.Abs(amps)) * flicker));
            }

            // the brightest few lights
            _hotSpots.Sort((x, y) => y.Strength.CompareTo(x.Strength));
            for (int i = 0; i < Math.Min(4, _hotSpots.Count); i++)
            {
                var (at, colour, strength) = _hotSpots[i];
                var lit = Color.FromRgb((byte)(colour.R * strength), (byte)(colour.G * strength), (byte)(colour.B * strength));
                group.Children.Add(new PointLight(lit, at) { ConstantAttenuation = 1, LinearAttenuation = 0, QuadraticAttenuation = 60, Range = 1.5 });
            }

            _hotSpots.Clear();
            if (group.Children.Count == 0)
            {
                if (_arcVisual.Content != null) _arcVisual.Content = null;
                return;
            }

            group.Freeze();
            _arcVisual.Content = group;
            if (!_view.Children.Contains(_arcVisual)) _view.Children.Add(_arcVisual);
        }

        private static readonly Material ArcCore = FrozenEmissive(Color.FromRgb(0xF4, 0xF8, 0xFF));
        private static readonly Material ArcSheath = FrozenEmissive(Color.FromArgb(0x90, 0x6E, 0x9C, 0xFF));

        private static Material FrozenEmissive(Color c)
        {
            var g = new MaterialGroup();
            g.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(c.A, 0, 0, 0))));
            g.Children.Add(new EmissiveMaterial(new SolidColorBrush(c)));
            g.Freeze();
            return g;
        }
    }
}
