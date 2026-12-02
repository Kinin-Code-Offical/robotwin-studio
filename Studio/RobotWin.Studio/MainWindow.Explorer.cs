using System;
using System.IO;
using System.Windows;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [l11] The project explorer, the left panel (Shell/ProjectExplorer.cs): the title bar's sidebar button and Ctrl+B
    /// show or hide it (kept between sessions); folded on a narrow window and in focus mode. The editors are in the title
    /// bar (Shell/ModeBar.cs).
    /// </summary>
    public partial class MainWindow
    {
        private ProjectExplorer? _explorer;
        private bool _explorerFolded;

        private void SetupExplorer()
        {
            _explorer = new ProjectExplorer(this);
            _explorer.CloseRequested += () => SetExplorerShown(false);
            ExplorerHost.Child = _explorer;
            Command("view.explorer", "Görünüm", "Proje gezgini", "Ctrl+B", () => SetExplorerShown(ExplorerHost.Visibility != Visibility.Visible));
            FollowExplorer();
        }

        /// <summary>The document the explorer marks and whose folder it shows: the Parça page's model there, else the open tab's file (a Montaj's project).</summary>
        private string? ExplorerActivePath()
        {
            if (_current == "model" && _model.Editor.FilePath is { } model) return model;
            var doc = W.ActiveDocument;
            return doc.FilePath ?? doc.OwnerProject?.FilePath ?? W.FilePath;
        }

        /// <summary>Keeps the explorer on the open document and shown as the setting, the window's width and focus mode say.</summary>
        private void FollowExplorer()
        {
            if (_explorer == null) return;
            if (Unattended.Active && !_explorerSnapshot) return;   // a snapshot shows it only when asked (--fault explorer)
            if (!_explorerSnapshot) _explorer.Follow(ExplorerActivePath());
            // the left panel: shown as the setting says (with nothing saved yet it offers a new project or opening one)
            bool show = _explorerSnapshot || (AppSettings.Current.ExplorerShown && !_explorerFolded && !_focusMode);
            var v = show ? Visibility.Visible : Visibility.Collapsed;
            if (ExplorerHost.Visibility != v) ExplorerHost.Visibility = v;
            RailButton.IsChecked = show;
        }

        /// <summary>Shows or hides the explorer (Proje on the rail, Ctrl+Shift+E); kept between sessions.</summary>
        public void SetExplorerShown(bool on, bool save = true)
        {
            if (save && !Unattended.Active)
            {
                AppSettings.Current.ExplorerShown = on;
                AppSettings.Current.Save();
            }

            _explorerFolded = false;
            FollowExplorer();
        }

        /// <summary>[l11] On a narrow window the explorer folds (not saved) and comes back when there is room again.</summary>
        private void FitExplorer(double room)
        {
            if (room < 1280) _explorerFolded = true;
            else if (room >= 1360) _explorerFolded = false;
            FollowExplorer();
        }

        private bool _explorerSnapshot;

        /// <summary>[l11] File → Open's dialog (the explorer's start when nothing is saved yet).</summary>
        public void OpenWithDialog() => OnOpen(this, new RoutedEventArgs());

        /// <summary>[snapshot] --fault explorer: a folder with two robot projects, a part and a world holding both robots, one of them changed since.</summary>
        private void SnapshotExplorer()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-explorer-snapshot");
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                string rover = Path.Combine(dir, "gezgin.rwproj"), arm = Path.Combine(dir, "kol.rwproj"), world = Path.Combine(dir, "depo-pisti.rwworld");
                string Q(string s) => System.Text.Json.JsonSerializer.Serialize(s);
                const string led = "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"470\"}},"
                    + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\"},"
                    + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}";
                static void Call(RobotTwin.CoreSim.Automation.ApiSession s, string method, string args) =>
                    s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}");
                using var a = new RobotTwin.CoreSim.Automation.ApiSession();
                using var b = new RobotTwin.CoreSim.Automation.ApiSession();
                using var w = new RobotTwin.CoreSim.Automation.ApiSession();
                Call(a, "circuit.new", "{\"title\":\"Gezgin\"}");
                Call(a, "circuit.edit", led);
                Call(a, "circuit.save", "{\"path\":" + Q(rover) + "}");
                Call(b, "circuit.new", "{\"title\":\"Kol\"}");
                Call(b, "circuit.edit", led);
                Call(b, "circuit.save", "{\"path\":" + Q(arm) + "}");
                Call(w, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
                Call(w, "world.edit", "{\"ops\":[{\"op\":\"add_robot\",\"path\":" + Q(rover) + "},{\"op\":\"add_robot\",\"path\":" + Q(arm) + "}]}");
                Call(w, "world.save", "{\"path\":" + Q(world) + "}");
                Call(a, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\"}]}");   // the rover changed since: its robot is out of date
                Call(a, "circuit.save", "{\"path\":" + Q(rover) + "}");
                var part = RobotWin.Studio.Modeling.ModelEditor.NewDocument();
                part.Title = Lang.T("Şasi");
                part.Save(Path.Combine(dir, "sasi.rwmodel"));
                _explorerSnapshot = true;
                _explorer?.ShowForSnapshot(dir, world);
                FollowExplorer();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                W.Status = "Gezgin örneği kurulamadı: " + ex.Message;
            }
        }
    }
}
