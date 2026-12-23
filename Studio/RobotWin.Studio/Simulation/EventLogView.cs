using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [u8] The run's event list as one view for the world and the circuit: each line with a dot in its kind's colour
    /// (failure, warning, the rest) and a failure's text in bold; above it, toggles that show or hide each kind with its
    /// count (as an IDE's error list), a toggle that groups the lines by their source, and a search over the source and the
    /// text. A failure's line selects the object it hit. In a narrow panel the source stands above the message, which then has the
    /// panel's width. The list stays the dock's own element, so it moves with its panel.
    /// </summary>
    public static class EventLogView
    {
        /// <summary>Narrower than this the clock and the source take a line of their own (a 300 px panel left the message 80).</summary>
        internal const double Narrow = 460;

        private const string Presentation = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

        private static readonly string TemplateXaml = $@"
<ControlTemplate TargetType=""ListBox"" {Presentation}>
  <DockPanel Background=""{{TemplateBinding Background}}"">
    <Border x:Name=""PART_Bar"" DockPanel.Dock=""Top"" Padding=""0,0,0,6""/>
    <ScrollViewer x:Name=""PART_Scroll"" Focusable=""False"" CanContentScroll=""True"" HorizontalScrollBarVisibility=""Disabled"" VerticalScrollBarVisibility=""Auto"">
      <ItemsPresenter/>
    </ScrollViewer>
  </DockPanel>
</ControlTemplate>";

        private static string ItemXaml(bool narrow) => $@"
<DataTemplate {Presentation}>
  <Grid>
    <Grid.ColumnDefinitions>
      <ColumnDefinition Width=""14""/>
      <ColumnDefinition Width=""Auto""/>
      <ColumnDefinition Width=""Auto""/>
      <ColumnDefinition Width=""*""/>
    </Grid.ColumnDefinitions>
    <Grid.RowDefinitions>
      <RowDefinition Height=""Auto""/>
      <RowDefinition Height=""Auto""/>
    </Grid.RowDefinitions>
    <Ellipse x:Name=""Dot"" Width=""6"" Height=""6"" VerticalAlignment=""Top"" Margin=""0,6,0,0"" HorizontalAlignment=""Left"" Fill=""{{DynamicResource B.TextMuted}}""/>
    <TextBlock Grid.Column=""1"" Text=""{{Binding ClockText, Mode=OneWay}}"" MinWidth=""72"" Margin=""0,0,10,0"" FontFamily=""{{DynamicResource F.Mono}}"" FontSize=""12"" Foreground=""{{DynamicResource B.TextMuted}}""/>
    <TextBlock Grid.Column=""2"" Text=""{{Binding Device, Mode=OneWay}}"" Margin=""0,0,10,0"" FontSize=""12"" Foreground=""{{DynamicResource B.TextSecondary}}""/>
    <TextBlock x:Name=""Msg"" {(narrow ? @"Grid.Row=""1"" Grid.Column=""1"" Grid.ColumnSpan=""3""" : @"Grid.Column=""3""")} Text=""{{Binding Message, Mode=OneWay}}"" FontSize=""12"" TextWrapping=""Wrap"" Foreground=""{{DynamicResource B.Text}}""/>
  </Grid>
  <DataTemplate.Triggers>
    <DataTrigger Binding=""{{Binding KindKey}}"" Value=""failure"">
      <Setter TargetName=""Dot"" Property=""Fill"" Value=""{{DynamicResource B.Danger}}""/>
      <Setter TargetName=""Msg"" Property=""FontWeight"" Value=""SemiBold""/>
    </DataTrigger>
    <DataTrigger Binding=""{{Binding KindKey}}"" Value=""warning"">
      <Setter TargetName=""Dot"" Property=""Fill"" Value=""{{DynamicResource B.Warning}}""/>
    </DataTrigger>
  </DataTemplate.Triggers>
</DataTemplate>";

        private static readonly string GroupXaml = $@"
<DataTemplate {Presentation}>
  <TextBlock Margin=""0,8,0,2"" FontSize=""12"">
    <Run Text=""{{Binding Name, Mode=OneWay}}"" FontWeight=""SemiBold"" Foreground=""{{DynamicResource B.Text}}""/>
    <Run Text=""  ""/>
    <Run Text=""{{Binding ItemCount, Mode=OneWay}}"" Foreground=""{{DynamicResource B.TextMuted}}""/>
  </TextBlock>
</DataTemplate>";

        /// <summary>Shows <paramref name="log"/> in <paramref name="list"/>; <paramref name="select"/> selects a failure's object.</summary>
        public static void Bind(ListBox list, ObservableCollection<SimLogEntry> log, Action<string>? select = null)
        {
            var view = new ListCollectionView(log);
            bool showFailure = true, showWarning = true, showInfo = true;
            string search = string.Empty;
            view.Filter = o =>
            {
                if (o is not SimLogEntry e) return false;
                bool kind = e.KindKey switch { "failure" => showFailure, "warning" => showWarning, _ => showInfo };
                if (!kind) return false;
                return search.Length == 0
                    || e.Device.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0
                    || e.Message.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0;
            };
            list.Template = (ControlTemplate)XamlReader.Parse(TemplateXaml);
            DataTemplate wide = (DataTemplate)XamlReader.Parse(ItemXaml(false)), narrow = (DataTemplate)XamlReader.Parse(ItemXaml(true));
            list.ItemTemplate = wide;
            list.SizeChanged += (_, _) =>
            {
                var fits = list.ActualWidth < Narrow ? narrow : wide;
                if (!ReferenceEquals(list.ItemTemplate, fits)) list.ItemTemplate = fits;
            };
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(list, true);
            list.ItemsSource = view;

            // the bar: a toggle per kind with its count, the grouping, the search
            var bar = new Grid();
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 158 });   // the search takes what is left, less in a narrow panel
            var toggles = new StackPanel { Orientation = Orientation.Horizontal };
            bar.Children.Add(toggles);
            ToggleButton Kind(string brush, string tip, Action<bool> set)
            {
                var count = new TextBlock { Text = "0", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                var dot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, brush);
                var t = new ToggleButton
                {
                    IsChecked = true,
                    Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, count } },
                    ToolTip = Shell.Lang.T(tip),
                    Tag = count
                };
                t.SetResourceReference(FrameworkElement.StyleProperty, "Chip");
                t.Click += (_, _) =>
                {
                    set(t.IsChecked == true);
                    view.Refresh();
                };
                toggles.Children.Add(t);
                return t;
            }

            var failures = Kind("B.Danger", "Arızalar: göster ya da gizle", v => showFailure = v);
            var warnings = Kind("B.Warning", "Uyarılar: göster ya da gizle", v => showWarning = v);
            var infos = Kind("B.TextMuted", "Bilgi ve durum değişiklikleri: göster ya da gizle", v => showInfo = v);
            var group = new ToggleButton { Content = Icon("I.Layers"), ToolTip = Shell.Lang.T("Kaynağa göre grupla"), Margin = new Thickness(8, 0, 2, 0) };
            group.SetResourceReference(FrameworkElement.StyleProperty, "Chip");
            group.Click += (_, _) =>
            {
                view.GroupDescriptions.Clear();
                list.GroupStyle.Clear();
                if (group.IsChecked == true)
                {
                    list.GroupStyle.Add(new GroupStyle { HeaderTemplate = (DataTemplate)XamlReader.Parse(GroupXaml) });
                    view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SimLogEntry.Device)));
                }
            };
            toggles.Children.Add(group);
            var find = new TextBox { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = Shell.Lang.T("Kaynakta ya da iletide ara") };
            find.TextChanged += (_, _) =>
            {
                search = find.Text.Trim();
                view.Refresh();
            };
            toggles.Children.Add(new ContentControl { Content = Icon("I.Search"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 });
            Grid.SetColumn(find, 1);
            bar.Children.Add(find);

            int nFailure = 0, nWarning = 0, nInfo = 0;
            bool following = false;

            void Show()
            {
                ((TextBlock)failures.Tag).Text = nFailure.ToString(CultureInfo.CurrentCulture);
                ((TextBlock)warnings.Tag).Text = nWarning.ToString(CultureInfo.CurrentCulture);
                ((TextBlock)infos.Tag).Text = nInfo.ToString(CultureInfo.CurrentCulture);
            }

            void Count(SimLogEntry e, int d)
            {
                if (e.KindKey == "failure") nFailure += d;
                else if (e.KindKey == "warning") nWarning += d;
                else nInfo += d;
            }

            void Recount()
            {
                nFailure = nWarning = nInfo = 0;
                foreach (var e in log) Count(e, 1);
                Show();
            }

            log.CollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null)
                {
                    // the list follows the newest line while it shows the end; scrolled up to read, it stays where it is
                    bool atEnd = list.Template?.FindName("PART_Scroll", list) is not ScrollViewer sv || sv.VerticalOffset >= sv.ScrollableHeight - 0.5;
                    foreach (SimLogEntry x in e.NewItems) Count(x, 1);
                    Show();
                    if (atEnd) FollowEnd();
                }
                else Recount();
            };

            void FollowEnd()
            {
                if (following) return;
                following = true;
                list.Dispatcher.BeginInvoke(new Action(() =>
                {
                    following = false;
                    if (view.Count > 0) list.ScrollIntoView(view.GetItemAt(view.Count - 1));
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
            Recount();

            void Place()
            {
                if (list.Template.FindName("PART_Bar", list) is Border host && host.Child != bar)
                {
                    if (bar.Parent is Border old) old.Child = null;
                    host.Child = bar;
                }
            }

            list.Loaded += (_, _) =>
            {
                list.ApplyTemplate();
                Place();
            };
            list.ApplyTemplate();
            Place();
            if (select != null)
            {
                list.SelectionChanged += (_, _) =>
                {
                    if (list.SelectedItem is SimLogEntry { ObjectId.Length: > 0 } e) select(e.ObjectId);
                };
            }
        }

        private static FrameworkElement Icon(string key)
        {
            var icon = new Theme.Icon { Size = 14 };
            icon.SetResourceReference(Theme.Icon.DataProperty, key);
            icon.SetResourceReference(Theme.Icon.ForegroundProperty, "B.TextSecondary");
            return icon;
        }
    }
}
