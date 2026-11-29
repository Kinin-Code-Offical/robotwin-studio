using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [integrity] The project check in the window: Dosya → Projeyi denetle, and after a project or world is opened a notice
    /// when this computer lacks something it needs (a compiler, a library, a part), with the window one click away.
    /// </summary>
    public partial class MainWindow
    {
        private Border? _notice;
        private TextBlock? _noticeText;
        private Button? _noticeAction;
        private Action? _noticeClick;
        private DispatcherTimer? _noticeTimer;

        /// <summary>Checks the active project or world: the window at once (<paramref name="quiet"/> false), or a notice when something is missing.</summary>
        public async void CheckProject(bool quiet) => await CheckProjectAsync(quiet);

        /// <summary>[problems] The project check by itself (no notice): the Problems panel's Proje and Montaj areas stay current.</summary>
        private DispatcherTimer? _autoCheck;

        private void ScheduleAutoCheck(double seconds)
        {
            if (_autoCheck == null)
            {
                _autoCheck = new DispatcherTimer();
                _autoCheck.Tick += async (_, _) =>
                {
                    _autoCheck.Stop();
                    try
                    {
                        await CheckProjectAsync(quiet: true, notice: false);
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.IO.IOException || ex is UnauthorizedAccessException)
                    {
                        // the area stays "not checked"; the menu's check shows why
                    }
                };
            }

            _autoCheck.Interval = TimeSpan.FromSeconds(seconds);
            _autoCheck.Stop();
            _autoCheck.Start();
        }

        // [problems] the project check's last result, for the Problems panel's Proje and Montaj areas
        private List<ProjectIssue>? _checkIssues;
        private OpenDocument? _checkedDoc;
        private bool _checkStale;
        private string _checkWhat = string.Empty;
        private Func<Task<List<ProjectIssue>>>? _checkRun;

        /// <summary>[soak] The last check's result and its re-run let go when their document closes.</summary>
        private void ForgetCheck(OpenDocument closed)
        {
            if (!ReferenceEquals(_checkedDoc, closed)) return;
            _checkedDoc = null;
            _checkIssues = null;
            _checkRun = null;
            _checkStale = true;
        }

        private Func<Task<List<ProjectIssue>>> Remembered(OpenDocument doc, string what, Func<Task<List<ProjectIssue>>> check)
        {
            Func<Task<List<ProjectIssue>>> run = null!;
            run = async () =>
            {
                var issues = await check();
                _checkIssues = issues;
                _checkedDoc = doc;
                _checkStale = false;
                _checkWhat = what;
                _checkRun = run;
                ProblemsHub.Notify();
                return issues;
            };
            return run;
        }

        private async Task CheckProjectAsync(bool quiet, bool notice = true)
        {
            var doc = W.ActiveDocument;
            string what;
            Func<Task<List<ProjectIssue>>> check;
            if (doc.Kind == DocumentKind.World && doc.World is { } world)
            {
                what = string.IsNullOrWhiteSpace(doc.BaseTitle) ? "Dünya" : doc.BaseTitle;
                check = async () =>
                {
                    var behind = MontajBehind(doc);   // [integrity] here, on the window's thread: it reads the open projects
                    return ProjectChecking.With(await ProjectChecking.CheckAsync(world, W.Library), behind);
                };
            }
            else
            {
                W.FlushActiveDesign();
                var design = W.DesignDocument;
                var package = design.Package;
                what = string.IsNullOrWhiteSpace(package.Schematic.Title) ? "Proje" : package.Schematic.Title;
                check = async () =>
                {
                    var behind = MontajBehind(design);
                    return ProjectChecking.With(await ProjectChecking.CheckAsync(package, W.Library), behind);
                };
            }

            check = Remembered(doc, what, check);   // [problems] every run of it (here, or again from its window) feeds the Problems panel
            if (!quiet)
            {
                ShowCheckWindow(what, check, null);
                return;
            }

            List<ProjectIssue> issues;
            try
            {
                issues = await check();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                return;   // a quiet check that could not run says nothing; the menu's check shows why
            }

            if (!notice) return;   // [problems] a check run by itself only feeds the Problems panel

            // [integrity] what this computer lacks, and apart from it what is out of step (a board or Montaj behind its project)
            var lacks = issues.Where(i => i.Area != ProjectCheck.ConsistencyArea).ToList();
            int missing = ProjectChecking.Blocking(lacks);
            int behind = ProjectChecking.Blocking(issues.Where(i => i.Area == ProjectCheck.ConsistencyArea));
            if (missing + behind == 0) return;
            var lines = new List<string>();
            if (missing > 0) lines.Add($"{what}: bu bilgisayarda {missing} eksik var ({Areas(lacks)}).");
            if (behind > 0) lines.Add(missing > 0 ? OutOfStep(behind) : $"{what}: şema, PCB ve montaj arasında {behind} tutarsızlık var.");
            ShowNotice(string.Join("\n", lines), "Göster", () => ShowCheckWindow(what, check, issues));   // a line each: translated one by one
        }

        /// <summary>
        /// [problems] The project check as two areas of the Problems panel: Proje (what this computer lacks: compilers,
        /// libraries, parts; the PCB behind the schematic) and Montaj (a Montaj behind the projects it follows). An area
        /// says when the check has not run for the open document, or ran before its last change; a row opens the check's
        /// window with its fixes.
        /// </summary>
        private AreaReport? CheckArea(bool montaj)
        {
            var doc = W.ActiveDocument;
            if (montaj && !HasMontaj(doc)) return null;
            var r = new AreaReport { Check = () => CheckProject(quiet: true) };
            if (_checkIssues == null || !ReferenceEquals(_checkedDoc, doc))
            {
                if (_autoCheck?.IsEnabled != true) ScheduleAutoCheck(1);   // it runs by itself in a moment
                r.NotChecked = "Proje denetimi bu belge için henüz çalışmadı";
                return r;
            }

            if (_checkStale) r.NotChecked = "Son değişiklikten önce denetlendi";
            var issues = _checkIssues;
            string what = _checkWhat;
            var run = _checkRun;
            foreach (var issue in issues.Where(i => IsMontajIssue(i) == montaj))
            {
                var level = issue.Level switch { IssueLevel.Error => ProblemLevel.Error, IssueLevel.Warning => ProblemLevel.Warning, _ => ProblemLevel.Info };
                Action? window = run == null ? null : () => ShowCheckWindow(what, run, issues);
                var (tip, fix) = IssueFixOf(issue, window);
                r.Problems.Add(new Problem(montaj ? ProblemsHub.Assembly : ProblemsHub.Project, level, issue.Area, issue.Subject + ": " + issue.Text, window) { Fix = fix, FixTip = tip });
            }

            return r;
        }

        /// <summary>
        /// [problems] A project issue's fix on its row: what can be done at once is done (the PCB page, the Montaj brought
        /// up to date, the ESP32 toolchain); an install that shows its progress opens the check window with its button.
        /// </summary>
        private (string? Tip, Action? Fix) IssueFixOf(ProjectIssue issue, Action? window) => issue.Fix switch
        {
            IssueFix.OpenPcb => ("PCB sayfasını aç: şemadaki değişiklikler karta gelir", () => Navigate("pcb")),
            IssueFix.SyncMontaj => ("Montajı güncelle: eklenen parçalar gelir, silinenler kalkar; yerleşim ve bağlantılarınız korunur", UpdateMontajFromCheck),
            IssueFix.Esp32Toolchain => ("Araç zincirini kur… (önce sorulur)", InstallEsp32Toolchain),
            IssueFix.Part => ("Kütüphane sayfası: parçanın dosyasını içe aktarın", () => Navigate("library")),
            IssueFix.ArduinoCompiler or IssueFix.Msvc or IssueFix.Library when window != null => ("Denetim penceresinde düzelt (kurulum ilerlemesiyle)", window),
            _ => (null, null)
        };

        private static bool IsMontajIssue(ProjectIssue i) => i.Fix == IssueFix.SyncMontaj || i.Subject.StartsWith("Montaj", StringComparison.Ordinal);

        private bool HasMontaj(OpenDocument doc)
        {
            try
            {
                return doc.Kind == DocumentKind.World ? doc.World?.AssemblySources.Count > 0 : W.MontajOf(doc) != null || doc.Package.Montaj != null;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is NullReferenceException)
            {
                return false;
            }
        }

        /// <summary>[problems] --snapshot --fault problems-check: a project from another computer, checked, and the Problems panel.</summary>
        private async void SnapshotProblemsAfterCheck()
        {
            await CheckProjectAsync(quiet: true);
            SnapshotProblems();
        }

        /// <summary>[integrity] How many things are out of step between the schematic, the PCB and the Montaj.</summary>
        internal static string OutOfStep(int count) => $"Şema, PCB ve montaj arasında {count} tutarsızlık var.";

        /// <summary>
        /// [integrity] A Montaj behind the projects it follows: what bringing it up to date would change, worked out on a
        /// copy (a Montaj follows its projects when it is opened, so this is what changed since). For a project its own
        /// Montaj (the open tab, else the one saved in the project); for a world the projects it is put together from.
        /// </summary>
        private List<ProjectIssue> MontajBehind(OpenDocument doc)
        {
            var issues = new List<ProjectIssue>();
            RobotTwin.CoreSim.Sandbox.WorldDocument? world = null;
            try
            {
                if (doc.Kind == DocumentKind.World) world = doc.World;
                else if (W.MontajOf(doc) is { World: { } open }) world = open;
                else if (doc.Package.Montaj is { } saved) world = RobotTwin.CoreSim.Sandbox.WorldDocument.FromBytes(saved);
            }
            catch (Exception ex) when (ex is System.IO.InvalidDataException || ex is System.IO.IOException || ex is System.Text.Json.JsonException)
            {
                return issues;   // a Montaj that cannot be read is rebuilt when opened
            }

            if (world == null || world.AssemblySources.Count == 0) return issues;
            W.FlushActiveDesign();
            var geometry = MontajGeometry();
            foreach (var src in world.AssemblySources.ToList())
            {
                string subject = "Montaj · " + src.Title;
                var (package, path) = SourcePackage(doc, src);
                if (package == null)
                {
                    issues.Add(ProjectCheck.AssemblySourceMissing(subject, path));
                    continue;
                }

                if (string.IsNullOrEmpty(package.Schematic.ProjectId)) continue;
                try
                {
                    var report = RobotTwin.CoreSim.Sandbox.ProjectAssembly.Sync(world.Clone(), package, W.Library, path, geometry);
                    if (ProjectCheck.AssemblyBehind(report, subject) is { } issue) issues.Add(issue);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is KeyNotFoundException || ex is ArgumentException)
                {
                    // the Montaj brings itself up to date when opened; the check says nothing it cannot work out
                }
            }

            return issues;
        }

        /// <summary>[integrity] The project check's fix for a Montaj behind its projects: brings it up to date.</summary>
        internal void UpdateMontajFromCheck()
        {
            var doc = W.ActiveDocument;
            if (doc.Kind == DocumentKind.World) SyncMontaj(doc, quiet: false);
            else OpenProjectAssembly(ask: false);   // opening a project's Montaj brings it up to date
        }

        private void ShowCheckWindow(string what, Func<Task<List<ProjectIssue>>> check, List<ProjectIssue>? issues)
        {
            var window = new ProjectCheckWindow(this, what, check, issues);
            if (App.IsSnapshot)
            {
                // --snapshot: shown without waiting, rendered instead of the main window.
                window.ShowActivated = false;
                window.Show();
                window.UpdateLayout();
                App.SnapshotTarget = VisualTreeHelper.GetChildrenCount(window) > 0 ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null;
                return;
            }

            window.ShowDialog();
        }

        /// <summary>
        /// --snapshot --fault check-demo: a project as it may come from another computer (a part from a library this one
        /// lacks, a sketch with libraries not installed here, an ESP32 in the hardware-compatible mode), checked against
        /// what this computer really has.
        /// </summary>
        private void LoadCheckDemo()
        {
            var p = new RobotTwin.CoreSim.Formats.ProjectPackage();
            p.Schematic.Title = Lang.T("Engel algılayan araç");   // [lang] the picture's demo project, named in the language shown
            p.Schematic.Parts.Add(new SchematicPart { RefDes = "U1", PartId = "arduino-uno", Position = new GridPoint(40, 40) });
            p.Schematic.Parts.Add(new SchematicPart { RefDes = "X1", PartId = "ozel-lidar-tf02", Position = new GridPoint(120, 40) });
            var esp = new SchematicPart { RefDes = "U2", PartId = Esp32Parts.DevKitCId, Position = new GridPoint(40, 120) };
            esp.Parameters[Esp32Parts.ModeKey] = Esp32Parts.HardwareMode;
            p.Schematic.Parts.Add(esp);
            p.Firmware.Add(new RobotTwin.CoreSim.Formats.FirmwareSource
            {
                BoardRefDes = "U1", Target = "arduino:avr:uno", FileName = "arac.ino",
                Source = "#include <Servo.h>\n#include <NewPing.h>\n\nServo kafa;\nNewPing sonar(12, 11, 200);\n\nvoid setup() { kafa.attach(9); }\nvoid loop() { kafa.write(sonar.ping_cm() < 20 ? 0 : 90); delay(50); }\n"
            });
            p.Firmware.Add(new RobotTwin.CoreSim.Formats.FirmwareSource
            {
                BoardRefDes = "U2", Target = ProjectCheck.Esp32Target, FileName = "telemetri.ino",
                Source = "#include <WiFi.h>\n#include <PubSubClient.h>\n\nvoid setup() { WiFi.begin(\"atolye\", \"sifre\"); }\nvoid loop() {}\n"
            });
            // its PCB was laid out with a resistor the schematic has since lost
            var r9 = p.Schematic.AddPart(W.Library, "res-1000", new GridPoint(120, 120));
            p.Schematic.Labels.Add(new NetLabel { Name = "ECHO", Position = r9.Transform(-3, 0) });
            p.Schematic.Labels.Add(new NetLabel { Name = "ECHO_PU", Position = r9.Transform(3, 0) });
            var board = RobotTwin.CoreSim.Pcb.BoardDocument.Synchronize(p.Schematic, W.Library);
            RobotTwin.CoreSim.Pcb.AutoPlacer.Place(board);
            board.Tracks.Add(new RobotTwin.CoreSim.Pcb.Track { Net = "ECHO_PU", X1 = 10, Y1 = 10, X2 = 34, Y2 = 10 });
            p.Schematic.Board = board;
            p.Schematic.Parts.Remove(r9);
            W.LoadPackage(p, null);
        }

        /// <summary>
        /// --snapshot --fault check-montaj: a project whose Montaj (saved in it) was put together before the circuit lost its
        /// distance sensor and gained an LED, and whose PCB lost the sensor too.
        /// </summary>
        private void LoadMontajCheckDemo()
        {
            var sch = RobotTwin.CoreSim.Mechanics.VehicleTemplates.ObstacleAvoider(W.Library);
            sch.Assembly = null;
            var p = new RobotTwin.CoreSim.Formats.ProjectPackage { Schematic = sch };
            var montaj = RobotTwin.CoreSim.Sandbox.ProjectAssembly.Build(p, W.Library, geometry: MontajGeometry());
            p.Montaj = montaj.ToBytes();
            sch.AddPart(W.Library, "led3-red", new GridPoint(60, 0));
            sch.Parts.Remove(sch.Parts.First(x => x.PartId == "hc-sr04"));
            W.LoadPackage(p, null);
        }

        private static string Areas(List<ProjectIssue> issues)
        {
            var areas = new List<string>();
            foreach (var i in issues)
                if (i.Level != IssueLevel.Note && !areas.Contains(i.Area)) areas.Add(i.Area);
            return string.Join(" · ", areas);   // " · ": the language pack translates each
        }

        /// <summary>A notice over the page with one action; it goes by itself after a while.</summary>
        public void ShowNotice(string text, string action, Action click)
        {
            if (_notice == null)
            {
                _noticeText = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 560, VerticalAlignment = VerticalAlignment.Center };
                _noticeText.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                _noticeAction = new Button { Style = (Style)FindResource("Btn.Primary"), Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
                _noticeAction.Click += (_, _) =>
                {
                    HideNotice();
                    _noticeClick?.Invoke();
                };
                var dismiss = new Button { Content = "Kapat", Style = (Style)FindResource("Btn.Ghost"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 3, 8, 3) };
                dismiss.Click += (_, _) => HideNotice();
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Border.BackgroundProperty, "B.Warning");
                row.Children.Add(dot);
                row.Children.Add(_noticeText);
                row.Children.Add(_noticeAction);
                row.Children.Add(dismiss);
                _notice = new Border
                {
                    Child = row,
                    Padding = new Thickness(14, 9, 10, 9),
                    Margin = new Thickness(0, 12, 0, 0),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                };
                _notice.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
                _notice.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
                Grid.SetRow(_notice, 1);
                Panel.SetZIndex(_notice, 950);
                Root.Children.Add(_notice);
                _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
                _noticeTimer.Tick += (_, _) => HideNotice();
            }

            _noticeText!.Text = text;
            _noticeAction!.Content = action;
            _noticeClick = click;
            _notice.Visibility = Visibility.Visible;
            _noticeTimer!.Stop();
            _noticeTimer.Start();
        }

        private void HideNotice()
        {
            _noticeTimer?.Stop();
            if (_notice != null) _notice.Visibility = Visibility.Collapsed;
        }

        /// <summary>Settings at one category ("Derleyiciler", "Güncellemeler" …).</summary>
        public void ShowSettings(string category)
        {
            Navigate("settings");
            if (_pages.ContainsKey("settings") && _pages["settings"] is Pages.SettingsPage settings) settings.ShowCategory(category);
        }

        /// <summary>The ESP32 toolchain's install (it asks first: about 1.3 GB), on the code page where its log shows.</summary>
        public void InstallEsp32Toolchain()
        {
            Navigate("code");
            _code.InstallToolchain();
        }
    }
}
