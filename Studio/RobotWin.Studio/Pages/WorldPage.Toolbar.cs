using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    public partial class WorldPage
    {
        // ================================================================ toolbar

        private void OnTool(object sender, RoutedEventArgs e)
        {
            var tool = (string)((FrameworkElement)sender).Tag switch { "Cable" => WorldTool.Cable, "Joint" => WorldTool.Joint, "Mate" => WorldTool.Mate, "Measure" => WorldTool.Measure, "Rope" => WorldTool.Rope, _ => WorldTool.Select };
            SetTool(tool);
        }

        private void SetTool(WorldTool tool)
        {
            if (tool == WorldTool.Mate && World?.IsAssembly != true)
            {
                // [montaj-ortami] mates are an assembly's: a world takes its parts already put together
                W.Status = Lang.T("Bağlar montajda kurulur");
                return;
            }

            Scene.Tool = tool;
            ToolSelect.IsChecked = tool == WorldTool.Select;
            ToolCable.IsChecked = tool is WorldTool.Cable or WorldTool.Joint or WorldTool.Mate or WorldTool.Rope;   // [toolbar] the connect group
            if (tool is WorldTool.Cable or WorldTool.Joint or WorldTool.Mate or WorldTool.Rope) Theme.ToolFlyout.Select(ToolCable, tool.ToString());
            ToolMeasure.IsChecked = BarMeasure.IsChecked = tool == WorldTool.Measure;   // [montaj-ortami] the ruler
            BarMate.IsChecked = tool == WorldTool.Mate;   // the assembly's bar
            BarJoint.IsChecked = tool == WorldTool.Joint;
            BarCable.IsChecked = tool == WorldTool.Cable;
            if (tool != WorldTool.Measure) ClearMeasure();
            // [bag-secim] its panel is there while the tool is in hand; what was picked goes with it
            if (tool != WorldTool.Mate) CloseMatePanel();
            else if (_matePanel == null) OpenMatePanel();
            if (tool == WorldTool.Joint && Scene.Selected == null) W.Status = "Seçim yok";
        }

        /// <summary>[grid] The rotate step of the Grid and Snap window (15° when it is 0).</summary>
        private double RotateStepNow => Scene.RotateStep > 0 ? Scene.RotateStep : 15;

        private void Rotate(double degrees)
        {
            var o = World?.Find(Scene.Selected);
            if (o == null) return;
            int mounted = World!.MountedOn(o.Id).Count;
            Edit(mounted > 0 ? $"{o.Name} ve üstündeki {mounted} parça döndürüldü" : $"{o.Name} döndürüldü", () => World.RotateAssembly(o, degrees));
        }

        private void Duplicate()
        {
            var world = World;
            var o = world?.Find(Scene.Selected);
            if (world == null || o == null) return;
            // [hierarchy] with what is mounted on it, the joints, cables and mates among them; [multiselect] the whole selection
            var ids = SelectionIds();
            var fragment = WorldFragment.Take(world, ids);
            List<WorldObject> copies = new List<WorldObject>();
            Edit(ids.Count > 1 ? $"{ids.Count} nesne çoğaltıldı" : $"{o.Name} çoğaltıldı", () => copies = fragment.PasteInto(world, new RobotTwin.CoreSim.Mechanics.Vec3(0.05, 0, 0)).ToList());
            if (copies.Count > 0) Scene.SelectMany(copies.Select(c => c.Id).ToList());
        }

        private void Delete()
        {
            if (DeleteTreeLink()) return;   // [montaj-ortami] a mate or joint row picked in the tree
            var world = World;
            if (world != null && SelectedAssembly() is { } assembly)
            {
                // [montaj-ortami] a world's assembly goes whole, with its joints and cables
                int n = 0;
                Edit(Shell.Lang.T("Montaj kaldırıldı"), () => n = WorldRobots.Remove(world, assembly.Id));
                Scene.Select(null);
                return;
            }

            var o = world?.Find(Scene.Selected);
            if (world == null || o == null) return;
            var ids = SelectionIds();
            if (ids.Count > 1)
            {
                // [multiselect] every selected one that may go (a locked one stays), with what is mounted on it
                var gone = ids.Where(id => world.Find(id) is { } x && !DeleteBlocked(x)).ToList();
                if (gone.Count == 0) return;
                Edit($"{gone.Count} nesne silindi", () => WorldFragment.RemoveFrom(world, gone));
                Scene.Select(null);
                return;
            }

            if (DeleteBlocked(o)) return; // [terrain] locked
            int mounted = world.MountedOn(o.Id).Count;
            // [hierarchy] as Unity: what is mounted on it goes with it (the menu also deletes it alone)
            Edit(mounted > 0 ? $"{o.Name} ve takılı {mounted} parça silindi" : $"{o.Name} silindi", () => WorldFragment.RemoveFrom(world, new[] { o.Id }));
            Scene.Select(null);
        }

        private void OnUndo(object sender, RoutedEventArgs e)
        {
            if (!TerrainUndoRedo(false)) W.Undo(); // [terrain] terrain strokes in the Arazi tab
        }

        private void OnRedo(object sender, RoutedEventArgs e)
        {
            if (!TerrainUndoRedo(true)) W.Redo(); // [terrain]
        }

        private void OnTop(object sender, RoutedEventArgs e) => Scene.TopView();

        /// <summary>[kamera-takip] The follow button: a click turns it on and off, held down it lists the three ways to follow.</summary>
        private void InitFollow() => Theme.ToolFlyout.Attach(FollowToggle, new[]
        {
            new Theme.ToolChoice(nameof(FollowMode.Place), "Birlikte takip et", "I.FollowWith", "Shift+F"),
            new Theme.ToolChoice(nameof(FollowMode.Behind), "Arkasından takip et", "I.FollowBehind", "Shift+F"),
            new Theme.ToolChoice(nameof(FollowMode.Look), "Yerinden izle", "I.Eye", "Shift+F")
        }, below: true);

        private void OnFollow(object sender, RoutedEventArgs e)
        {
            // picked from the list the button is not switched by the click: following starts in the way picked
            bool on = FollowToggle.IsChecked != Scene.Follow ? FollowToggle.IsChecked == true : true;
            if (Enum.TryParse(FollowToggle.Tag as string, out FollowMode mode)) Scene.FollowMode = mode;
            SetFollow(on);
            W.Status = on ? "Kamera seçili nesneyi takip ediyor" : "Kamera takibi kapalı";
        }

        private void SetFollow(bool on)
        {
            Scene.Follow = on;
            FollowToggle.IsChecked = on;
            Theme.ToolFlyout.Select(FollowToggle, Scene.FollowMode.ToString());
        }

        private void OnFit(object sender, RoutedEventArgs e) => Scene.FrameAll();

        // [b19-yogunluk] for the command palette
        internal void RotateByStep() => Rotate(RotateStepNow);

        internal void OpenOverlays() => ShowOverlayMenu(ViewButton);

        internal void ToggleStudio() => SetStudio(!_studio);

        internal void ToggleFollow()
        {
            FollowToggle.IsChecked = FollowToggle.IsChecked != true;
            OnFollow(this, new RoutedEventArgs());
        }

        private void OnKeys(object sender, KeyEventArgs e)
        {
            if (e.OriginalSource is TextBox box)
            {
                // F5 / Shift+F5 / Ctrl+F5 mean nothing to a text box: the field commits (it loses focus) and the run starts.
                if ((e.Key == Key.System ? e.SystemKey : e.Key) != Key.F5) return;
                if (!Scene.Focus()) box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }

            if (Shell.Pressing.Owns(e)) return;   // [b63-klavye] a button or a row the keyboard went to keeps Enter, Space, Tab and the arrows
            if (_pie?.IsOpen == true)   // [men-pasta] a number, Esc, or nothing
            {
                if (!e.IsRepeat) _pie.Press(e.Key == Key.System ? e.SystemKey : e.Key);
                e.Handled = true;
                return;
            }

            if (LoadKeys(e))   // [yuk-cizelgesi] the timeline's own keys while it has the keyboard
            {
                e.Handled = true;
                return;
            }

            if (TerrainKeys(e)) // [terrain] Arazi tab keys
            {
                e.Handled = true;
                return;
            }

            if (MateKeys(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers))   // [bag-secim] Enter, Tab, Backspace, Esc with the mate tool
            {
                e.Handled = true;
                return;
            }

            if (Scene.RopeKey(e.Key == Key.System ? e.SystemKey : e.Key))   // [ip-cizim] Enter, Backspace, Esc while a rope is drawn
            {
                e.Handled = true;
                return;
            }

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            if (Shell.Shortcuts.WindowOwns(Shell.PageShortcuts.World, key, mods)) return;   // [keys] Ctrl+K, Ctrl+W, Ctrl+1 …
            // [keys] a key the user moved a tool to becomes the tool's own key; the tool's old key does nothing
            if (!Shell.Shortcuts.Translate(Shell.PageShortcuts.World, ref key, ref mods))
            {
                e.Handled = true;
                return;
            }

            bool ctrl = mods.HasFlag(ModifierKeys.Control);
            switch (key)
            {
                case Key.Delete:
                    Delete();
                    break;
                case Key.N when mods == (ModifierKeys.Control | ModifierKeys.Alt):   // [empty] Unity's Create Empty (Ctrl+Shift+N is New world here)
                    CreateEmpty();
                    break;
                case Key.N when mods == (ModifierKeys.Alt | ModifierKeys.Shift):   // [empty] Create Empty Child
                    CreateEmptyChild();
                    break;
                case Key.G when mods == (ModifierKeys.Control | ModifierKeys.Shift):   // [empty] Create Empty Parent
                    CreateEmptyParent();
                    break;
                case Key.A when mods == ModifierKeys.Control:   // [multiselect] Unity's Select All
                    SelectAllObjects();
                    break;
                case Key.I when mods == ModifierKeys.Control:   // [multiselect] Unity's Select Invert
                    InvertSelection();
                    break;
                case Key.C when mods == ModifierKeys.None && Scene.Tool == RobotWin.Studio.World.WorldTool.Select && !Scene.TapeBrushOn:   // [fir-secim] the selection brush
                    Scene.SelectBrushOn = !Scene.SelectBrushOn;
                    break;
                case Key.OemOpenBrackets when Scene.SelectBrushOn:   // [fir-secim] the selection brush's size, as the others'
                case Key.OemCloseBrackets when Scene.SelectBrushOn:
                    Scene.SelectBrushRadius = Math.Max(8, Math.Min(300, Scene.SelectBrushRadius * (e.Key == Key.OemOpenBrackets ? 1 / 1.25 : 1.25)));
                    Scene.SelectBrushOn = true;   // the circle and the hint again, at the new size
                    break;
                case Key.OemOpenBrackets when Scene.HeatBrushOn:   // [fir-isi] the heat brush's size, as the others'
                case Key.OemCloseBrackets when Scene.HeatBrushOn:
                    Scene.HeatBrushRadius = Math.Max(8, Math.Min(300, Scene.HeatBrushRadius * (e.Key == Key.OemOpenBrackets ? 1 / 1.25 : 1.25)));
                    Scene.HeatBrushOn = true;   // the circle and the hint again, at the new size
                    break;
                case Key.OemOpenBrackets when Scene.TapeBrushOn:   // [fir-ortak] the track brush's width, as the terrain brush's radius
                case Key.OemCloseBrackets when Scene.TapeBrushOn:
                    Scene.TapeWidth = Math.Max(0.005, Math.Min(0.1, Scene.TapeWidth * (e.Key == Key.OemOpenBrackets ? 1 / 1.25 : 1.25)));
                    Scene.TapeBrushOn = true;   // the hint again, with the new width
                    W.Status = Shell.Lang.T($"Pist fırçası: {Scene.TapeWidth * 1000:0} mm bant");
                    break;
                case Key.A when mods == ModifierKeys.Shift:   // [men-bos] the Add menu, searched by typing
                    ShowAddSearch();
                    break;
                case Key.A when mods == (ModifierKeys.Alt | ModifierKeys.Shift):   // [active] Unity's Toggle Active State
                    ToggleActive(World?.Find(Scene.Selected));
                    break;
                case Key.E when ctrl:   // the 15° turn (R is Unity's scale handle now)
                    Rotate(mods.HasFlag(ModifierKeys.Shift) ? -RotateStepNow : RotateStepNow);
                    break;
                case Key.W when !ctrl:   // [gizmo] Unity's handles
                    PickGizmo(GizmoMode.Move);
                    break;
                case Key.E:
                    PickGizmo(GizmoMode.Rotate);
                    break;
                case Key.R when !ctrl:
                    PickGizmo(GizmoMode.Scale);
                    break;
                case Key.Q when !ctrl:
                    PickGizmo(GizmoMode.None);
                    break;
                case Key.D when ctrl:
                    Duplicate();
                    break;
                case Key.C when ctrl:   // [hierarchy] the clipboard
                    CopySelection();
                    break;
                case Key.X when ctrl:
                    CutSelection();
                    break;
                case Key.V when ctrl:
                    PasteClipboard(mods.HasFlag(ModifierKeys.Shift));
                    break;
                case Key.F2:
                    StartRename(Scene.Selected);
                    break;
                case Key.F when ctrl && mods.HasFlag(ModifierKeys.Alt):
                    MoveToView();
                    break;
                case Key.F when ctrl && mods.HasFlag(ModifierKeys.Shift):   // [align-view] Unity's Align With View
                    AlignWithView();
                    break;
                case Key.Z when mods == ModifierKeys.None && !e.IsRepeat:   // [men-pasta] held: the view and tool pie round the pointer
                    _pieKey = e.Key;
                    OpenViewPie();
                    break;
                case Key.Z when ctrl:
                    W.Undo();
                    break;
                case Key.Y when ctrl:
                    W.Redo();
                    break;
                case Key.Y:
                    PickGizmo(GizmoMode.All);
                    break;
                case Key.T when !ctrl:   // [rect] Unity's Rect Tool
                    PickGizmo(GizmoMode.Rect);
                    break;
                case Key.F when mods == ModifierKeys.Shift:   // Unity's Shift+F: the camera keeps the selection framed
                    ToggleFollow();
                    break;
                case Key.K:
                    SetTool(WorldTool.Cable);
                    break;
                case Key.B:
                    SetTool(WorldTool.Joint);
                    break;
                case Key.H when !ctrl:
                    SetTool(WorldTool.Mate);
                    break;
                case Key.M when !ctrl:   // [montaj-ortami] the ruler
                    SetTool(Scene.Tool == WorldTool.Measure ? WorldTool.Select : WorldTool.Measure);
                    break;
                case Key.Escape when Scene.LeaveSurfacePick():   // [yuk-formul]
                    break;
                case Key.Escape:
                    if (Scene.EndPull()) break;   // [elle-cekme] lets go of the part, nothing else
                    Scene.CancelTool();
                    SetTool(WorldTool.Select);
                    break;
                case Key.F when mods == ModifierKeys.Control:   // [ortak-tus]
                    _dock?.Reveal("scene");
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        TreeSearch.Focus();
                        TreeSearch.SelectAll();
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                    break;
                case Key.Home:   // [ortak-tus]
                    Scene.FrameAll();
                    break;
                case Key.F when !ctrl:
                    if (Scene.Selected != null) Scene.FrameSelected();
                    else Scene.FrameAll();
                    break;
                case Key.Oem3 when !ctrl:   // [overlays] Unity's ` : the overlay menu
                    ShowOverlayMenu(ViewButton);
                    break;
                case Key.R when ctrl:
                    OnRecord(this, new RoutedEventArgs());
                    break;
                case Key.F5:
                    if (mods.HasFlag(ModifierKeys.Shift)) StopSimulation();
                    else if (ctrl) OpenAnalysis();
                    else RunOrTry();
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }
    }
}
