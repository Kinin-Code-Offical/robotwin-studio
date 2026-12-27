using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [gorunum-dugmeleri] What a circuit is looked at as, by one name and one sign everywhere: the bar's buttons, a part's Go to menu, the
    /// project explorer and a world's panel.
    /// </summary>
    internal static class ViewNames
    {
        public static (string Name, string Icon, string Key) Of(string page) => page switch
        {
            "schematic" => ("Şema", "I.Schematic", "Alt+1"),
            "pcb" => ("PCB", "I.Pcb", "Alt+2"),
            "code" => ("Kod", "I.Code", "Alt+3"),
            "assembly" => ("Montaj", "I.Assembly", string.Empty),
            "world" => ("Dünya", "I.World", string.Empty),
            _ => throw new ArgumentOutOfRangeException(nameof(page), page, null)
        };

        /// <summary>A part's way to where else it is: the same menu on the schematic, the board, an assembly and a world.</summary>
        public static MenuItem GoTo(IEnumerable<(string Page, Action Run)> places)
        {
            var menu = new MenuItem { Header = Lang.T("Git") };
            foreach (var (page, run) in places)
            {
                var (name, icon, _) = Of(page);
                AddTo(menu, name, icon, run);
            }

            return menu;
        }

        public static void AddTo(MenuItem menu, string name, string icon, Action run)
        {
            var item = new MenuItem { Header = Lang.T(name) };
            if (Application.Current?.TryFindResource(icon) is Geometry g) item.Icon = new Icon { Data = g, Size = 14 };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
    }

    /// <summary>
    /// [gorunum-dugmeleri] Schematic, PCB and Code at the left end of the bar of each of the three pages (and of a world with a board in it, or
    /// an assembly, which then stand first): the one that is open is pressed, a click goes to another. They were rows in the project explorer
    /// and three keys, and nothing on the page itself said that there were others.
    /// </summary>
    public sealed class ViewSwitch : Border
    {
        /// <summary>From this width of the page on there is room for the words (DIPs).</summary>
        private const double WordsFrom = 1240;

        private readonly StackPanel _row = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly List<(string Page, ToggleButton Button, TextBlock Word)> _views = new List<(string, ToggleButton, TextBlock)>();
        private MainWindow? _main;
        private FrameworkElement? _host;

        public ViewSwitch()
        {
            Child = _row;
            Padding = new Thickness(2);
            Margin = new Thickness(0, 0, 10, 0);
            VerticalAlignment = VerticalAlignment.Center;
            Visibility = Visibility.Collapsed;
            SetResourceReference(BackgroundProperty, "B.Surface");
            SetResourceReference(CornerRadiusProperty, "R.Medium");
            ToolbarLabels.SetIconsOnly(this, true);   // it has words of its own
            System.Windows.Automation.AutomationProperties.SetName(this, Lang.T("Devrenin görünümleri"));
        }

        /// <summary>The page this one stands on.</summary>
        public string Page { get; set; } = string.Empty;

        internal void Attach(MainWindow main, FrameworkElement host)
        {
            (_main, _host) = (main, host);
            host.SizeChanged += (_, _) => Refresh();
            Refresh();
        }

        /// <summary>The button of a view, when it is on screen (a guide points at it).</summary>
        internal FrameworkElement? Of(string page) => IsVisible ? _views.FirstOrDefault(v => v.Page == page).Button : null;

        /// <summary>It came up, or went away.</summary>
        internal event Action<bool>? Shown;

        internal void Refresh()
        {
            if (_main == null || _host == null) return;
            var pages = _main.ViewsInHand(Page);
            var was = Visibility;
            Visibility = pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (Visibility != was) Shown?.Invoke(pages.Count > 1);
            if (!pages.SequenceEqual(_views.Select(v => v.Page))) Build(pages);
            bool words = _host.ActualWidth >= WordsFrom;
            foreach (var (page, button, word) in _views)
            {
                button.IsChecked = page == Page || (Page == "world" && page == "assembly");
                word.Visibility = words ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void Build(IReadOnlyList<string> pages)
        {
            _row.Children.Clear();
            _views.Clear();
            foreach (string page in pages)
            {
                var (name, icon, key) = ViewNames.Of(page);
                var glyph = new Icon { Size = 15, VerticalAlignment = VerticalAlignment.Center };
                glyph.SetResourceReference(Icon.DataProperty, icon);
                var word = new TextBlock { Text = Lang.T(name), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = TypeScale.Body };
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(glyph);
                content.Children.Add(word);
                var button = new ToggleButton
                {
                    Content = content, Width = double.NaN, Height = 26, Padding = new Thickness(8, 0, 8, 0),
                    ToolTip = Lang.T(name) + (key.Length > 0 ? " (" + key + ")" : string.Empty)
                };
                button.SetResourceReference(StyleProperty, "Toggle.Tool");
                System.Windows.Automation.AutomationProperties.SetName(button, Lang.T(name));
                button.Click += (_, _) =>
                {
                    Refresh();   // pressed stays the one that is open
                    _main?.ShowView(page);
                };
                _views.Add((page, button, word));
                _row.Children.Add(button);
            }
        }
    }
}
