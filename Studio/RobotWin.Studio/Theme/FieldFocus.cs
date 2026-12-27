using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// [k16] [alan-sekme] A panel that is built again after each edit takes the field the keyboard is in with it. Its fields are
    /// counted before and the same place is given the keyboard after, so Tab goes from one value to the next while each is committed.
    /// </summary>
    internal static class FieldFocus
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, DispatcherTimer> Late = new System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, DispatcherTimer>();

        /// <summary>
        /// [ui-tik-kaybi] Asked at the start of what builds a panel again. True: the mouse is down in the panel, or a list or a menu of it
        /// is open, and <paramref name="build"/> runs once that is over (a value typed and a button clicked took the value as the box lost
        /// the keyboard, and the click then fell on a button that was gone). False: build it now; the field the keyboard is in gets it back.
        /// </summary>
        public static bool Waits(FrameworkElement panel, Action build, bool keeps = true)
        {
            static bool Busy() => Mouse.LeftButton == MouseButtonState.Pressed || Mouse.Captured is FrameworkElement { IsVisible: true };
            if (App.IsSnapshot || !Busy() || (!panel.IsMouseOver && !panel.IsKeyboardFocusWithin))
            {
                if (keeps) Give(panel, In(panel));
                return false;
            }

            if (Late.TryGetValue(panel, out _)) return true;
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
            timer.Tick += (_, _) =>
            {
                if (Busy()) return;
                timer.Stop();
                Late.Remove(panel);
                build();
            };
            Late.Add(panel, timer);
            timer.Start();
            return true;
        }

        /// <summary>A panel's fields in order: text boxes, lists and switches that can take the keyboard.</summary>
        public static List<Control> Fields(DependencyObject panel)
        {
            var list = new List<Control>();
            void Walk(DependencyObject d)
            {
                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < n; i++)
                {
                    var c = VisualTreeHelper.GetChild(d, i);
                    if (c is TextBox or ComboBox or ToggleButton && c is Control ctl)
                    {
                        if (ctl.IsVisible && ctl.Focusable && ctl.IsEnabled) list.Add(ctl);
                        if (c is TextBox or ComboBox) continue;   // their own parts are not fields
                    }

                    Walk(c);
                }
            }

            Walk(panel);
            return list;
        }

        /// <summary>The field the keyboard is in, as its place among the panel's; -1 when it is elsewhere.</summary>
        public static int In(DependencyObject panel)
        {
            if (Keyboard.FocusedElement is not DependencyObject focused) return -1;
            var fields = Fields(panel);
            for (var d = focused; d != null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            {
                int i = d is Control c ? fields.IndexOf(c) : -1;
                if (i >= 0) return i;
                if (ReferenceEquals(d, panel)) break;
            }

            return -1;
        }

        /// <summary>Gives the keyboard to the field at a place once the new fields are laid out; -1: nobody had it.</summary>
        public static void Give(FrameworkElement panel, int place)
        {
            if (place < 0) return;
            panel.Dispatcher.BeginInvoke(new Action(() =>
            {
                var fields = Fields(panel);
                if (place >= fields.Count) return;
                if (Keyboard.FocusedElement is DependencyObject there && fields.Exists(f => ReferenceEquals(f, there))) return;   // the person is in another already
                fields[place].Focus();
                if (fields[place] is TextBox box) box.SelectAll();
            }), DispatcherPriority.Loaded);
        }
    }
}
