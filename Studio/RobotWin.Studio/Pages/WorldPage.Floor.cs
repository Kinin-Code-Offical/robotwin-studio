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
    /// [sonsuz-taban] The world's floor: bounded (its size, its walls) or endless, and what it is made of. Added from the
    /// create menus and the add search, set in the scene tree's floor row and in the Ortam tab.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>The floors to choose from: the material's id (null: the editing grid alone) and its name.</summary>
        private static readonly (string? Id, string Name)[] FloorMaterials =
        {
            (null, "Izgara"), ("concrete", "Beton"), ("asphalt", "Asfalt"), ("wood", "Ahşap"), ("tile", "Fayans"), ("carpet", "Halı"),
            ("grass", "Çim"), ("sand", "Kum"), ("ice", "Buz"), ("steel", "Çelik"), ("rubber", "Kauçuk")
        };

        private static string FloorName(string? material)
        {
            if (string.IsNullOrWhiteSpace(material)) return Lang.T("Izgara");
            string id = Materials.Canonical(material);
            foreach (var (known, name) in FloorMaterials)
                if (known == id) return Lang.T(name);
            return material!;
        }

        /// <summary>The floor's row in the scene tree: how far it reaches and what it is made of.</summary>
        private static string FloorNote(WorldDocument world)
        {
            if (world.Terrain is { } ground) return string.Format(CultureInfo.CurrentCulture, "{0:0.##} × {1:0.##} m · {2}", ground.Width, ground.Depth, Lang.T("arazi"));
            var env = world.Environment;
            string size = env.Endless ? Lang.T("sonsuz") : string.Format(CultureInfo.CurrentCulture, "{0:0.##} × {1:0.##} m", env.Width, env.Depth);
            return size + " · " + FloorName(env.FloorMaterial);
        }

        /// <summary>Puts an endless (or a bounded) floor under the world and opens its settings; with a material, of that one.</summary>
        private void AddFloor(bool endless, string? material = null)
        {
            if (World is not { IsAssembly: false, Terrain: null } world || Scene.ReadOnly) return;
            var env = world.Environment;
            if (env.Endless != endless || (material != null && env.FloorMaterial != material))
                Edit(endless ? "Sonsuz taban eklendi" : "Sınırlı taban eklendi", () =>
                {
                    env.Endless = endless;
                    if (material != null) env.FloorMaterial = material;
                });
            PickEnvironment("floor");
        }

        /// <summary>The floors a create menu offers.</summary>
        private void FloorMenuItems(MenuItem create)
        {
            if (World is not { IsAssembly: false, Terrain: null }) return;
            var floor = new MenuItem { Header = "Zemin" };
            floor.Items.Add(MenuEntry("Sonsuz taban", null, () => AddFloor(true)));
            floor.Items.Add(MenuEntry("Sınırlı taban", null, () => AddFloor(false)));
            create.Items.Add(floor);
        }

        private IEnumerable<PaletteCommand> FloorEntries()
        {
            if (World is not { IsAssembly: false, Terrain: null }) yield break;
            yield return new PaletteCommand("Oluştur › Zemin", "Sonsuz taban", () => AddFloor(true)) { Keywords = "endless infinite floor ground plane zemin yer" };
            foreach (var (id, name) in FloorMaterials.Where(m => m.Id != null))
                yield return new PaletteCommand("Oluştur › Zemin › Sonsuz taban", name, () => AddFloor(true, id)) { Keywords = "endless infinite floor ground zemin sonsuz " + id };
            yield return new PaletteCommand("Oluştur › Zemin", "Sınırlı taban", () => AddFloor(false)) { Keywords = "bounded floor ground plane zemin yer" };
        }

        /// <summary>The floor's settings, for the inspector's card and the Ortam tab alike.</summary>
        private void FloorFields(WorldDocument world, Action<UIElement> add)
        {
            var env = world.Environment;
            if (world.Terrain is { } ground)
            {
                // [dunya-duzenleme] one floor: with a terrain the ground is the terrain, its size set in Arazi mode
                add(InfoTable(("Zemin", $"{ground.Width:0.##} × {ground.Depth:0.##} m · {Lang.T("arazi")}")));
                add(Action("Arazi boyutu…", () => SetTerrainMode(true)));
            }
            else
            {
                var reach = new Theme.Segmented(new[] { ("bounded", Lang.T("Sınırlı")), ("endless", Lang.T("Sonsuz")) }, env.Endless ? "endless" : "bounded") { Margin = new Thickness(0, 0, 0, 8) };
                System.Windows.Automation.AutomationProperties.SetName(reach, Lang.T("Zemin"));
                reach.Changed += v => Edit("Zemin boyutu değişti", () => env.Endless = v == "endless");
                add(reach);
                if (!env.Endless)
                {
                    add(NumberField("Zemin genişliği (m)", env.Width, v => Edit("Zemin boyutu değişti", () => env.Width = v), 0.3, MaxGround));
                    add(NumberField("Zemin derinliği (m)", env.Depth, v => Edit("Zemin boyutu değişti", () => env.Depth = v), 0.3, MaxGround));
                }

                var material = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
                string? now = string.IsNullOrWhiteSpace(env.FloorMaterial) ? null : Materials.Canonical(env.FloorMaterial);
                foreach (var (id, name) in FloorMaterials) material.Items.Add(new ComboBoxItem { Content = Lang.T(name), Tag = id, IsSelected = id == now });
                if (material.SelectedItem == null) material.Items.Add(new ComboBoxItem { Content = env.FloorMaterial, Tag = env.FloorMaterial, IsSelected = true });   // set through the API: kept as it is
                material.SelectionChanged += (_, _) =>
                {
                    if (material.SelectedItem is ComboBoxItem { Tag: var tag } && (string?)tag != now) Edit("Zemin malzemesi değişti", () => env.FloorMaterial = (string?)tag);
                };
                add(Labeled(Lang.T("Malzeme"), material));
            }

            add(NumberField("Zemin sürtünmesi (μ)", env.Friction, v => Edit("Zemin sürtünmesi değişti", () => env.Friction = v), 0.02, 2));
            if (!env.Endless || world.Terrain != null)
            {
                var walls = new CheckBox { Content = "Çevre duvarları", IsChecked = env.Walls, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 6, 0, 8) };
                walls.Click += (_, _) => Edit("Duvarlar değişti", () => env.Walls = walls.IsChecked == true);
                add(walls);
                if (env.Walls) add(NumberField("Duvar yüksekliği (m)", env.WallHeight, v => Edit("Duvar yüksekliği değişti", () => env.WallHeight = v), 0.01, 5));
            }

            if (world.Terrain == null) add(Action("Araziye çevir", () => SetTerrainMode(true)));
        }
    }
}
