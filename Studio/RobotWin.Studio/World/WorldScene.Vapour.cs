using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.World
{
    // [vapour] Steam where the physics has it: the live run's puffs, a replay's recorded ones. Vapour itself is clear: a puff
    // is seen only by its mist, as white as its droplets make it opaque (fresh steam's 5 µm droplets), denser at its middle
    // than at its edge (a puff's mixing profile: a core at 0.6 of its radius and its shell, together its opacity through its
    // middle; front faces only, so a puff is one layer, not two). The vapour density
    // view shows the clear vapour as well, coloured by what it is (water blue, ethanol amber, others green) and as dense as
    // it is over the room's own, with a legend naming each liquid's vapour. The condensate on the parts shows as drops of
    // its liquid, as wide as their mass sits on the surface, running down a slope as the physics has them.
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _vapourVisual = new ModelVisual3D();
        private readonly ModelVisual3D _dropVisual = new ModelVisual3D();
        private readonly Border _vapourLegend = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x16, 0x16, 0x1A)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x42)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 8),
            Margin = new Thickness(14, 14, 14, 14),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };

        private DateTime _vapourBuilt;

        /// <summary>
        /// [vapour] Whether the scene draws the density view's legend itself (the World view); the render window has its
        /// timeline's densest-vapour and densest-mist lanes instead (its own text sat over the box).
        /// </summary>
        public bool VapourLegendShown { get; set; } = true;
        private double _vapourPlaybackTime = double.NaN;
        private bool _showVapourDensity;
        private bool _vapourLegendAdded;
        private static Point3D[]? _puffSphere;
        private static int[]? _puffTriangles;

        /// <summary>[vapour] One puff to draw: where, how big, what, its vapour over the room's (kg/m³), how opaque its mist.</summary>
        private readonly struct DrawnPuff
        {
            public DrawnPuff(Vec3 at, double radius, string species, double vapour, double opacity, double temperature = double.NaN)
            {
                At = at;
                Radius = radius;
                Species = species;
                Vapour = vapour;
                Opacity = opacity;
                Temperature = temperature;
            }

            public double Temperature { get; }

            public Vec3 At { get; }
            public double Radius { get; }
            public string Species { get; }
            public double Vapour { get; }
            public double Opacity { get; }
        }

        /// <summary>
        /// [vapour] Shows the clear vapour as well as the mist: each puff coloured by its liquid and as opaque as it is dense
        /// over the room's own, with a legend.
        /// </summary>
        public bool ShowVapourDensity
        {
            get => _showVapourDensity;
            set
            {
                if (_showVapourDensity == value) return;
                _showVapourDensity = value;
                VapourFrame(true);
            }
        }

        /// <summary>
        /// [r-esdeger] The density view on a shared colour scale (the render window's): a puff's vapour density (kg/m³ over
        /// the room's) to its colour, in place of its liquid's own colour and the legend; null keeps those.
        /// </summary>
        public Func<double, Color>? VapourDensityColour
        {
            get => _vapourDensityColour;
            set
            {
                if (_vapourDensityColour == value) return;
                _vapourDensityColour = value;
                if (_showVapourDensity) VapourFrame(true);
            }
        }

        private Func<double, Color>? _vapourDensityColour;

        /// <summary>[vapour] The colour of a liquid's vapour in the density view.</summary>
        private static Color VapourColour(string species) => species switch
        {
            "water" => Color.FromRgb(0x3F, 0x8F, 0xC9),
            "ethanol" => Color.FromRgb(0xE3, 0x9A, 0x2D),
            _ => Color.FromRgb(0x5F, 0xB8, 0x6A)
        };

        private void VapourFrame(bool force = false)
        {
            if (World == null) return;
            var puffs = new List<DrawnPuff>();
            var drops = new List<RobotTwin.CoreSim.Analysis.VapourTrack.Drop>();
            var physics = Session != null && Session.State != Simulation.SimState.Stopped ? Session.Physics : null;
            if (Playback is { } pb)
            {
                if (!force && pb.Time == _vapourPlaybackTime) return;
                _vapourPlaybackTime = pb.Time;
                if (TakeSteam(true))   // [buhar-hacim] World/WorldScene.Steam.cs
                {
                }
                else if (pb.VapourNow is { } recorded)
                    foreach (var p in recorded)
                        puffs.Add(new DrawnPuff(p.Position, p.Radius, p.Species, p.VapourDensity, p.Opacity, p.Temperature));
                if (pb.DropsNow is { } held) drops.AddRange(held);
            }
            else if (physics != null)
            {
                bool volume = TakeSteam(force);   // [buhar-hacim] each frame: the picture goes from one step to the next
                var now = DateTime.Now;
                if (!force && (now - _vapourBuilt).TotalMilliseconds < 50) return;   // the puffs move at the thermal step (20 Hz)
                _vapourBuilt = now;
                var list = physics.Vapour;
                for (int i = 0; i < list.Count && !volume; i++)
                {
                    var v = list[i];
                    puffs.Add(new DrawnPuff(v.Position, v.Radius, v.Species, v.VapourDensity, v.Opacity, v.Temperature));
                }

                foreach (var c in physics.Condensate) drops.Add(new RobotTwin.CoreSim.Analysis.VapourTrack.Drop(c.Position, c.Normal, (float)c.Kg, c.Species));
            }

            else if (_airs.Count > 0) ClearSteam();

            if (_inFrame)
            {
                // [per-kilit] what was read under the frame's gate is built after it (FrameBuild → BuildVapour)
                _vapourTaken = (puffs, drops);
                return;
            }

            DrawVapour(puffs, drops);
        }

        private (List<DrawnPuff> Puffs, List<RobotTwin.CoreSim.Analysis.VapourTrack.Drop> Drops)? _vapourTaken;

        /// <summary>[per-kilit] The puffs and drops the frame took, built with no gate held.</summary>
        private void BuildVapour()
        {
            if (_vapourTaken is not { } taken) return;
            _vapourTaken = null;
            DrawVapour(taken.Puffs, taken.Drops);
        }

        private void DrawVapour(List<DrawnPuff> puffs, List<RobotTwin.CoreSim.Analysis.VapourTrack.Drop> drops)
        {
            CondensateDrops(drops);

            if (puffs.Count == 0)
            {
                if (_vapourVisual.Content != null) _vapourVisual.Content = null;
                if (!SteamAsVolume) _vapourLegend.Visibility = Visibility.Collapsed;
                return;
            }

            using (Shell.Perf.Measure("buhar"))
            {
                double ambient = World.Environment.AmbientC;
                // what is drawn: its colour and its opacity, bucketed (one mesh and brush each)
                var buckets = new Dictionary<(Color Colour, int Level), (Point3DCollection Points, Int32Collection Indices)>();
                var densest = new Dictionary<string, double>();
                foreach (var p in puffs.OrderByDescending(p => _showVapourDensity ? p.Vapour : p.Opacity).Take(800))
                {
                    double alpha;
                    Color colour;
                    if (ThermalColourAt(p.Temperature) is Color hot)
                    {
                        // [render] under the thermal camera: its temperature's colour, as dense as its mist or its vapour shows it
                        var kind = LiquidKind.Find(p.Species) ?? LiquidKind.Water;
                        double share = p.Vapour / Math.Max(1e-6, kind.VapourDensity(ambient));
                        alpha = Math.Max(Math.Min(0.85, p.Opacity), share < 0.01 ? 0 : Math.Min(0.35, 0.04 + 0.08 * Math.Log(1 + share)));
                        if (alpha < 0.01) continue;
                        colour = hot;
                    }
                    else if (_showVapourDensity)
                    {
                        var kind = LiquidKind.Find(p.Species) ?? LiquidKind.Water;
                        double saturated = Math.Max(1e-6, kind.VapourDensity(ambient));
                        double share = p.Vapour / saturated;   // over the room's own, as a share of what saturates it
                        if (share < 0.01) continue;
                        alpha = Math.Min(0.35, 0.04 + 0.08 * Math.Log(1 + share));   // on a log scale: boiling water's steam is 35 times what saturates the room
                        colour = _vapourDensityColour?.Invoke(p.Vapour) ?? VapourColour(p.Species);   // [r-esdeger] the shared scale's colour
                        densest[p.Species] = Math.Max(densest.TryGetValue(p.Species, out double d) ? d : 0, p.Vapour);
                    }
                    else
                    {
                        if (p.Opacity < 0.01) continue;
                        alpha = Math.Min(0.85, p.Opacity);
                        colour = Color.FromRgb(0xF2, 0xF4, 0xF7);
                    }

                    // its shell and its core: 1 − (1 − a/3)(1 − a·2/3) ≈ a through the middle, a/3 at the edge
                    foreach (var (share, size) in new[] { (1.0 / 3, 1.0), (2.0 / 3, 0.6) })
                    {
                        int level = Math.Max(1, (int)Math.Round(alpha * share * 40));
                        if (!buckets.TryGetValue((colour, level), out var mesh)) buckets[(colour, level)] = mesh = (new Point3DCollection(), new Int32Collection());
                        AddPuff(mesh.Points, mesh.Indices, p.At, p.Radius * size);
                    }
                }

                var group = new Model3DGroup();
                foreach (var kv in buckets.OrderBy(k => k.Key.Level))
                {
                    var geometry = new MeshGeometry3D { Positions = kv.Value.Points, TriangleIndices = kv.Value.Indices };
                    geometry.Freeze();
                    var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Min(255, Math.Round(255 * kv.Key.Level / 40.0)), kv.Key.Colour.R, kv.Key.Colour.G, kv.Key.Colour.B));
                    brush.Freeze();
                    var material = new DiffuseMaterial(brush);
                    material.Freeze();
                    group.Children.Add(new GeometryModel3D(geometry, material));
                }

                group.Freeze();
                _vapourVisual.Content = group;
                // see-through: drawn after everything else (WPF blends in drawing order)
                int at = _view.Children.IndexOf(_vapourVisual);
                if (at != _view.Children.Count - 1)
                {
                    if (at >= 0) _view.Children.Remove(_vapourVisual);
                    _view.Children.Add(_vapourVisual);
                }

                if (_vapourDensityColour != null) densest.Clear();   // [r-esdeger] the shared scale says it: no legend of its own
                VapourLegend(densest);
            }
        }

        /// <summary>
        /// [vapour] The condensate on the parts: each spot a drop of its liquid sitting on the surface, a hemispherical cap as
        /// wide as its mass makes it (a sphere flattened to half along the surface's normal, half of it in the part).
        /// </summary>
        private void CondensateDrops(List<RobotTwin.CoreSim.Analysis.VapourTrack.Drop> drops)
        {
            if (drops.Count == 0)
            {
                if (_dropVisual.Content != null) _dropVisual.Content = null;
                return;
            }

            var meshes = new Dictionary<string, (Point3DCollection Points, Int32Collection Indices)>();
            foreach (var d in drops)
            {
                double r = 0.5 * d.Width;
                if (!(r > 1e-5)) continue;
                if (!meshes.TryGetValue(d.Species, out var mesh)) meshes[d.Species] = mesh = (new Point3DCollection(), new Int32Collection());
                if (_puffSphere == null) BuildPuffSphere();
                var n = d.Normal.Length > 1e-9 ? d.Normal / d.Normal.Length : Vec3.UnitZ;
                int first = mesh.Points.Count;
                foreach (var u in _puffSphere!)
                {
                    // flattened along the normal: its cap rises half its radius off the surface
                    var v = new Vec3(u.X, u.Y, u.Z);
                    double along = v.Dot(n);
                    var p = d.Position + (v - n * along) * r + n * (0.5 * along * r);
                    mesh.Points.Add(new Point3D(p.X, p.Y, p.Z));
                }

                foreach (int k in _puffTriangles!) mesh.Indices.Add(first + k);
            }

            var group = new Model3DGroup();
            foreach (var kv in meshes)
            {
                var geometry = new MeshGeometry3D { Positions = kv.Value.Points, TriangleIndices = kv.Value.Indices };
                geometry.Freeze();
                var kind = LiquidKind.Find(kv.Key) ?? LiquidKind.Water;
                group.Children.Add(new GeometryModel3D(geometry, LiquidLook.Material(kind, 0.5)));
            }

            group.Freeze();
            _dropVisual.Content = group;
            if (!_view.Children.Contains(_dropVisual))
            {
                // see-through: after the parts, before the steam (WPF blends in drawing order)
                int steam = _view.Children.IndexOf(_vapourVisual);
                if (steam >= 0) _view.Children.Insert(steam, _dropVisual);
                else _view.Children.Add(_dropVisual);
            }
        }

        /// <summary>[vapour] The density view's legend: each liquid's vapour, its colour and its densest puff (g/m³ over the room's).</summary>
        private void VapourLegend(Dictionary<string, double> densest)
        {
            if (!_showVapourDensity || densest.Count == 0 || !VapourLegendShown)
            {
                _vapourLegend.Visibility = Visibility.Collapsed;
                return;
            }

            if (!_vapourLegendAdded)
            {
                Children.Add(_vapourLegend);
                _vapourLegendAdded = true;
            }

            var text = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xEA));
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = Shell.Lang.T("Buhar yoğunluğu (odanınkinin üstünde)"), Foreground = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            foreach (var kv in densest)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
                row.Children.Add(new Border { Width = 12, Height = 12, Background = new SolidColorBrush(VapourColour(kv.Key)), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                string name = Shell.Lang.T((LiquidKind.Find(kv.Key) ?? LiquidKind.Water).Name);
                string grams = (kv.Value * 1000).ToString("0.#", CultureInfo.CurrentCulture);
                row.Children.Add(new TextBlock { Text = Shell.Lang.T($"{name} buharı: en yoğun {grams} g/m³"), Foreground = text, FontSize = 12 });
                panel.Children.Add(row);
            }

            _vapourLegend.Child = panel;
            _vapourLegend.Visibility = Visibility.Visible;
        }

        /// <summary>[vapour] A puff as a small sphere (an icosahedron split twice: 162 points, 320 faces, round to the eye).</summary>
        private static void AddPuff(Point3DCollection points, Int32Collection indices, Vec3 at, double radius)
        {
            if (_puffSphere == null) BuildPuffSphere();
            int first = points.Count;
            foreach (var u in _puffSphere!) points.Add(new Point3D(at.X + radius * u.X, at.Y + radius * u.Y, at.Z + radius * u.Z));
            foreach (int k in _puffTriangles!) indices.Add(first + k);
        }

        private static void BuildPuffSphere()
        {
            double t = (1 + Math.Sqrt(5)) / 2;
            var v = new List<Vector3D>
            {
                new Vector3D(-1, t, 0), new Vector3D(1, t, 0), new Vector3D(-1, -t, 0), new Vector3D(1, -t, 0),
                new Vector3D(0, -1, t), new Vector3D(0, 1, t), new Vector3D(0, -1, -t), new Vector3D(0, 1, -t),
                new Vector3D(t, 0, -1), new Vector3D(t, 0, 1), new Vector3D(-t, 0, -1), new Vector3D(-t, 0, 1)
            };
            var f = new List<int>
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1
            };
            var mid = new Dictionary<(int, int), int>();
            int Middle(int a, int b)
            {
                var key = a < b ? (a, b) : (b, a);
                if (mid.TryGetValue(key, out int m)) return m;
                v.Add(v[a] + v[b]);
                return mid[key] = v.Count - 1;
            }

            for (int round = 0; round < 2; round++)
            {
                for (int i = 0; i < v.Count; i++) v[i] = v[i] / v[i].Length;
                var split = new List<int>();
                for (int i = 0; i < f.Count; i += 3)
                {
                    int a = f[i], b = f[i + 1], c = f[i + 2], ab = Middle(a, b), bc = Middle(b, c), ca = Middle(c, a);
                    split.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }

                f = split;
                mid.Clear();
            }

            _puffSphere = v.Select(x =>
            {
                x.Normalize();
                return new Point3D(x.X, x.Y, x.Z);
            }).ToArray();
            _puffTriangles = f.ToArray();
        }
    }
}
