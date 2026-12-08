using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// The inspector shows what an object has, not everything it could have: a pressure vessel, a parachute, a shell,
    /// its own air settings and behaviours appear when they are on (with "Kaldır"), the others are one click away
    /// under "Özellik ekle ▾".
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>[components] How a component comes off again (Unity's Remove Component).</summary>
        private sealed class ComponentRemoval
        {
            public ComponentRemoval(string undo, Action remove, bool sdk, string? toggle = null)
            {
                Undo = undo;
                Remove = remove;
                Sdk = sdk;
                Toggle = toggle;
            }

            public string Undo { get; }
            public Action Remove { get; }
            public bool Sdk { get; }

            /// <summary>[components] The parameter that switches it (WorldComponents), when it can be switched off.</summary>
            public string? Toggle { get; }
        }

        /// <summary>[components] Marks a joint's own feature header (spring, bearing, coupling) by its source title.</summary>
        private sealed class SubFeature
        {
            public SubFeature(string title) => Title = title;
            public string Title { get; }
        }

        /// <summary>
        /// [components] The title of a component the object has: the inspector makes it a card of its own (Pages/WorldPage.Components.cs)
        /// with "Bileşeni kaldır" in its header and ⋮ menu, as Unity's component headers.
        /// </summary>
        private TextBlock FeatureHeader(string title, string undo, Action remove, bool sdk = false, string? toggle = null)
        {
            var caption = Caption(title);
            caption.Tag = new ComponentRemoval(undo, remove, sdk, toggle);
            return caption;
        }

        private void RemoveComponent(ComponentRemoval r)
        {
            var o = _inspected;
            void Remove()
            {
                r.Remove();
                if (r.Toggle != null && o != null) WorldComponents.ForgetOff(o, r.Toggle);   // its switched-off copy goes too
            }

            if (r.Sdk) SdkEdit(r.Undo, Remove);
            else Edit(r.Undo, Remove);
            BuildInspector();
        }

        /// <summary>
        /// [components] A switched-off component: its card with the box unticked and a note, and true; false when it is on
        /// (or not carried). Its settings wait in the part for when it is switched on again.
        /// </summary>
        private bool OffCard(WorldObject o, string key, string title, string undo, Action remove)
        {
            if (!WorldComponents.IsOff(o, key)) return false;
            Inspector.Children.Add(FeatureHeader(title, undo, remove, toggle: key));
            Inspector.Children.Add(Note("Kapalı"));
            return true;
        }

        /// <summary>A feature of one joint inside "Mekanik bağlantılar" (spring, bearing, coupling): its title with a "Kaldır" link.</summary>
        private FrameworkElement SubFeatureHeader(string title, string undo, Action remove, bool sdk = false)
        {
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 6), LastChildFill = true, Tag = new SubFeature(title), Background = Brushes.Transparent };
            var drop = new Button
            {
                Content = "Kaldır",
                Style = (Style)FindResource("Btn.Ghost"),
                Padding = new Thickness(8, 0, 8, 0),
                MinHeight = 0,
                Height = 22,
                FontSize = 12,
                ToolTip = title + " bu nesneden kaldırılır (Ctrl+Z ile geri alınır).",
                VerticalAlignment = VerticalAlignment.Center
            };
            drop.Click += (_, _) =>
            {
                if (sdk) SdkEdit(undo, remove);
                else Edit(undo, remove);
                BuildInspector();
            };
            DockPanel.SetDock(drop, Dock.Right);
            row.Children.Add(drop);
            row.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Text.Overline"), VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        /// <summary>"Özellik ekle ▾": the features this object can be given and does not have yet.</summary>
        private void FeaturesSection(WorldDocument world, WorldObject o)
        {
            var menu = new ContextMenu();
            void Item(string header, string tip, Action add, bool sdk = false)
            {
                var mi = new MenuItem { Header = header };   // its name alone, as Unity lists components
                mi.Click += (_, _) =>
                {
                    if (sdk) SdkEdit(header + " eklendi", add);
                    else Edit(header + " eklendi", add);
                    BuildInspector();
                };
                menu.Items.Add(mi);
            }

            bool body = o.Kind == WorldObjectKind.Body;
            if (body && o.Shape == "box" && !WorldComponents.Has(o, "shell") && WorldPhysics.LidOf(o) == null && !WorldComponents.Has(o, "vessel"))
                Item("Kabuk", "Kutu 2 mm duvarlı, üstü açık bir kabuğa döner: içine kart, pil ve servo konur, duvarlar onlarla çarpışır, kablolar deliklerden geçer.", () =>
                {
                    o.Parameters["shell"] = "true";
                    o.Parameters["wall"] = "0.002";
                });
            if (body && (o.Shape is "box" or "plate" || WorldPhysics.IsFlexRod(o) || WorldPhysics.IsFlexWing(o)) && !WorldComponents.Has(o, WorldPhysics.FlexKey) && !WorldComponents.Has(o, "shell") && !WorldComponents.Has(o, "vessel"))   // [flex]
                Item("Esnek gövde", "Parça malzemesinin E'si ve ν'süyle eğilir ve burulur: ince bir şerit (çelik cetvel, karbon çubuk, ince kol) uzun kenarı boyunca kiriş olarak, ince ve geniş bir levha (sac, kart, panel) iki yönde birden plaka olarak, bir silindir (çubuk ya da boru) ekseni boyunca yuvarlak kiriş olarak, bir kanat açıklığı boyunca (her şeridi kendi parçasında uçar).", () =>
                {
                    o.Parameters[WorldPhysics.FlexKey] = "true";   // [flex-plate] the cells from its shape: a beam's 10, a plate's 6
                });
            if (body && o.Shape == "box" && !WorldComponents.Has(o, WorldPhysics.HingeAtKey) && !WorldComponents.Has(o, WorldPhysics.FlexKey) && !WorldComponents.Has(o, "shell") && !WorldComponents.Has(o, "vessel"))   // [canli-mentese]
                Item("Canlı menteşe", "Parça kendi malzemesinden ince bir bantla katlanır (kutu ve kapağı, klips, katlanan tepsi): bant önce esner, sonra akar ve katlandığı açının bir kısmını tutar; her katlanışta yorulur, uzama sınırını geçerse yırtılır. Polipropilen milyonlarca kez katlanır, 0,4 mm'lik bir PLA bandı 26°'de yırtılır.",
                    () => o.Parameters[WorldPhysics.HingeAtKey] = "0");   // one band across the middle
            if (body && o.Shape is "cylinder" or "box" or "sphere" && !WorldComponents.Has(o, "vessel") && !WorldComponents.Has(o, "shell"))
                Item("Basınçlı kap (gaz fiziği)", "İçinde gaz tutan kapalı kap: basınç, lüle, vana, su ya da katı yakıt; su roketi, katı yakıtlı motor.", () => o.Parameters["vessel"] = "true");
            if (body && !WorldPhysics.IsWing(o) && !WorldComponents.Has(o, "parachute"))
                Item("Kurtarma paraşütü", "Tepe noktasında (ya da belli bir zamanda) atılan paraşüt; 45 cm kanopiyle başlar.", () => o.Parameters["parachute"] = "0.45");
            if (body && !WorldComponents.Has(o, WorldPhysics.TriggerKey) && !WorldComponents.Has(o, "shell") && !WorldComponents.Has(o, "vessel"))   // [trigger]
                Item("Tetik bölgesi", "Parça hiçbir şeyin çarpmadığı bir bölgeye döner; içine giren ve çıkan parçaları olaylara yazar, çalışırken içindekileri gösterir.",
                    () => o.Parameters[WorldPhysics.TriggerKey] = "1");
            if (o.Kind != WorldObjectKind.Empty && !HasHeat(o))   // [fir-isi] the Heat card
                Item("Isı (sıcaklık, kaynak, termostat)", "Parçanın dünya başlarken sıcaklığı, gövdesine sürekli ısı veren bir kaynak (W) ya da onu bir sıcaklıkta tutan termostat: ısıtıcı plaka, sıcak bir blok, soğutulan bir parça.",
                    () => o.Parameters["temperature"] = InvText(world.Environment.AmbientC + 25));
            if (!WorldComponents.Has(o, RobotTwin.CoreSim.Sandbox.Sensing.WorldLights.LightKey))   // [isik]
                Item("Işık", "Nokta, spot, yönlü ya da alan ışığı; algılayıcılar da görür.", () => o.Parameters[RobotTwin.CoreSim.Sandbox.Sensing.WorldLights.LightKey] = "point");
            if (o.Kind != WorldObjectKind.Empty && !o.IsStatic && !WorldComponents.Has(o, WorldPhysics.ConstantForceKey))   // [cforce]
                Item("Sabit kuvvet", "Her adımda etkiyen bir kuvvet (N) ve tork (N·m), dünya ya da parçanın kendi eksenlerinde; itici, rüzgâr itişi, sürekli dönen bir mil.",
                    () => o.Parameters[WorldPhysics.ConstantForceKey] = "0,0,0");
            if (o.Kind != WorldObjectKind.Empty && !WorldComponents.Has(o, WorldPhysics.Air3DKey))   // [d3-8]
                Item("3B hava", "Parça kendi akış kutusunda uçar: hava onu iter ve büker, o da havayı.",
                    () => o.Parameters[WorldPhysics.Air3DKey] = "1");
            if (o.Kind == WorldObjectKind.Body && !WorldComponents.Has(o, WorldPhysics.ClothKey) && !WorldComponents.Has(o, WorldPhysics.WaterKey))   // [kumas-zar]
                Item("Kumaş", "Gövde, iki uzun kenarı boyunca uzayan, eğilen ve katlanan bir yaprak olur: kumaş, kâğıt, ince levha.",
                    () => o.Parameters[WorldPhysics.ClothKey] = "true");
            if (o.Kind == WorldObjectKind.Body && !WorldComponents.Has(o, WorldPhysics.WaterKey) && !WorldComponents.Has(o, WorldPhysics.ClothKey))   // [f-acik-su]
                Item("Açık su", "Kutu, üstü yüzeyi olan bir havuz, göl ya da deniz olur: dalga ve akıntıyla; içindeki parçalar yüzer ya da batar.",
                    () => o.Parameters[WorldPhysics.WaterKey] = "water");
            if (o.Kind != WorldObjectKind.Empty && !WorldComponents.Has(o, WorldPhysics.MagnetKey))   // [cf-manyetik]
                Item("Mıknatıs", "Kalıcı mıknatıs: kendi Z ekseninde mıknatıslı, iki yüzü de çeliği çeker.",
                    () => o.Parameters[WorldPhysics.MagnetKey] = "N42");
            if (world.Sdk.AeroOf(o.Id) == null)
                Item("Hava (özel ayar)", "Sürüklemeyi kapatın, Cd ve referans alanı elle verin ya da kaldırma kuvveti (balon, köpük) ekleyin. Ayarlanmadıkça sürükleme gövdenin şeklinden hesaplanır.",
                    () => world.Sdk.AeroFor(o.Id), sdk: true);
            if (FaultMenu(o) is { } faults) menu.Items.Add(faults);   // [fault] Pages/WorldPage.Faults.cs
            if (CouplingMenu(world, o) is { } couple) menu.Items.Add(couple);   // [couple] Pages/WorldPage.Couplings.cs
            if (ConstraintMenu(o) is { } constraints) menu.Items.Add(constraints);   // [constraints] Pages/WorldPage.Constraints.cs
            if (MovingJoints(world, o).FirstOrDefault(j => !j.Sprung) is { } bare)   // [spring] Pages/WorldPage.Couplings.cs
                Item("Yay ve sönüm", "Eklemin kendisine yay ekleyin: menteşede burulma yayı, kızakta helezon yay; isterseniz amortisör gibi sönüm. Motor olsa da olmasa da eklemi serbest konumuna çeker.",
                    () => AddSpring(bare));
            if (MovingJoints(world, o).FirstOrDefault(j => j.Bearing == null) is { } loose)   // [bearing] Pages/WorldPage.Couplings.cs
                Item("Rulman / yatak", "Eklemin döndüğü ya da kaydığı yatağı seçin: bilyalı rulman, burç, doğrusal rulman, kayar yatak. Sürtünmesi taşıdığı yükle artar.",
                    () => loose.Bearing = loose.Kind == WorldJointKind.Hinge ? "ball" : "linear-ball");
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var behaviours = new MenuItem { Header = "Davranış (ifade, hazır davranış, betik)…", ToolTip = null };
            menu.Items.Add(behaviours);

            // [components] Unity's Add Component: a searchable list by category over the same features
            var add = Action("Bileşen ekle", () => { }, "Bileşen ekle");
            add.HorizontalAlignment = HorizontalAlignment.Stretch;
            add.HorizontalContentAlignment = HorizontalAlignment.Center;
            add.Margin = new Thickness(0, 10, 0, 6);
            behaviours.Click += (_, _) => BehaviorMenu(world, o.Id, add);
            add.Click += (_, _) => ShowComponentPicker(add, menu);
            // [bilesen] first, under the name, tag and layer (before the cards are made): what can be given, then what it has
            add.Margin = new Thickness(0, 6, 0, 8);
            Inspector.Children.Insert(Math.Min(3, Inspector.Children.Count), add);
        }
    }
}
