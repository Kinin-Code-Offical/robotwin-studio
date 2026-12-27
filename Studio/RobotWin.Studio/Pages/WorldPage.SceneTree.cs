using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// Scene tree: every object of the world as a hierarchy of what is mounted on what
    /// (a servo on its base, an arm on the servo horn, a wheel on the motor shaft), with
    /// its kind, the port it hangs on, live state while simulating and quick actions.
    /// </summary>
    public partial class WorldPage
    {
        private readonly HashSet<string> _collapsed = new HashSet<string>(StringComparer.Ordinal) { "§env" };

        /// <summary>[k16] What the scene tree last showed (0: something else, or a search's list).</summary>
        private int _sceneTreeShown;

        /// <summary>
        /// [k16] What the scene tree's rows show: each object's name, kind, part or shape and material, whether it is fixed or
        /// switched off, what it is mounted on and where; the cables' names, ends and gauge; the boards' part counts; the
        /// folded rows, the selection and whether the world runs. An edit that changes none of it (a mass, a value, a pose,
        /// a colour) leaves the tree as it is.
        /// </summary>
        private int SceneTreeSignature()
        {
            var world = World;
            if (world == null) return 0;
            var h = new HashCode();
            h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(world));
            foreach (var o in world.Objects)
            {
                h.Add(o.Id);
                h.Add(o.Name);
                h.Add(o.Kind);
                h.Add(o.PartId);
                h.Add(o.Shape);
                h.Add(o.Material);
                h.Add(o.IsStatic);
                h.Add(WorldBuilding.IsActive(o));
                h.Add((WorldBuilding.IsHidden(o), WorldBuilding.IsLocked(o), WorldBuilding.IsGhost(o)));   // [ui-agac-gorunurluk] a row's eye and lock
                h.Add(WorldLayers.TagOf(o));
                if (o.Kind == WorldObjectKind.Board) h.Add(world.FindDesign(o.DesignId)?.Package.Schematic.Parts.Count ?? -1);
                if (o.Kind == WorldObjectKind.Body) h.Add(RobotTwin.CoreSim.Sandbox.ReadyParts.Of(o)?.Name ?? RobotTwin.CoreSim.Sandbox.DriveParts.Of(o)?.Name);
            }

            foreach (var j in world.Joints)
            {
                h.Add(j.ObjectA);
                h.Add(j.ObjectB);
                h.Add(j.PortB);
            }

            if (world.ToleranceChains is { Count: > 0 }) h.Add(ChainKey(world));   // [tolerans-zinciri]
            if (world.Mates is { Count: > 0 }) h.Add(MateKey(world));   // [bag-secim] the Bağlar folder and the parts' freedoms (a mate put in did not show)

            // [ui-agac-ortam] the environment rows: what they say and which is picked; [ui-agac-gorunurluk] show only this
            h.Add(_envPick);
            h.Add((world.Environment.Gravity, world.RoomLight, world.Environment.Sensing?.LightElevationDeg, world.Environment.Sensing?.LightAzimuthDeg));
            h.Add((world.Sdk.Wind.Speed, world.Sdk.Wind.DirectionDeg, world.Sdk.Wind.Vertical));
            foreach (var v in world.CameraViews ?? new List<WorldCameraView>()) h.Add(v.Name);
            h.Add(Scene.Isolated?.Count ?? -1);

            foreach (var c in world.Cables)
            {
                h.Add(c.Name);
                h.Add(c.A.ObjectId);
                h.Add(c.A.Pin);
                h.Add(c.B.ObjectId);
                h.Add(c.B.Pin);
                h.Add(c.Awg);
            }

            foreach (var id in _collapsed.OrderBy(x => x, StringComparer.Ordinal)) h.Add(id);
            foreach (var id in _openAssemblies.OrderBy(x => x, StringComparer.Ordinal)) h.Add(id);   // [montaj-ortami]
            foreach (var id in Scene.SelectedAll) h.Add(id);
            h.Add(Scene.Selected);
            h.Add(_session.State);
            return h.ToHashCode();
        }

        private void BuildScenePalette()
        {
            _sceneTreeShown = TreeSearch.Text.Trim().Length == 0 && _session.State == Simulation.SimState.Stopped ? SceneTreeSignature() : 0;   // [k16]
            _treeOrder.Clear();   // [multiselect] the rows' order, for a Shift+click range
            TreeRootDrop();   // [reparent] a row dropped on empty room leaves its parent
            var world = World;
            if (world == null) return;
            // [u18] how the tree reads: a tip, put away once read
            if (world.Objects.Count > 0)
                TreePanel.Children.Add(Tip("Bir nesneye bağlanan (vidalanan, kola / mile takılan) her şey onun altında görünür; bir satırı başka bir satırın üstüne sürüklemek onu oraya sabitler, boş yere bırakmak ayırır."));
            if (world.Objects.Count == 0)
            {
                TreePanel.ContextMenu = SceneMenu(null);   // [sonsuz-taban] an empty world has its sun and its floor all the same
                if (TreeSearch.Text.Trim().Length == 0) EnvironmentSection(world);
                TreePanel.Children.Add(Tip("Dünya boş"));
                return;
            }

            // Parent of an object = what it is joined to (ObjectA hangs on ObjectB).
            var parent = new Dictionary<string, (string Parent, string Port)>(StringComparer.Ordinal);
            foreach (var j in world.Joints)
            {
                if (string.IsNullOrEmpty(j.ObjectB) || parent.ContainsKey(j.ObjectA)) continue;
                if (Creates(parent, j.ObjectA, j.ObjectB!)) continue;   // never build a cycle
                parent[j.ObjectA] = (j.ObjectB!, j.PortB);
            }

            TreePanel.ContextMenu = SceneMenu(null);   // [hierarchy] paste, create
            string query = TreeSearch.Text.Trim();
            if (query.Length > 0)
            {
                // [tree-search] Unity's Hierarchy search: the matches as a flat list ("t:" a tag, "l:" a layer)
                var hits = world.Objects.Where(o => TreeMatches(world, o, query)).OrderBy(o => o.Name, StringComparer.CurrentCulture).ToList();
                TreePanel.Children.Add(Caption(hits.Count == 0 ? "Eşleşen nesne yok" : $"{hits.Count} eşleşme", 6));
                var none = Enumerable.Empty<WorldObject>().ToLookup(o => string.Empty);
                foreach (var hit in hits) AddNode(hit, 0, none, parent);
                return;
            }

            var children = world.Objects.ToLookup(o => parent.TryGetValue(o.Id, out var p) ? p.Parent : string.Empty);
            TreePanel.Children.Add(GroupingSwitch());
            EnvironmentSection(world);   // [ui-agac-ortam] light, wind, gravity, cameras (Pages/WorldPage.EnvironmentTree.cs)
            if (_treeByKind)
            {
                // [sahne-agaci] grouped by what each thing is, each group folding on its own
                var none = Enumerable.Empty<WorldObject>().ToLookup(o => string.Empty);
                foreach (var (group, members) in world.Objects.GroupBy(KindGroup).OrderBy(g => GroupRank(g.Key)).Select(g => (g.Key, g.OrderBy(o => o.Name, StringComparer.CurrentCulture).ToList())))
                {
                    if (!Section("§" + group, group, members.Count)) continue;
                    foreach (var o in members) AddNode(o, 0, none, parent);
                }
            }
            else if (Section("§scene", "Sahne", world.Objects.Count))
            {
                // [montaj-ortami] a world's assemblies one row each, their parts under it (Pages/WorldPage.AssemblyUnit.cs)
                var assemblies = world.IsAssembly ? new List<WorldRobot>() : WorldRobots.Of(world).ToList();
                var shownAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var root in children[string.Empty].OrderBy(o => Rank(o.Kind)).ThenBy(o => o.Name, StringComparer.CurrentCulture))
                {
                    if (root.Robot is { } rid && assemblies.FirstOrDefault(r => string.Equals(r.Id, rid, StringComparison.OrdinalIgnoreCase)) is { } robot)
                    {
                        if (shownAssemblies.Add(robot.Id))
                            AssemblyRow(world, robot, children[string.Empty].Where(x => string.Equals(x.Robot, rid, StringComparison.OrdinalIgnoreCase)).ToList(), children, parent);
                        continue;
                    }

                    AddNode(root, 0, children, parent);
                }
            }

            // [montaj-ortami] an assembly's Bağlar folder: its mates, then its joints
            int mateCount = world.IsAssembly ? world.Mates?.Count ?? 0 : 0;
            // [montaj-ortami] in a world an assembly's own joints are its own: they are edited in the assembly, not listed here
            var ownJoints = world.Joints.Where(j => !InsideAssembly(world, j.ObjectA, j.ObjectB)).ToList();
            if (ownJoints.Count + mateCount > 0 && Section("§joints", world.IsAssembly ? "Bağlar" : "Bağlantılar", ownJoints.Count + mateCount))
            {
                if (mateCount > 0) MateRows(world);
                // [ui-montaj-baglanti] each joint: its part on what it is joined to, its kind; a click picks it in the view
                foreach (var j in ownJoints.Take(200))
                {
                    var a = world.Find(j.ObjectA);
                    var b = string.IsNullOrEmpty(j.ObjectB) ? null : world.Find(j.ObjectB!);
                    // the port by its name ("Servo kolu"), not its key ("horn")
                    string port = string.IsNullOrEmpty(j.PortB) ? string.Empty
                        : " · " + (b != null && Scene.PortOf(b.Id) is { } pf && pf.Name == j.PortB ? Shell.Lang.T(pf.Label) : j.PortB);
                    string on = b != null ? Shell.Lang.ObjectName(b.Name) + port : Shell.Lang.T("zemin");
                    string kind = j.Kind switch
                    {
                        WorldJointKind.Fixed when !string.IsNullOrEmpty(j.PortB) && b != null && Scene.PortOf(b.Id) != null => "tahrikli",   // on a turning shaft
                        WorldJointKind.Fixed => "sabit",
                        WorldJointKind.Hinge => "menteşe",
                        WorldJointKind.Slider => "kızak",
                        WorldJointKind.Character => "küre",
                        _ => "ayarlı"
                    };
                    string id = j.Id;
                    var jointRow = TreeRow(0, Kind.Joint, $"{(a != null ? Shell.Lang.ObjectName(a.Name) : "?")} ← {on}", kind, false, false, null, null, () =>
                    {
                        Scene.Select(j.ObjectA);
                        Scene.HighlightJoint(id);
                        PickTreeLink("joint", id);   // [montaj-ortami] Delete takes the joint, not the part
                    }, null, IsTreeLink("joint", id));
                    jointRow.ContextMenu = TreeLinkMenu("joint", id);
                    TreePanel.Children.Add(jointRow);
                }
            }

            ChainRows(world);   // [tolerans-zinciri] Pages/WorldPage.Tolerance.cs
            if (world.Cables.Count > 0 && Section("§cables", "Kablolar", world.Cables.Count))
            {
                foreach (var c in world.Cables.Take(200))
                {
                    var a = world.Find(c.A.ObjectId);
                    var b = world.Find(c.B.ObjectId);
                    // [ui-review] a cable reads by what it joins ("Uno 5V → Omuz servosu V+"); a name made of ids
                    // ("O1:5V → O3:V+") goes under it with the gauge, a name the user gave stays on top
                    string ends = CableEnds(a, c.A.Pin, b, c.B.Pin);   // [ad-butun] names and pins: nothing in it is read as words
                    bool ids = c.Name.Length == 0 || (c.Name.StartsWith(c.A.ObjectId + ":", StringComparison.Ordinal) && c.Name.Contains(" → " + c.B.ObjectId + ":", StringComparison.Ordinal));
                    TreePanel.Children.Add(TreeRow(0, Kind.Cable, ids ? ends : Shell.Lang.Name(c.Name),
                        (ids ? string.Empty : ends + " · ") + $"{c.Awg:0} AWG", false, false, null, () => Scene.Select(c.A.ObjectId), null));
                }
            }

            RopesSection(world);   // [ip-cizim] Pages/WorldPage.Ropes.cs
        }

        private static bool Creates(Dictionary<string, (string Parent, string Port)> parent, string child, string newParent)
        {
            for (string? p = newParent; p != null; p = parent.TryGetValue(p, out var q) ? q.Parent : null)
            {
                if (p == child) return true;
            }

            return false;
        }

        private static int Rank(WorldObjectKind k) => k switch
        {
            WorldObjectKind.Board => 0,
            WorldObjectKind.Component => 1,
            WorldObjectKind.Body => 2,
            _ => 3
        };

        // [sahne-agaci] the tree by hierarchy (what hangs on what) or by kind (the boards, the parts, the mechanics …)
        private bool _treeByKind;

        /// <summary>The switch between the hierarchy and the groups by kind, at the tree's top.</summary>
        private FrameworkElement GroupingSwitch()
        {
            var pick = new Theme.Segmented(new (string, string, string?)[] { ("tree", Shell.Lang.T("Hiyerarşi"), "I.Hierarchy"), ("kind", Shell.Lang.T("Türe göre"), "I.Kinds") }, _treeByKind ? "kind" : "tree")
            {
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 2, 0, 4),
            };
            pick.Changed += v =>
            {
                _treeByKind = v == "kind";
                BuildPalette();
            };
            return pick;
        }

        /// <summary>A section's heading with its count; a click folds it. Whether it is open.</summary>
        private bool Section(string key, string title, int count)
        {
            bool open = !_collapsed.Contains(key);
            var head = new Shell.ActivatableGrid { Cursor = Cursors.Hand, Margin = new Thickness(2, 6, 4, 2), Background = Brushes.Transparent };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            var chevron = new Theme.Icon { Data = Geometry.Parse(open ? "M6,9 L12,15 L18,9" : "M9,6 L15,12 L9,18"), Size = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            chevron.SetResourceReference(Theme.Icon.ForegroundProperty, "B.TextMuted");
            head.Children.Add(chevron);
            var label = new TextBlock { Text = Shell.Lang.T(title) + "  " + count, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(StyleProperty, "Text.Overline");
            Grid.SetColumn(label, 1);
            head.Children.Add(label);
            void Toggle()
            {
                if (!_collapsed.Remove(key)) _collapsed.Add(key);
                BuildPalette();
            }

            head.Describe(title);
            head.Activate = Toggle;
            head.Fold = (open, Toggle);
            TreePanel.Children.Add(head);
            return open;
        }

        /// <summary>The group an object goes in when the tree is by kind.</summary>
        private string KindGroup(WorldObject o) =>
            o.Kind == WorldObjectKind.Board ? "Kartlar"
            : WorldPhysics.IsLiquid(o) ? "Sıvılar"
            : o.Kind == WorldObjectKind.Component ? "Parçalar"
            : o.Kind == WorldObjectKind.Model ? "3D modeller"
            : o.Kind == WorldObjectKind.Empty ? "Boş nesneler"
            : "Mekanik";

        private static int GroupRank(string g) => g switch { "Kartlar" => 0, "Parçalar" => 1, "Mekanik" => 2, "Sıvılar" => 3, "3D modeller" => 4, _ => 5 };

        /// <summary>
        /// [sahne-agaci] An object's icon and its colour: a board, a part by what it does (a motor or servo, a battery, a lamp
        /// or LED, a sensor), a liquid, a body by its shape (a box, a cylinder, a sphere, a wheel), a 3D model, an empty.
        /// </summary>
        private (string Glyph, Brush Brush) IconOf(Kind kind, WorldObject? o)
        {
            Brush Stage(Color c) => new SolidColorBrush(c);
            if (kind == Kind.Cable) return ("I.Cable", (Brush)FindResource("B.TextMuted"));
            if (kind == Kind.Rope) return ("I.Rope", (Brush)FindResource("B.TextMuted"));   // [ip-cizim]
            if (kind == Kind.Light) return ("I.Bulb", (Brush)FindResource("B.Warning"));   // [ui-agac-ortam]
            if (kind == Kind.Floor) return ("I.Floor", (Brush)FindResource("B.TextMuted"));
            if (kind == Kind.Wind) return ("I.Wind", (Brush)FindResource("B.Info"));
            if (kind == Kind.Gravity) return ("I.Force", (Brush)FindResource("B.TextMuted"));
            if (kind == Kind.Step) return ("I.Step", (Brush)FindResource("B.TextMuted"));   // [adaptif-adim]
            if (kind == Kind.Camera) return ("I.Focus", (Brush)FindResource("B.TextMuted"));
            if (kind == Kind.Joint) return ("I.Joint", (Brush)FindResource("B.Warning"));
            if (kind == Kind.Tolerance) return ("I.Dimension", (Brush)FindResource("B.TextMuted"));   // [tolerans-zinciri]
            if (kind is Kind.Mate or Kind.Assembly) return ("I.Assembly", Stage(Shell.StageColors.Assembly));   // [montaj-ortami]
            if (o == null) return ("I.Cube", Stage(Shell.StageColors.Code));
            if (o.Kind == WorldObjectKind.Board) return ("I.Pcb", Stage(Shell.StageColors.Pcb));
            if (WorldPhysics.IsLiquid(o)) return ("I.Drop", (Brush)FindResource("B.Info"));
            if (o.Kind == WorldObjectKind.Empty) return ("I.Empty", (Brush)FindResource("B.TextMuted"));
            if (o.Kind == WorldObjectKind.Model) return ("I.Part", Stage(Shell.StageColors.Assembly));
            if (o.Kind == WorldObjectKind.Component)
            {
                string what = ((o.PartId ?? string.Empty) + " " + (Lib.Find(o.PartId ?? string.Empty)?.Category ?? string.Empty)).ToLowerInvariant();
                string glyph = what.Contains("servo") || what.Contains("motor") || what.Contains("stepper") || what.Contains("fan") || what.Contains("pump") || what.Contains("esc") ? "I.Motor"
                    : what.Contains("bat") || what.Contains("lipo") || what.Contains("güç") || what.Contains("power") || what.Contains("supply") ? "I.Battery"
                    : what.Contains("led") || what.Contains("lamp") || what.Contains("light") || what.Contains("ışık") ? "I.Bulb"
                    : what.Contains("sensor") || what.Contains("sensör") || what.Contains("ultrason") || what.Contains("lidar") || what.Contains("camera") || what.Contains("imu") || what.Contains("hc-sr") ? "I.Sensor"
                    : "I.Chip";
                return (glyph, Stage(Shell.StageColors.Schematic));
            }

            string shape = (o.Shape ?? string.Empty).ToLowerInvariant();
            string body = shape switch { "cylinder" => "I.Cylinder", "sphere" => "I.Sphere", "wheel" => "I.Wheel", _ => "I.Cube" };
            return (body, Stage(Shell.StageColors.Code));
        }

        private enum Kind
        {
            Light,   // [ui-agac-ortam] the environment's rows
            Floor,   // [sonsuz-taban]
            Wind,
            Gravity,
            Step,   // [adaptif-adim]
            Camera,
            Board,
            Part,
            Body,
            Model,
            Cable,
            Joint,
            Mate,
            Assembly,
            Rope,   // [ip-cizim]
            Tolerance   // [tolerans-zinciri]
        }

        /// <summary>[tree-search] Whether an object matches the scene search: its name, part, kind or tag; "t:" only tags, "l:" only layers.</summary>
        private bool TreeMatches(WorldDocument world, WorldObject o, string query)
        {
            bool Has(string? text, string q) => text != null && Shell.Lang.Fold(text).Contains(Shell.Lang.Fold(q));
            if (query.StartsWith("t:", StringComparison.OrdinalIgnoreCase)) return Has(WorldLayers.TagOf(o), query.Substring(2).Trim());
            if (query.StartsWith("l:", StringComparison.OrdinalIgnoreCase))
            {
                string l = query.Substring(2).Trim();
                return Has(WorldLayers.NameOf(world, WorldLayers.LayerOf(o)), l) || Has(Shell.Lang.T(WorldLayers.NameOf(world, WorldLayers.LayerOf(o))), l);
            }

            return Has(o.Name, query) || Has(o.PartId, query) || Has(WorldLayers.TagOf(o), query) || Has(KindText(o), query) || Has(Shell.Lang.T(KindText(o)), query);
        }

        private void AddNode(WorldObject o, int depth, ILookup<string, WorldObject> children, Dictionary<string, (string Parent, string Port)> parent)
        {
            var kids = children[o.Id].ToList();
            bool open = !_collapsed.Contains(o.Id);
            var kind = o.Kind switch
            {
                WorldObjectKind.Board => Kind.Board,
                WorldObjectKind.Component => Kind.Part,
                WorldObjectKind.Model => Kind.Model,
                _ => Kind.Body
            };
            string sub = o.Kind switch
            {
                WorldObjectKind.Board => "Kart" + (World?.FindDesign(o.DesignId) is { } d ? " · " + d.Package.Schematic.Parts.Count + " parça" : string.Empty),
                WorldObjectKind.Component => Lib.Find(o.PartId ?? string.Empty)?.Name ?? o.PartId ?? "Parça",
                WorldObjectKind.Model => "3D model",
                WorldObjectKind.Empty => "Boş nesne",   // [empty]
                _ => RobotTwin.CoreSim.Sandbox.ReadyParts.Of(o)?.Name ?? RobotTwin.CoreSim.Sandbox.DriveParts.Of(o)?.Name ?? Shell.ShapeNames.Of(o.Shape) + (string.IsNullOrEmpty(o.Material) ? string.Empty : " · " + Shell.Lang.T(RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name))   // [objs] [drive]
            };
            if (parent.TryGetValue(o.Id, out var pp) && !string.IsNullOrEmpty(pp.Port)) sub += pp.Port == "horn" ? " · servo koluna takılı" : pp.Port == "shaft" ? " · mile takılı" : " · " + pp.Port;
            if (o.IsStatic) sub += " · sabit";
            if (_session.State != Simulation.SimState.Stopped)
            {
                double t = _session.Temperature(o);
                if (_session.FaultOf(o.Id) is { } fault) sub = fault.AreaName + " arızası · " + sub;   // [u8]
                else if (!double.IsNaN(t) && t > 60) sub = $"{t:0} °C · " + sub;
            }

            // [u9] a board's or a PLC's state, a dot and a word before the subtitle; [montaj-ortami] in an assembly, a part's freedom
            var chip = StateChip(o) ?? (World is { } cw ? FreedomChip(cw, o) : null);
            _treeOrder.Add(o.Id);
            TreePanel.Children.Add(TreeRow(depth, kind, Shell.Lang.ObjectName(o.Name), sub, kids.Count > 0, open, o.Id, chip,   // [ad-butun]
                () => ClickTreeRow(o.Id),   // [multiselect] Ctrl+click, Shift+click (Pages/WorldPage.MultiSelect.cs)
                kids.Count == 0 ? null : () =>
                {
                    if (!_collapsed.Remove(o.Id)) _collapsed.Add(o.Id);
                    BuildPalette();
                }));
            if (!open) return;
            foreach (var k in kids.OrderBy(x => Rank(x.Kind)).ThenBy(x => x.Name, StringComparer.CurrentCulture)) AddNode(k, depth + 1, children, parent);
        }

        /// <summary>
        /// [u9] The state chip of a board or a PLC: while the world runs, how its code fared (çalışıyor, kod yok, derleme hatası
        /// …) or the PLC's RUN / STOP / FAULT; stopped, a board without any code says so.
        /// </summary>
        private (string Text, string Kind)? StateChip(WorldObject o)
        {
            if (_session.State != Simulation.SimState.Stopped)
            {
                if (_session.BoardState(o.Id) is { } b) return b;
                // [u8] a failure marks its object until the next run (a PLC says its own STOP / FAULT below)
                if (_session.FaultOf(o.Id) != null && o.PartId != RobotTwin.CoreSim.Design.CellParts.PlcId) return ("arıza", "fault");
                if (o.PartId == RobotTwin.CoreSim.Design.CellParts.PlcId)
                {
                    var (text, kind) = PlcBand(o.Id);
                    int colon = text.IndexOf(':');
                    return kind == "idle" ? null : (colon > 0 ? text.Substring(0, colon) : text, kind);   // RUN, STOP, FAULT: the reason is in the inspector
                }

                return null;
            }

            if (o.Kind == WorldObjectKind.Board && World?.FindDesign(o.DesignId) is { } d && d.Package.Firmware.Count == 0) return ("kod yok", "idle");
            return null;
        }

        /// <summary>The tree's rows by object id (as last built), for opening a row's menu after the tree was built again.</summary>
        private readonly Dictionary<string, FrameworkElement> _treeRows = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);

        private FrameworkElement TreeRow(int depth, Kind kind, string title, string subtitle, bool hasKids, bool open, string? id, Action click, Action? toggle) =>
            TreeRow(depth, kind, title, subtitle, hasKids, open, id, null, click, toggle);

        /// <summary>
        /// An object's size as it is drawn (its own box, unturned): a part or a model has no size fields of its own, and a
        /// 140 × 100 × 18 mm base read "100 × 100 × 100 mm".
        /// </summary>
        private string SizeText(WorldObject obj)
        {
            var b = Scene.LocalBounds(obj.Id);
            return b.IsEmpty
                ? $"{obj.SizeX * 1000:0.#} × {obj.SizeY * 1000:0.#} × {obj.SizeZ * 1000:0.#} mm"
                : $"{b.SizeX * 1000:0.#} × {b.SizeY * 1000:0.#} × {b.SizeZ * 1000:0.#} mm";
        }

        /// <summary>
        /// [ad-butun] A cable by what it joins ("Uno 5V → Omuz servosu V+"), each object's name read whole and the text
        /// marked as names: a pin's letter after a name ("Sol sinyal on A") gave a pattern its words.
        /// </summary>
        private static string CableEnds(WorldObject? a, string pinA, WorldObject? b, string pinB) =>
            Shell.Lang.Name($"{(a != null ? Shell.Lang.NameText(a.Name) : "?")} {pinA} → {(b != null ? Shell.Lang.NameText(b.Name) : "?")} {pinB}");

        /// <summary>
        /// [lang] A body from the user's own part file is called what the part calls it ("Kol 1" stood as "Arm 1"): never
        /// translated. A template's objects and a circuit's parts (named after the library's parts) still are.
        /// </summary>
        private static TextBlock Keep(WorldObject? o, TextBlock text)
        {
            if (o?.ModelSource != null) Shell.Lang.SetKeep(text, true);
            return text;
        }

        private FrameworkElement TreeRow(int depth, Kind kind, string title, string subtitle, bool hasKids, bool open, string? id, (string Text, string Kind)? chip, Action click, Action? toggle, bool highlight = false, IReadOnlyList<WorldObject>? holds = null)
        {
            bool selected = highlight || (id != null && Scene.IsSelected(id));   // [multiselect]
            // [sahne-agaci] one line a row: what it is (its icon), its name, then a short muted note; the note in full in its tooltip
            var row = new Shell.ActivatableGrid { OwnClick = true, Activate = click, Chosen = selected, Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 4, 0), MinHeight = 22 };
            var obj = id != null ? World?.Find(id) : null;
            // [onizleme] its details a moment's rest away, the row itself one line
            Shell.HoverPreview.Attach(row, () => Shell.HoverPreview.Card(title, subtitle, obj == null ? null : new[]
            {
                (Shell.Lang.T("Tür"), Shell.Lang.T(KindText(obj))),
                (Shell.Lang.T("Malzeme"), Shell.Lang.T(RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(obj.Material).Name)),
                (Shell.Lang.T("Boyut"), SizeText(obj)),
                (Shell.Lang.T("Konum"), $"{obj.Pose.X * 1000:0}, {obj.Pose.Y * 1000:0}, {obj.Pose.Z * 1000:0} mm"),
                (Shell.Lang.T("Katman"), Shell.Lang.T(WorldLayers.NameOf(World!, WorldLayers.LayerOf(obj)))),
            }));
            if (obj != null && World is { } tw && !WorldBuilding.ActiveInHierarchy(tw, obj)) row.Opacity = 0.5;   // [active] Unity greys inactive rows
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6 + depth * 14) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(19) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // [ui-agac-gorunurluk] the eye and the lock at its right (Pages/WorldPage.ViewState.cs)
            if (ViewButtons(holds ?? (obj != null && kind != Kind.Assembly ? new[] { obj } : null), Shell.Lang.Name(title), row) is { } viewButtons)
            {
                Grid.SetColumn(viewButtons, 4);
                row.Children.Add(viewButtons);
            }

            if (hasKids && toggle != null) row.Fold = (open, toggle);
            // Guide lines of the hierarchy.
            if (depth > 0)
            {
                var guide = new Rectangle { Width = 1, Fill = (Brush)FindResource("B.BorderStrong"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
                row.Children.Add(guide);
            }

            if (hasKids)
            {
                var chevron = new Theme.Icon
                {
                    Data = Geometry.Parse(open ? "M6,9 L12,15 L18,9" : "M9,6 L15,12 L9,18"),
                    Size = 12,
                    Foreground = (Brush)FindResource("B.TextMuted"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var hit = new Border { Background = Brushes.Transparent, Child = chevron, ToolTip = open ? "Daralt" : "Genişlet" };
                hit.MouseLeftButtonUp += (_, e) =>
                {
                    toggle?.Invoke();
                    e.Handled = true;
                };
                Grid.SetColumn(hit, 1);
                row.Children.Add(hit);
            }

            // [d14-1] [sahne-agaci] what it is at a glance: its shape or kind's icon, in its editor's colour (Shell/StageColors.cs)
            var (glyph, brush) = IconOf(kind, obj);
            var icon = new Theme.Icon { Data = (Geometry)FindResource(glyph), Size = 13, Foreground = brush, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(icon, 2);
            row.Children.Add(icon);

            var text = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = true };
            if (id != null && id == _renaming && World?.Find(id) is { } renamed) text.Children.Add(RenameBox(renamed));   // [hierarchy] F2
            else text.Children.Add(Keep(obj, new TextBlock
            {
                Text = title, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)FindResource(selected ? "B.Text" : "B.TextSecondary"), VerticalAlignment = VerticalAlignment.Center,
                FontWeight = id != null && string.Equals(World?.DefaultParent, id, StringComparison.OrdinalIgnoreCase) ? FontWeights.Bold : FontWeights.Normal,   // [default-parent] bold, as Unity shows it
                ToolTip = id != null && string.Equals(World?.DefaultParent, id, StringComparison.OrdinalIgnoreCase) ? Shell.Lang.T("Varsayılan üst nesne: yeni nesneler buna takılır") : null
            }));
            if (text.Children[0] is FrameworkElement name) DockPanel.SetDock(name, Dock.Left);
            var subLine = new TextBlock { Text = subtitle, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = Shell.TypeScale.Caption - 0.5 };
            if (selected) subLine.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            if (chip is { } c)
            {
                // [u9] the state first: a coloured dot (its word in the tooltip), then the note
                var dot = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = Shell.Lang.T(c.Text) };
                dot.SetResourceReference(Shape.FillProperty, c.Kind switch { "run" => "B.Success", "fault" => "B.Danger", "stop" => "B.Warning", _ => "B.TextMuted" });
                DockPanel.SetDock(dot, Dock.Left);
                text.Children.Add(dot);
            }

            text.Children.Add(subLine);
            Grid.SetColumn(text, 3);
            row.Children.Add(text);

            TreeRowDrag(row, id);   // [reparent] Unity's drag onto another row (Pages/WorldPage.TreeDrag.cs)
            if (selected) Shell.SelectedRow.Paint(row, true);
            row.MouseEnter += (_, _) => { if (!selected) row.Background = (Brush)FindResource("B.Hover"); };
            row.MouseLeave += (_, _) => { if (!selected) row.Background = Brushes.Transparent; };
            row.MouseLeftButtonUp += (_, e) =>
            {
                if (e.ClickCount >= 2 && id != null)
                {
                    Scene.Select(id);
                    Scene.FrameCurrent();
                }
                else
                {
                    click();
                }
            };
            if (id != null && World?.Find(id) != null)
            {
                // [hierarchy] Unity's menu (Pages/WorldPage.SceneMenu.cs); a right click also selects the row
                var menu = SceneMenu(id);
                if (hasKids)
                {
                    var fold = new MenuItem { Header = open ? "Alt nesneleri gizle" : "Alt nesneleri göster" };
                    fold.Click += (_, _) => toggle?.Invoke();
                    menu.Items.Insert(0, new Separator());
                    menu.Items.Insert(0, fold);
                }

                row.ContextMenu = menu;
                _treeRows[id] = row;
                row.MouseRightButtonDown += (_, e) =>
                {
                    if (Scene.IsSelected(id)) return;   // [multiselect] a right click on the selection keeps it
                    // selecting builds the tree again and this row goes with its menu: the new row's menu is opened instead
                    Scene.Select(id);
                    e.Handled = true;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_treeRows.TryGetValue(id, out var now) && now.ContextMenu is { } m && now.IsVisible)
                        {
                            m.PlacementTarget = now;
                            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                            m.IsOpen = true;
                        }
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                };
            }

            return row;
        }
    }
}
