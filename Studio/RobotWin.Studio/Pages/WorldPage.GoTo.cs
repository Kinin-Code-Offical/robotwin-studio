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
        /// <summary>The menu's "Git" item; null when the part leads nowhere else.</summary>
        private MenuItem? GoMenu(WorldObject o)
        {
            var world = World;
            if (world == null) return null;
            var go = new MenuItem { Header = Lang.T("Git") };
            void Add(string header, string icon, Action run)
            {
                var item = new MenuItem { Header = Lang.T(header) };
                if (TryFindResource(icon) is Geometry g) item.Icon = new Theme.Icon { Data = g, Size = 14 };
                item.Click += (_, _) => run();
                go.Items.Add(item);
            }

            bool board = o.Kind == WorldObjectKind.Board || (o.PartId != null && Lib.Find(o.PartId)?.Symbol == RobotTwin.CoreSim.Design.SymbolKind.Board);
            if (board)
            {
                Add("Devresi", "I.Schematic", () => _main.OpenWorldBoard(o.Id, "schematic"));
                if (o.Kind == WorldObjectKind.Board) Add("PCB'si", "I.Pcb", () => _main.OpenWorldBoard(o.Id, "pcb"));
                Add("Kodu", "I.Build", () => _main.OpenWorldBoard(o.Id, "code"));
            }
            else if (RefDesOf(o) is { } refDes)
            {
                Add("Devresi", "I.Schematic", () => OpenCircuitOf(o, refDes, "schematic"));
                Add("PCB'si", "I.Pcb", () => OpenCircuitOf(o, refDes, "pcb"));
                Add("Kodu", "I.Build", () => OpenCircuitOf(o, refDes, "code"));
            }

            if (!world.IsAssembly && o.Robot != null && WorldRobots.Find(world, o.Robot) is { } robot && File.Exists(robot.SourcePath))
                Add("Montajı", "I.Assembly", () => OpenAssemblyAt(robot.SourcePath, o.RobotPart));
            if (!string.IsNullOrEmpty(o.ModelPath) && File.Exists(o.ModelPath)) Add("3B modeli", "I.Part", () => _main.OpenFile(o.ModelPath!));
            if (!world.IsAssembly)
            {
                Add("Sıcaklığı", "I.Thermometer", () => OpenRender()?.SetColourMode(3));   // the run coloured by temperature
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
