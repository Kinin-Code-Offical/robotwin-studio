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
    /// regulator's dropout. Or a part's value (SPICE's .STEP): a resistor, a potentiometer's position, any number a part
    /// takes, stepped linearly or by decades: a divider against its lower resistor, an LED's current against its series
    /// resistor. The running simulation is not touched.
    /// </summary>
    public partial class SchematicPage
    {
        private RadioButton? _dockDc;
        private Grid? _dcPane;
        private ComboBox? _dcSource, _dcMode, _dcParam;
        private CheckBox? _dcLog;
        private TextBlock? _dcSourceLabel, _dcUnit;
        private StackPanel? _dcParamRow;

        private bool DcByPart => _dcMode?.SelectedIndex == 1;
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
            _dcMode = new ComboBox { Margin = new Thickness(0, 0, 0, 6), ToolTip = "Ne taranır: bir kaynağın gerilimi ya da bir parçanın değeri (direnç, potansiyometre konumu, …)" };
            _dcMode.Items.Add("Kaynak gerilimi");
            _dcMode.Items.Add("Parça değeri");
            _dcMode.SelectedIndex = 0;
            _dcMode.SelectionChanged += (_, _) => OnDcMode();
            _dcSource = new ComboBox { Margin = new Thickness(0, 0, 0, 6), ToolTip = "Taranan gerilim kaynağı; öteki kaynaklar değerlerinde kalır" };
            _dcSource.SelectionChanged += (_, _) => { if (DcByPart) FillDcParams(); };
            _dcParam = new ComboBox { MinWidth = 150, ToolTip = "Taranan değer; parçanın öteki değerleri olduğu gibi kalır" };
            _dcParam.SelectionChanged += (_, _) => PresetDcRange();
            _dcLog = new CheckBox { Content = "Onluk adımlar", Margin = new Thickness(0, 0, 0, 6), Visibility = Visibility.Collapsed, ToolTip = "Değer her adımda aynı oranla büyür (100 Ω, 158 Ω, 251 Ω, …): geniş aralıklar için" };
            _dcFrom = new TextBox { Text = "0", Width = 70 };
            _dcTo = new TextBox { Text = "5", Width = 70 };
            _dcPoints = new TextBox { Text = "51", Width = 70, ToolTip = "Adım sayısı (2 … 10001)" };
            _dcNets = new ListBox { SelectionMode = SelectionMode.Multiple, MaxHeight = 140, Margin = new Thickness(0, 0, 0, 6), ToolTip = "Çizilen ağlar (birden çok seçilebilir)" };
            _dcCurrent = new CheckBox { Content = "Kaynağın akımı", IsChecked = true, Margin = new Thickness(0, 0, 0, 6), ToolTip = "Kaynaktan çekilen akım, sağdaki kendi ekseninde" };
            left.Children.Add(_dcMode);
            _dcSourceLabel = new TextBlock { Text = "Taranan kaynak" };
            left.Children.Add(_dcSourceLabel);
            left.Children.Add(_dcSource);
            _dcParamRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6), Visibility = Visibility.Collapsed };
            _dcParamRow.Children.Add(new TextBlock { Text = "Değer", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _dcParamRow.Children.Add(_dcParam);
            left.Children.Add(_dcParamRow);
            var range = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _dcUnit = new TextBlock { Text = "V", MinWidth = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            range.Children.Add(_dcUnit);
            range.Children.Add(_dcFrom);
            range.Children.Add(new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
            range.Children.Add(_dcTo);
            left.Children.Add(range);
            left.Children.Add(_dcLog);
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
            _dcSource.ItemsSource = DcByPart
                ? W.Schematic.Parts.Where(p => ParameterSweep.Sweepable(p, W.Library).Any()).Select(p => p.RefDes).OrderBy(x => x, StringComparer.CurrentCulture).ToList()
                : DcSweep.Sweepable(compiled).Select(d => d.Id).OrderBy(x => x, StringComparer.CurrentCulture).ToList();
            var nets = compiled.Netlist.Nets.Where(n => !n.IsGround).Select(n => n.Name).Where(compiled.NodeByNet.ContainsKey)
                .OrderBy(x => x, StringComparer.CurrentCulture).ToList();
            _dcNets.ItemsSource = nets;
            _dcSource.SelectedItem = keepSource != null && _dcSource.Items.Contains(keepSource) ? keepSource : _dcSource.Items.Count > 0 ? _dcSource.Items[0] : null;
            var pick = keepNets.Where(nets.Contains).ToList();
            if (pick.Count == 0) pick = nets.Take(4).ToList();
            foreach (var n in pick) _dcNets.SelectedItems.Add(n);
            if (_dcSource.Items.Count == 0 && _dcResult != null)
                _dcResult.Text = DcByPart ? Shell.Lang.T("Değeri taranacak parça yok: bir direnç, potansiyometre ya da değer alan bir parça ekleyin.")
                    : Shell.Lang.T("Taranacak gerilim kaynağı yok: bir güç kaynağı ya da sinyal üreteci ekleyin (pilin gerilimi kimyasından gelir).");
            if (DcByPart) FillDcParams();
        }

        private void OnDcMode()
        {
            if (_dcSourceLabel == null || _dcParamRow == null || _dcLog == null || _dcUnit == null || _dcCurrent == null || _dcSource == null) return;
            bool part = DcByPart;
            _dcSourceLabel.Text = Shell.Lang.T(part ? "Taranan parça" : "Taranan kaynak");
            _dcParamRow.Visibility = part ? Visibility.Visible : Visibility.Collapsed;
            _dcLog.Visibility = part ? Visibility.Visible : Visibility.Collapsed;
            _dcCurrent.Content = Shell.Lang.T(part ? "Parçanın akımı" : "Kaynağın akımı");
            _dcSource.ToolTip = Shell.Lang.T(part ? "Değeri taranan parça" : "Taranan gerilim kaynağı; öteki kaynaklar değerlerinde kalır");
            if (_dcResult != null) _dcResult.Text = string.Empty;
            _dcSource.ItemsSource = null;
            if (!part)
            {
                _dcUnit.Text = "V";
                _dcLog.IsChecked = false;
                if (_dcFrom != null) _dcFrom.Text = "0";
                if (_dcTo != null) _dcTo.Text = "5";
            }

            RefreshDcChoices();
        }

        /// <summary>The chosen part's numbers, each as its label and unit.</summary>
        private void FillDcParams()
        {
            if (_dcParam == null) return;
            string? keep = (_dcParam.SelectedItem as ComboBoxItem)?.Tag as string;
            _dcParam.Items.Clear();
            var part = _dcSource?.SelectedItem is string refDes ? W.Schematic.Parts.FirstOrDefault(p => p.RefDes == refDes) : null;
            if (part == null) return;
            foreach (var p in ParameterSweep.Sweepable(part, W.Library))
                _dcParam.Items.Add(new ComboBoxItem { Content = Shell.Lang.T(p.Label) + (DcUnitOf(p).Length > 0 ? " (" + DcUnitOf(p) + ")" : string.Empty), Tag = p.Key });
            _dcParam.SelectedItem = _dcParam.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == keep) ?? (_dcParam.Items.Count > 0 ? _dcParam.Items[0] : null);
        }

        private static string DcUnitOf(ParameterDefinition p) => p.Unit == "0-1" ? string.Empty : p.Unit;

        private ParameterDefinition? DcParamDef(out SchematicPart? part)
        {
            part = _dcSource?.SelectedItem is string refDes ? W.Schematic.Parts.FirstOrDefault(p => p.RefDes == refDes) : null;
            string? key = (_dcParam?.SelectedItem as ComboBoxItem)?.Tag as string;
            return part == null || key == null ? null : ParameterSweep.Sweepable(part, W.Library).FirstOrDefault(p => p.Key == key);
        }

        /// <summary>A range around the part's value: a decade either side of it, or a 0 … 1 travel end to end.</summary>
        private void PresetDcRange()
        {
            var def = DcParamDef(out var part);
            if (def == null || part == null || _dcFrom == null || _dcTo == null || _dcUnit == null || _dcLog == null) return;
            string unit = DcUnitOf(def);
            _dcUnit.Text = unit;
            if (def.Unit == "0-1")
            {
                _dcFrom.Text = "0";
                _dcTo.Text = "1";
                _dcLog.IsChecked = false;
                return;
            }

            var values = W.Library.ResolveParameters(W.Library.Find(part.PartId)!, part.PresetId != null ? W.Library.FindPreset(part.PresetId) : null, part.Parameters);
            if (!values.TryGetValue(def.Key, out var text) || !SiValue.TryParse(text, out double v)) return;
            if (v > 0)
            {
                _dcFrom.Text = SiValue.Format(v / 10, string.Empty);
                _dcTo.Text = SiValue.Format(v * 10, string.Empty);
                _dcLog.IsChecked = true;
            }
            else
            {
                _dcFrom.Text = "0";
                _dcTo.Text = "1";
                _dcLog.IsChecked = false;
            }
        }

        private void RunDc()
        {
            if (DcByPart)
            {
                RunPartSweep();
                return;
            }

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
                _dcPlot.XLabel = Shell.Lang.T("kaynak (V)");
                _dcPlot.XTickLabel = null;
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

        private void RunPartSweep()
        {
            if (_dcNets == null || _dcResult == null || _dcPlot == null || _dcFrom == null || _dcTo == null || _dcPoints == null) return;
            var def = DcParamDef(out var part);
            if (def == null || part == null)
            {
                _dcResult.Text = Shell.Lang.T("Önce bir parça ve değerini seçin.");
                return;
            }

            string unit = DcUnitOf(def);
            bool decades = _dcLog?.IsChecked == true;
            if (!Theme.NumberCheck.TryTake(_dcFrom, out double from, unit, -1e12, 1e12, positive: decades)) return;
            if (!Theme.NumberCheck.TryTake(_dcTo, out double to, unit, -1e12, 1e12, positive: decades)) return;
            if (!Theme.NumberCheck.TryTake(_dcPoints, out double count, string.Empty, 2, 2001, whole: true)) return;
            if (from == to)
            {
                _dcResult.Text = Shell.Lang.T("Taramanın iki ucu farklı olmalı.");
                return;
            }

            var nets = _dcNets.SelectedItems.Cast<string>().ToList();
            try
            {
                var sweep = ParameterSweep.Run(W.Schematic, W.Library, part.RefDes, def.Key, from, to, (int)count, decades, nets);
                var x = decades ? sweep.Values.Select(Math.Log10).ToArray() : sweep.Values;
                _dcPlot.Series.Clear();
                int k = 0;
                foreach (var n in nets.Where(sweep.Nets.ContainsKey))
                    _dcPlot.Series.Add(new PlotSeries { Name = n, Unit = "V", X = x, Y = sweep.Nets[n], Color = LinePlot.Palette[k++ % LinePlot.Palette.Length] });
                if (_dcCurrent?.IsChecked == true && sweep.PartCurrent.Any(double.IsFinite))
                    _dcPlot.Series.Add(new PlotSeries { Name = $"{part.RefDes} akımı", Unit = "A", X = x, Y = sweep.PartCurrent.Select(Math.Abs).ToArray(), Color = LinePlot.Palette[k % LinePlot.Palette.Length], Dashed = true });
                _dcPlot.XLabel = part.RefDes + " " + Shell.Lang.T(def.Label) + (unit.Length > 0 ? " (" + unit + ")" : string.Empty);
                _dcPlot.XTickLabel = decades ? v => SiValue.Format(Math.Pow(10, v), unit) : v => SiValue.Format(v, unit);
                _dcPlot.View = null;
                _dcPlot.Refresh();
                var lines = new List<string> { $"{part.RefDes} {Shell.Lang.T(def.Label)}: {SiValue.Format(from, unit)} → {SiValue.Format(to, unit)}, {sweep.Values.Length} {Shell.Lang.T("adım")}" };
                foreach (var n in nets.Where(sweep.Nets.ContainsKey).Take(4)) lines.Add($"{n}: {SiValue.Format(sweep.Nets[n][0], "V")} → {SiValue.Format(sweep.Nets[n][^1], "V")}");
                if (sweep.PartCurrent.Length > 0 && double.IsFinite(sweep.PartCurrent[0]))
                    lines.Add($"I: {SiValue.Format(Math.Abs(sweep.PartCurrent[0]), "A")} → {SiValue.Format(Math.Abs(sweep.PartCurrent[^1]), "A")}");
                if (sweep.Failed > 0) lines.Add(Shell.Lang.T($"{sweep.Failed} adımda çalışma noktası bulunamadı"));
                _dcResult.Text = string.Join("\n", lines);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                _dcResult.Text = Shell.Lang.T("Hesaplanamadı: ") + ex.Message;
            }
        }
    }
}
