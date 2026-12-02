using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Branding;
using RobotWin.Studio.Pages;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using AutoPlacer = RobotTwin.CoreSim.Pcb.AutoPlacer;
using AutoRouter = RobotTwin.CoreSim.Pcb.AutoRouter;
using BoardDocument = RobotTwin.CoreSim.Pcb.BoardDocument;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        // ================================================================ window modes

        private void OnSplitMenu(object sender, RoutedEventArgs e) => ToggleSplit();

        private void ToggleSplit()
        {
            if (_second != null) CloseSplit();
            else ShowSplit(_current == "pcb" ? "schematic" : _current == "schematic" ? "pcb" : _current == "world" ? "schematic" : "world");
        }

        /// <summary>Shows a second page to the right of the current one.</summary>
        public void ShowSplit(string page)
        {
            if (page == _current || !_pages.ContainsKey(page) || _detached.ContainsKey(page)) return;
            if (_second != null) SecondHost.Content = null;
            _second = page;
            SecondHost.Content = _pages[page];
            SplitterColumn.Width = new GridLength(5);
            SecondColumn.Width = new GridLength(1, GridUnitType.Star);
            SecondColumn.MinWidth = 320;
            Splitter.Visibility = Visibility.Visible;
            SecondPane.Visibility = Visibility.Visible;
            SelectSecond(page);
            Shown(page);
            W.Status = $"Bölünmüş görünüm: {_pageNames[_current]} | {_pageNames[page]} (sağdaki sayfayı üstteki listeden değiştirin)";
        }

        private void CloseSplit()
        {
            SecondHost.Content = null;
            _second = null;
            SplitterColumn.Width = new GridLength(0);
            SecondColumn.Width = new GridLength(0);
            SecondColumn.MinWidth = 0;
            Splitter.Visibility = Visibility.Collapsed;
            SecondPane.Visibility = Visibility.Collapsed;
        }

        private void OnCloseSplit(object sender, RoutedEventArgs e) => CloseSplit();

        private bool _selectingSecond;

        private void SelectSecond(string page)
        {
            _selectingSecond = true;
            SecondPageBox.SelectedItem = SecondPageBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == page);
            _selectingSecond = false;
        }

        private void OnSwapSplit(object sender, RoutedEventArgs e) => SwapSplit();

        private void SwapSplit()
        {
            if (_second == null) return;
            string left = _current, right = _second;
            PageHost.Content = null;
            SecondHost.Content = null;
            _current = right;
            _second = left;
            PageHost.Content = _pages[right];
            SecondHost.Content = _pages[left];
            SelectSecond(left);
            UpdateNav(right);
            Shown(right);
        }

        private void OnSecondPageChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_selectingSecond || SecondPageBox.SelectedItem is not ComboBoxItem item || _second == null) return;
            string page = (string)item.Tag;
            if (page == _second) return;
            if (page == _current)
            {
                SwapSplit();
                return;
            }

            if (_detached.ContainsKey(page)) return;
            SecondHost.Content = null;
            _second = page;
            SecondHost.Content = _pages[page];
            Shown(page);
        }

        /// <summary>Moves the current page into its own window (e.g. PCB on a second monitor while the schematic stays here).</summary>
        private void OnDetach(object sender, RoutedEventArgs e) => Detach(_current);

        public void Detach(string page)
        {
            if (page == "home" || _detached.ContainsKey(page) || !_pages.ContainsKey(page)) return;
            var control = _pages[page];
            if (PageHost.Content == control) PageHost.Content = new DetachedPlaceholder(_pageNames[page], () => _detached[page].Activate(), () => _detached[page].Close());
            if (SecondHost.Content == control) CloseSplit();

            var window = new Window
            {
                Title = "RobotWin — " + _pageNames[page],
                Width = Math.Max(900, ActualWidth * 0.8),
                Height = Math.Max(600, ActualHeight * 0.8),
                Background = (Brush)FindResource("B.Canvas"),
                Icon = Icon,
                Content = control,
                Owner = null,
                ShowInTaskbar = true
            };
            window.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "B.Text");
            window.FontFamily = FontFamily;
            window.FontSize = FontSize;
            window.SourceInitialized += (_, _) => ApplyDarkTitle(window);
            window.Closed += (_, _) =>
            {
                window.Content = null;
                _detached.Remove(page);
                if (PageHost.Content is DetachedPlaceholder) Navigate(page);
                W.Status = _pageNames[page] + " ana pencereye geri döndü";
            };
            foreach (InputBinding b in InputBindings) window.InputBindings.Add(b);
            _detached[page] = window;
            window.Show();
            Shown(page);
            W.Status = _pageNames[page] + " ayrı pencerede. Pencereyi kapatınca ana pencereye döner.";
        }

        private void OnFocusMode(object sender, RoutedEventArgs e) => SetFocusMode(!_focusMode);

        private void OnRailButton(object sender, RoutedEventArgs e) => SetExplorerShown(RailButton.IsChecked == true);   // [l11] the project explorer

        /// <summary>[rail] Hides or shows the left rail (kept between sessions); the pages stay a click away in the title bar's button, Ctrl+1…7 and the palette.</summary>
        public void SetRailHidden(bool hidden, bool save = true) => SetExplorerShown(!hidden, save);   // [l11] the left panel is the explorer now

        /// <summary>Hides the navigation rail and status bar to give the editor the whole window.</summary>
        public void SetFocusMode(bool on)
        {
            _focusMode = on;
            StatusRow.Height = new GridLength(on ? 0 : 26);
            StatusBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            FollowExplorer();   // [l11] focus mode folds the explorer too
            if (on) W.Status = "Odak modu: gezinme çubuğu gizlendi (tekrar tıklayın veya F11 ile tam ekran)";
        }

        private void ToggleFullScreen()
        {
            _fullScreen = !_fullScreen;
            if (_fullScreen)
            {
                _stateBeforeFull = WindowState;
                if (_behavior != null) _behavior.FullScreen = true;
                SetFocusMode(true);
                TitleRow.Height = new GridLength(0);
                TitleBar.Visibility = Visibility.Collapsed;
                WindowState = WindowState.Normal;
                WindowState = WindowState.Maximized;
                Root.Margin = new Thickness(0);
                W.Status = "Tam ekran (Esc veya F11 ile çık)";
            }
            else
            {
                TitleRow.Height = new GridLength(42);
                TitleBar.Visibility = Visibility.Visible;
                SetFocusMode(false);
                if (_behavior != null) _behavior.FullScreen = false;
                WindowState = WindowState.Normal;
                WindowState = _stateBeforeFull;
                OnStateChanged();
            }

            _world.OnFullScreenChanged(_fullScreen, _current == "world");   // [sense] full screen opens Scene + Game
        }

        private void ApplyStartupSettings()
        {
            var s = AppSettings.Current;
            if (s.WindowWidth > 400) Width = s.WindowWidth;
            if (s.WindowHeight > 300) Height = s.WindowHeight;
            if (!double.IsNaN(s.WindowLeft) && !double.IsNaN(s.WindowTop) && WindowBehavior.IsOnScreen(s.WindowLeft, s.WindowTop, Width))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = s.WindowLeft;
                Top = s.WindowTop;
            }
            if (s.WindowMaximized) WindowState = WindowState.Maximized;
            ApplyUiScale(s.UiScale);
            RecentFiles.Limit = Math.Max(3, s.RecentFileCount);
        }

        /// <summary>The window size the interface is laid out for at 100 % (a full-HD screen, maximized, less the taskbar).</summary>
        private const double DesignWidth = 1920, DesignHeight = 1032;

        private double _uiScale = 1.0;

        /// <summary>
        /// Scales the whole interface (Ayarlar → Görünüm). [uiscale] Automatic (the default): by the window, shrinking a
        /// layout that does not fit a small window, never enlarging it: [yogunluk] a big screen gives more room for the work,
        /// not bigger letters (it used to grow everything up to 150 %).
        /// </summary>
        public void ApplyUiScale(double scale)
        {
            if (AppSettings.Current.UiScaleAuto && ActualWidth > 0 && ActualHeight > 0)
                scale = Math.Round(Math.Min(ActualWidth / DesignWidth, ActualHeight / DesignHeight), 2);
            // [u2-u3] automatic: never below 85 % (12 px text stays 10 px); a window too small for the layout at that size
            // folds its left side panels instead (FitPanels)
            scale = AppSettings.Current.UiScaleAuto ? Math.Max(MinAutoScale, Math.Min(1.0, scale)) : Math.Max(0.75, Math.Min(1.75, scale));
            FitPanels(scale);
            if (Math.Abs(scale - _uiScale) < 0.005 && Root.LayoutTransform is not null && (Root.LayoutTransform != Transform.Identity || Math.Abs(scale - 1) < 1e-3)) return;
            _uiScale = scale;
            Root.LayoutTransform = Math.Abs(scale - 1.0) < 1e-3 ? Transform.Identity : new ScaleTransform(scale, scale);
            // the title bar's drag area scales with it
            if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome) chrome.CaptionHeight = 42 * scale;
        }

        /// <summary>[u2-u3] The automatic scale's floor.</summary>
        private const double MinAutoScale = 0.85;

        /// <summary>[u2-u3] The pages' left sides this window folded for room (unfolded when it has room again).</summary>
        private readonly HashSet<DockManager> _foldedForRoom = new HashSet<DockManager>();

        /// <summary>
        /// [u2-u3] Below 1500 px of room (at the scale drawn), each page's left side panels fold to their strip, as the user
        /// would; at 1600 they come back, those this did and only those. Not kept in the saved layout.
        /// </summary>
        private void FitPanels(double scale)
        {
            if (ActualWidth <= 0) return;
            double room = ActualWidth / scale;
            FitExplorer(room);   // [l11]
            foreach (var dock in new[] { _schematic?.Panels, _pcb?.Panels, _code?.Panels, _model?.Panels, _world?.Panels })   // the pages may not be made yet
            {
                if (dock == null) continue;
                if (room < 1500 && !_foldedForRoom.Contains(dock) && !dock.IsMinimized(DockPlace.Left))   // opened again by hand: left open
                {
                    dock.Minimize(DockPlace.Left, true, save: false);
                    _foldedForRoom.Add(dock);
                }
                else if (room >= 1600 && _foldedForRoom.Remove(dock) && dock.IsMinimized(DockPlace.Left))
                {
                    dock.Minimize(DockPlace.Left, false, save: false);
                }
            }
        }

        /// <summary>[uiscale] The scale the interface is drawn at now.</summary>
        public double UiScaleNow => _uiScale;
    }
}
