using System.Windows;
using System.Windows.Controls;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [u18] A paragraph that explains rather than shows, on any page: read once, put away with its × for good (Settings →
    /// Bring back the explanations returns them all). Kept by its page and the start of its words, so the same words on
    /// two pages are two explanations. Data, warnings and what is true only now (a running world, an empty list) stay
    /// plain notes.
    /// </summary>
    public static class Tips
    {
        /// <summary>The explanation as the page draws it (<paramref name="shown"/>), with its ×; nothing once put away.</summary>
        public static FrameworkElement Wrap(string page, string text, FrameworkElement shown)
        {
            string key = page + ":" + (text.Length > 80 ? text.Substring(0, 80) : text);
            if (AppSettings.Current.DismissedTips.Contains(key)) return new Border { Visibility = Visibility.Collapsed };
            var dock = new DockPanel { Margin = shown.Margin };
            shown.Margin = new Thickness(0);
            var icon = new Theme.Icon { Size = 10 };
            icon.SetResourceReference(Theme.Icon.DataProperty, "I.Close");
            var close = new Button
            {
                Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 0, 0, 0), Content = icon,
                ToolTip = Lang.T("Bu açıklamayı bir daha gösterme (Ayarlar'dan geri getirilir)"),
            };
            close.SetResourceReference(FrameworkElement.StyleProperty, "Btn.Icon");
            System.Windows.Automation.AutomationProperties.SetName(close, Lang.T("Açıklamayı kapat"));
            close.Click += (_, _) =>
            {
                AppSettings.Current.DismissedTips.Add(key);
                AppSettings.Current.Save();
                dock.Visibility = Visibility.Collapsed;
            };
            DockPanel.SetDock(close, Dock.Right);
            dock.Children.Add(close);
            dock.Children.Add(shown);
            return dock;
        }
    }
}
