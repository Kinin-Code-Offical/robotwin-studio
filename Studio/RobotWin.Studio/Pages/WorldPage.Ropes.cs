using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [ip-cizim] The world's mechanical ropes in the page: the Rope tool's rope added (one undo step), the scene tree's
    /// Ropes rows, and a picked rope's card (its length, diameter, material, the parts it goes round and their friction).
    /// The rope itself is CoreSim's WorldRope (Sandbox/WorldPhysics.Ropes.cs); the view draws it (World/WorldScene.Ropes.cs).
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>The rope row picked in the scene tree; null: none.</summary>
        private string? _ropePick;

        private static readonly (string Name, double Modulus)[] RopeMaterials =
        {
            ("Naylon", 2e9), ("Polyester", 5e9), ("Aramid", 70e9), ("Çelik tel", 200e9)
        };

        private static string RopeId(WorldDocument world)
        {
            int n = 1;
            var taken = new HashSet<string>((world.Ropes ?? new List<WorldRope>()).Select(r => r.Id), StringComparer.OrdinalIgnoreCase);
            while (taken.Contains("R" + n.ToString(CultureInfo.InvariantCulture))) n++;
            return "R" + n.ToString(CultureInfo.InvariantCulture);
        }

        private void AddRope(WorldRope rope)
        {
            if (World is not { } world) return;
            Edit("İp eklendi", () =>
            {
                world.Ropes ??= new List<WorldRope>();
                rope.Id = RopeId(world);
                int n = world.Ropes.Count + 1;
                while (world.Ropes.Any(r => r.Name == "İp " + n)) n++;
                rope.Name = "İp " + n;
                world.Ropes.Add(rope);
            });
            PickRope(rope.Id);
        }

        private WorldRope? PickedRope(WorldDocument world) =>
            _ropePick == null ? null : world.Ropes?.FirstOrDefault(r => string.Equals(r.Id, _ropePick, StringComparison.OrdinalIgnoreCase));

        private void PickRope(string id)
        {
            if (Scene.Selected != null) Scene.Select(null);   // the selection's handler lets the pick go: picked after it
            ForgetEnvironmentPick();
            _envPick = null;
            _ropePick = id;
            Scene.HighlightedRope = id;
            BuildTree();
            BuildInspector();
        }

        private void ForgetRopePick()
        {
            if (_ropePick == null) return;
            _ropePick = null;
            Scene.HighlightedRope = null;
        }

        /// <summary>The scene tree's Ropes rows: a rope by what it ties ("Kutu → Makara → Kutu 2").</summary>
        private void RopesSection(WorldDocument world)
        {
            if (world.Ropes is not { Count: > 0 } ropes || !Section("§ropes", "İpler", ropes.Count)) return;
            foreach (var r in ropes.Take(200))
            {
                string Named(string objectId) => world.Find(objectId) is { } o ? Shell.Lang.ObjectName(o.Name) : "?";   // [ad-butun]
                string End(WorldRopeEnd e) => string.IsNullOrEmpty(e.ObjectId) ? Shell.Lang.T("zemin") : Named(e.ObjectId);
                var way = new List<string> { End(r.A) };
                way.AddRange(r.Wraps.Select(w => Named(w.ObjectId)));
                way.Add(End(r.B));
                string id = r.Id;
                TreePanel.Children.Add(TreeRow(0, Kind.Rope, Shell.Lang.ObjectName(r.Name), string.Join(" → ", way), false, false, null, null, () => PickRope(id), null,
                    string.Equals(_ropePick, id, StringComparison.OrdinalIgnoreCase)));
            }
        }

        /// <summary>A picked rope's card; false when no rope is picked.</summary>
        private bool RopeCard(WorldDocument world)
        {
            if (PickedRope(world) is not { } rope) return false;
            void Add(UIElement e) => Inspector.Children.Add(e);
            Add(Caption(rope.Name, 0));
            double taut = WorldRopes.Lay(world, rope)?.Length ?? 0;
            Add(NumberField("Uzunluk (mm)", (rope.Length > 0 ? rope.Length : taut) * 1000,
                v => Edit("İp uzunluğu değişti", () => rope.Length = v / 1000), 1, 1e6, "0.#"));
            if (rope.Length > 0 && taut > 0)
                Add(Action("Gergin başlasın", () => Edit("İp uzunluğu değişti", () => rope.Length = 0)));
            Add(NumberField("Çap (mm)", rope.Diameter * 1000, v => Edit("İp çapı değişti", () => rope.Diameter = v / 1000), 0.05, 100, "0.##"));
            var material = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (name, modulus) in RopeMaterials)
                material.Items.Add(new ComboBoxItem { Content = Shell.Lang.T(name), Tag = modulus, IsSelected = Math.Abs(rope.Modulus - modulus) < 1 });
            material.SelectionChanged += (_, _) =>
            {
                if (material.SelectedItem is ComboBoxItem it && Math.Abs((double)it.Tag - rope.Modulus) >= 1)
                    Edit("İp malzemesi değişti", () => rope.Modulus = (double)it.Tag);
            };
            Add(Labeled("Malzeme", material));
            Add(NumberField("Esneklik modülü (GPa)", rope.Modulus / 1e9, v => Edit("İp malzemesi değişti", () => rope.Modulus = v * 1e9), 0.01, 1000, "0.##"));
            if (rope.Wraps.Count > 0)
            {
                Add(Caption("Sarıldığı parçalar"));
                foreach (var w in rope.Wraps)
                {
                    var wrap = w;
                    string on = Shell.Lang.ObjectName(world.Find(w.ObjectId)?.Name ?? "?");
                    Add(NumberField(on + " · " + Shell.Lang.T("tam tur"), w.Turns,
                        v => Edit("Sarım değişti", () => wrap.Turns = (int)Math.Round(v)), 0, WorldRopeWrap.MaxTurns, "0"));
                    string label = on + " · μ";
                    Add(NumberField(label, w.Friction ?? WorldRopeWrap.DefaultFriction,
                        v => Edit("Sürtünme değişti", () => wrap.Friction = v), 0, 5, "0.###"));
                }
            }

            Add(Action("İpi kaldır", () =>
            {
                Edit("İp kaldırıldı", () => world.Ropes?.Remove(rope));
                ForgetRopePick();
                BuildTree();
                BuildInspector();
            }));
            return true;
        }
    }
}
