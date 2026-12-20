using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [okuyucu-adi] What a screen reader says of a button that shows only an icon. Such a button has no words of its own: of
    /// the 80 buttons a world's page shows, 57 had no name at all, and their tooltips went out as help text only. A button
    /// with no name of its own and no text for its content is named by its tooltip's first line, and follows it when it
    /// changes or is first given (a tab's close button, the record button, whose tooltips code sets later). In every
    /// language: the language pass translates the tooltip, and the name with it. A text box and a choice box likewise
    /// (a world's page had four with no name: the two searches, the speed, the move step); a text box that shows a hint
    /// when empty is named by that hint, its tooltip then being more than a name.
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
            // [okuyucu-adi] a text with a name in it: the reader is given it without the name's marks
            EventManager.RegisterClassHandler(typeof(TextBlock), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => NameText(s as TextBlock)), true);
            EventManager.RegisterClassHandler(typeof(TextBlock), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => NameText(s as TextBlock)), true);
            foreach (var input in new[] { typeof(TextBoxBase), typeof(ComboBox) })
            {
                EventManager.RegisterClassHandler(input, FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => NameInput(s as Control)), true);
                EventManager.RegisterClassHandler(input, FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => NameInput(s as Control)), true);
            }
        }

        /// <summary>
        /// Names a text box by its hint (its Tag, shown in the empty box), one without a hint and a choice box by the
        /// tooltip's first line, when it has no name of its own. One inside another control (a choice box's own text box) is left.
        /// </summary>
        internal static void NameInput(Control? input)
        {
            if (input == null || input.TemplatedParent is Control) return;   // (a row's own box, made by a data template, is named)
            if (input.ReadLocalValue(AutomationProperties.NameProperty) != DependencyProperty.UnsetValue) return;   // named, or already following
            if (AutomationProperties.GetLabeledBy(input) != null) return;
            var both = new MultiBinding { Mode = BindingMode.OneWay, Converter = TipOrHint.Only };
            both.Bindings.Add(new Binding { Source = input, Path = new PropertyPath(FrameworkElement.ToolTipProperty), Mode = BindingMode.OneWay });
            // (a choice box's Tag is no hint: code keeps what it likes there)
            if (input is TextBoxBase) both.Bindings.Add(new Binding { Source = input, Path = new PropertyPath(FrameworkElement.TagProperty), Mode = BindingMode.OneWay });
            input.SetBinding(AutomationProperties.NameProperty, both);
        }

        /// <summary>
        /// A text that carries a name's mark (the zero-width space <see cref="Lang.Name"/> puts round a name the user gave, so it
        /// is never read as words) is named by its own text without the marks, and follows it: the mark is not seen, but it
        /// went out to the reader with the name (134 of a world page's 326 texts), and a script that looks an element up by
        /// its name did not find "Far sag".
        /// </summary>
        internal static void NameText(TextBlock? text)
        {
            if (text == null || !Lang.IsMarked(text.Text)) return;
            if (text.ReadLocalValue(AutomationProperties.NameProperty) != DependencyProperty.UnsetValue) return;   // named, or already following
            text.SetBinding(AutomationProperties.NameProperty, new Binding
            {
                Source = text, Path = new PropertyPath(TextBlock.TextProperty), Mode = BindingMode.OneWay, Converter = Plain.Only,
            });
        }

        /// <summary>A text without the marks of the names in it.</summary>
        private sealed class Plain : IValueConverter
        {
            public static readonly Plain Only = new Plain();

            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Lang.Unmarked(value as string);

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
        }

        /// <summary>The hint in the language shown when there is one, else the tooltip's first line; nothing when neither is words.</summary>
        private sealed class TipOrHint : IMultiValueConverter
        {
            public static readonly TipOrHint Only = new TipOrHint();

            public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
            {
                if (values.Length > 1 && values[1] is string hint && hint.Length > 0) return Lang.T(hint);
                return values.Length > 0 && values[0] is string tip ? Words.Only.Convert(tip, targetType, parameter, culture) : string.Empty;
            }

            public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => Array.Empty<object>();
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
