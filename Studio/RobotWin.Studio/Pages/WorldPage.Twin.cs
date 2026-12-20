using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [ikiz-golge] The real twin on the world page (docs/gelistirici/tasarim/ikiz-golge.md): "Gerçek ikiz…" under the run
    /// button's arrow opens a small window (robot, source, topics, thresholds, Bağlan); the see-through shadow is drawn over the
    /// robot running or stopped; a strip beside the task strip gives the robot, the link, the last message's age and the
    /// largest difference, its × ends it.
    /// </summary>
    public partial class WorldPage
    {
        private WorldTwin? _twin;
        private DispatcherTimer? _twinTimer;

        private void OpenTwin()
        {
            if (World is not { } world) return;
            var robots = TwinRobots(world);
            if (robots.Count == 0)
            {
                W.Status = Lang.T("Dünyada eklemli montaj yok");
                return;
            }

            var s = world.Twin ?? new WorldTwinSettings();
            var dlg = new Window
            {
                Title = Lang.T("Gerçek ikiz"),
                Owner = Window.GetWindow(this),
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
            };
            dlg.SetResourceReference(Window.BackgroundProperty, "B.Surface");
            var grid = new Grid { Margin = new Thickness(16) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            int row = 0;
            void Row(string label, FrameworkElement control)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = Lang.T(label), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 8) };
                l.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                control.Margin = new Thickness(0, 0, 0, 8);
                Grid.SetRow(l, row);
                Grid.SetRow(control, row);
                Grid.SetColumn(control, 1);
                grid.Children.Add(l);
                grid.Children.Add(control);
                row++;
            }

            var robot = new ComboBox();
            foreach (var (id, name) in robots) robot.Items.Add(new ComboBoxItem { Content = Lang.Name(name), Tag = id, IsSelected = id == s.Robot });
            if (robot.SelectedIndex < 0) robot.SelectedIndex = 0;
            Row("Montaj", robot);

            var source = new TextBox { Text = s.Source, ToolTip = "ws://… · .jsonl" };
            // (as wide as the other windows' browse button, and no padding inside: at 28 with the button's own padding one dot showed)
            var browse = new Button { Content = "…", Width = 34, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0), ToolTip = Lang.T("Kayıt dosyası") };
            System.Windows.Automation.AutomationProperties.SetName(browse, Lang.T("Kayıt dosyası"));   // (its three dots say nothing to a screen reader)
            browse.Click += (_, _) =>
            {
                var open = new OpenFileDialog { Filter = Lang.Filter("Kayıt (*.jsonl;*.json)|*.jsonl;*.json"), Title = Lang.T("Kayıt dosyası") };
                if (_main.ProjectFolder is { } folder && System.IO.Directory.Exists(folder)) open.InitialDirectory = folder;
                if (open.ShowDialog(dlg) == true) source.Text = open.FileName;
            };
            var sourceRow = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            sourceRow.Children.Add(browse);
            sourceRow.Children.Add(source);
            Row("Kaynak", sourceRow);

            var joints = new TextBox { Text = s.JointsTopic };
            Row("Eklem konusu", joints);
            var pose = new TextBox { Text = s.PoseTopic ?? string.Empty };
            Row("Konum konusu", pose);
            var deg = new TextBox { Text = s.ThresholdDeg.ToString("0.##", CultureInfo.CurrentCulture) };
            Theme.NumberCheck.Of(deg, "°", 0.001, 180);
            Row("Eşik (°)", deg);
            var mm = new TextBox { Text = s.ThresholdMm.ToString("0.##", CultureInfo.CurrentCulture) };
            Theme.NumberCheck.Of(mm, "mm", 0.001, 100000);
            Row("Eşik (mm)", mm);

            // why it did not start, in the window itself (a warning, empty until then)
            var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
            problem.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(problem, row);
            Grid.SetColumnSpan(problem, 2);
            grid.Children.Add(problem);
            row++;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var connect = new Button { Content = Lang.T("Bağlan"), IsDefault = true, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
            connect.SetResourceReference(StyleProperty, "Btn.Primary");
            var cancel = new Button { Content = Lang.T("Vazgeç"), IsCancel = true, MinWidth = 88 };
            buttons.Children.Add(connect);
            buttons.Children.Add(cancel);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(buttons, row);
            Grid.SetColumnSpan(buttons, 2);
            grid.Children.Add(buttons);
            dlg.Content = grid;

            connect.Click += async (_, _) =>
            {
                if (!Theme.NumberCheck.TryTake(deg, out double d, "°", 0.001, 180) || !Theme.NumberCheck.TryTake(mm, out double m, "mm", 0.001, 100000)) return;
                var settings = new WorldTwinSettings
                {
                    Robot = (robot.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty,
                    Source = source.Text.Trim(),
                    JointsTopic = string.IsNullOrWhiteSpace(joints.Text) ? "/joint_states" : joints.Text.Trim(),
                    PoseTopic = string.IsNullOrWhiteSpace(pose.Text) ? null : pose.Text.Trim(),
                    ThresholdDeg = d,
                    ThresholdMm = m,
                };
                connect.IsEnabled = false;
                string? why = await StartTwin(world, settings);
                connect.IsEnabled = true;
                if (why == null) dlg.Close();
                else
                {
                    problem.Text = Lang.T("Gerçek ikiz başlamadı") + ": " + why;
                    problem.Visibility = Visibility.Visible;
                }
            };
            dlg.ShowDialog();
        }

        /// <summary>The world's robots (its assemblies) and its other jointed objects, by id and name.</summary>
        private static List<(string Id, string Name)> TwinRobots(WorldDocument world)
        {
            var list = new List<(string, string)>();
            var inRobot = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in world.Robots ?? new List<WorldRobot>())
            {
                var parts = world.Objects.Where(o => o.Robot == r.Id).ToList();
                if (!world.Joints.Any(j => j.Axial && parts.Any(p => p.Id == j.ObjectA))) continue;
                list.Add((r.Id, r.Name));
                foreach (var p in parts) inRobot.Add(p.Id);
            }

            // a jointed arm that is not an assembly: named by its base (the object no axial joint moves)
            var moved = new HashSet<string>(world.Joints.Where(j => j.Axial).Select(j => j.ObjectA), StringComparer.Ordinal);
            foreach (var j in world.Joints.Where(j => j.Axial && j.ObjectB != null && !inRobot.Contains(j.ObjectA)))
            {
                if (moved.Contains(j.ObjectB!) || list.Any(x => x.Item1 == j.ObjectB)) continue;
                if (world.Find(j.ObjectB!) is { } b) list.Add((b.Id, b.Name ?? b.Id));
            }

            return list;
        }

        private async System.Threading.Tasks.Task<string?> StartTwin(WorldDocument world, WorldTwinSettings settings)
        {
            _twin ??= new WorldTwin(_session, () => World, Scene.GeometryOf);
            string? why = await _twin.Start(settings);
            if (why != null) return why;
            if (!SameTwin(world.Twin, settings)) Edit(Lang.T("Gerçek ikiz ayarlandı"), () => world.Twin = settings);
            if (_twinTimer == null)
            {
                // stopped: a frame every 50 ms (the messages come in); running: with the run's own frame, after the parts were
                // moved, so the shadow and the part it is drawn from are of the same moment (a timer frame lagged and shook)
                _twinTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
                _twinTimer.Tick += (_, _) =>
                {
                    if (_session.State == RobotWin.Studio.Simulation.SimState.Stopped) TwinFrame();
                };
                _session.Updated += (_, _) =>
                {
                    if (_twin?.Shadow != null && _session.State != RobotWin.Studio.Simulation.SimState.Stopped) TwinFrame();
                };
            }

            _twinTimer.Start();
            TwinFrame();
            return null;
        }

        private static bool SameTwin(WorldTwinSettings? a, WorldTwinSettings b) =>
            a != null && a.Robot == b.Robot && a.Source == b.Source && a.JointsTopic == b.JointsTopic && a.PoseTopic == b.PoseTopic
            && a.ThresholdDeg == b.ThresholdDeg && a.ThresholdMm == b.ThresholdMm;

        /// <summary>A frame of the shadow: its parts moved, the strip's values.</summary>
        private void TwinFrame()
        {
            var twin = _twin;
            if (twin?.Shadow is not { } shadow)
            {
                ShowTwinStrip();
                return;
            }

            var frame = twin.Frame();
            Scene.ShowTwin(frame?.Moves, frame?.Apart);
            ShowTwinStrip();
        }

        private void ShowTwinStrip()
        {
            var twin = _twin;
            var shadow = twin?.Shadow;
            TwinStrip.Visibility = shadow == null ? Visibility.Collapsed : Visibility.Visible;
            if (twin == null || shadow == null) return;
            var culture = CultureInfo.CurrentCulture;
            TwinName.Text = Lang.Name(twin.RobotName);
            TwinLink.Text = Lang.T(twin.Link);
            TwinStrip.ToolTip = twin.Settings.Source;
            string dot = twin.LinkLost ? "B.Danger" : shadow.Messages > 0 ? "B.Success" : "B.TextMuted";
            TwinDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, dot);
            TwinAge.Text = shadow.AgeMs is double age ? age.ToString("0", culture) + " ms" : string.Empty;
            var (rad, m, _) = shadow.WorstNow;
            bool joint = rad / shadow.ThresholdRad >= m / shadow.ThresholdM;
            TwinDiff.Text = shadow.Messages == 0 ? string.Empty : joint ? (rad * 180 / Math.PI).ToString("0.0", culture) + "°" : (m * 1000).ToString("0", culture) + " mm";
            TwinDiff.SetResourceReference(TextBlock.ForegroundProperty, shadow.Diverged ? "B.Warning" : "B.TextSecondary");
        }

        private void OnTwinClose(object sender, RoutedEventArgs e) => StopTwin();

        private void StopTwin()
        {
            _twinTimer?.Stop();
            _twin?.Stop();
            Scene.ShowTwin(null, null);
            ShowTwinStrip();
        }

        /// <summary>The document was edited or a run ended: the still copy the stopped shadow stands on is built again.</summary>
        private void TwinWorldChanged() => _twin?.Invalidate();
    }
}
