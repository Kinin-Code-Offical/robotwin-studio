using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Instruments;
using RobotWin.Studio.Editor;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    public partial class SchematicPage
    {
        // ================================================================ simulation

        private async void OnRun(object sender, RoutedEventArgs e)
        {
            var sim = W.Simulation;
            switch (sim.State)
            {
                case SimState.Stopped:
                    Canvas.Tool = EditorTool.Select;
                    if (W.Schematic.Parts.Count == 0)
                    {
                        ShowToast("Simüle edilecek parça yok");
                        return;
                    }

                    if (await sim.StartBuilt())
                    {
                        AutoProbe();
                        W.Status = "Simülasyon çalışıyor";
                    }

                    break;
                case SimState.Running:
                    sim.Pause();
                    break;
                case SimState.Paused:
                    sim.Resume();
                    break;
            }
        }

        /// <summary>First run with no probes: watch the most interesting net automatically.</summary>
        private void AutoProbe()
        {
            var sim = W.Simulation;
            if (sim.Probes.Count > 0 || sim.Compiled == null) return;
            int Score(Net n)
            {
                int score = 0;
                foreach (var c in n.Connections)
                {
                    var def = W.Library.Find(W.Schematic.FindPart(c.RefDes)?.PartId ?? string.Empty);
                    if (def == null) continue;
                    bool supply = def.Symbol is SymbolKind.Battery or SymbolKind.VoltageSource || (def.Symbol == SymbolKind.Regulator && c.Pin == "OUT");
                    if (supply) score -= 10;
                    if (def.Symbol == SymbolKind.Led && c.Pin == "A") score += 4;
                    if (c.Pin is "D" or "C" or "OUT" or "Y" or "SIG") score += 3;
                    if (def.Symbol is SymbolKind.Capacitor or SymbolKind.PolarCapacitor or SymbolKind.Motor) score += 2;
                    score += 1;
                }

                return score;
            }

            var net = sim.Compiled.Netlist.Nets
                .Where(n => !n.IsGround && n.Connections.Count >= 2)
                .OrderByDescending(Score)
                .FirstOrDefault();
            // [prob-sekme] nobody asked for this one: an open panel keeps its tab (a DC sweep, the multimeter), a folded one opens on the scope
            if (net != null) sim.AddVoltageProbe(net.Name, show: !DockKeys.Where((_, i) => DockShowing(i)).Any());
        }

        private async void OnStep(object sender, RoutedEventArgs e)
        {
            if (W.Simulation.IsActive || await W.Simulation.StartBuilt()) W.Simulation.StepOnce(1e-3);
        }

        private void OnStop(object sender, RoutedEventArgs e) => W.Simulation.Stop();

        /// <summary>[devre-hizli] The run button's arrow, as the World page has it (WorldPage.OnRunMore): the run's other ways.</summary>
        private void OnRunMore(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = RunMore, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            MenuItem Item(string header, string keys, RoutedEventHandler act)
            {
                var m = new MenuItem { Header = header, InputGestureText = keys };
                m.Click += act;
                return m;
            }

            menu.Items.Add(Item(W.Simulation.State == SimState.Running ? "Duraklat" : "Çalıştır", "F5", OnRun));
            menu.Items.Add(Item("1 ms ilerlet", "", OnStep));
            var fast = new MenuItem { Header = "Hızlı çalışma", IsCheckable = true, IsChecked = W.Simulation.Fast };
            fast.Click += (_, _) => W.Simulation.Fast = fast.IsChecked;
            menu.Items.Add(fast);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Durdur", "Shift+F5", OnStop));
            menu.IsOpen = true;
        }

        /// <summary>[palette] The multimeter's leads, red then black, onto the pins clicked.</summary>
        internal void PlaceLeads()
        {
            Canvas.BeginLeadPlacement(true);
            ShowDock(1);
        }

        private void OnSpeedChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SpeedBox.SelectedItem is ComboBoxItem item && double.TryParse((string)item.Tag, NumberStyles.Float, CultureInfo.InvariantCulture, out double speed))
            {
                W.Simulation.Speed = speed;
            }
        }

        private void OnSimStateChanged()
        {
            EmptyHint.Visibility = !W.Schematic.Parts.Any(p => Schematic.SameSheet(p.Sheet, Canvas.CurrentSheet)) && !W.Schematic.SheetsOn(Canvas.CurrentSheet).Any() ? Visibility.Visible : Visibility.Collapsed;   // [sheets] the shown sheet   // a circuit being simulated is never an empty sheet
            var state = W.Simulation.State;
            RunText.Text = state == SimState.Running ? "Duraklat" : state == SimState.Paused ? "Devam" : "Simüle et";
            RunButton.ToolTip = RobotWin.Studio.Shell.Lang.T(RunText.Text) + " (F5)";   // [toolbar] an icon: its word is the tooltip
            RunIcon.Data = (Geometry)FindResource(state == SimState.Running ? "I.Pause" : "I.Play");
            RunIcon.Filled = state != SimState.Running;
            StopButton.IsEnabled = state != SimState.Stopped;
            SimStatus.Text = state == SimState.Stopped ? string.Empty : W.Simulation.StatusText;   // [toolbar] nothing to say while it is off
            BuildPinPanel();
            BuildInspector();
            if (state == SimState.Running && W.Simulation.Time == 0)
            {
                SerialOutput.Clear();
                foreach (string tab in new[] { "diag", "log" }) _dock?.NoNews(tab);   // [sekme-grubu] a new run
            }

            Canvas.InvalidateVisual();
        }

        private void OnSimFrame()
        {
            UpdatePinPanel();
            RefreshLive(throttled: true);   // [live] the selected part's values
            var fw = W.Simulation.Firmware.FirstOrDefault();
            var esp = W.Simulation.Esp32Boards.FirstOrDefault();   // [esp32hw] ESP32 boards, either mode
            double baud = fw != null ? fw.Mcu.BaudRate : esp?.SerialBaud ?? 0;
            BaudText.Text = fw == null && esp == null ? "Firmware yok" : baud > 0 ? $"{baud:0} baud" : "Serial kapalı";
            if (W.Simulation.Log.Count != _lastLogCount)
            {
                _lastLogCount = W.Simulation.Log.Count;
                LogHeader.Text = _lastLogCount > 0 ? $"Olaylar ({_lastLogCount})" : "Olaylar";   // the list follows its newest line itself (Simulation/EventLogView)
            }
        }

        private void ShowToast(string text, string? part = null)
        {
            ToastText.Text = text;
            ToastHost.Visibility = Visibility.Visible;
            _toastPart = part;
            ToastAction.Visibility = part != null ? Visibility.Visible : Visibility.Collapsed;
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(part != null ? 8 : 5);
            _toastTimer.Start();
        }

        /// <summary>"Neden?" on the failure toast: open the diagnosis with the burnt part highlighted.</summary>
        private void OnToastAction(object sender, RoutedEventArgs e)
        {
            ToastHost.Visibility = Visibility.Collapsed;
            ShowDock(2);
            RunDiagnosis();
            if (!string.IsNullOrEmpty(_toastPart)) Canvas.HighlightParts(new[] { _toastPart! });
        }
    }
}
