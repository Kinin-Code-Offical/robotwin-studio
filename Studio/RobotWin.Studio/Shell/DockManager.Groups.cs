using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [sekme-grubu] The bottom tabs in groups (measuring, analysis, the run): the strip holds the groups' names, and once the
    /// bottom is open the picked group's tabs beside them. A group opens on the tab last picked in it. A tab with something
    /// new while it is not on screen shows a dot, and so does its group.
    /// </summary>
    public sealed partial class DockManager
    {
        private readonly List<(string Name, RadioButton Chip, Ellipse Dot)> _groups = new List<(string, RadioButton, Ellipse)>();
        private readonly Dictionary<string, string> _groupTab = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> _news = new HashSet<string>(StringComparer.Ordinal);
        private Border? _groupLine;

        /// <summary>The element that stands for a bottom tab now: its own button, or its group's while that is all the strip shows.</summary>
        public FrameworkElement? ButtonOf(string key) =>
            Find(key) is not { Chip: { } chip } it ? null
            : chip.Visibility == Visibility.Visible ? chip
            : _groups.FirstOrDefault(g => g.Name == it.Group).Chip ?? (FrameworkElement)chip;

        /// <summary>Something new came to a tab: a dot until it is looked at (nothing when it is on screen).</summary>
        public void HasNews(string key)
        {
            if (IsShowing(key) || !_news.Add(key)) return;
            SyncGroups();
        }

        /// <summary>Nothing new to look at in a tab any more (a new run, a fault gone).</summary>
        public void NoNews(string key)
        {
            if (_news.Remove(key)) SyncGroups();
        }

        private DockItem? PickedTab => _items.FirstOrDefault(i => i.Place == DockPlace.Bottom && i.Chip?.IsChecked == true);

        /// <summary>A tab's button is in the strip: docked at the bottom, its group picked and open, and picked itself when it is a rare one.</summary>
        private bool InStrip(DockItem it) =>
            it.Place == DockPlace.Bottom && (it.Group == null || !_bottomHidden && !_collapsed && it.Group == PickedTab?.Group) && (!it.Rare || it.Chip?.IsChecked == true);

        private void BuildGroups()
        {
            foreach (string name in _items.Where(i => i.Group != null && i.Chip != null).Select(i => i.Group!).Distinct())
            {
                var text = new TextBlock { Text = Lang.T(name), VerticalAlignment = VerticalAlignment.Center };
                var dot = new Ellipse { Width = 5, Height = 5, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
                dot.SetResourceReference(Shape.FillProperty, "B.Accent");
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(text);
                row.Children.Add(dot);
                var chip = new RadioButton { Content = row, GroupName = _layoutKey + "-groups", Margin = new Thickness(0, 0, 2, 0) };
                chip.SetResourceReference(FrameworkElement.StyleProperty, "Chip");
                System.Windows.Automation.AutomationProperties.SetName(chip, Lang.T(name));
                chip.Click += (_, _) => OpenGroup(name);
                _tabStrip.Children.Insert(_groups.Count, chip);
                _groups.Add((name, chip, dot));
            }

            if (_groups.Count == 0) return;
            _groupLine = new Border { Width = 1, Height = 14, Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            _groupLine.SetResourceReference(Border.BackgroundProperty, "B.Border");
            _tabStrip.Children.Insert(_groups.Count, _groupLine);
        }

        private void OpenGroup(string name)
        {
            var tabs = _items.Where(i => i.Group == name && i.Place == DockPlace.Bottom && i.Chip != null).ToList();
            var tab = tabs.FirstOrDefault(i => i.Key == PickedTab?.Key)
                      ?? tabs.FirstOrDefault(i => _groupTab.TryGetValue(name, out string? key) && key == i.Key)
                      ?? tabs.FirstOrDefault(i => !i.Rare) ?? tabs.FirstOrDefault();
            if (tab == null) return;
            bool was = IsShowing(tab.Key);
            _bottomHidden = false;
            tab.Chip!.IsChecked = true;   // (its own Checked tells the page it is shown, unless it was the picked one of a folded bottom)
            Sizes();
            SyncTabs();
            if (!was) Shown?.Invoke(tab.Key);
            ScheduleSave();
        }

        private void SyncGroups()
        {
            if (_groups.Count == 0) return;
            bool open = !_bottomHidden && !_collapsed;
            var picked = PickedTab;
            if (picked?.Group is { } now)
            {
                _groupTab[now] = picked.Key;
                if (open) _news.Remove(picked.Key);
            }

            foreach (var it in _items)
                if (it.Chip != null) it.Chip.Visibility = InStrip(it) ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (name, chip, dot) in _groups)
            {
                var tabs = _items.Where(i => i.Group == name && i.Place == DockPlace.Bottom).ToList();
                chip.Visibility = tabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                chip.IsChecked = open && picked?.Group == name;
                dot.Visibility = tabs.Any(i => _news.Contains(i.Key)) ? Visibility.Visible : Visibility.Collapsed;
            }

            if (_groupLine != null) _groupLine.Visibility = open && picked?.Group != null ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
