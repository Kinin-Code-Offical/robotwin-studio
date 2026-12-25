using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [hmi] The world's operator panel, a dock tab like the sensors: the panel the HMI designer laid out (World/HmiDesigner.cs),
    /// scaled to the tab, its elements bound to the PLCs' variables. While the world runs they show the program's values and
    /// write into it (a button holds its variable TRUE while pressed, as an operator's finger on a panel), the alarms come
    /// and go and the bar above says how many are active; when it is stopped the panel shows its layout.
    /// </summary>
    public partial class WorldPage
    {
        private RadioButton? _dockHmi;
        private Border? _hmiPanel;
        private readonly List<Action> _hmiRefresh = new List<Action>();
        private DateTime _lastHmi = DateTime.MinValue;
        private TextBlock? _hmiAlarmText;
        private HmiDesigner? _hmiDesigner;
        private bool _hmiFit;   // the panel scaled to the tab, or at its own size with scroll bars
        private string _hmiScreenName = string.Empty;   // [hmi-screens] the screen shown ("": the first)
        private Border? _hmiScreen;   // the panel's screen as built last (the snapshot's picture)
        private bool _hmiQuiet;   // an HMI edit: the world changed, the 3D scene did not
        private bool _hmiScreenShot;   // --snapshot "…:hmi:screen": the screen alone is the picture, however often it is rebuilt

        private void BuildHmiDock()
        {
            if (DockRf.Parent is not Panel tabs || LogList.Parent is not Grid host) return;
            _dockHmi = new RadioButton
            {
                Style = (Style)FindResource("Chip"), Content = "HMI", GroupName = "dock", Margin = new Thickness(4, 0, 0, 0),
                ToolTip = "Operatör paneli"
            };
            tabs.Children.Add(_dockHmi);
            _hmiPanel = new Border { Visibility = Visibility.Collapsed };
            host.Children.Add(_hmiPanel);
            _dockHmi.Checked += (_, _) =>
            {
                if (_dock == null) BuildHmiPanel();
            };
            _session.Updated += (_, _) =>
            {
                if ((DateTime.Now - _lastHmi).TotalMilliseconds < 100) return;
                _lastHmi = DateTime.Now;
                ShowAlarmSummary();   // alarms come and go whether the tab is open or not
                if (DockShowing("hmi", _dockHmi)) foreach (var refresh in _hmiRefresh) refresh();
            };
            _session.StateChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (DockShowing("hmi", _dockHmi)) BuildHmiPanel();
            }));
        }

        private double HmiRead(string plc, string variable) => variable.Length == 0 ? double.NaN : _session.Engine?.Plcs.Read(plc, variable) ?? double.NaN;

        private void HmiWrite(string plc, string variable, double value)
        {
            if (_session.Engine is not { } engine) return;
            using (SimThread.Hold())
            {
                if (engine.Plcs.Write(plc, variable, value) == false) W.Status = $"{variable} yazılamaz (bir girişe bağlı ya da tanımlı değil).";
            }
        }

        /// <summary>
        /// [panel-pencere] The alarms as the run has them. (The window looked at the variables ten times a second itself: an alarm that
        /// lasted one scan of the PLC was not in its list, though the run had it.)
        /// </summary>
        private PanelAlarmsReading HmiAlarmsNow() => _session.State == SimState.Stopped ? PanelAlarmsReading.None : _session.Engine?.Plcs.Alarms ?? PanelAlarmsReading.None;

        /// <summary>The world changed: a run that goes on watches the panel's alarms as they are now.</summary>
        private void HmiAlarmsFollow()
        {
            if (_session.State == SimState.Stopped || _session.Engine is not { } engine || World != _shown) return;
            engine.Plcs.WatchAlarms((World?.HmiAlarms ?? new List<HmiAlarm>()).Select(a => a.Told()).ToList());
        }

        private void ShowAlarmSummary()
        {
            if (_hmiAlarmText == null) return;
            var now = HmiAlarmsNow();
            int active = now.Active, open = now.Unacknowledged;
            _hmiAlarmText.Text = World?.HmiAlarms is not { Count: > 0 } ? string.Empty
                : active == 0 && open == 0 ? Shell.Lang.T("Alarm yok")
                : Shell.Lang.T($"{active} etkin alarm · {open} onaysız");
            _hmiAlarmText.SetResourceReference(TextBlock.ForegroundProperty, active > 0 ? "B.Danger" : open > 0 ? "B.Warning" : "B.TextSecondary");
        }

        /// <summary>[hmi-designer] An undoable change of the panel or its alarms: the scene is not rebuilt for it.</summary>
        private void EditHmi(string status, Action change)
        {
            if (World == null) return;
            W.BeginWorldChange();
            change();
            _hmiQuiet = true;
            try
            {
                W.CommitWorldChange(status);
            }
            finally
            {
                _hmiQuiet = false;
            }
        }

        /// <summary>The HMI designer on this world's panel (one window; brought forward when already open).</summary>
        public void OpenHmiDesigner()
        {
            if (World is not { } world) return;
            if (_hmiDesigner is { IsLoaded: true })
            {
                _hmiDesigner.Activate();
                return;
            }

            _hmiDesigner = new HmiDesigner(Window.GetWindow(this), world, EditHmi, redo =>
            {
                if (redo) W.Redo();
                else W.Undo();
            });
            _hmiDesigner.Closed += (_, _) =>
            {
                _hmiDesigner = null;
                BuildHmiPanel();
            };
            _hmiDesigner.Show();
        }

        private void BuildHmiPanel()
        {
            if (_hmiPanel == null || World is not { } world) return;
            _hmiRefresh.Clear();
            var root = new DockPanel();
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var design = new Button { Content = Shell.Lang.T("Tasarla…"), Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(10, 2, 10, 2), MinHeight = 24, ToolTip = Shell.Lang.T("HMI tasarımcısı") };
            design.Click += (_, _) => OpenHmiDesigner();
            DockPanel.SetDock(design, Dock.Right);
            bar.Children.Add(design);
            var fit = new System.Windows.Controls.Primitives.ToggleButton
            {
                Content = Shell.Lang.T("Sığdır"), Style = (Style)FindResource("Chip"), IsChecked = _hmiFit, Margin = new Thickness(0, 0, 6, 0),
                ToolTip = Shell.Lang.T("Sekmeye sığdır"),
            };
            fit.Click += (_, _) =>
            {
                _hmiFit = fit.IsChecked == true;
                BuildHmiPanel();
            };
            DockPanel.SetDock(fit, Dock.Right);
            bar.Children.Add(fit);
            var screens = (world.HmiPanel ?? new HmiPanelSettings()).ScreenNames;
            string shown = screens.Contains(_hmiScreenName) ? _hmiScreenName : screens[0];
            if (screens.Count > 1)
            {
                // [hmi-screens] which screen the operator sees (screen buttons switch it too)
                var pick = new ComboBox { ItemsSource = screens, SelectedItem = shown, MinWidth = 130, Margin = new Thickness(0, 0, 8, 0), ToolTip = Shell.Lang.T("Gösterilen ekran") };
                pick.SelectionChanged += (_, _) =>
                {
                    if (pick.SelectedItem is string s && s != _hmiScreenName)
                    {
                        _hmiScreenName = s;
                        Dispatcher.BeginInvoke(new Action(BuildHmiPanel));
                    }
                };
                DockPanel.SetDock(pick, Dock.Right);
                bar.Children.Add(pick);
            }
            _hmiAlarmText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
            bar.Children.Add(_hmiAlarmText);
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);
            _hmiPanel.Child = root;

            var plcs = world.Objects.Where(o => o.PartId == CellParts.PlcId).ToList();
            if (plcs.Count == 0)
            {
                root.Children.Add(Note("Dünyada PLC yok."));
                return;
            }

            var widgets = world.Hmi ?? new List<HmiWidget>();
            if (widgets.Count == 0)
            {
                root.Children.Add(Note("Panel boş."));
                ShowAlarmSummary();
                return;
            }

            // a panel made before the designer gets its places here too (the same rows the designer would make)
            var panel = world.HmiPanel ?? new HmiPanelSettings();
            if (widgets.Any(w => w.Width <= 0 || w.Height <= 0)) HmiLayout.Place(widgets, panel);
            var canvas = new Canvas { Width = panel.Width, Height = panel.Height, Background = (Brush)FindResource("B.Base") };
            var ctx = new HmiContext
            {
                Live = true, Read = HmiRead, Write = HmiWrite, Time = () => _session.Time, Alarms = HmiAlarmsNow,
                Acknowledge = number => _session.Engine?.Plcs.AcknowledgeAlarms(number),
                PlcName = id => world.Find(id)?.Name ?? id,
                ShowScreen = name =>
                {
                    _hmiScreenName = name;
                    Dispatcher.BeginInvoke(new Action(BuildHmiPanel));
                },
            };
            foreach (var w in widgets.Where(w => panel.ScreenOf(w) == shown))
            {
                var item = HmiElements.Build(w, ctx, _hmiRefresh);
                Canvas.SetLeft(item, w.X);
                Canvas.SetTop(item, w.Y);
                canvas.Children.Add(item);
            }

            // the screen's edge drawn, as an HMI's bezel would be: the panel is that size and no larger
            _hmiScreen = new Border
            {
                Child = canvas, BorderBrush = (Brush)FindResource("B.BorderStrong"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            if (_hmiScreenShot)
            {
                _hmiScreen.Background = (Brush)FindResource("B.Base");
                App.SnapshotTarget = _hmiScreen;
            }

            root.Children.Add(_hmiFit
                ? new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, Child = _hmiScreen, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }
                : new ScrollViewer { Content = _hmiScreen, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            ShowAlarmSummary();
            foreach (var refresh in _hmiRefresh) refresh();
        }

        /// <summary>
        /// --snapshot "…:hmi" / "…:hmi-designer": a PLC running the example program and a panel on its variables (a title,
        /// the blinker and the lamp, the push button, the counter on a dial, a trend, a motor, the alarm list and two alarms).
        /// </summary>
        private void HmiSnapshotSetup()
        {
            if (World is not { } world || !(_snapshotModes.Contains("hmi") || _snapshotModes.Contains("hmi-designer") || _snapshotModes.Contains("plc"))) return;
            var plc = world.Objects.FirstOrDefault(o => o.PartId == CellParts.PlcId) ?? world.AddComponent(Lib, CellParts.PlcId, new WorldPose { X = 0.35, Y = 0.3, Z = 0 });
            plc.Name = "PLC";
            if (_snapshotModes.Contains("fbd"))
            {
                // [plc-fbd] an FBD PLC: start / stop through SR (started from the panel), and a timer after it, its elapsed time kept
                var fbd = new FbdProgram { Declarations = "VAR\n    Start : BOOL := TRUE;\n    Stop AT %IX0.1 : BOOL;\n    Motor AT %QX0.0 : BOOL;\n    Lamba AT %QX0.1 : BOOL;\n    Gecen : TIME;\nEND_VAR" };
                var seal = new FbdNetwork { Comment = "Mühürlü start / stop" };
                var timer = new FbdNetwork { Comment = "Motor 2 s çalışınca lamba" };
                fbd.Networks.Add(seal);
                fbd.Networks.Add(timer);
                var startIn = fbd.Add(seal, "in", 0, 0, "Start");
                var stop = fbd.Add(seal, "in", 0, 120, "Stop");
                var sr = fbd.Add(seal, "SR", 280, 40, "M1");
                var motorOut = fbd.Add(seal, "out", 560, 40, "Motor");
                fbd.Connect(seal, startIn.Id, "OUT", sr.Id, "S1");
                fbd.Connect(seal, stop.Id, "OUT", sr.Id, "R");
                fbd.Connect(seal, sr.Id, "Q1", motorOut.Id, "IN");
                var m = fbd.Add(timer, "in", 0, 40, "Motor");
                var ton = fbd.Add(timer, "TON", 280, 40, "T1", "T#2s");
                var lamp = fbd.Add(timer, "out", 560, 0, "Lamba");
                var et = fbd.Add(timer, "out", 560, 120, "Gecen");
                fbd.Connect(timer, m.Id, "OUT", ton.Id, "IN");
                fbd.Connect(timer, ton.Id, "Q", lamp.Id, "IN");
                fbd.Connect(timer, ton.Id, "ET", et.Id, "IN");
                plc.Parameters["language"] = CellParts.PlcFbd;
                plc.Parameters["fbd"] = fbd.Save();
            }

            if (_snapshotModes.Contains("ld"))
            {
                // [plc-workspace] a ladder PLC: start / stop with a seal-in, and a timer after it
                var ld = new LdProgram { Declarations = "VAR\n    Start AT %IX0.0 : BOOL;\n    Stop AT %IX0.1 : BOOL;\n    Motor AT %QX0.0 : BOOL;\n    Lamba AT %QX0.1 : BOOL;\n    T1 : TON;\nEND_VAR" };
                var seal = new LdRung { Comment = "Mühürlü start / stop" };
                seal.Cells.Add(new LdCell { Row = 0, Col = 0, Kind = LdKind.Contact, Operand = "Start", LinkDown = true });
                seal.Cells.Add(new LdCell { Row = 0, Col = 1, Kind = LdKind.ContactNot, Operand = "Stop" });
                for (int c = 2; c < 7; c++) seal.Cells.Add(new LdCell { Row = 0, Col = c, Kind = LdKind.Wire });
                seal.Cells.Add(new LdCell { Row = 0, Col = 7, Kind = LdKind.Coil, Operand = "Motor" });
                seal.Cells.Add(new LdCell { Row = 1, Col = 0, Kind = LdKind.Contact, Operand = "Motor" });
                var timer = new LdRung { Comment = "Motor 2 s çalışınca lamba" };
                timer.Cells.Add(new LdCell { Row = 0, Col = 0, Kind = LdKind.Contact, Operand = "Motor" });
                timer.Cells.Add(new LdCell { Row = 0, Col = 1, Kind = LdKind.Ton, Operand = "T1", Param = "T#2s" });
                for (int c = 2; c < 7; c++) timer.Cells.Add(new LdCell { Row = 0, Col = c, Kind = LdKind.Wire });
                timer.Cells.Add(new LdCell { Row = 0, Col = 7, Kind = LdKind.Coil, Operand = "Lamba" });
                ld.Rungs.Add(seal);
                ld.Rungs.Add(timer);
                plc.Parameters["language"] = CellParts.PlcLadder;
                plc.Parameters["ladder"] = ld.Save();
            }

            if (world.Hmi != null) return;
            HmiWidget W(string kind, string variable, string label, double x, double y, double w, double h) =>
                new HmiWidget { Kind = kind, Plc = plc.Id, Variable = variable, Label = label, X = x, Y = y, Width = w, Height = h, Max = kind == HmiWidget.Trend ? 1.2 : 10 };

            var motor = W(HmiWidget.Motor, string.Empty, "İtici", 16, 176, 248, 150);
            motor.SetRole(HmiWidget.RoleStart, "Dugme");
            motor.SetRole(HmiWidget.RoleRunning, "Itici");
            var trend = W(HmiWidget.Trend, "Flas", "Flaş ve lamba", 280, 176, 280, 200);
            trend.SetRole("2", "Lamba");
            trend.Seconds = 5;
            world.Hmi = new List<HmiWidget>
            {
                W(HmiWidget.Text, string.Empty, "Hücre paneli", 16, 12, 300, 40),
                W(HmiWidget.Lamp, "Flas", "Flaş", 16, 64, 120, 96),
                W(HmiWidget.Lamp, "Lamba", "Lamba", 144, 64, 120, 96),
                W(HmiWidget.Button, "Dugme", "Düğme", 272, 64, 120, 96),
                W(HmiWidget.Number, "Adim", "Adım", 400, 64, 160, 96),
                W(HmiWidget.Gauge, "Sayi", "Sayaç", 576, 64, 208, 184),
                motor,
                trend,
                W(HmiWidget.Alarms, string.Empty, "Alarmlar", 576, 264, 208, 200),
                new HmiWidget { Kind = HmiWidget.Navigate, Label = "Bakım →", Target = "Bakım", X = 16, Y = 344, Width = 160, Height = 56 },
                // [hmi-screens] a second screen: the counter, the pusher, and the way back
                new HmiWidget { Kind = HmiWidget.Text, Label = "Bakım", Screen = "Bakım", X = 16, Y = 12, Width = 300, Height = 40 },
                new HmiWidget { Kind = HmiWidget.Number, Plc = plc.Id, Variable = "Sayi", Label = "Parça sayısı", Screen = "Bakım", X = 16, Y = 64, Width = 200, Height = 96 },
                new HmiWidget { Kind = HmiWidget.Lamp, Plc = plc.Id, Variable = "Itici", Label = "İtici", Screen = "Bakım", X = 232, Y = 64, Width = 120, Height = 96 },
                new HmiWidget { Kind = HmiWidget.Navigate, Label = "← Ana ekran", Target = "Ana ekran", Screen = "Bakım", X = 16, Y = 176, Width = 160, Height = 56 },
            };
            world.HmiPanel = new HmiPanelSettings { Screens = new List<string> { "Ana ekran", "Bakım" } };
            world.HmiAlarms = new List<HmiAlarm>
            {
                new HmiAlarm { Plc = plc.Id, Variable = "Flas", Level = HmiAlarm.Message, Condition = "=", Threshold = 1, Text = "Flaş yanıyor" },
                new HmiAlarm { Plc = plc.Id, Variable = "Adim", Level = HmiAlarm.HighHigh, Condition = ">=", Threshold = 10, Text = "İtici çalışıyor" },
            };
        }

        private void HmiSnapshotFinish()
        {
            if (_snapshotModes.Contains("fbd-window") && World?.Objects.FirstOrDefault(o => o.PartId == CellParts.PlcId) is { } fbdPlc)
            {
                // [plc-fbd] "…:plc:fbd:fbd-window[:net2]": the FBD editor, live
                if (OpenFbd(fbdPlc) is not { } fw) return;
                fw.Show();
                fw.ShowForSnapshot(_snapshotModes.Contains("net2") ? 1 : 0);
                if (_snapshotModes.Contains("menu"))
                {
                    fw.Canvas.Commands.SelectAll!();
                    Shell.MenuPicture.Over(fw, fw.Canvas.Commands, new Point(620, 260));
                }

                App.SnapshotTarget = fw.Content as FrameworkElement;
                return;
            }

            if (_snapshotModes.Contains("ladder-window") && World?.Objects.FirstOrDefault(o => o.PartId == CellParts.PlcId) is { } ladderPlc)
            {
                // [u16-k18] "…:plc:ld:ladder-window": the ladder editor's own window with its RUN / STOP / FAULT band
                var ladder = LdProgram.Load(ladderPlc.Parameters.TryGetValue("ladder", out var json) ? json : string.Empty);
                var lw = new LadderWindow(ladder, _ => { }, name => _session.Engine?.Plcs.Read(ladderPlc.Id, name) ?? double.NaN, ladderPlc.Name,
                    () => PlcBand(ladderPlc.Id), () => _session.Engine?.Plcs.Restart(ladderPlc.Id)) { Owner = Window.GetWindow(this) };
                lw.Show();
                lw.UpdateLayout();
                if (_snapshotModes.Contains("menu"))
                {
                    lw.Editor.PickForCheck((0, 0, 0), null);
                    Shell.MenuPicture.Over(lw, lw.Editor.Commands, new Point(160, 260));
                }

                App.SnapshotTarget = lw.Content as FrameworkElement;
                return;
            }

            if (_snapshotModes.Contains("hmi-designer"))   // before the PLC's workspace: "…:plc:hmi-designer" asks for the panel of that PLC
            {
                OpenHmiDesignerForSnapshot();
                return;
            }

            if (_snapshotModes.Contains("plc") && World?.Objects.FirstOrDefault(o => o.PartId == CellParts.PlcId) is { } plcObject)
            {
                // [plc-workspace] "…:plc[:vars|:watch]": the PLC's workspace on that tab
                var ws = OpenPlcWorkspace(plcObject);
                if (ws == null) return;
                ws.ShowForSnapshot(_snapshotModes.Contains("vars") ? "vars" : _snapshotModes.Contains("watch") ? "watch" : "program", _snapshotModes.Contains("ld") ? new[] { "Motor", "Lamba" } : new[] { "Flas", "Adim" });
                ws.UpdateLayout();
                App.SnapshotTarget = VisualTreeHelper.GetChildrenCount(ws) > 0 ? VisualTreeHelper.GetChild(ws, 0) as FrameworkElement : ws.Content as FrameworkElement;
                return;
            }

            if (_snapshotModes.Contains("hmi") && _dockHmi != null)
            {
                _hmiScreenShot = _snapshotModes.Contains("screen");   // the panel alone, live, at its own size (the docs' picture)
                RevealDock("hmi", _dockHmi);
                BuildHmiPanel();
            }
        }

        /// <summary>--snapshot "…:hmi-designer": the designer on the world's panel, the first element selected.</summary>
        internal void OpenHmiDesignerForSnapshot()
        {
            OpenHmiDesigner();
            if (_hmiDesigner == null) return;
            _hmiDesigner.SelectFirstForSnapshot();
            _hmiDesigner.UpdateLayout();
            if (_snapshotModes.Contains("menu"))
            {
                _hmiDesigner.SelectSeveralForSnapshot(3);
                Shell.MenuPicture.Over(_hmiDesigner, _hmiDesigner.Commands, new Point(560, 300));
            }

            App.SnapshotTarget = VisualTreeHelper.GetChildrenCount(_hmiDesigner) > 0 ? VisualTreeHelper.GetChild(_hmiDesigner, 0) as FrameworkElement : _hmiDesigner.Content as FrameworkElement;
        }
    }
}
