using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [dunya-duzenleme] The terrain is a mode of the view, not a palette tab (docs/gelistirici/tasarim/dunya-duzenleme.md):
    /// the tools rail on the view switches between Nesne (select, move, rotate …) and Arazi (raise, lower, smooth … paint,
    /// road); in Arazi the wide panel on the right is the chosen tool's: its brush, its options, the layers it paints, the
    /// history and the ground's size. The palette keeps the libraries; the terrain's objects are in Ortam, with pictures.
    /// </summary>
    public partial class WorldPage
    {
        private bool _terrainMode;

        /// <summary>The view's two modes: Arazi edits the ground with its tools, Nesne the objects with theirs.</summary>
        private void SetTerrainMode(bool on)
        {
            if (on && (World == null || World.IsAssembly)) on = false;
            bool changed = _terrainMode != on;
            _terrainMode = on;
            if (on)
            {
                if (changed && Scene.Selected != null) Scene.Select(null);   // the panel is the ground's: no object's bar or handles over it
                if (changed) SetTool(WorldTool.Select);
                Scene.TerrainEditing = World?.Terrain != null;
            }
            else if (changed)
            {
                Scene.TerrainEditing = false;
                Scene.PendingProp = null;
                Scene.CancelRoad();
            }

            UpdateModeRail();
            BuildInspector();
        }

        /// <summary>The terrain's panel and the rail built again (a tool, a brush value or the ground changed).</summary>
        private void RefreshTerrainPanel()
        {
            Scene.TerrainEditing = _terrainMode && World?.Terrain != null;
            UpdateModeRail();
            if (_terrainMode) BuildInspector();
        }

        /// <summary>The wide panel in Arazi mode (no object selected): the ground's own, or the form that makes one.</summary>
        private void BuildTerrainPanel(WorldDocument world)
        {
            if (world.Terrain == null) BuildTerrainCreate(world);
            else BuildTerrainPalette();
        }

        /// <summary>[dunya-duzenleme] The largest brush radius (m): a kilometre ground is worked in strokes of tens of metres.</summary>
        private const double MaxBrush = 100;

        /// <summary>[dunya-duzenleme] The brush's outline as icons, and its turn when the outline has one.</summary>
        private void BrushShapeRow(TerrainBrush brush)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (shape, icon, tip) in new[]
                     {
                         (TerrainBrushShape.Circle, "I.BCircle", "Daire"), (TerrainBrushShape.Square, "I.BSquare", "Kare"),
                         (TerrainBrushShape.Rock, "I.BRock", "Kaya"), (TerrainBrushShape.Blotch, "I.BBlotch", "Leke")
                     })
            {
                var s = shape;
                var b = new ToggleButton
                {
                    Content = new Theme.Icon { Data = (Geometry)FindResource(icon), Size = 16 }, Margin = new Thickness(0, 0, 2, 0),
                    ToolTip = Lang.T(tip), IsChecked = brush.Shape == s
                };
                b.SetResourceReference(StyleProperty, "Toggle.Tool");
                b.Click += (_, _) =>
                {
                    brush.Shape = s;
                    RefreshTerrainPanel();
                };
                row.Children.Add(b);
            }

            Inspector.Children.Add(Labeled("Şekil", row));
            if (brush.Shape != TerrainBrushShape.Circle)
                Inspector.Children.Add(BrushSlider("Dönüş (°)  Q / E", brush.Rotation, 0, 360, " °", "0", v => brush.Rotation = v));
        }

        /// <summary>A brush value as a slider and its typed box on one line, its name above (as the other panels' sliders).</summary>
        private FrameworkElement BrushSlider(string label, double value, double min, double max, string unit, string format, Action<double> set)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            sp.Children.Add(new TextBlock { Text = Lang.T(label), Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 0, 0, 2) });
            var line = new DockPanel();
            var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), VerticalAlignment = VerticalAlignment.Center };
            var box = Theme.SliderInput.Create(slider, format, unit, committed: () => set(slider.Value), width: 76);
            DockPanel.SetDock(box, Dock.Right);
            line.Children.Add(box);
            line.Children.Add(slider);
            slider.ValueChanged += (_, _) =>
            {
                if (slider.IsMouseCaptureWithin || slider.IsKeyboardFocusWithin) set(slider.Value);   // dragged: the brush follows at once
            };
            sp.Children.Add(line);
            return sp;
        }

        /// <summary>
        /// The surface layers as their own textures (the ones the view draws), a tile each; the chosen one framed. Held under
        /// the pointer: the layer's name, what it is and how it grips (rubber, plastic, steel, rolling, loose ground).
        /// </summary>
        private void BuildLayerList(TerrainBrush brush, TerrainMap map)
        {
            Inspector.Children.Add(Caption("Yüzey katmanı"));
            var grid = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var l in TerrainLayers.All)
            {
                var layer = l;
                bool on = brush.Layer == l.Index;
                var image = new Image { Source = LayerPicture(l.Index), Width = 44, Height = 44, Stretch = Stretch.UniformToFill };
                var tile = new ActivatableBorder
                {
                    Chosen = on, Child = image, Width = 50, Height = 50, Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(4), Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(on ? 2 : 1), Padding = new Thickness(on ? 1 : 2), ClipToBounds = true
                };
                tile.SetResourceReference(Border.BorderBrushProperty, on ? "B.Accent" : "B.Border");
                bool used = map.ActiveLayers.Contains(l.Index);
                var soil = l.Soil is { } s ? $"c {s.Cohesion / 1000:0.##} kPa, φ {s.FrictionAngle:0}°, n {s.N:0.#}" : null;
                var facts = new List<(string, string)>
                {
                    ("μ kauçuk", $"{l.Rubber.Static:0.00} / {l.Rubber.Kinetic:0.00}"), ("μ plastik", $"{l.Plastic.Static:0.00}"), ("μ çelik", $"{l.Steel.Static:0.00}"),
                    ("Yuvarlanma (Crr)", $"{l.Rubber.Rolling:0.000}")
                };
                if (soil != null) facts.Add(("Gevşek zemin", soil));
                if (used) facts.Add(("Arazide", "kullanımda"));
                HoverPreview.Attach(tile, () => HoverPreview.Card(l.Name, l.Note.Length > 0 ? l.Note : null, facts,
                    new Image { Source = image.Source, Width = 160, Height = 160, Stretch = Stretch.UniformToFill }));
                tile.Describe(l.Name);
                tile.Activate = () =>
                {
                    brush.Layer = layer.Index;
                    RefreshTerrainPanel();
                };
                grid.Children.Add(tile);
            }

            ArrowGroup.Attach(grid);
            Inspector.Children.Add(grid);
            Inspector.Children.Add(new TextBlock { Text = TerrainLayers.Get(brush.Layer).Name, Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 0, 0, 6) });
        }

        private static readonly Dictionary<int, BitmapSource> LayerPictures = new Dictionary<int, BitmapSource>();

        /// <summary>The layer's texture as the view tiles it (World/TerrainTextures.cs), for its tile in the panel.</summary>
        private static BitmapSource LayerPicture(int layer)
        {
            if (LayerPictures.TryGetValue(layer, out var known)) return known;
            var px = TerrainTextures.Get(layer);
            var bmp = BitmapSource.Create(TerrainTextures.Size, TerrainTextures.Size, 96, 96, PixelFormats.Bgra32, null, px, TerrainTextures.Size * 4);
            bmp.Freeze();
            LayerPictures[layer] = bmp;
            return bmp;
        }

        /// <summary>The terrain's objects (stones, trees, cones …) in Ortam, each with its picture; a click and the next click on the ground places one.</summary>
        private void TerrainPropsPalette()
        {
            Palette.Children.Add(Caption("Arazi nesneleri"));
            foreach (var def in TerrainProps.All)
            {
                var id = def.Id;
                Palette.Children.Add(Row(def.Name, $"{def.SizeX * 1000:0} × {def.SizeY * 1000:0} × {def.SizeZ * 1000:0} mm{(def.Dynamic ? " · hareketli" : " · sabit")}",
                    () => Scene.PendingProp = id, "p:" + id, w => WorldBuilding.AddProp(w, id, 0, 0)));
            }

            var snap = new CheckBox { Content = "Yüzeye yapıştır", IsChecked = Scene.SurfaceSnap, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 6, 0, 4) };
            snap.Click += (_, _) => Scene.SurfaceSnap = snap.IsChecked == true;
            Palette.Children.Add(snap);
            var align = new CheckBox { Content = "Eğime hizala", IsChecked = Scene.AlignToNormal, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 8) };
            align.Click += (_, _) => Scene.AlignToNormal = align.IsChecked == true;
            Palette.Children.Add(align);
        }

        /// <summary>A terrain tool's icon on the rail.</summary>
        private static string ToolIcon(TerrainTool t) => t switch
        {
            TerrainTool.Raise => "I.TRaise",
            TerrainTool.Lower => "I.TLower",
            TerrainTool.Smooth => "I.TSmooth",
            TerrainTool.Flatten => "I.TFlatten",
            TerrainTool.SetHeight => "I.TSetHeight",
            TerrainTool.Noise => "I.TNoise",
            TerrainTool.Erode => "I.TErode",
            TerrainTool.Ramp => "I.TRamp",
            TerrainTool.Stamp => "I.TStamp",
            TerrainTool.Paint => "I.TPaint",
            TerrainTool.Terrace => "I.TTerrace",
            TerrainTool.Pinch => "I.TPinch",
            TerrainTool.Smudge => "I.TSmudge",
            _ => "I.TRoad",
        };

        // ---------------------------------------------------------------- the rail

        private Panel? _objectTools;
        private Panel? _terrainTools;
        private ToggleButton? _modeObject, _modeTerrain;
        private readonly List<(ToggleButton Button, TerrainTool Tool)> _terrainToolButtons = new List<(ToggleButton, TerrainTool)>();

        /// <summary>The rail's mode switch, and the tools of each mode (built into the tools overlay, Pages/WorldPage.Overlays.cs).</summary>
        /// <summary>
        /// [dunya-duzenleme] A strip's tools in a row, or down the side in as many columns as the view's height asks for: fourteen tools
        /// are taller than a short view (a 200 % scale, or the bottom panel open).
        /// </summary>
        private Panel ToolColumn(Orientation orientation)
        {
            if (orientation != Orientation.Vertical) return new StackPanel { Orientation = orientation };
            var wrap = new WrapPanel { Orientation = Orientation.Vertical };
            void Fit() => wrap.MaxHeight = Math.Max(2 * 34, Scene.ActualHeight - 150);
            SizeChangedEventHandler resized = (_, _) => Fit();
            wrap.Loaded += (_, _) =>
            {
                Scene.SizeChanged += resized;
                Fit();
            };
            wrap.Unloaded += (_, _) => Scene.SizeChanged -= resized;
            return wrap;
        }

        private void AddModeRail(StackPanel rail, Orientation orientation, Panel objectTools)
        {
            ToggleButton Mode(string icon, string tip, bool terrain)
            {
                var b = new ToggleButton { Content = new Theme.Icon { Data = (Geometry)FindResource(icon), Size = 16 }, Margin = new Thickness(1), ToolTip = Lang.T(tip) };
                b.SetResourceReference(StyleProperty, "Toggle.Tool");
                b.Click += (_, _) => SetTerrainMode(terrain);
                return b;
            }

            _modeObject = Mode("I.Cube", "Nesne", false);
            _modeTerrain = Mode("I.Terrain", "Arazi", true);
            rail.Children.Add(_modeObject);
            rail.Children.Add(_modeTerrain);
            rail.Children.Add(Divider(orientation));
            _objectTools = objectTools;
            rail.Children.Add(objectTools);
            if (orientation == Orientation.Vertical)
            {
                _terrainTools = ToolColumn(orientation);
            }
            else _terrainTools = new StackPanel { Orientation = orientation };
            _terrainToolButtons.Clear();
            foreach (var (tool, key) in ToolKeys)
            {
                var t = tool;
                var b = new ToggleButton
                {
                    Content = new Theme.Icon { Data = (Geometry)FindResource(ToolIcon(tool)), Size = 16 }, Margin = new Thickness(1),
                    ToolTip = Lang.T(WorldScene.ToolName(tool)) + " (" + key + ")"
                };
                b.SetResourceReference(StyleProperty, "Toggle.Tool");
                b.Click += (_, _) =>
                {
                    Scene.TerrainTool = t;
                    Scene.CancelRoad();
                    if (!_terrainMode) SetTerrainMode(true);
                    else RefreshTerrainPanel();
                };
                _terrainToolButtons.Add((b, tool));
                _terrainTools.Children.Add(b);
            }

            rail.Children.Add(_terrainTools);
            UpdateModeRail();
        }

        /// <summary>The rail shows the mode's tools, the mode and the tool in use lit.</summary>
        private void UpdateModeRail()
        {
            bool montaj = World?.IsAssembly == true;
            if (_modeObject != null) _modeObject.IsChecked = !_terrainMode;
            if (_modeTerrain != null)
            {
                _modeTerrain.IsChecked = _terrainMode;
                _modeTerrain.Visibility = montaj ? Visibility.Collapsed : Visibility.Visible;
            }

            if (_modeObject != null) _modeObject.Visibility = montaj ? Visibility.Collapsed : Visibility.Visible;
            if (_objectTools != null) _objectTools.Visibility = _terrainMode ? Visibility.Collapsed : Visibility.Visible;
            if (_terrainTools != null) _terrainTools.Visibility = _terrainMode ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (b, t) in _terrainToolButtons)
            {
                b.IsChecked = _terrainMode && Scene.TerrainTool == t;
                b.IsEnabled = World?.Terrain != null;
            }
        }
    }
}
