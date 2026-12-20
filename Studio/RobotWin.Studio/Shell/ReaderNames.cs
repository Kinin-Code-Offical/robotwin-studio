using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [okuyucu-adi] What a screen reader says of a button that shows only an icon. Such a button has no words of its own: of
    /// the 80 buttons a world's page shows, 57 had no name at all, and their tooltips went out as help text only. A button
    /// with no name of its own and no text for its content is named by its tooltip's first line, and follows it when it
    /// changes or is first given (a tab's close button, the record button, whose tooltips code sets later). In every
    /// language: the language pass translates the tooltip, and the name with it.
    /// </summary>
    internal static class ReaderNames
    {
        private static bool _installed;

        /// <summary>
        /// From then on every button is looked at as it is first laid out (once, at startup). Loaded alone does not reach them
        /// all: it is raised only down the branches of the tree where something listens for it, so a button with nothing of
        /// the kind inside it (the record button) was never seen; every element gets SizeChanged on its first layout.
        /// </summary>
        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => Name(s as ButtonBase)), true);
            EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Name(s as ButtonBase)), true);
        }

        /// <summary>Names the button by its tooltip when it has neither a name nor words (does nothing otherwise).</summary>
        internal static void Name(ButtonBase? button)
        {
            if (button == null || button.Content is string) return;
            if (button.ReadLocalValue(AutomationProperties.NameProperty) != DependencyProperty.UnsetValue) return;   // named, or already following
            button.SetBinding(AutomationProperties.NameProperty, new Binding
            {
                Source = button, Path = new PropertyPath(FrameworkElement.ToolTipProperty), Mode = BindingMode.OneWay, Converter = Words.Only,
            });
        }

        /// <summary>A tooltip that is words is the name, its first line when it has several; one that is a control of its own gives none.</summary>
        private sealed class Words : IValueConverter
        {
            public static readonly Words Only = new Words();

            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                if (!(value is string tip)) return string.Empty;
                int end = tip.IndexOfAny(new[] { '\r', '\n' });
                return end < 0 ? tip : tip.Substring(0, end);
            }

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
        }
    }
}
