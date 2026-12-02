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
        // ================================================================ Monte Carlo

        private ComboBox _mcNet = null!, _mcMetric = null!;
        private TextBox _mcRuns = null!, _mcDuration = null!, _mcFrom = null!;
        private NumberCheck _mcRunsCheck = null!, _mcDurationCheck = null!, _mcFromCheck = null!;
        private Button _mcRun = null!;
        private TextBlock _mcProgress = null!;

        private void BuildMonteCarloPanel()
        {
            McPanel.Children.Clear();
            McPanel.Children.Add(new TextBlock { Text = "Monte Carlo tolerans analizi", Style = (Style)FindResource("Text.Overline"), Margin = new Thickness(0, 0, 0, 6) });
            FrameworkElement Field(string label, FrameworkElement editor)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Text.Caption"), VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(editor, 1);
                row.Children.Add(editor);
                McPanel.Children.Add(row);
                return editor;
            }

            _mcNet = (ComboBox)Field("Hat", new ComboBox());
            _mcMetric = (ComboBox)Field("Ölçüm", new ComboBox());
            foreach (MonteCarloMetric m in Enum.GetValues(typeof(MonteCarloMetric))) _mcMetric.Items.Add(MonteCarlo.MetricName(m));
            _mcMetric.SelectedIndex = 0;
            _mcDuration = (TextBox)Field("Süre", new TextBox { Text = "20m" });
            _mcFrom = (TextBox)Field("Ölçüm başı", new TextBox { Text = "10m" });
            _mcRuns = (TextBox)Field("Koşu (N)", new TextBox { Text = (W.Schematic.Tolerances?.Runs ?? 50).ToString(CultureInfo.InvariantCulture) });
            _mcDurationCheck = NumberCheck.Attach(_mcDuration, "s", 1e-5, 1e4);   // [k10-k14]
            _mcFromCheck = NumberCheck.Attach(_mcFrom, "s", 0, 1e4);
            _mcRunsCheck = NumberCheck.Attach(_mcRuns, string.Empty, 2, 2000, whole: true);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
            _mcRun = new Button { Content = "Çalıştır", Style = (Style)FindResource("Btn.Primary"), Padding = new Thickness(14, 3, 14, 3) };
            _mcRun.Click += (_, _) => RunMonteCarlo();
            var cancel = new Button { Content = "İptal", Style = (Style)FindResource("Btn.Ghost"), Margin = new Thickness(6, 0, 0, 0) };
            cancel.Click += (_, _) => _mcCancel?.Cancel();
            buttons.Children.Add(_mcRun);
            buttons.Children.Add(cancel);
            McPanel.Children.Add(buttons);
            _mcProgress = new TextBlock { Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap };
            McPanel.Children.Add(_mcProgress);
            McPanel.Children.Add(Tip("Her koşuda tüm parçalar toleranslarından yeniden çekilir (projenin tohumuyla); seçilen hattaki ölçümün dağılımı çizilir. Firmware çalıştırılmaz."));
            RefreshMonteCarloNets();
        }

        private void RefreshMonteCarloNets()
        {
            if (_mcNet == null) return;
            string? old = _mcNet.SelectedItem as string;
            _mcNet.Items.Clear();
            var netlist = W.Schematic.BuildNetlist(W.Library);
            foreach (var n in netlist.Nets.Where(n => !n.IsGround).OrderBy(n => n.IsAutoNamed ? 1 : 0).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)) _mcNet.Items.Add(n.Name);
            int idx = old != null ? _mcNet.Items.IndexOf(old) : -1;
            if (idx < 0 && W.Simulation.ScopeProbes.FirstOrDefault(p => p?.Kind == ProbeKind.Voltage) is { } probe) idx = _mcNet.Items.IndexOf(probe.Name);
            _mcNet.SelectedIndex = idx >= 0 ? idx : (_mcNet.Items.Count > 0 ? 0 : -1);
        }

        /// <summary>Runs the analysis on a worker thread (on the UI thread when <paramref name="blocking"/>, for snapshots).</summary>
        public void RunMonteCarlo(bool blocking = false)
        {
            if (_mcNet.SelectedItem is not string net)
            {
                _mcProgress.Text = "Önce ölçülecek hattı seçin.";
                return;
            }

            // [k10-k14] the run's numbers read as typed, or the run waits with the reason under the box
            var duration = _mcDurationCheck.Take();
            var from = _mcFromCheck.Take();
            var runs = _mcRunsCheck.Take();
            if (!duration.Ok || !from.Ok || !runs.Ok)
            {
                _mcProgress.Text = Lang.T("Bir değer okunamadı: kutunun altındaki nota bakın.");
                return;
            }

            var options = new MonteCarloOptions
            {
                Net = net,
                Metric = (MonteCarloMetric)Math.Max(0, _mcMetric.SelectedIndex),
                Duration = duration.Value,
                MeasureFrom = from.Value,
                Runs = (int)runs.Value,
                Seed = W.Schematic.Tolerances?.Seed ?? 1,
                MaxStep = Math.Min(AppSettings.Current.MaxStep, 1e-4),
                AmbientC = AppSettings.Current.AmbientTempC
            };
            if (options.MeasureFrom >= options.Duration) options.MeasureFrom = 0;
            var schematic = Schematic.FromJson(Variants.Active(W.Schematic).ToJson());   // [variants] the active alternative, a copy for the other thread
            var lib = W.Library;
            _mcCancel?.Cancel();
            _mcCancel = new System.Threading.CancellationTokenSource();
            var token = _mcCancel.Token;
            _mcRun.IsEnabled = false;
            _mcProgress.Text = $"0 / {options.Runs} koşu…";
            var progress = new Progress<int>(n => _mcProgress.Text = $"{n} / {options.Runs} koşu…");
            void Done(MonteCarloResult result)
            {
                _mcRun.IsEnabled = true;
                Histogram.Unit = "V";
                Histogram.Result = result;
                int ok = result.Values.Count(v => !double.IsNaN(v));
                _mcProgress.Text = result.Cancelled ? $"İptal edildi ({ok} koşu)." : $"{ok} koşu tamamlandı." + (result.Errors.Count > 0 ? $" {result.Errors.Count} hata: {result.Errors[0]}" : string.Empty);
                double spread = result.Max - result.Min;
                McStats.Text = ok == 0
                    ? string.Empty
                    : $"{options.Net} · {MonteCarlo.MetricName(options.Metric)}   nominal {SiValue.Format(result.Nominal, "V", 4)}   ortalama {SiValue.Format(result.Mean, "V", 4)}   σ {SiValue.Format(result.StdDev, "V", 3)}\n" +
                      $"en düşük {SiValue.Format(result.Min, "V", 4)} (koşu {result.MinRun})   en yüksek {SiValue.Format(result.Max, "V", 4)} (koşu {result.MaxRun})   yayılım {SiValue.Format(spread, "V", 3)}" +
                      (Math.Abs(result.Nominal) > 1e-12 ? $" ({spread / Math.Abs(result.Nominal) * 100:0.0} %)".Replace(',', '.') : string.Empty);
            }

            if (blocking)
            {
                Done(MonteCarlo.Run(schematic, lib, options, token));
                return;
            }

            System.Threading.Tasks.Task.Run(() => MonteCarlo.Run(schematic, lib, options, token, progress))
                .ContinueWith(t =>
                {
                    if (t.Exception != null)
                    {
                        _mcRun.IsEnabled = true;
                        _mcProgress.Text = "Analiz başarısız: " + t.Exception.GetBaseException().Message;
                        return;
                    }

                    Done(t.Result);
                }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
