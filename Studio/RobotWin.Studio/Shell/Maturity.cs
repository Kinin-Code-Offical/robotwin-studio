using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [d21-3] A feature's standing, said where it is used: "deneysel" beside a feature that works but has not been
    /// compared with a reference or the real thing (the ROS 2 bridge against a real ROS 2, the radio's propagation against
    /// measurements, the fast simulation's instruction timing). The validation page lists every feature's standing
    /// (validated against references, tested for function, experimental) with its tests.
    /// </summary>
    public static class Maturity
    {
        /// <summary>A small "deneysel" tag; <paramref name="why"/> says what is not yet compared, in its tooltip.</summary>
        public static FrameworkElement Experimental(string why)
        {
            var text = new TextBlock { Text = Lang.T("deneysel"), VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(FrameworkElement.StyleProperty, "Text.Caption");   // the caption token, not a fixed size
            text.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
            var tag = new Border
            {
                Child = text,
                Padding = new Thickness(6, 1, 6, 2),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Lang.T("Deneysel") + ": " + Lang.T(why) + " " + Lang.T("Neyin sınandığı: Yardım → Doğrulama.")
            };
            tag.SetResourceReference(Border.BorderBrushProperty, "B.Warning");
            return tag;
        }

        /// <summary>A section heading with the tag after it.</summary>
        public static FrameworkElement Heading(TextBlock heading, string why)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = heading.Margin };
            heading.Margin = new Thickness(0);
            heading.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(heading);
            row.Children.Add(Experimental(why));
            return row;
        }
    }
}
