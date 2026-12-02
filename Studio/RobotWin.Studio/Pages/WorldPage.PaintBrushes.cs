using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [fir-sivi] The liquid brush in the Mechanical tab's liquids: which liquid, how full a cup fills, how deep a poured
    /// layer is; a cup clicked is filled (a cylinder of the liquid inside its wall, on its bottom), a rectangle dragged on
    /// the floor or a part's top becomes a layer of the liquid there. [fir-isi] The heat brush in the Environment tab: the
    /// temperature it paints; the objects a stroke passes over start the world at it ("temperature", what the heat
    /// network, the liquids and the ledger read), with Ctrl they start at the room's again. One undo takes a stroke back.
    /// </summary>
    public partial class WorldPage
    {
        private static string _brushLiquid = "water";
        private static string _liquidMode = "fill", _heatMode = "start";
        private static double _tapFlow = 1, _tapMost = 0.5, _heatWatts = 10;

        private void LiquidBrushPalette()
        {
            Palette.Children.Add(Caption("Sıvı fırçası"));
            var on = new CheckBox
            {
                Content = Lang.T("Sıvı fırçası: kabı tıkla ya da yüzeye sürükle"), IsChecked = Scene.LiquidBrushOn, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 4, 0, 6),
                ToolTip = Lang.T("Bir bardağa ya da kâseye tıklamak onu seçilen sıvıyla doldurur; zemine ya da bir parçanın üstüne sürüklemek oraya bir sıvı tabakası serer, gerçekte olduğu gibi yayılır. Sağ tuş ya da Esc fırçayı bırakır."),
            };
            on.Click += (_, _) =>
            {
                Scene.LiquidBrushOn = on.IsChecked == true;
                W.Status = Scene.LiquidBrushOn ? "Sıvı fırçası: bir kabı tıklayın ya da bir yüzeye sürükleyin · Esc bitirir" : "Sıvı fırçası bırakıldı";
            };
            Palette.Children.Add(on);
            var kind = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var k in LiquidKind.All) kind.Items.Add(new ComboBoxItem { Content = Lang.T(k.Name), Tag = k.Id, IsSelected = k.Id == _brushLiquid });
            kind.SelectionChanged += (_, _) =>
            {
                if (kind.SelectedItem is ComboBoxItem { Tag: string id }) _brushLiquid = id;
            };
            Palette.Children.Add(Labeled("Sıvı", kind));
            var mode = new Theme.Segmented(new[] { ("fill", Lang.T("Doldur")), ("source", Lang.T("Musluk")) }, _liquidMode)
            {
                Margin = new Thickness(0, 0, 0, 6), ToolTip = Lang.T("Doldur: kabı doldurur ya da tabaka serer · Musluk: tıklanan yerin ya da kabın üstüne akan bir kaynak koyar"),
            };
            mode.Changed += v =>
            {
                _liquidMode = v;
                Scene.LiquidBrushText = v == "source" ? Lang.T($"musluk, {_tapFlow:0.###} L/dk") : string.Empty;
                BuildPalette();
            };
            Palette.Children.Add(Labeled("Ne yapar", mode));
            Scene.LiquidBrushText = _liquidMode == "source" ? Lang.T($"musluk, {_tapFlow:0.###} L/dk") : string.Empty;
            if (_liquidMode == "source")
            {
                Palette.Children.Add(NumberField("Debi (L/dk)", _tapFlow, v => _tapFlow = Math.Max(0.001, v), 0.001, 1000, "0.###"));
                Palette.Children.Add(NumberField("En çok (L, 0 = sınırsız)", _tapMost, v => _tapMost = Math.Max(0, v), 0, 1000, "0.###"));
                return;
            }

            Palette.Children.Add(NumberField("Kabın doluluğu (%)", Scene.FillLevel * 100, v => Scene.FillLevel = Math.Max(0.05, Math.Min(1, v / 100)), 5, 100, "0"));
            Palette.Children.Add(NumberField("Serilen tabakanın derinliği (mm)", Scene.PourDepth * 1000, v => Scene.PourDepth = Math.Max(0.001, Math.Min(0.2, v / 1000)), 1, 200, "0.#"));
        }

        private void HeatBrushPalette()
        {
            Palette.Children.Add(Caption("Isı fırçası"));
            var on = new CheckBox
            {
                Content = Lang.T("Isı fırçası: nesnelere başlangıç sıcaklığı boya"), IsChecked = Scene.HeatBrushOn, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 4, 0, 6),
                ToolTip = Lang.T("Sol tuşla sürükleyin: dairenin altından geçen nesneler dünya başlarken bu sıcaklıkta olur (ısıl testler için); Ctrl ile oda sıcaklığına döner. [ ] ya da Shift+teker daireyi büyütür, Esc fırçayı bırakır."),
            };
            on.Click += (_, _) =>
            {
                Scene.HeatBrushOn = on.IsChecked == true;
                W.Status = Scene.HeatBrushOn ? "Isı fırçası: nesnelerin üstünden sürükleyin · Esc bitirir" : "Isı fırçası bırakıldı";
            };
            Palette.Children.Add(on);
            var mode = new Theme.Segmented(new[] { ("start", Lang.T("Sıcaklık")), ("power", Lang.T("Kaynak")), ("hold", Lang.T("Termostat")) }, _heatMode)
            {
                Margin = new Thickness(0, 0, 0, 6),
                ToolTip = Lang.T("Sıcaklık: nesne dünya başlarken bu sıcaklıktadır · Kaynak: gövdesine sürekli bu kadar watt girer · Termostat: onu bu sıcaklıkta tutar"),
            };
            mode.Changed += v =>
            {
                _heatMode = v;
                HeatBrushLabel();
                BuildPalette();
            };
            Palette.Children.Add(Labeled("Ne boyar", mode));
            if (_heatMode is "start" or "hold")
                Palette.Children.Add(NumberField(_heatMode == "hold" ? "Tutulan sıcaklık (°C)" : "Sıcaklık (°C)", Scene.HeatBrushC, v =>
                {
                    Scene.HeatBrushC = v;
                    HeatBrushLabel();
                }, -60, 1200, "0.#"));
            if (_heatMode is "power" or "hold")
                Palette.Children.Add(NumberField(_heatMode == "hold" ? "En çok güç (W, 0 = sınırsız)" : "Güç (W)", _heatWatts, v =>
                {
                    _heatWatts = v;
                    HeatBrushLabel();
                }, _heatMode == "hold" ? 0 : -10000, 10000, "0.##"));
            HeatBrushLabel();
        }

        /// <summary>What the heat brush paints, in the scene's hint.</summary>
        private void HeatBrushLabel()
        {
            Scene.HeatBrushText = _heatMode switch
            {
                "power" => string.Format(CultureInfo.CurrentCulture, "{0:0.##} W", _heatWatts),
                "hold" => string.Format(CultureInfo.CurrentCulture, Lang.T("{0:0.#} °C termostat"), Scene.HeatBrushC),
                _ => string.Format(CultureInfo.CurrentCulture, "{0:0.#} °C", Scene.HeatBrushC),
            };
            if (Scene.HeatBrushOn) Scene.HeatBrushOn = true;   // the hint again
        }

        /// <summary>[fir-sivi] A cup clicked with the brush: filled to the level, inside its wall, on its bottom.</summary>
        private void OnLiquidFill(string containerId)
        {
            var world = World;
            if (world?.Find(containerId) is not { } cup) return;
            if (_liquidMode == "source")
            {
                PlaceTap(cup.Pose.X, cup.Pose.Y, cup.Pose.Z + cup.SizeZ + 0.05, cup.Name);   // over the cup, pouring into it
                return;
            }

            var k = LiquidKind.Find(_brushLiquid);
            double wall = WorldPhysics.TubeWall(cup), bottom = WorldPhysics.TubeBottom(cup);
            double ri = Math.Max(0.002, Math.Min(cup.SizeX, cup.SizeY) / 2 - wall - 0.0005);
            double inside = cup.SizeZ - bottom - 0.0005;
            double depth = Math.Max(0.002, inside * Scene.FillLevel);
            if (inside <= 0.002) return;
            WorldObject? made = null;
            Edit(Lang.T($"{cup.Name} {Lang.T(k.Name)} ile dolduruldu"), () =>
            {
                var pose = cup.Pose.Clone();
                pose.Z += bottom + 0.0005;
                made = world.AddBody("cylinder", 2 * ri, 2 * ri, depth, pose, "PLA");
                made.Name = world.UniqueName(Lang.T(k.Name));
                made.Parameters["liquid"] = k.Id;
                made.MassKg = k.Density * WorldPhysics.LiquidVolume(made);
                if (cup.Parameters.TryGetValue("temperature", out var t)) made.Parameters["temperature"] = t;   // a warm cup's own
            });
            if (made != null)
                W.Status = string.Format(CultureInfo.CurrentCulture, Lang.T("{0}: {1:0.#} ml {2} (çalışınca parçacıklarla akar)"), cup.Name, WorldPhysics.LiquidVolume(made) * 1e6, Lang.T(k.Name));
        }

        /// <summary>[fir-sivi] A rectangle dragged with the brush: a layer of the liquid over it, at the depth set.</summary>
        private void OnLiquidPour(double x0, double y0, double x1, double y1, double z)
        {
            var world = World;
            if (world == null) return;
            if (_liquidMode == "source")
            {
                PlaceTap((x0 + x1) / 2, (y0 + y1) / 2, z + 0.10, null);   // 10 cm over the spot
                return;
            }

            var k = LiquidKind.Find(_brushLiquid);
            double sx = x1 - x0, sy = y1 - y0, depth = Scene.PourDepth;
            WorldObject? made = null;
            Edit(Lang.T($"{Lang.T(k.Name)} serildi"), () =>
            {
                made = world.AddBody("box", sx, sy, depth, new WorldPose { X = (x0 + x1) / 2, Y = (y0 + y1) / 2, Z = z + 0.0005 }, "PLA");
                made.Name = world.UniqueName(Lang.T(k.Name));
                made.Parameters["liquid"] = k.Id;
                made.MassKg = k.Density * WorldPhysics.LiquidVolume(made);
            });
            if (made != null)
                W.Status = string.Format(CultureInfo.CurrentCulture, Lang.T("{0:0} × {1:0} mm, {2:0.#} ml {3} serildi (çalışınca yayılır)"), sx * 1000, sy * 1000, WorldPhysics.LiquidVolume(made) * 1e6, Lang.T(k.Name));
        }

        /// <summary>[fir-sivi] A tap: a small liquid body that starts empty and pours down at the flow set, up to the most set.</summary>
        private void PlaceTap(double x, double y, double z, string? over)
        {
            var world = World;
            if (world == null) return;
            var k = LiquidKind.Find(_brushLiquid);
            WorldObject? made = null;
            Edit(Lang.T("Musluk kondu"), () =>
            {
                made = world.AddBody("box", 0.02, 0.02, 0.01, new WorldPose { X = x, Y = y, Z = z }, "PLA");
                made.Name = world.UniqueName(Lang.T("Musluk"));
                made.Parameters["liquid"] = k.Id;
                made.Parameters["liquid.empty"] = "true";
                made.Parameters["liquid.flow"] = _tapFlow.ToString("0.###", CultureInfo.InvariantCulture);
                made.Parameters["liquid.flow.dir"] = "-z";
                if (_tapMost > 0) made.Parameters["liquid.flow.max"] = _tapMost.ToString("0.###", CultureInfo.InvariantCulture);
                made.MassKg = 1e-4;
            });
            if (made == null) return;
            Scene.Select(made.Id);
            W.Status = over != null
                ? string.Format(CultureInfo.CurrentCulture, Lang.T("{0} üstüne musluk: {1:0.###} L/dk {2} (çalışınca akar)"), over, _tapFlow, Lang.T(k.Name))
                : string.Format(CultureInfo.CurrentCulture, Lang.T("Musluk: {0:0.###} L/dk {1} (çalışınca akar)"), _tapFlow, Lang.T(k.Name));
        }

        /// <summary>[fir-isi] A stroke of the heat brush: the objects it passed start at its temperature (or the room's, with Ctrl).</summary>
        private void OnHeatPainted(IReadOnlyList<string> ids, bool remove)
        {
            var world = World;
            if (world == null) return;
            var objects = ids.Select(world.Find).Where(o => o != null && o!.Kind != WorldObjectKind.Empty).Cast<WorldObject>().ToList();
            if (objects.Count == 0) return;
            string c = Scene.HeatBrushC.ToString("0.###", CultureInfo.InvariantCulture), w = _heatWatts.ToString("0.###", CultureInfo.InvariantCulture);
            if (_heatMode != "start") objects = objects.Where(o => !WorldPhysics.IsLiquid(o)).ToList();   // a liquid's heat is its own node
            if (objects.Count == 0) return;
            string undo = _heatMode switch
            {
                "power" => remove ? "Isı kaynağı kaldırıldı" : "Isı kaynağı boyandı",
                "hold" => remove ? "Termostat kaldırıldı" : "Termostat boyandı",
                _ => remove ? "Başlangıç sıcaklığı kaldırıldı" : "Başlangıç sıcaklığı boyandı",
            };
            Edit(undo, () =>
            {
                foreach (var o in objects)
                {
                    switch (_heatMode)
                    {
                        case "power":
                            if (remove) o.Parameters.Remove("heat.w");
                            else o.Parameters["heat.w"] = w;
                            break;
                        case "hold":
                            if (remove)
                            {
                                o.Parameters.Remove("heat.hold");
                                continue;
                            }

                            o.Parameters["heat.hold"] = c;
                            if (_heatWatts > 0) o.Parameters["heat.w"] = w;
                            else o.Parameters.Remove("heat.w");
                            break;
                        default:
                            if (remove) o.Parameters.Remove("temperature");
                            else o.Parameters["temperature"] = c;
                            break;
                    }
                }
            });
            W.Status = _heatMode switch
            {
                "power" => remove ? string.Format(CultureInfo.CurrentCulture, Lang.T("{0} nesnenin ısı kaynağı kaldırıldı"), objects.Count)
                    : string.Format(CultureInfo.CurrentCulture, Lang.T("{0} nesneye {1:0.##} W ısı kaynağı"), objects.Count, _heatWatts),
                "hold" => remove ? string.Format(CultureInfo.CurrentCulture, Lang.T("{0} nesnenin termostatı kaldırıldı"), objects.Count)
                    : string.Format(CultureInfo.CurrentCulture, Lang.T("{0} nesne {1:0.#} °C'de tutulur"), objects.Count, Scene.HeatBrushC),
                _ => remove ? string.Format(CultureInfo.CurrentCulture, Lang.T("{0} nesne oda sıcaklığında başlar"), objects.Count)
                    : string.Format(CultureInfo.CurrentCulture, Lang.T("{0} nesne {1:0.#} °C'de başlar"), objects.Count, Scene.HeatBrushC),
            };
        }

        /// <summary>[snapshot] --fault liquid-brush: an empty glass filled by the brush and a layer poured beside it.</summary>
        public void SnapshotLiquidBrush() => Dispatcher.BeginInvoke(new Action(() =>
        {
            AddGlass(false);
            var glass = World?.Objects.LastOrDefault(o => RobotWin.Studio.World.WorldScene.IsContainer(o));
            Scene.LiquidBrushOn = true;
            if (glass != null) OnLiquidFill(glass.Id);
            OnLiquidPour(glass?.Pose.X + 0.08 ?? 0.08, -0.06, (glass?.Pose.X ?? 0) + 0.2, 0.06, 0);
            if (glass != null) Scene.Select(glass.Id);
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        /// <summary>[snapshot] --fault heat-brush: the heat brush in hand and a stroke across the view's middle.</summary>
        public void SnapshotHeatBrush() => Dispatcher.BeginInvoke(new Action(() =>
        {
            Scene.HeatBrushOn = true;
            var under = Scene.ObjectsAcross(0.1, 0.3, 0.9, 0.8).Where(id => World?.Find(id) != null).ToList();   // the scene may still show the world before
            if (under.Count == 0 && World != null) under = World.Objects.Select(o => o.Id).ToList();   // a view whose objects lie off the stroke
            OnHeatPainted(under, false);
            if (under.Count > 0) Scene.Select(under[0]);   // its Heat card in the inspector
            BuildInspector();
        }), System.Windows.Threading.DispatcherPriority.Background);   // before the picture is taken
    }
}
