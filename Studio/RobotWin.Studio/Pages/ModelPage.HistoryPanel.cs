using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [ui-cad-gecmis] The parts' feature histories as a tree in a panel of their own (it was in the selected part's
    /// properties only): each part with features, its base, then its features in order, each with its box to suppress it,
    /// a mark when it failed; a click picks the part and opens the feature in the properties. Between the rows lies the
    /// rollback bar: a click on a gap rolls the part back to there (the features after it wait, kept, not applied), its
    /// end rolls it forward again.
    /// </summary>
    public partial class ModelPage
    {
        private readonly StackPanel _historyRows = new StackPanel { Margin = new Thickness(6, 4, 6, 8) };
        private DockPanel? _historyPane;

        /// <summary>The panel itself, made once (a dock item of its own).</summary>
        private FrameworkElement HistoryPane()
        {
            if (_historyPane != null) return _historyPane;
            _historyPane = new DockPanel();
            _historyPane.Children.Add(new ScrollViewer { Content = _historyRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return _historyPane;
        }

        private void BuildHistoryPanel()
        {
            _historyRows.Children.Clear();
            var parts = _ed.Doc.Objects.Where(o => o.Features is { Count: > 0 }).ToList();
            if (parts.Count == 0)
            {
                var none = new TextBlock { Text = Shell.Lang.T("Özellik geçmişi yok"), Margin = new Thickness(8, 6, 8, 6) };
                none.SetResourceReference(StyleProperty, "Text.Caption");
                _historyRows.Children.Add(none);
                return;
            }

            foreach (var o in parts) HistoryOf(o);
        }

        private void HistoryOf(ModelObject o)
        {
            var list = o.Features!;
            int applied = o.RollbackAt is int r ? Math.Clamp(r, 0, list.Count) : list.Count;
            bool picked = _ed.Selected.Contains(o.Id);
            var head = new TextBlock { Text = o.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 8, 4, 2), TextTrimming = TextTrimming.CharacterEllipsis, Cursor = Cursors.Hand };
            head.SetResourceReference(TextBlock.ForegroundProperty, picked ? "B.Text" : "B.TextSecondary");
            Shell.Lang.SetKeep(head, true);
            head.MouseLeftButtonUp += (_, _) => _ed.Select(o.Id);
            _historyRows.Children.Add(head);
            var baseRow = new TextBlock { Text = "◆ " + Shell.Lang.T(o.Primitive != null ? PrimitiveSchema.Name(o.Primitive.Kind) : "Düzenlenebilir ağ"), Margin = new Thickness(14, 0, 4, 0), ToolTip = Shell.Lang.T("Taban") };
            baseRow.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            _historyRows.Children.Add(baseRow);
            var notes = o.FeatureNotes;
            for (int i = 0; i <= list.Count; i++)
            {
                _historyRows.Children.Add(RollbackGap(o, i, applied));
                if (i == list.Count) break;
                int index = i;
                var f = list[i];
                bool waiting = i >= applied;
                string? note = i < notes.Count ? notes[i] : null;
                var row = new DockPanel { Margin = new Thickness(14, 0, 4, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                var on = new CheckBox { IsChecked = !f.Suppressed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = Shell.Lang.T("Etkin") };
                on.Click += (_, _) => _ed.Do(f.Suppressed ? "Özellik etkinleştirildi" : "Özellik bastırıldı", () => f.Suppressed = on.IsChecked != true);
                DockPanel.SetDock(on, Dock.Left);
                row.Children.Add(on);
                var name = new TextBlock { Text = (index + 1) + ". " + Shell.Lang.T(f.Name), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                if (f.Suppressed || waiting)
                {
                    name.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
                    if (f.Suppressed) name.TextDecorations = TextDecorations.Strikethrough;
                }
                else if (note != null)
                {
                    name.Text = "⚠ " + name.Text;
                    name.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
                    name.ToolTip = Shell.Lang.T(note);
                }
                else name.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");

                if (_openFeature == (o.Id, index)) name.FontWeight = FontWeights.SemiBold;
                row.Children.Add(name);
                row.MouseEnter += (_, _) => row.SetResourceReference(Panel.BackgroundProperty, "B.Hover");
                row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
                row.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.OriginalSource is DependencyObject d && IsIn(d, on)) return;
                    _openFeature = (o.Id, index);   // the part picked, the feature open in its properties' history
                    _propsTab = "history";
                    _ed.Select(o.Id);
                    BuildProperties();
                    BuildHistoryPanel();
                };
                _historyRows.Children.Add(row);
            }
        }

        private static bool IsIn(DependencyObject d, DependencyObject container)
        {
            for (var x = d; x != null; x = VisualTreeHelper.GetParent(x))
                if (ReferenceEquals(x, container)) return true;
            return false;
        }

        /// <summary>
        /// The gap before feature <paramref name="at"/> (or after the last): the rollback bar where the part stands, a thin
        /// line elsewhere that takes it there when clicked.
        /// </summary>
        private FrameworkElement RollbackGap(ModelObject o, int at, int applied)
        {
            bool here = at == applied;
            var gap = new Border { Height = here ? 8 : 6, Margin = new Thickness(14, 0, 4, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var line = new Border { Height = here ? 3 : 1, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(1.5), Opacity = here ? 1 : 0 };
            line.SetResourceReference(Border.BackgroundProperty, here ? "B.Accent" : "B.BorderStrong");
            gap.Child = line;
            gap.ToolTip = Shell.Lang.T(here ? "Geri sarma çubuğu" : at == (o.Features?.Count ?? 0) ? "Sona al" : "Buraya geri sar");
            gap.MouseEnter += (_, _) => { if (!here) line.Opacity = 1; };
            gap.MouseLeave += (_, _) => { if (!here) line.Opacity = 0; };
            gap.MouseLeftButtonUp += (_, _) =>
            {
                if (here) return;
                int count = o.Features?.Count ?? 0;
                _ed.Do(at >= count ? "Geçmiş sona alındı" : "Geçmiş geri sarıldı", () => o.RollbackAt = at >= count ? null : at, ModelChange.All);
            };
            return gap;
        }

        /// <summary>
        /// [ui-cad-gecmis] --snapshot --page model --fault history-panel: the history demo's block rolled back before its
        /// second feature; how many features it holds, how many are applied and whether its shape changed.
        /// </summary>
        private void HistoryPanelSnapshot()
        {
            var block = _ed.Doc.Objects.FirstOrDefault(o => o.Features is { Count: > 1 });
            if (block == null) return;
            int whole = block.LocalMesh().Faces.Count;
            _ed.Do("Geçmiş geri sarıldı", () => block.RollbackAt = 1, ModelChange.All);
            int rolled = block.LocalMesh().Faces.Count;
            BuildHistoryPanel();
            _dock?.SetVisible("history", true);
            if (App.SnapshotPath != null)
                System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"),
                    $"features {block.Features!.Count}, applied {block.FeatureNotes.Count}, faces {whole} -> {rolled}, rows {_historyRows.Children.Count}");
        }
    }
}
