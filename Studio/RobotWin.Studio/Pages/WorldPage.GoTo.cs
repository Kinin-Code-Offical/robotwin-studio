using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [baglamsal-gecis] From a part picked in a world or an assembly to everything it is elsewhere, in one click: its
    /// circuit, its PCB and its code (the part picked there), the assembly it came with (picked in it), its 3D model, its
    /// temperature and the analysis of the run. Each is offered only when the part has one.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>[gorunum-dugmeleri] What a board in the world is looked at as: a plain module has no PCB of its own.</summary>
        private static string[] BoardViews(WorldObject o) => o.Kind == WorldObjectKind.Board ? new[] { "schematic", "pcb", "code" } : new[] { "schematic", "code" };

        /// <summary>[gorunum-dugmeleri] A board's views in the panel, named and drawn as in the bar.</summary>
        private FrameworkElement BoardViewRow(WorldObject o)
        {
            var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -6, 6) };
            foreach (string page in BoardViews(o))
            {
                var (name, icon, _) = ViewNames.Of(page);
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                var glyph = new Theme.Icon { Size = 15, VerticalAlignment = VerticalAlignment.Center };
                glyph.SetResourceReference(Theme.Icon.DataProperty, icon);
                content.Children.Add(glyph);
                content.Children.Add(new TextBlock { Text = Lang.T(name), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                var b = new Button { Content = content, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(4, 0, 4, 0) };
                System.Windows.Automation.AutomationProperties.SetName(b, Lang.T(name));
                b.Click += (_, _) => _main.OpenWorldBoard(o.Id, page);
                row.Children.Add(b);
            }

            return row;
        }

        /// <summary>The menu's "Git" item; null when the part leads nowhere else.</summary>
        private MenuItem? GoMenu(WorldObject o)
        {
            var world = World;
            if (world == null) return null;
            var go = new MenuItem { Header = Lang.T("Git") };
            void Add(string header, string icon, Action run) => ViewNames.AddTo(go, header, icon, run);
            void To(string page, Action run)
            {
                var (name, icon, _) = ViewNames.Of(page);
                Add(name, icon, run);
            }

            bool board = o.Kind == WorldObjectKind.Board || (o.PartId != null && Lib.Find(o.PartId)?.Symbol == RobotTwin.CoreSim.Design.SymbolKind.Board);
            if (board)
            {
                foreach (string page in BoardViews(o)) To(page, () => _main.OpenWorldBoard(o.Id, page));
            }
            else if (RefDesOf(o) is { } refDes)
            {
                To("schematic", () => OpenCircuitOf(o, refDes, "schematic"));
                To("pcb", () => OpenCircuitOf(o, refDes, "pcb"));
                if (o.PartId == null || Lib.Find(o.PartId)?.Symbol == RobotTwin.CoreSim.Design.SymbolKind.Board) To("code", () => OpenCircuitOf(o, refDes, "code"));
            }

            if (!world.IsAssembly && o.Robot != null && WorldRobots.Find(world, o.Robot) is { } robot && File.Exists(robot.SourcePath))
                To("assembly", () => OpenAssemblyAt(robot.SourcePath, o.RobotPart));
            if (!string.IsNullOrEmpty(o.ModelPath) && File.Exists(o.ModelPath)) Add("3B model", "I.Part", () => _main.OpenFile(o.ModelPath!));
            if (!world.IsAssembly)
            {
                Add("Sıcaklık", "I.Thermometer", () => OpenRender()?.SetColourMode(3));   // the run coloured by temperature
                Add("Analiz sonuçları", "I.Analysis", () => OpenRender());
            }

            return go.Items.Count > 0 ? go : null;
        }

        /// <summary>
        /// The circuit a part of an assembly stands for, opened on a page with the part picked: the circuit file the assembly
        /// links to (an assembly in a world: read from its file), else the project the assembly belongs to.
        /// </summary>
        private void OpenCircuitOf(WorldObject o, string refDes, string page)
        {
            string? pid = o.ProjectRef is { } r && r.Contains('/') ? r.Substring(0, r.LastIndexOf('/')) : null;
            string? path = null;
            var world = World;
            if (world != null && pid != null)
            {
                path = world.SourceOf(pid)?.Path;
                if (path == null && o.Robot != null && WorldRobots.Find(world, o.Robot) is { } robot && File.Exists(robot.SourcePath))
                {
                    try
                    {
                        path = WorldDocument.Load(robot.SourcePath).SourceOf(pid)?.Path;   // the placed assembly's own links
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
                    {
                    }
                }
            }

            if (path != null && File.Exists(path)) _main.OpenCircuitView(path, "schematic");
            else if (Workspace.Current.ActiveDocument.OwnerProject is { } owner) Workspace.Current.Activate(owner);
            else
            {
                Workspace.Current.Status = Lang.T("Devresi bulunamadı") + ": " + refDes;
                return;
            }

            switch (page)
            {
                case "pcb":
                    _main.ShowPartInPcb(refDes);
                    break;
                case "code":
                    _main.ShowPartCode(refDes);
                    break;
                default:
                    _main.ShowPartInSchematic(refDes);
                    break;
            }

            CrossProbe.SelectPart(this, o.PartUid, refDes);
        }

        /// <summary>An assembly's file opened with one of its objects picked (the one a placed part came from).</summary>
        private void OpenAssemblyAt(string path, string? objectId)
        {
            _main.OpenFile(path);
            if (objectId == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (World?.Find(objectId) == null) return;
                Scene.Select(objectId);
                Scene.FrameCurrent();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>
        /// [baglamsal-gecis] --fault go-to: the servo arm's menu items under Git for its board, its servo and its arm body,
        /// then its servo's circuit opened from Git with the servo picked there.
        /// </summary>
        internal string GoToSnapshot()
        {
            var world = World;
            if (world == null) return "no world";
            var lines = new List<string>();
            foreach (var o in world.Objects.Take(4))
            {
                var menu = GoMenu(o);
                lines.Add(o.Name + ": " + (menu == null ? "-" : string.Join(", ", menu.Items.OfType<MenuItem>().Select(i => (string)i.Header))));
            }

            return string.Join("\n", lines);
        }

        /// <summary>[baglamsal-gecis] The pendulum saved as an assembly and placed in a new world: its parts' Git items.</summary>
        internal string GoToAssemblySnapshot()
        {
            var montaj = Examples.WorldTemplates.Find("sarkac")!.Build();
            montaj.IsAssembly = true;
            montaj.Title = "Sarkaç";
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-go-to");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "Sarkaç" + WorldDocument.Extension);
            montaj.Save(path);
            _main.NewWorld(new WorldDocument { Title = "Deney" });
            OnShown();
            PlaceRobot(path, null);
            return GoToSnapshot();
        }
    }
}
