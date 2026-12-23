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
        // ================================================================ fault diagnosis

        private void OnAnalyze(object sender, RoutedEventArgs e) => RunDiagnosis();

        private void MarkDiagnosisDirty()
        {
            if (DockShowing(2)) RunDiagnosis();
            else DiagHeader.Text = "Arıza tespiti •";
        }

        public void RunDiagnosis()
        {
            List<Diagnosis> list;
            try
            {
                list = W.Simulation.Diagnose();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is KeyNotFoundException)
            {
                DiagSummary.Text = "Analiz yapılamadı: " + Lang.Of(ex);
                return;
            }

            DiagList.Children.Clear();
            int errors = list.Count(d => d.Severity == DiagnosisSeverity.Error), warnings = list.Count(d => d.Severity == DiagnosisSeverity.Warning);
            DiagHeader.Text = errors + warnings > 0 ? $"Arıza tespiti ({errors + warnings})" : "Arıza tespiti";
            DiagSummary.Text = list.Count == 0
                ? (W.Simulation.IsActive ? "Sorun bulunmadı: tüm parçalar sınırları içinde." : "Yapısal sorun bulunmadı. Değer sınırlarını görmek için simülasyonu çalıştırın.")
                : $"{errors} hata · {warnings} uyarı · {list.Count - errors - warnings} bilgi" + (W.Simulation.IsActive ? $" · t = {SiValue.Shown(W.Simulation.Time, "s")}" : " · statik analiz");
            foreach (var d in list) DiagList.Children.Add(DiagnosisCard(d));
        }

        private UIElement DiagnosisCard(Diagnosis d)
        {
            var brush = (Brush)FindResource(d.Severity == DiagnosisSeverity.Error ? "B.Danger" : d.Severity == DiagnosisSeverity.Warning ? "B.Warning" : "B.TextMuted");
            var card = new Shell.ActivatableBorder
            {
                BorderBrush = (Brush)FindResource("B.Border"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(4, 8, 4, 10),
                Background = Brushes.Transparent,
                Cursor = d.Parts.Count > 0 ? Cursors.Hand : Cursors.Arrow,
                ToolTip = d.Parts.Count > 0 ? "Tıkla: şemada göster" : null
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = brush, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) });
            var text = new StackPanel();
            Grid.SetColumn(text, 1);
            text.Children.Add(new TextBlock { Text = d.Title, Foreground = (Brush)FindResource("B.Text"), FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = d.Detail, Style = (Style)FindResource("Text.Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Foreground = (Brush)FindResource("B.TextSecondary") });
            if (!string.IsNullOrEmpty(d.Suggestion))
            {
                var tip = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), FontSize = 12 };
                tip.Inlines.Add(new System.Windows.Documents.Run("Öneri: ") { Foreground = (Brush)FindResource("B.AccentText") });
                tip.Inlines.Add(new System.Windows.Documents.Run(d.Suggestion) { Foreground = (Brush)FindResource("B.TextSecondary") });
                text.Children.Add(tip);
            }

            grid.Children.Add(text);
            if (d.MarginPercent is double margin && !double.IsNaN(margin))
            {
                var badge = new TextBlock
                {
                    Text = "marj " + (margin > -1000 ? margin.ToString("+0;-0", CultureInfo.InvariantCulture) + " %" : "≪ 0"),
                    FontFamily = (FontFamily)FindResource("F.Mono"),
                    FontSize = 12,
                    Foreground = brush,
                    Margin = new Thickness(10, 2, 0, 0)
                };
                Grid.SetColumn(badge, 2);
                grid.Children.Add(badge);
            }

            card.Child = grid;
            if (d.Parts.Count == 0) card.Focusable = false;
            card.Activate = () =>
            {
                if (d.Parts.Count == 0) return;
                if (W.Simulation.IsActive && W.Simulation.Compiled != null)
                {
                    // [path] while it runs: the way the part's current goes round, its parts and nets lit
                    var (parts, nets) = CurrentPath.Trace(W.Schematic.BuildNetlist(W.Library), d.Parts[0], r => W.Simulation.MainDevice(r) is { } dev ? SimulationSession.DeviceCurrent(dev) : double.NaN, IsSupply);
                    foreach (var p in d.Parts) parts.Add(p);
                    Canvas.HighlightPath(parts, nets);
                }
                else Canvas.HighlightParts(d.Parts);
            };
            card.MouseEnter += (_, _) => card.Background = (Brush)FindResource("B.Hover");
            card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
            return card;
        }
    }
}
