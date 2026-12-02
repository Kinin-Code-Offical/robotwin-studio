using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [siniflar] The app's dialogs in one frame: a borderless, see-through window sized to its content, centred on its owner,
    /// out of the taskbar, holding its content on one card (the overlay colour, a strong edge, 14 px corners, 20 px of room
    /// for its shadowless edge), moved by dragging the card's background. Each dialog used to build this itself.
    /// </summary>
    public static class CardWindow
    {
        /// <summary>The window's chrome: borderless, see-through, sized to content, centred on <paramref name="owner"/>, its title translated.</summary>
        public static void Chrome(Window window, Window? owner, string title)
        {
            if (owner != null) window.Owner = owner;
            window.Title = Lang.T(title);
            window.WindowStyle = WindowStyle.None;
            window.AllowsTransparency = true;
            window.Background = Brushes.Transparent;
            window.ResizeMode = ResizeMode.NoResize;
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            window.ShowInTaskbar = false;
            if (Application.Current.TryFindResource("F.Ui") is FontFamily ui) window.FontFamily = ui;
            window.SetResourceReference(Control.ForegroundProperty, "B.Text");
        }

        /// <summary>The card holding <paramref name="body"/>, dragged by its background (a press on the card itself, not on a control).</summary>
        public static Border Card(Window window, UIElement body)
        {
            var card = new Border { Margin = new Thickness(20), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = body };
            card.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            card.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            card.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed && (e.OriginalSource is Border or StackPanel or Grid or TextBlock)) window.DragMove();
            };
            return card;
        }
    }
}
