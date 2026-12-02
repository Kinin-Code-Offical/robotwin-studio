using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Analysis;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [d7-8] The circuit page's "DC tarama" tab, SPICE's .DC: a voltage source stepped between two values, the operating
    /// point solved at each, the chosen nets' voltages and the source's current drawn against it on the shared plot (its
    /// zoom, A/B cursors and second axis for the current): a diode's I–V curve, a transistor's transfer curve, a
    /// regulator's dropout. The running simulation is not touched.
    /// </summary>
    public partial class SchematicPage
    {
        private RadioButton? _dockDc;
        private Grid? _dcPane;
        private ComboBox? _dcSource;
        private ListBox? _dcNets;
        private TextBox? _dcFrom, _dcTo, _dcPoints;
        private CheckBox? _dcCurrent;
        private TextBlock? _dcResult;
        private LinePlot? _dcPlot;

        private void BuildDcDock()
        {
            if (DockMc.Parent is not Panel tabs || McPane.Parent is not Grid host) return;
            _dockDc = new RadioButton
            {
                Style = (Style)FindResource("Chip"), Content = "DC tarama", GroupName = "schdock", Margin = new Thickness(4, 0, 0, 0),
                ToolTip = "DC tarama: bir gerilim kaynağını iki değer arasında adım adım değiştirip her adımda ağların gerilimini ve kaynağın akımını çizer"
            };
            int at = _dockAc != null ? tabs.Children.IndexOf(_dockAc) + 1 : tabs.Children.IndexOf(DockMc) + 1;
            tabs.Children.Insert(at, _dockDc);
            _dcPane = new Grid { Visibility = Visibility.Collapsed };
            _dcPane.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            _dcPane.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel { Margin = new Thickness(14, 8, 10, 10) };
            _dcSource = new ComboBox { Margin = new Thickness(0, 0, 0, 6), ToolTip = "Taranan gerilim kaynağı; öteki kaynaklar değerlerinde kalır" };
            _dcFrom = new TextBox { Text = "0", Width = 70 };
            _dcTo = new TextBox { Text = "5", Width = 70 };
            _dcPoints = new TextBox { Text = "51", Width = 70, ToolTip = "Adım sayısı (2 … 10001)" };
            _dcNets = new ListBox { SelectionMode = SelectionMode.Multiple, MaxHeight = 140, Margin = new Thickness(0, 0, 0, 6), ToolTip = "Çizilen ağlar (birden çok seçilebilir)" };
            _dcCurrent = new CheckBox { Content = "Kaynağın akımı", IsChecked = true, Margin = new Thickness(0, 0, 0, 6), ToolTip = "Kaynaktan çekilen akım, sağdaki kendi ekseninde" };
            left.Children.Add(new TextBlock { Text = "Taranan kaynak" });
            left.Children.Add(_dcSource);
            var range = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            range.Children.Add(new TextBlock { Text = "V", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            range.Children.Add(_dcFrom);
            range.Children.Add(new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
            range.Children.Add(_dcTo);
            left.Children.Add(range);
            var steps = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            steps.Children.Add(new TextBlock { Text = "Adım", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            steps.Children.Add(_dcPoints);
            left.Children.Add(steps);
            left.Children.Add(new TextBlock { Text = "Ağlar" });
            left.Children.Add(_dcNets);
            left.Children.Add(_dcCurrent);
            var run = new Button { Content = "Hesapla", Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)FindResource("Btn.Primary") };
            run.Click += (_, _) => RunDc();
            left.Children.Add(run);
            _dcResult = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontFamily = (FontFamily)FindResource("F.Mono"), FontSize = 12 };
            left.Children.Add(_dcResult);
            _dcPane.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            _dcPlot = new LinePlot { Title = "DC tarama", XLabel = "kaynak (V)", Margin = new Thickness(4, 8, 10, 8) };
            Grid.SetColumn(_dcPlot, 1);
            _dcPane.Children.Add(_dcPlot);
            host.Children.Add(_dcPane);
        }

        /// <summary>Fills the source and net lists from the board as it is now, keeping what was chosen.</summary>
        private void RefreshDcChoices()
        {
            if (_dcSource == null || _dcNets == null) return;
            CompiledCircuit compiled;
            try
            {
                compiled = CircuitCompiler.Compile(W.Schematic, W.Library);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                if (_dcResult != null) _dcResult.Text = "Devre derlenemedi: " + ex.Message;
                return;
            }

            string? keepSource = _dcSource.SelectedItem as string;
            var keepNets = _dcNets.SelectedItems.Cast<string>().ToList();
            _dcSource.ItemsSource = DcSweep.Sweepable(compiled).Select(d => d.Id).OrderBy(x => x, StringComparer.CurrentCulture).ToList();
            var nets = compiled.Netlist.Nets.Where(n => !n.IsGround).Select(n => n.Name).Where(compiled.NodeByNet.ContainsKey)
                .OrderBy(x => x, StringComparer.CurrentCulture).ToList();
            _dcNets.ItemsSource = nets;
            _dcSource.SelectedItem = keepSource != null && _dcSource.Items.Contains(keepSource) ? keepSource : _dcSource.Items.Count > 0 ? _dcSource.Items[0] : null;
            var pick = keepNets.Where(nets.Contains).ToList();
            if (pick.Count == 0) pick = nets.Take(4).ToList();
            foreach (var n in pick) _dcNets.SelectedItems.Add(n);
            if (_dcSource.Items.Count == 0 && _dcResult != null) _dcResult.Text = "Taranacak gerilim kaynağı yok: bir güç kaynağı ya da sinyal üreteci ekleyin (pilin gerilimi kimyasından gelir).";
        }

        private void RunDc()
        {
            if (_dcSource?.SelectedItem is not string source || _dcNets == null || _dcResult == null || _dcPlot == null) return;
            if (!Theme.NumberCheck.TryTake(_dcFrom!, out double from, "V", -1e4, 1e4)) return;
            if (!Theme.NumberCheck.TryTake(_dcTo!, out double to, "V", -1e4, 1e4)) return;
            if (!Theme.NumberCheck.TryTake(_dcPoints!, out double count, string.Empty, 2, 10001)) return;
            if (from == to)
            {
                _dcResult.Text = "Taramanın iki ucu farklı olmalı.";
                return;
            }

            var nets = _dcNets.SelectedItems.Cast<string>().ToList();
            try
            {
                var compiled = CircuitCompiler.Compile(W.Schematic, W.Library);
                var sweep = DcSweep.Run(compiled, source, from, to, (int)Math.Round(count), nets);
                _dcPlot.Series.Clear();
                int k = 0;
                foreach (var n in nets)
                    _dcPlot.Series.Add(new PlotSeries { Name = n, Unit = "V", X = sweep.Values, Y = sweep.Nets[n], Color = LinePlot.Palette[k++ % LinePlot.Palette.Length] });
                if (_dcCurrent?.IsChecked == true)
                    _dcPlot.Series.Add(new PlotSeries { Name = $"{source} akımı", Unit = "A", X = sweep.Values, Y = sweep.SourceCurrent, Color = LinePlot.Palette[k % LinePlot.Palette.Length], Dashed = true });
                _dcPlot.View = null;
                _dcPlot.Refresh();
                var lines = new List<string> { $"{source}: {SiValue.Format(from, "V")} → {SiValue.Format(to, "V")}, {sweep.Values.Length} adım" };
                foreach (var n in nets.Take(4)) lines.Add($"{n}: {SiValue.Format(sweep.Nets[n][0], "V")} → {SiValue.Format(sweep.Nets[n][^1], "V")}");
                if (sweep.SourceCurrent.Length > 0) lines.Add($"I: {SiValue.Format(sweep.SourceCurrent[0], "A")} → {SiValue.Format(sweep.SourceCurrent[^1], "A")}");
                if (sweep.Failed > 0) lines.Add($"{sweep.Failed} adımda çalışma noktası bulunamadı");
                _dcResult.Text = string.Join("\n", lines.Select(Shell.Lang.T));
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                _dcResult.Text = Shell.Lang.T("Hesaplanamadı: ") + ex.Message;
            }
        }
    }
}
