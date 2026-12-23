using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [ui-agac-ortam] The world's environment at the top of the scene tree: the light, the floor, the wind (while it blows), gravity
    /// and the saved cameras. A row picked opens its settings in the inspector and draws its direction in the view; a camera
    /// row takes the view to it. Before, they were set in the Ortam tab alone and never seen in the tree.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>The environment row picked ("light", "floor", "wind", "gravity", "camera:N"); null: none.</summary>
        private string? _envPick;


        private void EnvironmentSection(WorldDocument world)
        {
            if (world.IsAssembly) return;
            var se = world.Environment.Sensing;
            var wind = world.Sdk.Wind;
            var rows = new List<(string Key, Kind Kind, string Title, string Note)>
            {
                ("light", Kind.Light, Lang.T("Güneş"), string.Format(CultureInfo.CurrentCulture, "{0:0}° · {1:0}° · %{2:0}",
                    se?.LightElevationDeg ?? SensingEnvironment.DefaultElevationDeg, se?.LightAzimuthDeg ?? SensingEnvironment.DefaultAzimuthDeg, world.RoomLight * 100)),
            };
            rows.Add(("floor", Kind.Floor, Lang.T("Zemin"), FloorNote(world)));   // [sonsuz-taban]
            if (wind.Speed > 0 || Math.Abs(wind.Vertical) > 0)
                rows.Add(("wind", Kind.Wind, Lang.T("Rüzgâr"), string.Format(CultureInfo.CurrentCulture, "{0:0.##} m/s · {1:0}°", wind.Speed, wind.DirectionDeg)));
            rows.Add(("gravity", Kind.Gravity, Lang.T("Yerçekimi"), string.Format(CultureInfo.CurrentCulture, "{0:0.##} m/s²", world.Environment.Gravity)));
            // [adaptif-adim] the mechanics' substeps: fixed, or each body at what its own error estimate allows
            rows.Add(("step", Kind.Step, Lang.T("Fizik adımı"), world.Environment.AdaptiveStep
                ? Lang.T("uyarlanabilir") + string.Format(CultureInfo.CurrentCulture, " · {0:0.##} mm/s", world.Environment.RunStepTolerance * 1000)
                : Lang.T("sabit")));
            var views = world.CameraViews ?? new List<WorldCameraView>();
            for (int i = 0; i < views.Count; i++) rows.Add(("camera:" + i.ToString(Inv), Kind.Camera, Lang.Name(views[i].Name), Lang.T("kamera")));
            // [b53-bos-panel] folded until it is asked for, so the tree begins with the objects; with none it is all there is
            if (!Section(world.Objects.Count > 0 ? "§env" : "§env-only", "Ortam", rows.Count)) return;
            foreach (var (key, kind, title, note) in rows)
            {
                string k = key;
                TreePanel.Children.Add(TreeRow(0, kind, title, note, false, false, null, null, () => PickEnvironment(k), null, _envPick == k));
            }
        }

        /// <summary>An environment row picked: nothing else selected, its settings in the inspector, its direction in the view.</summary>
        private void PickEnvironment(string key)
        {
            if (Scene.Selected != null) Scene.Select(null);   // the selection's handler lets the pick go: picked after it
            _treeLink = null;
            ForgetRopePick();   // [ip-cizim]
            _envPick = key;
            _collapsed.Remove("§env");
            if (CameraOf(key) is { } view) GoToCameraView(view);
            ShowEnvironmentArrow();
            BuildTree();
            BuildInspector();
        }

        /// <summary>Lets go of the picked environment row (another thing was picked).</summary>
        private void ForgetEnvironmentPick()
        {
            if (_envPick == null) return;
            _envPick = null;
            Scene.ShowDirection(null, Colors.Transparent);
            Scene.SunHandle = null;
        }

        /// <summary>[isik] The exposure a camera would take of the world: its brightest light (the room's or the sun's) at full white.</summary>
        private static double SuggestedExposure(WorldDocument world)
        {
            var se = world.Environment.Sensing ?? new SensingEnvironment();
            double lux = Math.Max(1, Math.Max(se.AmbientLux * Math.Max(0, Math.Min(1, world.RoomLight)), se.SunLux));
            return Math.Round(Math.Log(lux / (1.2 * Math.PI), 2), 1);
        }

        private WorldCameraView? CameraOf(string? key)
        {
            if (key == null || !key.StartsWith("camera:", StringComparison.Ordinal) || World?.CameraViews is not { } views) return null;
            return int.TryParse(key.Substring(7), NumberStyles.Integer, Inv, out int i) && i >= 0 && i < views.Count ? views[i] : null;
        }

        /// <summary>The picked row's direction: the sun's handle and its line to where the view looks, where the wind blows, gravity down.</summary>
        private void ShowEnvironmentArrow()
        {
            var world = World;
            Vec3? along = null;
            string brush = "B.TextSecondary";
            if (world != null)
            {
                switch (_envPick)
                {
                    case "wind":
                    {
                        var w = world.Sdk.Wind;
                        double d = w.DirectionDeg * Math.PI / 180;
                        along = new Vec3(w.Speed * Math.Cos(d), w.Speed * Math.Sin(d), w.Vertical);
                        brush = "B.Info";
                        break;
                    }

                    case "gravity":
                        along = world.Environment.Gravity > 0 ? new Vec3(0, 0, -1) : null;
                        break;
                }
            }

            var colour = FindResource(brush) is SolidColorBrush b ? b.Color : Colors.Gray;
            Scene.ShowDirection(along, colour);
            // [isik] the sun picked: a handle where it stands, dragged round the sky
            Scene.SunHandle = _envPick == "light" && world != null && !world.IsAssembly ? (world.Environment.Sensing ?? new SensingEnvironment()).ToSun() : null;
        }

        /// <summary>The picked environment row's settings in the inspector; false when none is picked.</summary>
        private bool EnvironmentCard(WorldDocument world)
        {
            if (_envPick == null || world.IsAssembly) return false;
            ShowEnvironmentArrow();   // after an edit too: the arrow follows the new direction
            var env = world.Environment;
            SensingEnvironment Se() => env.Sensing ??= new SensingEnvironment { FloorReflectance = 0.3, FloorGloss = 0.02 };
            void Add(UIElement e) => Inspector.Children.Add(e);
            switch (_envPick)
            {
                case "light":
                {
                    // [isik] the sun: where it stands (the view's handle drags it round the sky) and its own lux; the room's
                    // light; the exposure the view draws every light through
                    var se = env.Sensing ?? new SensingEnvironment();
                    Add(Caption("Güneş", 0));
                    Add(NumberField("Güneş (lx)", se.SunLux, v => Edit("Güneş değişti", () => Se().SunLux = Math.Max(0, v)), 0, 150000, "0"));
                    Add(NumberField("Yükseklik (°)", se.LightElevationDeg, v => Edit("Işık yönü değişti", () => Se().LightElevationDeg = v), 0, 90, "0"));
                    Add(NumberField("Yön (° +X'ten)", se.LightAzimuthDeg, v => Edit("Işık yönü değişti", () => Se().LightAzimuthDeg = v), -360, 360, "0"));
                    Add(Caption("Oda"));
                    Add(NumberField("Oda ışığı (%)", world.RoomLight * 100, v => Edit($"Oda ışığı %{v:0}", () => world.RoomLight = v / 100), 0, 300, "0"));
                    Add(NumberField("Ortam ışığı (lx)", se.AmbientLux, v => Edit("Ortam ışığı değişti", () => Se().AmbientLux = v), 0, 120000, "0"));
                    Add(Caption("Pozlama"));
                    var manual = new CheckBox { Content = Lang.T("Elle"), IsChecked = world.Exposure != null, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 6) };
                    manual.Click += (_, _) =>
                    {
                        bool on = manual.IsChecked == true;
                        Edit(on ? "Pozlama elle" : "Pozlama otomatik", () => world.Exposure = on ? SuggestedExposure(world) : null);
                    };
                    Add(manual);
                    if (world.Exposure is { } ev)
                        Add(NumberField("Pozlama (EV100)", ev, v => Edit("Pozlama değişti", () => world.Exposure = v), -6, 20, "0.#"));
                    return true;
                }

                case "wind":
                {
                    var wind = world.Sdk.Wind;
                    Add(Caption("Rüzgâr", 0));
                    Add(NumberField("Ortalama hız (m/s)", wind.Speed, v => SdkEdit("Rüzgâr hızı değişti", () => wind.Speed = v), 0, 100, "0.##"));
                    Add(NumberField("Estiği yön (°)", wind.DirectionDeg, v => SdkEdit("Rüzgâr yönü değişti", () => wind.DirectionDeg = v), -360, 360, "0.#"));
                    Add(NumberField("Dikey bileşen (m/s, + yukarı)", wind.Vertical, v => SdkEdit("Dikey rüzgâr değişti", () => wind.Vertical = v), -50, 50, "0.##"));
                    return true;
                }

                case "floor":   // [sonsuz-taban] Pages/WorldPage.Floor.cs
                    Add(Caption("Zemin", 0));
                    FloorFields(world, Add);
                    return true;

                case "gravity":
                    Add(Caption("Yerçekimi", 0));
                    Add(NumberField("Yerçekimi (m/s²)", env.Gravity, v => Edit("Yerçekimi değişti", () => env.Gravity = v), 0, 100, "0.##"));
                    return true;

                case "step":
                {
                    // [adaptif-adim] Sandbox: WorldSpec.StepMode / StepTolerance, read when the run is built
                    Add(Caption("Fizik adımı", 0));
                    var mode = new ComboBox();
                    mode.Items.Add(new ComboBoxItem { Content = Lang.T("Sabit") });
                    mode.Items.Add(new ComboBoxItem { Content = Lang.T("Uyarlanabilir") });
                    mode.SelectedIndex = env.AdaptiveStep ? 1 : 0;
                    mode.SelectionChanged += (_, _) =>
                    {
                        bool adaptive = mode.SelectedIndex == 1;
                        if (adaptive != env.AdaptiveStep) Edit("Fizik adımı değişti", () => env.StepMode = adaptive ? "adaptive" : null);
                    };
                    Add(Labeled(Lang.T("Adım"), mode));
                    if (!env.AdaptiveStep) return true;
                    // the tolerance on a logarithmic slider (0.1–30 mm/s), typed in mm/s
                    var tolerance = new Slider { Minimum = -1, Maximum = Math.Log10(30), Value = Math.Log10(Math.Clamp(env.RunStepTolerance * 1000, 0.1, 30)), VerticalAlignment = VerticalAlignment.Center };
                    void Commit()
                    {
                        double mmps = Math.Pow(10, tolerance.Value);
                        if (Math.Abs(mmps - env.RunStepTolerance * 1000) > 1e-9) Edit("Tolerans değişti", () => env.StepTolerance = mmps / 1000);
                    }

                    tolerance.PreviewMouseUp += (_, _) => Commit();
                    var box = RobotWin.Studio.Theme.SliderInput.Create(tolerance, "0.##", " mm/s", v => Math.Pow(10, v), x => Math.Log10(Math.Max(1e-6, x)), committed: Commit, width: 86);   // [slider-input]
                    var toleranceRow = new DockPanel();
                    DockPanel.SetDock(box, Dock.Right);
                    toleranceRow.Children.Add(box);
                    toleranceRow.Children.Add(tolerance);
                    Add(Labeled(Lang.T("Tolerans"), toleranceRow));
                    return true;
                }
            }

            if (CameraOf(_envPick) is not { } view) return false;
            Add(Caption("Kamera", 0));
            var name = new TextBox { Text = view.Name, Margin = new Thickness(0, 0, 0, 8) };
            name.LostFocus += (_, _) =>
            {
                string n = name.Text.Trim();
                if (n.Length > 0 && n != view.Name) Edit(Lang.T("Kamera adı değişti"), () => view.Name = n);
            };
            Add(name);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var go = new Button { Content = Lang.T("Görünüme geç"), Margin = new Thickness(0, 0, 6, 0) };
            go.SetResourceReference(StyleProperty, "Btn.Ghost");
            go.Click += (_, _) => GoToCameraView(view);
            row.Children.Add(go);
            var remove = new Button { Content = Lang.T("Sil") };
            remove.SetResourceReference(StyleProperty, "Btn.Ghost");
            remove.Click += (_, _) =>
            {
                _envPick = null;
                Edit(Lang.T("Kamera görünümü silindi: ") + view.Name, () =>
                {
                    world.CameraViews!.Remove(view);
                    if (world.CameraViews.Count == 0) world.CameraViews = null;
                });
            };
            row.Children.Add(remove);
            Add(row);
            return true;
        }

        /// <summary>
        /// [ui-agac-ortam] --fault tree-env: the servo arm with a breeze and a saved camera; the wind row picked. Writes the
        /// environment rows, the inspector's fields and whether the arrow is drawn.
        /// </summary>
        internal string EnvironmentTreeSnapshot()
        {
            var world = World;
            if (world == null) return "no world";
            world.Sdk.Wind.Speed = 3;
            world.Sdk.Wind.DirectionDeg = 45;
            world.CameraViews = new List<WorldCameraView> { new WorldCameraView { Name = "Üstten", Target = new double[] { 0, 0, 0 }, Distance = 0.8, Yaw = 0, Pitch = 80 } };
            PickEnvironment("wind");
            var rows = TreePanel.Children.OfType<FrameworkElement>().Count();
            int fields = Inspector.Children.OfType<FrameworkElement>().Count();
            string first = string.Join(" | ", new[] { "light", "floor", "wind", "gravity", "camera:0" }.Select(k => k + (k == _envPick ? "*" : string.Empty)));
            return $"rows {rows}, inspector {fields}, arrow {Scene.DirectionShown}, picked {first}";
        }
    }
}
