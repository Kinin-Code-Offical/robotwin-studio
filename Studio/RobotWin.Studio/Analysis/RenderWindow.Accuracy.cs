using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [d3-3] The render's "Doğruluk" tab: its numerical uncertainty as a report, not lines in the log. The run's verdict
    /// in a band at the top (the worst of its checks), then each check (the time step halved, the solvers' order, a part's
    /// mesh refined, the flow's grid refined) as a row: a bar of its change against the 2 % and 10 % bounds drawn across
    /// every row, its verdict in its colour, and what to do when it is not independent.
    /// </summary>
    public partial class RenderWindow
    {
        private readonly StackPanel _accuracyReport = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };

        private void BuildAccuracyTab()
        {
            _tabs.Items.Add(new TabItem
            {
                Header = "Doğruluk",
                Content = new ScrollViewer { Content = _accuracyReport, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                ToolTip = "Sayısal belirsizlik"
            });
        }

        /// <summary>[d3-3] --render-checks: the time-step and mesh checks on for the snapshot's render.</summary>
        public void SetChecks(bool step, bool mesh)
        {
            _stepCheck.IsChecked = step;
            _meshCheck.IsChecked = mesh;
        }

        private static string VerdictWord(AccuracyVerdict v) => v switch
        {
            AccuracyVerdict.Independent => "bağımsız",
            AccuracyVerdict.Slight => "az duyarlı",
            _ => "duyarlı"
        };

        private static Brush VerdictBrush(AccuracyVerdict v) =>
            Res(v == AccuracyVerdict.Independent ? "B.Success" : v == AccuracyVerdict.Slight ? "B.Warning" : "B.Danger");

        private static string CheckName(AccuracyItem i) => i.Check switch
        {
            AccuracyCheck.TimeStep => i.Chosen ? "Zaman adımı" : "Zaman adımı (yarım adımla)",
            AccuracyCheck.StepOrder => "Çözücülerin sırası",
            AccuracyCheck.Mesh => $"Ağ: {i.Subject}",
            _ => $"Akış ızgarası: {i.Subject}"
        };

        private static string Advice(AccuracyItem i) => i.Check switch
        {
            AccuracyCheck.TimeStep or AccuracyCheck.StepOrder => "Ayarlarda Doğruluk'u bir kademe yükseltip yeniden render alın.",
            AccuracyCheck.Mesh => "Parçanın ağını inceltin; gerilme yığılan köşeleri yuvarlatmak da sonucu ağdan kurtarır.",
            _ => "Akış ızgarasını inceltin ya da render alanını cismin çevresine daraltın."
        };

        private void FillAccuracy(AnalysisResult r)
        {
            _accuracyReport.Children.Clear();
            var items = AccuracyReport.Of(r);
            var overall = AccuracyReport.Overall(items);
            if (overall is not { } worst)
            {
                _accuracyReport.Children.Add(new TextBlock
                {
                    Text = Lang.T("Sayısal belirsizlik ölçülmedi"),
                    TextWrapping = TextWrapping.Wrap, Foreground = Res("B.TextSecondary")
                });
                return;
            }

            // the run's verdict
            var band = new Border
            {
                BorderBrush = VerdictBrush(worst), BorderThickness = new Thickness(4, 0, 0, 0), Background = Res("B.Raised"),
                Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 12)
            };
            string headline = worst switch
            {
                AccuracyVerdict.Independent => "Sonuçlar sayısal ayarlardan bağımsız sayılır (her denetimde değişim %2'nin altında).",
                AccuracyVerdict.Sensitive when items.Any(i => i.Verdict == AccuracyVerdict.Sensitive && !i.Settled && i.Check != AccuracyCheck.Mesh) => "Sonuçlardan biri adımla yakınsamıyor (%10'un üstünde): o büyüklüğü karar için kullanmayın.",
                AccuracyVerdict.Sensitive when items.Any(i => i.Verdict == AccuracyVerdict.Sensitive && !i.Settled) => "Sonuçlardan biri ağla yakınsamıyor (%10'un üstünde): o büyüklüğü karar için kullanmayın.",
                AccuracyVerdict.Slight => "Sonuçlar sayısal ayarlara az duyarlı (en çok %10): eğilimler güvenilir, son basamaklar değil.",
                _ => "Sonuçlardan biri sayısal ayarlara duyarlı (%10'un üstünde): o büyüklüğü karar için kullanmadan önce aşağıdaki öneriyi uygulayın."
            };
            band.Child = new TextBlock { Text = Lang.T(headline), TextWrapping = TextWrapping.Wrap, Foreground = Res("B.Text") };
            _accuracyReport.Children.Add(band);

            // each check: name, a bar against the bounds, the change and its verdict, the advice
            double scaleTop = Math.Max(0.15, items.Max(i => double.IsFinite(i.Share) ? i.Share : 0) * 1.1);
            foreach (var item in items.OrderByDescending(i => i.Verdict).ThenByDescending(i => i.Share))
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
                row.RowDefinitions.Add(new RowDefinition());
                row.RowDefinitions.Add(new RowDefinition());
                var name = new TextBlock { Text = Lang.T(CheckName(item)), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("B.Text") };
                name.ToolTip = name.Text;
                row.Children.Add(name);

                var bar = new Grid { Height = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
                double share = double.IsFinite(item.Share) ? item.Share : scaleTop;
                bar.Children.Add(new Border { Background = Res("B.Base"), BorderBrush = Res("B.Border"), BorderThickness = new Thickness(1) });
                var fill = new Rectangle { Fill = VerdictBrush(item.Verdict), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(1) };
                var marks = new List<Rectangle>();
                foreach (double bound in new[] { AccuracyReport.Fine, AccuracyReport.Coarse })
                    marks.Add(new Rectangle { Width = 1, Fill = Res("B.TextSecondary"), HorizontalAlignment = HorizontalAlignment.Left, Tag = bound });
                bar.SizeChanged += (_, e) =>
                {
                    double w = Math.Max(0, e.NewSize.Width - 2);
                    fill.Width = Math.Min(w, w * share / scaleTop);
                    foreach (var m in marks) m.Margin = new Thickness(1 + w * (double)m.Tag / scaleTop, 0, 0, 0);
                };
                bar.Children.Add(fill);
                foreach (var m in marks) bar.Children.Add(m);
                bar.ToolTip = Lang.T("İnce çizgiler %2 ve %10 sınırları");
                Grid.SetColumn(bar, 1);
                row.Children.Add(bar);

                var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                value.Inlines.Add(new System.Windows.Documents.Run(Lang.Percent(item.Share * 100, "0.#") + "  ") { Foreground = Res("B.Text"), FontFamily = (FontFamily)Application.Current.FindResource("F.Mono") });
                value.Inlines.Add(new System.Windows.Documents.Run(Lang.T(VerdictWord(item.Verdict))) { Foreground = VerdictBrush(item.Verdict), FontWeight = FontWeights.SemiBold });
                Grid.SetColumn(value, 2);
                row.Children.Add(value);

                var detail = new List<string>();
                if (item.Subject.Length > 0 && item.Check is AccuracyCheck.TimeStep or AccuracyCheck.StepOrder) detail.Add(Lang.T($"en çok değişen: {item.Subject}"));
                if (double.IsFinite(item.PositionM) && item.PositionM > 0)
                    detail.Add(Lang.T($"konum farkı {item.PositionM * 1000:0.###} mm") + (item.PositionObject != null ? " (" + item.PositionObject + ")" : string.Empty));
                if (item.Chosen && !item.Settled) detail.Add(Lang.T(item.Check == AccuracyCheck.Mesh ? "ağla yakınsamıyor: gerilmenin yığıldığı iç köşeyi yuvarlatın" : "adımla yakınsamıyor"));
                else if (item.Verdict != AccuracyVerdict.Independent && !item.Chosen) detail.Add(Lang.T(Advice(item)));
                if (detail.Count > 0)
                {
                    var note = new TextBlock { Text = string.Join(" · ", detail), TextWrapping = TextWrapping.Wrap, Foreground = Res("B.TextSecondary"), Margin = new Thickness(0, 2, 0, 0) };
                    Grid.SetRow(note, 1);
                    Grid.SetColumnSpan(note, 3);
                    row.Children.Add(note);
                }

                _accuracyReport.Children.Add(row);
            }

        }
    }
}
