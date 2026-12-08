using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [isik] The Light card of an object that carries a light (Bileşen ekle → Işık, or the Environment tab's lights): its kind,
    /// colour temperature, flux (lm; lux for a directional light), reach and a spot's cone. The light shines along
    /// the object's −Z: turned with the rotate handle, it aims. Its shadows are always there (what stands in its way is dark
    /// for the sensors), as a real light's. The physics is CoreSim Sandbox/Sensing/WorldLights.Scene.cs;
    /// the view draws it with World/LightModels.cs.
    /// </summary>
    public partial class WorldPage
    {
        private static readonly (SceneKind Kind, string Name)[] LightKinds =
        {
            (SceneKind.Point, "Nokta"), (SceneKind.Spot, "Spot"), (SceneKind.Directional, "Yönlü"), (SceneKind.Area, "Alan")
        };

        /// <summary>[isik] The view's light handles (World/WorldScene.LightHandles.cs) as edits: the sun's direction, a light's reach and cone.</summary>
        private void WireLightHandles()
        {
            Scene.SunDragged += (el, az, done) =>
            {
                var world = World;
                if (world == null) return;
                if (!done) return;   // the handle and the view's light follow it as it moves

                Edit("Güneşin yönü değişti", () =>
                {
                    var se = world.Environment.Sensing ??= new SensingEnvironment { FloorReflectance = 0.3, FloorGloss = 0.02 };
                    se.LightElevationDeg = el;
                    se.LightAzimuthDeg = az;
                });
            };
            Scene.LightHandleCommitted += (id, key, value) =>
            {
                if (World?.Find(id) is not { } o) return;
                Edit(key == WorldLights.RangeKey ? "Işık menzili değişti" : "Işık konisi değişti", () => o.Parameters[key] = WorldLights.Text(value));
            };
        }

        private void LightSection(WorldObject o)
        {
            const string key = WorldLights.LightKey;
            if (!WorldComponents.Has(o, key)) return;   // else under "Bileşen ekle"
            void Remove()
            {
                foreach (var k in new[] { key, WorldLights.LumenKey, WorldLights.LuxKey, WorldLights.KelvinKey, WorldLights.RangeKey, WorldLights.AngleKey, WorldLights.InnerKey })
                    o.Parameters.Remove(k);
                WorldComponents.ForgetOff(o, key);
            }

            if (OffCard(o, key, "Işık", "Işık kaldırıldı", Remove)) return;
            Inspector.Children.Add(FeatureHeader("Işık", "Işık kaldırıldı", Remove, toggle: key));
            var l = WorldLights.Read(o);
            var kind = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (k, name) in LightKinds) kind.Items.Add(new ComboBoxItem { Content = Shell.Lang.T(name), Tag = k, IsSelected = k == l.Kind });
            kind.SelectionChanged += (_, _) =>
            {
                if (kind.SelectedItem is ComboBoxItem it && (SceneKind)it.Tag != l.Kind)
                    Edit("Işık türü değişti", () => o.Parameters[key] = WorldLights.IdOf((SceneKind)it.Tag));
            };
            Inspector.Children.Add(Labeled("Tür", kind));
            void Set(string k, double v, string undo) => Edit(undo, () => o.Parameters[k] = WorldLights.Text(v));
            if (l.Kind == SceneKind.Directional)
                Inspector.Children.Add(NumberField("Aydınlık (lx)", l.Flux, v => Set(WorldLights.LuxKey, v, "Işık şiddeti değişti"), 0, 200000, "0"));
            else
                Inspector.Children.Add(NumberField("Işık akısı (lm)", l.Flux, v => Set(WorldLights.LumenKey, v, "Işık şiddeti değişti"), 0, 1000000, "0"));
            Inspector.Children.Add(NumberField("Renk sıcaklığı (K)", l.Kelvin, v => Set(WorldLights.KelvinKey, v, "Işık rengi değişti"), 1000, 20000, "0"));
            if (l.Kind != SceneKind.Directional)
                Inspector.Children.Add(NumberField("Menzil (m)", l.Range, v => Set(WorldLights.RangeKey, v, "Işık menzili değişti"), 0, 10000, "0.##"));
            if (l.Kind == SceneKind.Spot)
            {
                Inspector.Children.Add(NumberField("Koni açısı (°)", l.Angle, v => Set(WorldLights.AngleKey, v, "Işık konisi değişti"), 1, 179, "0.#"));
                Inspector.Children.Add(NumberField("Tam şiddetli iç koni (%)", l.Inner, v => Set(WorldLights.InnerKey, v, "Işık konisi değişti"), 0, 100, "0"));
            }
        }

        /// <summary>
        /// [isik] A light of that kind as an object of its own (an empty carrying it) above where the view looks: two metres up,
        /// the sun three; its kind's room values (an 800 lm bulb at 2700 K, a 40° spot, a 1500 lm panel, 20 000 lx of daylight).
        /// </summary>
        private void AddSceneLight(SceneKind kind)
        {
            EnsureWorld();
            var world = World!;
            WorldObject? added = null;
            var at = Scene.DropPoint();
            string name = kind switch { SceneKind.Spot => "Spot ışık", SceneKind.Directional => "Yönlü ışık", SceneKind.Area => "Alan ışığı", _ => "Nokta ışık" };
            Edit(Shell.Lang.T(name) + " eklendi", () =>
            {
                added = NewEmpty(world, name, new WorldPose { X = at.X, Y = at.Y, Z = kind == SceneKind.Directional ? 3 : 2 });
                added.Name = world.UniqueName(added.Name);
                added.IsStatic = true;
                added.Parameters[WorldLights.LightKey] = WorldLights.IdOf(kind);
                world.Objects.Add(added);
            });
            if (added != null) Scene.Select(added.Id);
        }

        /// <summary>[isik] The Environment tab's lights: a point, a spot, a directional and an area light, each with its picture.</summary>
        private void SceneLightsPalette()
        {
            Palette.Children.Add(Caption("Işıklar"));
            foreach (var (kind, name) in new[] { (SceneKind.Point, "Nokta ışık"), (SceneKind.Spot, "Spot ışık"), (SceneKind.Directional, "Yönlü ışık"), (SceneKind.Area, "Alan ışığı") })
            {
                var k = kind;
                Palette.Children.Add(Row(Shell.Lang.T(name), null, () => AddSceneLight(k), "light:" + WorldLights.IdOf(k), w =>
                {
                    var o = NewEmpty(w, name, new WorldPose());
                    o.Parameters[WorldLights.LightKey] = WorldLights.IdOf(k);
                    w.Objects.Add(o);
                    return o;
                }));
            }
        }
    }
}
