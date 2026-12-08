using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    // [terrain] "Arazi" palette tab: create/resize terrain, sculpt and paint tools, surface layers,
    // prefab props; editor flags (hide, lock, group) and prop sizes in the inspector.
    public partial class WorldPage
    {
        private bool _terrainQuiet;
        private TerrainMap? _removedTerrain;
        private string? _snapshotTerrainMode;

        private void InitTerrain()
        {
            // [dunya-duzenleme] an object picked (in the tree, or a placed stone) leaves Arazi: its panel and the object tools come back
            Scene.SelectionChanged += id =>
            {
                if (id != null && _terrainMode) SetTerrainMode(false);
            };
            Scene.TerrainEdited += name =>
            {
                // Terrain strokes have their own undo; mark the world dirty without rebuilding the scene.
                _terrainQuiet = true;
                try
                {
                    W.CommitWorldChange("Arazi: " + name);
                }
                finally
                {
                    _terrainQuiet = false;
                }

                if (_terrainMode) RefreshTerrainPanel();
            };
            Scene.PropPlaceRequested += (id, x, y) =>
            {
                var world = World;
                if (world == null) return;
                WorldObject? added = null;
                Edit($"{TerrainProps.Find(id)?.Name ?? id} yerleştirildi", () => added = WorldBuilding.AddProp(world, id, x, y, 0, Scene.AlignToNormal));
                if (added != null) Scene.Select(added.Id);
            };
            Scene.TerrainHeightPicked += _ =>
            {
                if (_terrainMode) RefreshTerrainPanel();
            };
        }

        private static readonly (TerrainTool Tool, string Key)[] ToolKeys =
        {
            (TerrainTool.Raise, "1"), (TerrainTool.Lower, "2"), (TerrainTool.Smooth, "3"), (TerrainTool.Flatten, "4"), (TerrainTool.SetHeight, "5"),
            (TerrainTool.Noise, "6"), (TerrainTool.Erode, "7"), (TerrainTool.Terrace, "U"), (TerrainTool.Pinch, "I"), (TerrainTool.Smudge, "O"),
            (TerrainTool.Ramp, "8"), (TerrainTool.Stamp, "9"), (TerrainTool.Paint, "0"), (TerrainTool.Road, "Y")
        };

        private void BuildTerrainPalette()
        {
            var world = World;
            if (world == null)
            {
                Inspector.Children.Add(Tip("Dünya açık değil"));
                return;
            }

            var map = world.Terrain;
            if (map == null)
            {
                BuildTerrainCreate(world);
                return;
            }

            // [dunya-duzenleme] the ground's panel: what it is on top; the tool in use (chosen on the view's rail) and its
            // brush as the first card, then what that tool takes, the history and the size
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var icon = new Theme.Icon { Data = (Geometry)FindResource("I.Terrain"), Size = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            head.Children.Add(icon);
            head.Children.Add(new TextBlock { Text = Shell.Lang.T("Arazi"), FontSize = TitleSize, VerticalAlignment = VerticalAlignment.Center });
            Inspector.Children.Add(head);
            Inspector.Children.Add(InfoTable(("Boyut", $"{map.Width:0.##} × {map.Depth:0.##} m"), ("Hücre", $"{map.CellSize * 100:0.#} cm"),
                ("Nokta", $"{map.Columns} × {map.Rows}")));
            var brush = Scene.Brush;
            var tool0 = Scene.TerrainTool;

            // Brush.
            Inspector.Children.Add(Caption(WorldScene.ToolName(tool0)));
            if (tool0 != TerrainTool.Stamp && tool0 != TerrainTool.Road)
            {
                Inspector.Children.Add(BrushSlider("Boyut (yarıçap)  [ ]", brush.Radius * 100, 1, Math.Max(50, Math.Min(2500, Math.Max(map.Width, map.Depth) * 50)), " cm", "0.#", v => brush.Radius = v / 100));
                if (tool0 != TerrainTool.Ramp) Inspector.Children.Add(BrushSlider("Güç", brush.Strength * 100, 1, 100, " %", "0", v => brush.Strength = v / 100));
                Inspector.Children.Add(BrushSlider("Sertlik", brush.Hardness * 100, 0, 100, " %", "0", v => brush.Hardness = v / 100));
            }

            switch (tool0)
            {
                case TerrainTool.SetHeight:
                case TerrainTool.Flatten:
                    Inspector.Children.Add(NumberField("Hedef yükseklik (mm)", brush.TargetHeight * 1000, v => brush.TargetHeight = v / 1000, -10000, 10000, "0.#"));
                    Inspector.Children.Add(Tip(tool0 == TerrainTool.Flatten
                        ? "Düzleştir: fırçanın ilk değdiği yüksekliğe çeker. Ctrl+tık hedef yüksekliği zeminden alır."
                        : "Fırça altını hedef yüksekliğe çeker. Ctrl+tık hedefi zeminden alır."));
                    break;
                case TerrainTool.Noise:
                    Inspector.Children.Add(NumberField("Pürüz boyu (cm)", brush.NoiseScale * 100, v => brush.NoiseScale = v / 100, 1, 500, "0.#"));
                    Inspector.Children.Add(Tip("Engebe ekler (fraktal gürültü); Shift ile ters yönde. Küçük pürüz boyu: taşlı/bozuk zemin, büyük: dalgalı arazi."));
                    break;
                case TerrainTool.Erode:
                    Inspector.Children.Add(Tip("Termal erozyon: 30°'den dik yamaçlardan malzeme aşağı kayar; sırtlar yuvarlanır, eteklerde birikir."));
                    break;
                case TerrainTool.Ramp:
                    Inspector.Children.Add(NumberField("Bitiş yüksekliği (Ctrl, mm)", brush.TargetHeight * 1000, v => brush.TargetHeight = v / 1000, -10000, 10000, "0.#"));
                    break;
                case TerrainTool.Stamp:
                    BuildStampOptions(brush);
                    break;
                case TerrainTool.Terrace:   // [dunya-duzenleme]
                    Inspector.Children.Add(NumberField("Basamak yüksekliği (mm)", brush.TerraceStep * 1000, v => brush.TerraceStep = v / 1000, 1, 100000, "0.#"));
                    break;
                case TerrainTool.Paint:
                    BuildLayerList(brush, map);
                    Inspector.Children.Add(Action("Tüm araziyi bu katmanla kapla", () =>
                    {
                        map.History.BeginStroke("Kapla");
                        map.BeginModify(0, 0, map.Columns - 1, map.Rows - 1);
                        map.FillLayer(brush.Layer);
                        if (map.History.EndStroke(map)) Scene_TerrainCommitted("Kapla");
                    }));
                    break;
                case TerrainTool.Road:
                    Inspector.Children.Add(Caption("Yol"));
                    Inspector.Children.Add(NumberField("Genişlik (cm)", brush.RoadWidth * 100, v => brush.RoadWidth = v / 100, 5, 2000, "0.#"));
                    var flat = new CheckBox { Content = "Enine düzleştir", IsChecked = brush.RoadFlatten, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 4, 0, 6) };
                    flat.Click += (_, _) => brush.RoadFlatten = flat.IsChecked == true;
                    Inspector.Children.Add(flat);
                    Inspector.Children.Add(Action($"Yolu döşe (Enter) · {Scene.RoadPoints} nokta", () => Scene.FinishRoad(), primary: true));
                    BuildLayerList(brush, map);
                    break;
            }

            // Undo of strokes.
            Inspector.Children.Add(Caption("Geçmiş"));
            var hist = new WrapPanel();
            var undo = new Button { Content = "Geri al (Ctrl+Z)", Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 4), IsEnabled = map.History.CanUndo, ToolTip = map.History.UndoName };
            undo.Click += (_, _) => TerrainUndoRedo(false);
            var redo = new Button { Content = "Yinele (Ctrl+Y)", Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 4), IsEnabled = map.History.CanRedo, ToolTip = map.History.RedoName };
            redo.Click += (_, _) => TerrainUndoRedo(true);
            hist.Children.Add(undo);
            hist.Children.Add(redo);
            Inspector.Children.Add(hist);

            // Size.
            Inspector.Children.Add(Caption("Boyut ve çözünürlük"));
            double nw = map.Width, nd = map.Depth, nc = map.CellSize * 100;
            Inspector.Children.Add(NumberField("Genişlik (m)", nw, v => nw = v, 1, MaxGround));
            Inspector.Children.Add(NumberField("Derinlik (m)", nd, v => nd = v, 1, MaxGround));
            Inspector.Children.Add(NumberField("Hücre (cm)", nc, v => nc = v, 0.5, 500, "0.#"));
            Inspector.Children.Add(Action("Yeniden örnekle", () =>
            {
                var next = map.Resampled(nw, nd, nc / 100);
                Edit($"Arazi {next.Width:0.##} × {next.Depth:0.##} m, {next.CellSize * 100:0.#} cm", () =>
                {
                    world.Terrain = next;
                    world.Environment.Width = next.Width;
                    world.Environment.Depth = next.Depth;
                });
                RefreshTerrainPanel();
            }, "Yükseklikler ve boyalar yeni ızgaraya aktarılır (en fazla 2049 × 2049 nokta)."));
            TerrainExtendRow(world, map);
            Inspector.Children.Add(Action("Araziyi kaldır", () =>
            {
                _removedTerrain = world.Terrain;
                Edit("Arazi kaldırıldı", () => world.Terrain = null);
                RefreshTerrainPanel();
            }));
        }

        /// <summary>[dunya-duzenleme] The largest ground a side (m): 2049 points at 1 m cells.</summary>
        internal const double MaxGround = 2000;

        /// <summary>
        /// [dunya-duzenleme] Genişlet: so many metres added on one side, what is sculpted and painted staying where it is (the new
        /// ground carries on the edge's height and layer). An arrow a side; refused past 2049 × 2049 points.
        /// </summary>
        private void TerrainExtendRow(WorldDocument world, TerrainMap map)
        {
            double by = Math.Max(1, Math.Round(Math.Max(map.Width, map.Depth) / 2));
            Inspector.Children.Add(NumberField("Genişlet (m)", by, v => by = v, 0.1, MaxGround));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            void Side(string icon, string tip, double w, double e, double s, double n)
            {
                var b = new Button { Content = new Theme.Icon { Data = (Geometry)FindResource(icon), Size = 16 }, ToolTip = Shell.Lang.T(tip), Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 4, 8, 4) };
                b.Click += (_, _) =>
                {
                    var next = map.Extended(w * by, e * by, s * by, n * by);
                    if (next == null)
                    {
                        W.Status = Shell.Lang.T("Arazi en fazla 2049 × 2049 nokta olabilir; hücreyi büyütün");
                        return;
                    }

                    Edit($"Arazi genişletildi: {next.Width:0.##} × {next.Depth:0.##} m", () =>
                    {
                        world.Terrain = next;
                        world.Environment.Width = next.Width;
                        world.Environment.Depth = next.Depth;
                    });
                    Scene.FrameTerrain();
                    RefreshTerrainPanel();
                };
                row.Children.Add(b);
            }

            Side("I.ChevronLeft", "−X yönüne", 1, 0, 0, 0);
            Side("I.Chevron", "+X yönüne", 0, 1, 0, 0);
            Side("I.ChevronDown", "−Y yönüne", 0, 0, 1, 0);
            Side("I.ChevronUp", "+Y yönüne", 0, 0, 0, 1);
            Inspector.Children.Add(row);
        }

        private void BuildTerrainCreate(WorldDocument world)
        {
            var env = world.Environment;
            Inspector.Children.Add(Caption("Arazi oluştur", 0));
            Inspector.Children.Add(Tip("Yükseklik haritası tabanlı, şekillendirilebilir ve boyanabilir zemin. Fiziği gerçektir: tekerler eğimde, tümseklerde ve gevşek zeminde (kum, çakıl, çamur) batarak ve kayarak hareket eder."));
            double w = Math.Max(2, env.Width), d = Math.Max(2, env.Depth);
            // [dunya-duzenleme] a cell the size calls for: about 300 points a side, never finer than 0.5 cm
            double cell = Math.Max(2, Math.Round(Math.Max(w, d) / 300 * 100));
            int layer = TerrainLayers.IndexOf("grass");
            Inspector.Children.Add(NumberField("Genişlik (m)", w, v => w = v, 1, MaxGround));
            Inspector.Children.Add(NumberField("Derinlik (m)", d, v => d = v, 1, MaxGround));
            Inspector.Children.Add(NumberField("Hücre (cm)", cell, v => cell = v, 0.5, 500, "0.#"));
            var combo = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var l in TerrainLayers.All) combo.Items.Add(new ComboBoxItem { Content = l.Name, Tag = l.Index, IsSelected = l.Index == layer });
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is ComboBoxItem it) layer = (int)it.Tag;
            };
            Inspector.Children.Add(Labeled("Zemin", combo));
            Inspector.Children.Add(Action("Düz arazi oluştur", () => CreateTerrain(world, w, d, cell / 100, layer, false), primary: true));
            Inspector.Children.Add(Action("Engebeli arazi oluştur", () => CreateTerrain(world, w, d, cell / 100, layer, true)));
            if (_removedTerrain != null) Inspector.Children.Add(Action("Kaldırılan araziyi geri getir", () =>
            {
                var back = _removedTerrain;
                _removedTerrain = null;
                Edit("Arazi geri getirildi", () => world.Terrain = back);
                RefreshTerrainPanel();
            }));
            Inspector.Children.Add(Tip("Hazır şablonlar: Dosya → Yeni dünya → 'Arazi parkuru' veya 'Kapalı atölye'."));
        }

        private void CreateTerrain(WorldDocument world, double w, double d, double cell, int layer, bool bumpy)
        {
            var map = new TerrainMap(w, d, cell, 0, 0, TerrainLayers.Get(layer).Id);
            if (bumpy)
            {
                double s = Math.Max(map.Width, map.Depth);
                map.Fill((x, y) =>
                {
                    double big = 0.06 * s / 4 * TerrainSculpt.Fbm(x / s * 3 + 5.3, y / s * 3 - 2.1, 3);
                    double small = 0.012 * TerrainSculpt.Fbm(x * 4 + 1.7, y * 4 + 9.2, 3);
                    return Math.Max(0, big + 0.03 * s / 4) + small;
                });
            }

            Edit(bumpy ? "Engebeli arazi oluşturuldu" : "Arazi oluşturuldu", () =>
            {
                world.Terrain = map;
                world.Environment.Width = map.Width;
                world.Environment.Depth = map.Depth;
                world.Environment.Walls = false;
                foreach (var o in world.Objects.Where(o => o.Pose.Z < 0.002)) o.Pose.Z = map.Height(o.Pose.X, o.Pose.Y);
            });
            Scene.FrameTerrain();
            RefreshTerrainPanel();
        }

        private void BuildStampOptions(TerrainBrush brush)
        {
            Inspector.Children.Add(Caption("Damga"));
            var combo = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
            foreach (TerrainStamp s in Enum.GetValues(typeof(TerrainStamp))) combo.Items.Add(new ComboBoxItem { Content = WorldScene.StampName(s), Tag = s, IsSelected = s == brush.Stamp });
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is not ComboBoxItem it || (TerrainStamp)it.Tag == brush.Stamp) return;
                brush.Stamp = (TerrainStamp)it.Tag;
                // Typical sizes for robot-scale test courses.
                (brush.StampHeight, brush.StampLength, brush.StampWidth) = brush.Stamp switch
                {
                    TerrainStamp.Bump => (0.03, 0.3, 0.3),
                    TerrainStamp.Pothole => (0.04, 0.3, 0.3),
                    TerrainStamp.SpeedBump => (0.015, 0.12, 0.8),
                    TerrainStamp.Kerb => (0.04, 0.1, 1.0),
                    _ => (0.03, 0.4, 0.6)
                };
                RefreshTerrainPanel();
            };
            Inspector.Children.Add(Labeled("Şekil", combo));
            bool round = brush.Stamp == TerrainStamp.Bump || brush.Stamp == TerrainStamp.Pothole;
            Inspector.Children.Add(NumberField(brush.Stamp == TerrainStamp.Pothole ? "Derinlik (mm)" : "Yükseklik (mm)", brush.StampHeight * 1000, v => brush.StampHeight = v / 1000, 0.5, 5000, "0.#"));
            Inspector.Children.Add(NumberField(round ? "Çap (mm)" : "Boy, ilerleme yönünde (mm)", brush.StampLength * 1000, v => brush.StampLength = v / 1000, 5, 20000, "0"));
            if (!round)
            {
                Inspector.Children.Add(NumberField("Genişlik (mm)", brush.StampWidth * 1000, v => brush.StampWidth = v / 1000, 5, 20000, "0"));
                Inspector.Children.Add(NumberField("Yön (°)  Q / E", brush.Angle, v => brush.Angle = v, -360, 360, "0"));
            }

        }

        /// <summary>[perf] The bench's terrain edit (ROBOTWIN_BENCH_TERRAIN=1): a Yükselt stroke dragged across the ground, as by mouse.</summary>
        internal void TerrainStrokeForBench()
        {
            if (World?.Terrain is not { } map) return;
            var b = Scene.Brush;
            map.History.BeginStroke("Yükselt");
            for (int i = 0; i < 120; i++)
                TerrainSculpt.Raise(map, b, map.CenterX - map.Width * 0.3 + i * map.Width * 0.6 / 120, map.CenterY + Math.Sin(i * 0.1) * 2, TerrainSculpt.RaiseRate(b) / 60);
            if (map.History.EndStroke(map)) Scene_TerrainCommitted("Yükselt");
        }

        private void Scene_TerrainCommitted(string name)
        {
            _terrainQuiet = true;
            try
            {
                W.CommitWorldChange("Arazi: " + name);
            }
            finally
            {
                _terrainQuiet = false;
            }

            RefreshTerrainPanel();
        }

        // ================================================================ undo, keys

        private bool TerrainUndoActive => _terrainMode && World?.Terrain != null;

        /// <summary>Toolbar/keyboard undo hook: in the Arazi tab, undo terrain strokes.</summary>
        private bool TerrainUndoRedo(bool redo)
        {
            if (!TerrainUndoActive) return false;
            var name = Scene.TerrainUndo(redo);
            W.Status = name == null ? (redo ? "Yinelenecek arazi adımı yok" : "Geri alınacak arazi adımı yok") : (redo ? "Yinelendi: " : "Geri alındı: ") + name;
            return true;
        }

        /// <summary>Keyboard hook (before the page's own keys).</summary>
        private bool TerrainKeys(KeyEventArgs e)
        {
            if (e.OriginalSource is TextBox) return false;
            bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            if (e.Key == Key.Escape && Scene.PendingProp != null)
            {
                Scene.PendingProp = null;
                return true;
            }

            if (!TerrainUndoActive) return false;
            var b = Scene.Brush;
            switch (e.Key)
            {
                case Key.Z when ctrl:
                    return TerrainUndoRedo(false);
                case Key.Y when ctrl:
                    return TerrainUndoRedo(true);
                case Key.Enter:
                    Scene.FinishRoad();
                    RefreshTerrainPanel();
                    return true;
                case Key.Back:
                    Scene.RemoveLastRoadPoint();
                    return true;
                case Key.Escape:
                    Scene.CancelRoad();
                    return true;
                case Key.OemOpenBrackets:
                    b.Radius = Math.Max(0.01, b.Radius / 1.25);
                    RefreshTerrainPanel();
                    return true;
                case Key.OemCloseBrackets:
                    b.Radius = Math.Min(25, b.Radius * 1.25);
                    RefreshTerrainPanel();
                    return true;
                case Key.Q when !ctrl:
                case Key.E when !ctrl:
                    b.Angle = (b.Angle + (e.Key == Key.Q ? -15 : 15) + 360) % 360;
                    RefreshTerrainPanel();
                    return true;
            }

            if (ctrl) return false;
            string k = e.Key switch
            {
                >= Key.D0 and <= Key.D9 => ((int)(e.Key - Key.D0)).ToString(CultureInfo.InvariantCulture),
                >= Key.NumPad0 and <= Key.NumPad9 => ((int)(e.Key - Key.NumPad0)).ToString(CultureInfo.InvariantCulture),
                Key.Y => "Y",
                Key.U => "U",
                Key.I => "I",
                Key.O => "O",
                _ => string.Empty
            };
            foreach (var (tool, key) in ToolKeys)
            {
                if (key != k) continue;
                Scene.TerrainTool = tool;
                Scene.CancelRoad();
                RefreshTerrainPanel();
                return true;
            }

            return false;
        }

        // ================================================================ inspector: editor flags, prop size

        private void EditorSection(WorldDocument world, WorldObject o)
        {
            Inspector.Children.Add(Caption("Düzenleyici"));
            if (WorldBuilding.PropOf(o) is { } def)
            {
                var size = TerrainProps.SizeOf(o.Parameters, def);
                Inspector.Children.Add(Vector3Row("Boyut X · Y · Z (mm)", size.X * 1000, size.Y * 1000, size.Z * 1000, (x, y, z) =>
                    Edit($"{o.Name} boyutu değişti", () => WorldBuilding.ResizeProp(o, new Vec3(x / 1000, y / 1000, z / 1000)))));
            }

            var hidden = new CheckBox { Content = "Gizle", IsChecked = WorldBuilding.IsHidden(o), Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 6) };
            hidden.Click += (_, _) => Edit(hidden.IsChecked == true ? $"{o.Name} gizlendi" : $"{o.Name} gösterildi", () => WorldBuilding.SetHidden(o, hidden.IsChecked == true));
            Inspector.Children.Add(hidden);
            var locked = new CheckBox { Content = "Kilitle", IsChecked = WorldBuilding.IsLocked(o), Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 6) };
            locked.Click += (_, _) => Edit(locked.IsChecked == true ? $"{o.Name} kilitlendi" : $"{o.Name} kilidi açıldı", () => WorldBuilding.SetLocked(o, locked.IsChecked == true));
            Inspector.Children.Add(locked);

            var group = new TextBox { Text = WorldBuilding.GroupOf(o) ?? string.Empty, Tag = "grup adı (aynı adlı nesneler birlikte taşınır)" };
            group.LostFocus += (_, _) =>
            {
                string g = group.Text.Trim();
                if (g != (WorldBuilding.GroupOf(o) ?? string.Empty)) Edit(g.Length == 0 ? $"{o.Name} gruptan çıktı" : $"{o.Name} → {g}", () => WorldBuilding.SetGroup(o, g));
            };
            Inspector.Children.Add(Labeled("Grup", group));
            int mates = WorldBuilding.GroupMates(world, o).Count;
            if (mates > 0) Inspector.Children.Add(Note($"Grupta {mates} nesne daha"));
            else Inspector.Children.Add(Action("Yeni grup başlat", () => Edit("Grup oluşturuldu", () => WorldBuilding.SetGroup(o, WorldBuilding.NewGroupName(world)))));

            if (world.Terrain != null)
            {
                Inspector.Children.Add(Action("Zemine oturt", () => Edit($"{o.Name} zemine oturtuldu", () =>
                {
                    double z = world.Terrain.Height(o.Pose.X, o.Pose.Y);
                    world.MoveAssembly(o, 0, 0, z - o.Pose.Z);
                })));
                if (world.MountedOn(o.Id).Count == 0)
                    Inspector.Children.Add(Action("Eğime hizala", () => Edit($"{o.Name} eğime hizalandı", () => WorldBuilding.PlaceOnGround(world, o, true))));
            }

        }

        /// <summary>Delete hook: locked objects are kept.</summary>
        private bool DeleteBlocked(WorldObject o)
        {
            if (!WorldBuilding.IsLocked(o)) return false;
            W.Status = $"{o.Name} kilitli";
            return true;
        }

        // ================================================================ snapshot hooks

        /// <summary>"--fault arazi-parkuru+arazi" shows the sculpt mode, "+boya" the paint mode, "+yakın" a close camera.</summary>
        private string? ParseTerrainSnapshot(string? template)
        {
            _snapshotTerrainMode = null;
            if (template == null) return null;
            int plus = template.IndexOf('+');
            if (plus < 0) return template;
            _snapshotTerrainMode = template.Substring(plus + 1);
            return template.Substring(0, plus);
        }

        private void FinishTerrainSnapshot(bool simulated)
        {
            var world = World;
            if (world?.Terrain is not { } map) return;
            string mode = _snapshotTerrainMode ?? string.Empty;
            if (mode == "arazi" || mode == "boya")
            {
                Scene.TerrainTool = mode == "boya" ? TerrainTool.Paint : TerrainTool.Raise;
                Scene.Brush.Layer = TerrainLayers.IndexOf("mud");
                Scene.Brush.Radius = 0.45;
                SetTerrainMode(true);
                Scene.LookAt(new System.Windows.Media.Media3D.Point3D(1.2, 0.6, 0.1), 4.2, 0.62, 1.05);
                Scene.ShowBrushAt(1.6, 1.0);
                return;
            }

            if (simulated || mode == "yakın")
            {
                // Follow the car: the first moving object.
                var first = world.Objects.FirstOrDefault(o => !o.IsStatic && !WorldBuilding.IsProp(o));
                var pose = first != null ? _session.Physics?.PoseOf(first.Id) : null;
                double x = pose?.Position.X ?? first?.Pose.X ?? 0, y = pose?.Position.Y ?? first?.Pose.Y ?? 0;
                Scene.LookAt(new System.Windows.Media.Media3D.Point3D(x + 0.5, y, map.Height(x, y)), 2.2, 0.5, 1.25);
                return;
            }

            Scene.FrameTerrain();
        }
    }
}
