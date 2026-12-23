using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Formats;

namespace RobotWin.Studio.Shell
{
    /// <summary>[b61-kod-dosyasi] Which text of a file stays.</summary>
    internal enum TextConflict
    {
        Neither,
        Disk,
        Mine
    }

    /// <summary>
    /// [b61-kod-dosyasi] A file that changed on disk while it was edited here: the two texts side by side, and which one
    /// stays. Enter chooses nothing; Esc leaves both as they are.
    /// </summary>
    internal sealed class TextConflictWindow : Window
    {
        private TextConflict _answer = TextConflict.Neither;

        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        public TextConflictWindow(Window? owner, string file, string disk, string mine)
        {
            Owner = owner;
            Title = Lang.T("Dosya diskte değişti");
            Width = 1000;
            Height = 640;
            MinWidth = 640;
            MinHeight = 360;
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            WindowPlace.Keep(this, "text-conflict");
            ShowInTaskbar = false;
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(BackgroundProperty, "B.Surface");
            SetResourceReference(ForegroundProperty, "B.Text");

            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 14) };
            root.SetResourceReference(Panel.BackgroundProperty, "B.Surface");
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            head.Children.Add(new TextBlock { Text = Title, Style = R<Style>("Text.Title"), FontSize = TypeScale.Heading });
            head.Children.Add(new TextBlock { Text = file, Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            void Add(string text, TextConflict answer, bool cancel = false)
            {
                var b = new Button { Content = Lang.T(text), MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = cancel };
                b.Click += (_, _) =>
                {
                    _answer = answer;
                    Close();
                };
                buttons.Children.Add(b);
            }

            Add("Diskteki kalsın", TextConflict.Disk);
            Add("Benimki kalsın", TextConflict.Mine);
            Add("Vazgeç", TextConflict.Neither, cancel: true);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            var (heads, rows) = VersionCompareWindow.SideBySide(TextDiff.SideBySide(disk, mine), Lang.T("Diskteki"), Lang.T("Benimki"));
            DockPanel.SetDock(heads, Dock.Top);
            root.Children.Add(heads);
            root.Children.Add(rows);
            Content = root;
        }

        /// <summary>Asks; a run with no one to answer changes nothing.</summary>
        public static TextConflict Ask(Window? owner, string file, string disk, string mine)
        {
            if (Dialog.Unanswered != null)
            {
                Dialog.Unanswered(Lang.T("Dosya diskte değişti") + ": " + file);
                return TextConflict.Neither;
            }

            var w = new TextConflictWindow(owner, file, disk, mine);
            if (Unattended.Active)
            {
                w.Show();   // it is in the picture, and nothing waits
                return TextConflict.Neither;
            }

            w.ShowDialog();
            return w._answer;
        }
    }
}
