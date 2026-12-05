using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [ui-agac-gorunurluk] What the view shows of each object, from the scene tree: an eye (hidden in the view only, the
    /// run keeps it), a lock (not picked in the view, not moved, not deleted), translucent, and "show only this" (the others
    /// out of the view for the moment; asked again, they come back). A placed assembly's row acts on all of its parts.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>The objects a row's eye and lock act on: an assembly's parts, else the object itself.</summary>
        private List<WorldObject> ViewHolds(WorldObject o)
        {
            var world = World;
            if (world == null) return new List<WorldObject> { o };
            var ids = AssemblyGroup(o.Id);
            return ids == null ? new List<WorldObject> { o } : ids.Select(world.Find).Where(x => x != null).Select(x => x!).ToList();
        }

        /// <summary>Hides the objects in the view, or shows them when all are hidden.</summary>
        private void ToggleHidden(IReadOnlyList<WorldObject> objs, string name)
        {
            if (objs.Count == 0) return;
            bool hide = !objs.All(WorldBuilding.IsHidden);
            Edit(hide ? $"{name} gizlendi" : $"{name} gösterildi", () =>
            {
                foreach (var o in objs) WorldBuilding.SetHidden(o, hide);
            });
        }

        /// <summary>Locks the objects (or unlocks them when all are locked).</summary>
        private void ToggleLocked(IReadOnlyList<WorldObject> objs, string name)
        {
            if (objs.Count == 0) return;
            bool lockIt = !objs.All(WorldBuilding.IsLocked);
            Edit(lockIt ? $"{name} kilitlendi" : $"{name} kilidi açıldı", () =>
            {
                foreach (var o in objs) WorldBuilding.SetLocked(o, lockIt);
            });
        }

        /// <summary>Draws the objects translucent (or solid again when all are).</summary>
        private void ToggleGhost(IReadOnlyList<WorldObject> objs, string name)
        {
            if (objs.Count == 0) return;
            bool ghost = !objs.All(WorldBuilding.IsGhost);
            Edit(ghost ? $"{name} yarı saydam" : $"{name} katı", () =>
            {
                foreach (var o in objs) WorldBuilding.SetGhost(o, ghost);
            });
        }

        /// <summary>Only these in the view (not saved); asked again while it holds, everything comes back.</summary>
        private void ToggleIsolate(IReadOnlyList<WorldObject> objs, string name)
        {
            if (Scene.Isolated != null)
            {
                Scene.Isolated = null;
                W.Status = Lang.T("Hepsi gösterildi");
            }
            else
            {
                Scene.Isolated = new HashSet<string>(objs.Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
                W.Status = $"{name}: " + Lang.T("yalnız bu gösteriliyor");
            }

            Scene.Rebuild(reuseModels: true);
            BuildTree();
        }

        /// <summary>The view's commands of an object for its right-click menu: hide, only this, translucent, lock.</summary>
        private void AddViewItems(ContextMenu menu, WorldObject o)
        {
            var holds = ViewHolds(o);
            string name = holds.Count > 1 && o.Robot is { } rid && World != null && WorldRobots.Find(World, rid) is { } robot ? Lang.Name(robot.Name) : o.Name;
            bool hidden = holds.All(WorldBuilding.IsHidden), locked = holds.All(WorldBuilding.IsLocked), ghost = holds.All(WorldBuilding.IsGhost);
            menu.Items.Add(MenuEntry(hidden ? "Göster" : "Gizle", null, () => ToggleHidden(holds, name)));
            menu.Items.Add(MenuEntry(Scene.Isolated != null ? "Hepsini göster" : "Yalnız bunu göster", null, () => ToggleIsolate(holds, name)));
            var translucent = new MenuItem { Header = "Yarı saydam", IsCheckable = true, IsChecked = ghost };
            translucent.Click += (_, _) => ToggleGhost(holds, name);
            menu.Items.Add(translucent);
            menu.Items.Add(MenuEntry(locked ? "Kilidi aç" : "Kilitle", null, () => ToggleLocked(holds, name)));
        }

        /// <summary>
        /// A row's eye and lock at its right: shown while the pointer is on the row, and always when they say something (a
        /// hidden, translucent or locked object). A click toggles; the row is not picked by it.
        /// </summary>
        private FrameworkElement? ViewButtons(IReadOnlyList<WorldObject>? objs, string name, Grid row)
        {
            if (objs == null || objs.Count == 0 || World?.IsAssembly == true && objs.Count > 1) return null;
            bool hidden = objs.All(WorldBuilding.IsHidden), locked = objs.All(WorldBuilding.IsLocked), ghost = objs.All(WorldBuilding.IsGhost);
            bool isolatedOut = Scene.Isolated != null && !objs.Any(o => Scene.Isolated.Contains(o.Id));
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 2, 0) };

            FrameworkElement Button(string glyph, string tip, bool on, Action toggle)
            {
                var icon = new Theme.Icon { Data = (Geometry)FindResource(glyph), Size = 12, VerticalAlignment = VerticalAlignment.Center };
                icon.SetResourceReference(Theme.Icon.ForegroundProperty, on ? "B.TextSecondary" : "B.TextMuted");
                var hit = new Border { Background = Brushes.Transparent, Width = 18, Height = 18, Child = icon, ToolTip = Lang.T(tip), Cursor = Cursors.Arrow, Opacity = on ? 1 : 0 };
                System.Windows.Automation.AutomationProperties.SetName(hit, Lang.T(tip));
                hit.MouseLeftButtonDown += (_, e) => e.Handled = true;   // not the row's drag or pick
                hit.MouseLeftButtonUp += (_, e) =>
                {
                    toggle();
                    e.Handled = true;
                };
                if (!on)
                {
                    row.MouseEnter += (_, _) => hit.Opacity = 0.7;
                    row.MouseLeave += (_, _) => hit.Opacity = 0;
                }

                return hit;
            }

            string eye = hidden || isolatedOut ? "I.EyeOff" : ghost ? "I.ShadeXray" : "I.Eye";
            panel.Children.Add(Button(eye, hidden ? "Göster" : "Gizle", hidden || ghost || isolatedOut, () => ToggleHidden(objs, name)));
            panel.Children.Add(Button("I.Lock", locked ? "Kilidi aç" : "Kilitle", locked, () => ToggleLocked(objs, name)));
            if (hidden || isolatedOut) row.Opacity = 0.5;   // faded, as an inactive row
            return panel;
        }

        /// <summary>
        /// [ui-agac-gorunurluk] --fault tree-view-state: a template's first object hidden, the second translucent, the third
        /// locked and the fourth isolated, then each one's row, its drawing and whether a click in the view picks it.
        /// </summary>
        internal string ViewStateSnapshot()
        {
            var world = World;
            if (world == null) return "no world";
            var objs = world.Objects.Where(o => AssemblyGroup(o.Id) == null).Take(4).ToList();
            if (objs.Count < 4) return "fewer than four objects";
            WorldBuilding.SetHidden(objs[0], true);
            WorldBuilding.SetGhost(objs[1], true);
            WorldBuilding.SetLocked(objs[2], true);
            Scene.Rebuild(reuseModels: true);
            BuildTree();
            var lines = new List<string>();
            foreach (var o in objs.Take(3))
                lines.Add($"{o.Id} hidden={WorldBuilding.IsHidden(o)} ghost={WorldBuilding.IsGhost(o)} locked={WorldBuilding.IsLocked(o)} drawn={Scene.IsDrawn(o.Id)} translucent={Scene.IsTranslucent(o.Id)} pickable={Scene.CanPick(o.Id)}");
            Scene.Isolated = new HashSet<string>(new[] { objs[3].Id }, StringComparer.OrdinalIgnoreCase);
            Scene.Rebuild(reuseModels: true);
            lines.Add($"isolated {objs[3].Id}: drawn {world.Objects.Count(o => Scene.IsDrawn(o.Id))} of {world.Objects.Count}");
            Scene.Isolated = null;
            Scene.Rebuild(reuseModels: true);
            lines.Add($"isolation off: drawn {world.Objects.Count(o => Scene.IsDrawn(o.Id))} of {world.Objects.Count}");
            BuildTree();
            return string.Join("\n", lines);
        }
    }
}
