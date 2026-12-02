using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [fir-isi] The Heat card of a part that carries one (Bileşen ekle → Isı, or the heat brush): the temperature it starts
    /// at, a heat source (W into its body, constant) and a thermostat (holds it at a temperature, putting in or taking out
    /// what it needs, the source's watts its limit when both are set), from the core's "temperature", "heat.w" and
    /// "heat.hold" (Sandbox/WorldPhysics.Sources.cs); while the world runs, the power it applies. A liquid's heat is its own
    /// node: it has only the starting temperature.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>
        /// [r-esdeger] A snapshot's world: a 30 mm steel block giving off 200 W holds a 150 × 30 × 3 mm aluminium fin, so the
        /// physics solves the temperature inside the fin cell by cell (a section and an iso-surface show it).
        /// </summary>
        private static RobotTwin.CoreSim.Sandbox.WorldDocument HeatFinWorld()
        {
            var w = new RobotTwin.CoreSim.Sandbox.WorldDocument { Title = "Isı kanadı" };
            w.Environment.AmbientC = 20;
            const double h = 0.05, t = 0.003;
            var block = w.AddBody("box", 0.03, 0.03, 0.03, new RobotTwin.CoreSim.Sandbox.WorldPose { X = -0.015, Z = h - 0.0135 }, "ÇELİK");
            block.Name = "Isıtıcı blok";
            block.IsStatic = true;
            block.Parameters["heat.w"] = "200";
            var fin = w.AddBody("box", 0.15, 0.03, t, new RobotTwin.CoreSim.Sandbox.WorldPose { X = 0.075, Z = h }, "ALÜMİNYUM");
            fin.Name = "Alüminyum kanat";
            fin.IsStatic = true;
            w.Joints.Add(new RobotTwin.CoreSim.Sandbox.WorldJoint { Id = "held", Kind = RobotTwin.CoreSim.Sandbox.WorldJointKind.Fixed, ObjectA = fin.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = h + t / 2 });
            return w;
        }

        private TextBlock? _heatSourceLive;
        private string? _heatSourceId;

        internal static bool HasHeat(WorldObject o) =>
            o.Parameters.ContainsKey("temperature") || o.Parameters.ContainsKey("heat.w") || o.Parameters.ContainsKey("heat.hold");

        private static string InvText(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static double ParamOr(WorldObject o, string key, double fallback) =>
            o.Parameters.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

        private void HeatSection(WorldDocument world, WorldObject o)
        {
            _heatSourceLive = null;
            _heatSourceId = null;
            if (!HasHeat(o)) return;   // else under "Bileşen ekle"
            void Remove()
            {
                o.Parameters.Remove("temperature");
                o.Parameters.Remove("heat.w");
                o.Parameters.Remove("heat.hold");
            }

            Inspector.Children.Add(FeatureHeader("Isı", "Isı kaldırıldı", Remove));
            double ambient = world.Environment.AmbientC;
            Inspector.Children.Add(NumberField("Başlangıç sıcaklığı (°C)", ParamOr(o, "temperature", ambient), v => Edit("Başlangıç sıcaklığı değişti", () =>
            {
                if (Math.Abs(v - ambient) < 1e-9 && (o.Parameters.ContainsKey("heat.w") || o.Parameters.ContainsKey("heat.hold"))) o.Parameters.Remove("temperature");
                else o.Parameters["temperature"] = InvText(v);
            }), -60, 1500, "0.#"));
            if (WorldPhysics.IsLiquid(o)) return;   // a liquid's heat is its own node
            Inspector.Children.Add(NumberField("Isı kaynağı (W, 0 = yok)", ParamOr(o, "heat.w", 0), v => Edit("Isı kaynağı değişti", () =>
            {
                if (v == 0) o.Parameters.Remove("heat.w");
                else o.Parameters["heat.w"] = InvText(v);
            }), -10000, 10000, "0.##"));
            bool hold = o.Parameters.ContainsKey("heat.hold");
            var thermostat = new CheckBox { Content = Lang.T("Termostat: bu sıcaklıkta tut"), IsChecked = hold, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 2, 0, 6),
                ToolTip = Lang.T("Parçayı yazılan sıcaklıkta tutmak için gereken ısıyı verir ya da alır; ısı kaynağı da yazılıysa onun wattı her iki yönde sınırdır") };
            thermostat.Click += (_, _) => Edit(thermostat.IsChecked == true ? "Termostat açıldı" : "Termostat kapandı", () =>
            {
                if (thermostat.IsChecked == true) o.Parameters["heat.hold"] = InvText(ParamOr(o, "temperature", ambient + 25));
                else o.Parameters.Remove("heat.hold");
            });
            Inspector.Children.Add(thermostat);
            if (hold)
                Inspector.Children.Add(NumberField("Tutulan sıcaklık (°C)", ParamOr(o, "heat.hold", ambient), v => Edit("Termostat değişti", () => o.Parameters["heat.hold"] = InvText(v)), -60, 1500, "0.#"));
            if (o.Parameters.ContainsKey("heat.w") || hold)
            {
                _heatSourceLive = new TextBlock { Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
                _heatSourceId = o.Id;
                Inspector.Children.Add(_heatSourceLive);
                UpdateHeatSourceLive();
            }
        }

        private void UpdateHeatSourceLive()
        {
            if (_heatSourceLive == null || _heatSourceId == null) return;
            var physics = _session.State == RobotWin.Studio.Simulation.SimState.Stopped ? null : _session.Physics;
            _heatSourceLive.Text = physics == null
                ? Lang.T("Çalışırken uygulanan güç burada görünür.")
                : string.Format(CultureInfo.CurrentCulture, Lang.T("Uygulanan güç: {0:0.##} W"), physics.HeatSourcePower(_heatSourceId));
        }

        // ================================================================ a liquid's tap

        private TextBlock? _sourceLive;
        private string? _sourceId;

        /// <summary>[fir-sivi] A liquid body as a tap (the core's liquid.flow, .dir, .max, liquid.empty): its fields, what has run.</summary>
        private void LiquidSourceFields(WorldObject o)
        {
            _sourceLive = null;
            _sourceId = null;
            bool tap = o.Parameters.ContainsKey("liquid.flow");
            var on = new CheckBox { Content = Lang.T("Musluk: sıvı akıtan kaynak"), IsChecked = tap, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 4, 0, 6),
                ToolTip = Lang.T("Çalışırken seçilen yüzünden bu debiyle sıvı akar: musluk, hortum, sızıntı") };
            on.Click += (_, _) => Edit(on.IsChecked == true ? "Musluk açıldı" : "Musluk kapandı", () =>
            {
                if (on.IsChecked == true)
                {
                    o.Parameters["liquid.flow"] = "1";
                    o.Parameters["liquid.flow.dir"] = "-z";
                }
                else
                {
                    o.Parameters.Remove("liquid.flow");
                    o.Parameters.Remove("liquid.flow.dir");
                    o.Parameters.Remove("liquid.flow.max");
                }
            });
            Inspector.Children.Add(on);
            if (!tap) return;
            Inspector.Children.Add(NumberField("Debi (L/dk)", ParamOr(o, "liquid.flow", 1), v => Edit("Debi değişti", () => o.Parameters["liquid.flow"] = InvText(v)), 0.001, 1000, "0.###"));
            Inspector.Children.Add(NumberField("En çok (L, 0 = parçacık sınırına kadar)", ParamOr(o, "liquid.flow.max", 0), v => Edit("Musluğun sınırı değişti", () =>
            {
                if (v <= 0) o.Parameters.Remove("liquid.flow.max");
                else o.Parameters["liquid.flow.max"] = InvText(v);
            }), 0, 1000, "0.###"));
            string dir = o.Parameters.TryGetValue("liquid.flow.dir", out var d) ? d : "+z";
            var face = new ComboBox { MinWidth = 150 };
            foreach (var (key, label) in new[] { ("-z", "Alt yüz (aşağı akar)"), ("+z", "Üst yüz"), ("+x", "+X yüzü"), ("-x", "−X yüzü"), ("+y", "+Y yüzü"), ("-y", "−Y yüzü") })
                face.Items.Add(new ComboBoxItem { Content = Lang.T(label), Tag = key, IsSelected = key == dir });
            face.SelectionChanged += (_, _) =>
            {
                if (face.SelectedItem is ComboBoxItem { Tag: string key } && key != dir) Edit("Musluğun yönü değişti", () => o.Parameters["liquid.flow.dir"] = key);
            };
            Inspector.Children.Add(Labeled("Aktığı yüz", face));
            var empty = new CheckBox { Content = Lang.T("Boş başlar (yalnız akan gelir)"), IsChecked = o.Parameters.TryGetValue("liquid.empty", out var e) && e == "true", Margin = new Thickness(0, 2, 0, 6) };
            empty.Click += (_, _) => Edit("Musluğun başlangıcı değişti", () =>
            {
                if (empty.IsChecked == true) o.Parameters["liquid.empty"] = "true";
                else o.Parameters.Remove("liquid.empty");
            });
            Inspector.Children.Add(empty);
            _sourceLive = new TextBlock { Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            _sourceId = o.Id;
            Inspector.Children.Add(_sourceLive);
            UpdateLiquidSourceLive();
        }

        private void UpdateLiquidSourceLive()
        {
            if (_sourceLive == null || _sourceId == null) return;
            var physics = _session.State == RobotWin.Studio.Simulation.SimState.Stopped ? null : _session.Physics;
            _sourceLive.Text = physics == null
                ? Lang.T("Çalışırken akan miktar burada görünür.")
                : string.Format(CultureInfo.CurrentCulture, Lang.T("Akan: {0:0.#} ml"), physics.LiquidSourceEmitted(_sourceId) * 1e6);
        }
    }
}
