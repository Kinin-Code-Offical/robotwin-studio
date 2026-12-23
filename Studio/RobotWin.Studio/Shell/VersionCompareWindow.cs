using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [d16-9] Two versions of a project or a world side by side: first what changed in the project's own words (parts
    /// added or removed, a value, a net's pins, a board's code; in a world its objects and cables), then a project's two
    /// schematics drawn with what changed marked (Shell/SchematicCompareView.cs) and, in a second tab, the
    /// stable text (each file inside it by name, its JSON indented, the save time left out) in two columns, the old on the
    /// left, a changed line beside its old one, the unchanged stretches folded to three lines round each change. The same
    /// text git shows with the textconv driver, so a comparison here and one in git read alike.
    /// </summary>
    internal sealed class VersionCompareWindow : Window
    {
        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        private static string T(string s) => Lang.T(s);

        /// <summary>A part's kind by its name in the library ("TT Redüktörlü Motor 1:48") where the difference has its id.</summary>
        private static string Named(string detail)
        {
            var library = Workspace.Current.Library;
            string? Name(string id) => (library.FindPreset(id)?.Name ?? library.Find(id)?.Name) is { } name ? Lang.T(name) : null;
            return string.Join("; ", detail.Split("; ").Select(one =>
            {
                var names = one.Split(" → ").Select(Name).ToList();
                return names.Contains(null) ? one : string.Join(" → ", names);
            }));
        }

        private static readonly Dictionary<string, string> Kinds = new Dictionary<string, string>
        {
            ["part_added"] = "Parça eklendi", ["part_removed"] = "Parça çıkarıldı", ["part_changed"] = "Parça değişti",
            ["net_added"] = "Hat eklendi", ["net_removed"] = "Hat silindi", ["net_changed"] = "Hat değişti",
            ["firmware_added"] = "Kod eklendi", ["firmware_removed"] = "Kod çıkarıldı", ["firmware_changed"] = "Kod değişti",
            ["object_added"] = "Nesne eklendi", ["object_removed"] = "Nesne silindi", ["object_changed"] = "Nesne değişti",
            ["cable_added"] = "Kablo eklendi", ["cable_removed"] = "Kablo çıkarıldı", ["title_changed"] = "Başlık değişti", ["entry_changed"] = "Dosya değişti",
        };

        public VersionCompareWindow(Window? owner, string oldPath, string newPath, string oldLabel, string newLabel)
        {
            Owner = owner;
            Title = T("Sürüm karşılaştırması");
            Width = 1100;
            Height = 760;
            MinWidth = 640;
            MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowPlace.Keep(this, "version-compare");
            ShowInTaskbar = false;
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(BackgroundProperty, "B.Surface");
            SetResourceReference(ForegroundProperty, "B.Text");

            List<ProjectChange> changes;
            List<DiffRow> rows;
            (Schematic Old, Schematic New)? drawn = null;
            string? problem = null;
            try
            {
                changes = ProjectDiff.Compare(oldPath, newPath, Workspace.Current.Library);
                rows = TextDiff.SideBySide(ProjectText.Canonical(oldPath), ProjectText.Canonical(newPath));
                if (oldPath.EndsWith(RobotWinFormats.ProjectExtension, StringComparison.OrdinalIgnoreCase))
                {
                    var (was, now) = (ProjectPackage.Load(oldPath).Schematic, ProjectPackage.Load(newPath).Schematic);
                    if (was.Parts.Count + now.Parts.Count > 0) drawn = (was, now);
                }
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                changes = new List<ProjectChange>();
                rows = new List<DiffRow>();
                problem = Lang.Of(ex);
            }

            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 14) };
            root.SetResourceReference(Panel.BackgroundProperty, "B.Surface");
            var (removed, added) = TextDiff.Count(rows);
            var head = new StackPanel();
            head.Children.Add(new TextBlock { Text = T("Sürüm karşılaştırması"), Style = R<Style>("Text.Title"), FontSize = TypeScale.Heading });
            head.Children.Add(new TextBlock
            {
                Text = problem ?? string.Format(Lang.Culture, T("{0} → {1} · {2} değişiklik · −{3} / +{4} satır"), oldLabel, newLabel, changes.Count, removed, added),
                Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 4, 0, 10), TextWrapping = TextWrapping.Wrap
            });
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var close = new Button { Content = T("Kapat"), MinWidth = 96, IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            close.Click += (_, _) => Close();
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);

            // what changed, in the project's words
            var summary = new StackPanel();
            if (changes.Count == 0 && problem == null)
                summary.Children.Add(new TextBlock { Text = T(rows.Count == 0 ? "İki sürüm aynı." : "Projenin parçalarında, hatlarında ve kodunda değişiklik yok; metindeki farklar aşağıda."), Style = R<Style>("Text.Caption") });
            foreach (var c in changes)
            {
                var line = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
                var kind = new TextBlock { Text = T(Kinds.TryGetValue(c.Kind, out var k) ? k : c.Kind), Width = 130, FontWeight = FontWeights.SemiBold, FontSize = 12 };
                kind.SetResourceReference(TextBlock.ForegroundProperty, c.Kind.EndsWith("_added", StringComparison.Ordinal) ? "B.Success" : c.Kind.EndsWith("_removed", StringComparison.Ordinal) ? "B.Danger" : "B.Warning");
                line.Children.Add(kind);
                string subject = c.Kind == "entry_changed" && Entries.TryGetValue(c.Subject, out var e) ? T(e) : Lang.Name(c.Subject);
                line.Children.Add(new TextBlock { Text = subject + (c.Detail.Length > 0 ? " · " + Named(Lang.Event(c.Turkish, c.Detail, packed: false)) : string.Empty), FontSize = 12, TextWrapping = TextWrapping.Wrap });
                summary.Children.Add(line);
            }

            var summaryBox = new ScrollViewer { Content = summary, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(summaryBox, Dock.Top);
            root.Children.Add(summaryBox);

            var (columns, list) = SideBySide(rows, oldLabel, newLabel);
            DockPanel.SetDock(columns, Dock.Top);
            if (drawn is { } both)
            {
                columns.Margin = new Thickness(0, 8, 0, 4);
                var text = new DockPanel();
                text.Children.Add(columns);
                text.Children.Add(list);
                Tabs = new TabControl();
                Tabs.Items.Add(new TabItem { Header = T("Şema"), Content = Drawing = new SchematicCompareView(both.Old, both.New, oldLabel, newLabel) });
                Tabs.Items.Add(new TabItem { Header = T("Metin"), Content = text });
                root.Children.Add(Tabs);
            }
            else
            {
                root.Children.Add(columns);
                root.Children.Add(list);
            }

            Content = root;
        }

        /// <summary>The project's files that have no words of their own, as the interface names them.</summary>
        private static readonly Dictionary<string, string> Entries = new Dictionary<string, string>
        {
            ["pcb"] = "PCB", ["harnesses"] = "Demetler", ["assembly"] = "Montaj", ["montaj"] = "Montaj", ["library"] = "Kütüphane", ["settings"] = "Ayarlar",
        };

        internal TabControl? Tabs { get; }

        internal SchematicCompareView? Drawing { get; }

        /// <summary>Two texts in two columns: the heads (what is on the left, what on the right) and the rows.</summary>
        internal static (FrameworkElement Heads, FrameworkElement Rows) SideBySide(List<DiffRow> rows, string oldLabel, string newLabel)
        {
            var columns = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new TextBlock { Text = oldLabel, FontWeight = FontWeights.SemiBold, FontSize = 12 };
            var right = new TextBlock { Text = newLabel, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(right, 1);
            columns.Children.Add(left);
            columns.Children.Add(right);
            var list = new ListBox { BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            list.SetResourceReference(BorderBrushProperty, "B.Border");
            VirtualizingPanel.SetIsVirtualizing(list, true);
            var tight = new Style(typeof(ListBoxItem), list.TryFindResource(typeof(ListBoxItem)) as Style);   // one text line a row
            tight.Setters.Add(new Setter(PaddingProperty, new Thickness(4, 0, 4, 0)));
            tight.Setters.Add(new Setter(MinHeightProperty, 0.0));
            list.ItemContainerStyle = tight;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            foreach (var r in rows) list.Items.Add(Row(r));
            return (columns, list);
        }

        private static FrameworkElement Row(DiffRow r)
        {
            var mono = R<FontFamily>("F.Mono");
            if (r.Kind == DiffKind.Skipped)
            {
                var gap = new TextBlock { Text = string.Format(Lang.Culture, T("⋯ {0} satır aynı"), r.LeftLine), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
                gap.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
                return gap;
            }

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition());
            TextBlock Cell(string? text, int line, string brush, int col)
            {
                var t = new TextBlock
                {
                    Text = text == null ? string.Empty : line.ToString(Lang.Culture).PadLeft(5) + "  " + text,
                    FontFamily = mono, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(col == 0 ? 0 : 8, 0, 0, 0), ToolTip = text
                };
                t.SetResourceReference(TextBlock.ForegroundProperty, brush);
                Grid.SetColumn(t, col);
                g.Children.Add(t);
                return t;
            }

            string l = r.Kind == DiffKind.Same ? "B.TextSecondary" : r.Kind == DiffKind.Added ? "B.TextMuted" : "B.Danger";
            string rt = r.Kind == DiffKind.Same ? "B.TextSecondary" : r.Kind == DiffKind.Removed ? "B.TextMuted" : "B.Success";
            Cell(r.Left, r.LeftLine, l, 0);
            Cell(r.Right, r.RightLine, rt, 1);
            return g;
        }
    }
}
