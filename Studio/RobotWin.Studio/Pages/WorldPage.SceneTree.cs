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
        private readonly HashSet<string> _collapsed = new HashSet<string>(StringComparer.Ordinal);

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
            foreach (var id in Scene.SelectedAll) h.Add(id);
            h.Add(Scene.Selected);
            h.Add(_session.State);
            return h.ToHashCode();
        }

        private void BuildScenePalette()
        {
            _sceneTreeShown = SearchBox.Text.Trim().Length == 0 && _session.State == Simulation.SimState.Stopped ? SceneTreeSignature() : 0;   // [k16]
            _treeOrder.Clear();   // [multiselect] the rows' order, for a Shift+click range
            TreeRootDrop();   // [reparent] a row dropped on empty room leaves its parent
            var world = World;
            if (world == null) return;
            Palette.Children.Add(Note($"{world.Objects.Count} nesne · {world.Cables.Count} kablo · {world.Joints.Count} mekanik bağlantı"));
            // [u18] how the tree reads: a tip, put away once read
            if (world.Objects.Count > 0)
                Palette.Children.Add(Tip("Bir nesneye bağlanan (vidalanan, kola / mile takılan) her şey onun altında görünür; bir satırı başka bir satırın üstüne sürüklemek onu oraya sabitler, boş yere bırakmak ayırır."));
            if (world.Objects.Count == 0)
            {
                Palette.Children.Add(Tip("Dünya boş. Kartlar, Parçalar veya Mekanik sekmesinden nesne ekleyin."));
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

            Palette.ContextMenu = SceneMenu(null);   // [hierarchy] paste, create
            string query = SearchBox.Text.Trim();
            if (query.Length > 0)
            {
                // [tree-search] Unity's Hierarchy search: the matches as a flat list ("t:" a tag, "l:" a layer)
                var hits = world.Objects.Where(o => TreeMatches(world, o, query)).OrderBy(o => o.Name, StringComparer.CurrentCulture).ToList();
                Palette.Children.Add(Caption(hits.Count == 0 ? "Eşleşen nesne yok" : $"{hits.Count} eşleşme", 6));
                var none = Enumerable.Empty<WorldObject>().ToLookup(o => string.Empty);
                foreach (var hit in hits) AddNode(hit, 0, none, parent);
                return;
            }

            var children = world.Objects.ToLookup(o => parent.TryGetValue(o.Id, out var p) ? p.Parent : string.Empty);
            Palette.Children.Add(Caption("Sahne", 6));
            foreach (var root in children[string.Empty].OrderBy(o => Rank(o.Kind)).ThenBy(o => o.Name, StringComparer.CurrentCulture))
            {
                AddNode(root, 0, children, parent);
            }

            if (world.Cables.Count > 0)
            {
                Palette.Children.Add(Caption("Kablolar"));
                foreach (var c in world.Cables.Take(60))
                {
                    var a = world.Find(c.A.ObjectId);
                    var b = world.Find(c.B.ObjectId);
                    // [ui-review] a cable reads by what it joins ("Uno 5V → Omuz servosu V+"); a name made of ids
                    // ("O1:5V → O3:V+") goes under it with the gauge, a name the user gave stays on top
                    string ends = $"{a?.Name ?? "?"} {c.A.Pin} → {b?.Name ?? "?"} {c.B.Pin}";
                    bool ids = c.Name.Length == 0 || c.Name == $"{c.A.ObjectId}:{c.A.Pin} → {c.B.ObjectId}:{c.B.Pin}";
                    Palette.Children.Add(TreeRow(0, Kind.Cable, ids ? ends : c.Name,
                        (ids ? (c.Name.Length > 0 ? c.Name + " · " : string.Empty) : ends + " · ") + $"{c.Awg:0} AWG", false, false, null, () => Scene.Select(c.A.ObjectId), null));
                }
            }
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

        private enum Kind
        {
            Board,
            Part,
            Body,
            Model,
            Cable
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
                _ => RobotTwin.CoreSim.Sandbox.ReadyParts.Of(o)?.Name ?? RobotTwin.CoreSim.Sandbox.DriveParts.Of(o)?.Name ?? o.Shape + (string.IsNullOrEmpty(o.Material) ? string.Empty : " · " + o.Material)   // [objs] [drive]
            };
            if (parent.TryGetValue(o.Id, out var pp) && !string.IsNullOrEmpty(pp.Port)) sub += pp.Port == "horn" ? " · servo koluna takılı" : pp.Port == "shaft" ? " · mile takılı" : " · " + pp.Port;
            if (o.IsStatic) sub += " · sabit";
            if (_session.State != Simulation.SimState.Stopped)
            {
                double t = _session.Temperature(o);
                if (_session.FaultOf(o.Id) is { } fault) sub = fault.AreaName + " arızası · " + sub;   // [u8]
                else if (!double.IsNaN(t) && t > 60) sub = $"{t:0} °C · " + sub;
            }

            var chip = StateChip(o);   // [u9] a board's or a PLC's state, a dot and a word before the subtitle
            _treeOrder.Add(o.Id);
            Palette.Children.Add(TreeRow(depth, kind, o.Name, sub, kids.Count > 0, open, o.Id, chip,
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

        private FrameworkElement TreeRow(int depth, Kind kind, string title, string subtitle, bool hasKids, bool open, string? id, Action click, Action? toggle) =>
            TreeRow(depth, kind, title, subtitle, hasKids, open, id, null, click, toggle);

        private FrameworkElement TreeRow(int depth, Kind kind, string title, string subtitle, bool hasKids, bool open, string? id, (string Text, string Kind)? chip, Action click, Action? toggle)
        {
            bool selected = id != null && Scene.IsSelected(id);   // [multiselect]
            var row = new Grid { Cursor = Cursors.Hand, Background = selected ? (Brush)FindResource("B.AccentSoft") : Brushes.Transparent, Margin = new Thickness(0, 0, 4, 1) };
            if (id != null && World is { } tw && tw.Find(id) is { } to && !WorldBuilding.ActiveInHierarchy(tw, to)) row.Opacity = 0.5;   // [active] Unity greys inactive rows
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8 + depth * 16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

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

            // [d14-1] a kind in its editor's colour (Shell/StageColors.cs); a cable in the theme's muted ink
            var (glyph, brush) = kind switch
            {
                Kind.Board => ("I.Pcb", (Brush)new SolidColorBrush(Shell.StageColors.Pcb)),
                Kind.Part => ("I.Chip", new SolidColorBrush(Shell.StageColors.Schematic)),
                Kind.Model => ("I.Cube", new SolidColorBrush(Shell.StageColors.Assembly)),
                Kind.Cable => ("I.Cable", (Brush)FindResource("B.TextMuted")),
                _ => ("I.Cube", new SolidColorBrush(Shell.StageColors.Code))
            };
            var icon = new Theme.Icon { Data = (Geometry)FindResource(glyph), Size = 14, Foreground = brush, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(icon, 2);
            row.Children.Add(icon);

            var text = new StackPanel { Margin = new Thickness(0, 5, 0, 5) };
            if (id != null && id == _renaming && World?.Find(id) is { } renamed) text.Children.Add(RenameBox(renamed));   // [hierarchy] F2
            else text.Children.Add(new TextBlock
            {
                Text = title, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)FindResource(selected ? "B.Text" : "B.TextSecondary"),
                FontWeight = id != null && string.Equals(World?.DefaultParent, id, StringComparison.OrdinalIgnoreCase) ? FontWeights.Bold : FontWeights.Normal,   // [default-parent] bold, as Unity shows it
                ToolTip = id != null && string.Equals(World?.DefaultParent, id, StringComparison.OrdinalIgnoreCase) ? Shell.Lang.T("Varsayılan üst nesne: yeni nesneler buna takılır") : null
            });
            var subLine = new TextBlock { Text = subtitle, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis };
            if (chip is { } c)
            {
                // [u9] the state first: a coloured dot and its word, then the subtitle
                var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, c.Kind switch { "run" => "B.Success", "fault" => "B.Danger", "stop" => "B.Warning", _ => "B.TextMuted" });
                var word = new TextBlock { Text = Shell.Lang.T(c.Text), Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 0, 6, 0) };
                var line = new DockPanel();
                DockPanel.SetDock(dot, Dock.Left);
                DockPanel.SetDock(word, Dock.Left);
                line.Children.Add(dot);
                line.Children.Add(word);
                line.Children.Add(subLine);
                text.Children.Add(line);
            }
            else
            {
                text.Children.Add(subLine);
            }
            Grid.SetColumn(text, 3);
            row.Children.Add(text);

            TreeRowDrag(row, id);   // [reparent] Unity's drag onto another row (Pages/WorldPage.TreeDrag.cs)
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
                row.MouseRightButtonDown += (_, _) =>
                {
                    if (!Scene.IsSelected(id)) Scene.Select(id);   // [multiselect] a right click on the selection keeps it
                };
            }

            return row;
        }
    }
}
