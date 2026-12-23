using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using RobotTwin.CoreSim.Automation;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [ai-gorev-kalan] A task file followed on the open world (Görev… under the run button's arrow): its episodes judged as
    /// the API and robotwin.env judge them, the world's own controller the agent. The strip over the view gives the task, the
    /// episode, its step and return, the last episodes and the success rate; an episode's end rewinds the world and runs the
    /// next; Stop ends the run, the strip's × the task.
    /// </summary>
    public partial class WorldPage
    {
        private WorldTask? _task;
        private bool _taskHooked;
        private const int TaskDots = 8;

        private void OpenTask()
        {
            var dlg = new OpenFileDialog
            {
                Filter = Shell.Lang.Filter("Görev (*.json)|*.json"),
                Title = Shell.Lang.T("Görev"),
            };
            if (_main.ProjectFolder is { } folder && System.IO.Directory.Exists(folder)) dlg.InitialDirectory = folder;   // not the bare Documents
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            TaskSpec spec;
            try
            {
                spec = TaskSpec.Load(dlg.FileName);
            }
            catch (Exception ex) when (ex is TaskException || ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                W.Status = Shell.Lang.T("Görev açılamadı") + ": " + Shell.Lang.Of(ex);
                return;
            }

            _task = new WorldTask(spec, dlg.FileName);
            if (!_taskHooked)
            {
                _taskHooked = true;
                _session.Updated += (_, _) => TaskFrame();
            }

            ShowTask();
        }

        private void OnTaskClose(object sender, RoutedEventArgs e)
        {
            _task = null;
            ShowTask();
        }

        /// <summary>The run's frame: the task's steps; at an episode's end the world goes back to its start and runs again.</summary>
        private void TaskFrame()
        {
            var task = _task;
            if (task == null || !task.Frame(_session)) return;
            ShowTask();
            if (task.Tracker.End == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(_task, task) || _session.State != SimState.Running) return;
                StopSimulation();   // its rewind starts the next episode (TaskRewound)
                Run();
            }));
        }

        /// <summary>From StopSimulation: the world is back at its start.</summary>
        private void TaskRewound()
        {
            if (_task == null) return;
            _task.Rewound();
            ShowTask();
        }

        private void ShowTask()
        {
            var task = _task;
            TaskStrip.Visibility = task == null ? Visibility.Collapsed : Visibility.Visible;
            if (task == null) return;
            var t = task.Tracker;
            var culture = CultureInfo.CurrentCulture;
            TaskName.Text = t.Spec.Name;
            TaskStrip.ToolTip = task.Path;
            TaskEpisode.Text = "#" + t.EpisodeNumber.ToString(culture);
            TaskStep.Text = t.Steps.ToString(culture) + " / " + t.Spec.MaxEpisodeSteps.ToString(culture);
            TaskReturn.Text = "Σ " + t.Return.ToString("0.00", culture);
            TaskEpisodes.Children.Clear();
            foreach (var e in t.Episodes.Skip(Math.Max(0, t.Episodes.Count - TaskDots)))
            {
                string brush = e.End switch { "success" => "B.Success", "failure" => "B.Danger", _ => "B.TextMuted" };
                var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, brush);
                dot.ToolTip = "#" + e.Number.ToString(culture) + " · " + Shell.Lang.T(EndName(e.End)) + " · " + e.Return.ToString("0.00", culture);
                TaskEpisodes.Children.Add(dot);
            }

            double rate = t.SuccessRate;
            TaskRate.Text = double.IsNaN(rate) ? string.Empty : rate.ToString("P0", culture);
            // a source that reads nothing here (the task file's own sensor, an id not in this world): its reward counts 0
            TaskUnread.Visibility = task.Unread.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            TaskUnread.Text = task.Unread.Count > 0 ? Shell.Lang.T($"Okunamadı: {string.Join(", ", task.Unread)}") : string.Empty;
        }

        /// <summary>
        /// [ai-gorev-kalan] --snapshot --page world --example task: the car with the drive-to-the-line task, three episodes
        /// behind it (a success, a failure, the step limit) and the fourth under way.
        /// </summary>
        private void TaskSnapshot()
        {
            var car = WorldTemplates.Find("car") ?? WorldTemplates.All[0];
            _main.NewWorld(car.Build());
            OnShown();
            Scene.FrameAll();
            var spec = TaskSpec.Parse((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(
                "{\"name\": \"Çizgiye sür\", \"world\": {\"example\": \"car\"}, \"dt\": 0.05, \"max_episode_steps\": 200," +
                "\"observations\": [{\"pose\": \"O1\", \"field\": \"position\", \"index\": [0]}]," +
                "\"values\": {\"x\": \"pose:O1.position[0]\"}, \"reward\": \"-abs(x - 0.5)\"," +
                "\"success\": \"abs(x - 0.5) < 0.03\", \"success_reward\": 10, \"failure\": \"x < -0.3\", \"failure_reward\": -10}")!);
            _task = new WorldTask(spec, "drive-to-line.json");
            var t = _task.Tracker;
            System.Text.Json.Nodes.JsonNode At(double x) => new System.Text.Json.Nodes.JsonObject { ["position"] = new System.Text.Json.Nodes.JsonArray(x, 0.0, 0.04) };
            for (int i = 0; i < 31; i++) t.AfterStep(_ => At(0.016 * i), 0.05 * (i + 1), false, false);
            t.NewEpisode();
            for (int i = 0; i < 12; i++) t.AfterStep(_ => At(-0.03 * i), 0.05 * (i + 1), false, false);
            t.NewEpisode();
            for (int i = 0; i < 200; i++) t.AfterStep(_ => At(0.2), 0.05 * (i + 1), false, false);
            t.NewEpisode();
            for (int i = 0; i < 41; i++) t.AfterStep(_ => At(0.01 * i), 0.05 * (i + 1), false, false);
            ShowTask();
        }

        private static string EndName(string end) => end switch
        {
            "success" => "başarı",
            "failure" => "başarısızlık",
            "steps" => "adım sınırı",
            _ => "yarıda",
        };
    }
}
