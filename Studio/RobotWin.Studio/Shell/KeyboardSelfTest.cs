using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b63-klavye] --selftest: drawn buttons under real key events, in a window off the screen. Six tiles, three a line, that are built
    /// again at every press, as the pages do: the arrows go between them, Enter and Space press one, the focus is on the
    /// same tile of the new row after it, and a screen reader's Invoke does the same.
    /// </summary>
    internal static class KeyboardSelfTest
    {
        public static string Run()
        {
            var wrap = ArrowGroup.Attach(new WrapPanel { Width = 330 });
            var pressed = new List<int>();
            int chosen = 4, folded = 0;
            void Build()
            {
                wrap.Children.Clear();
                for (int i = 0; i < 6; i++)
                {
                    int k = i;
                    wrap.Children.Add(new ActivatableBorder
                    {
                        Width = 100, Height = 40, Chosen = k == chosen, Child = new TextBlock { Text = "tile " + k },
                        Activate = () =>
                        {
                            pressed.Add(k);
                            chosen = k;
                            Build();
                        }
                    });
                }
            }

            Build();
            var row = new ActivatableGrid { Height = 20, Width = 100 };
            row.Fold = (false, () => folded++);
            var tree = ArrowGroup.Attach(new StackPanel());
            tree.Children.Add(row);
            var stack = new StackPanel();
            stack.Children.Add(wrap);
            stack.Children.Add(tree);
            var window = new Window { Content = stack, Width = 400, Height = 300, Left = -4000, Top = -4000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
            window.Show();
            try
            {
                window.UpdateLayout();
                int At() => wrap.Children.IndexOf(FocusManager.GetFocusedElement(window) as UIElement);
                void Press(Key key)
                {
                    if (FocusManager.GetFocusedElement(window) is not UIElement at) return;
                    at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                }

                FocusManager.SetFocusedElement(window, wrap.Children[0]);
                foreach (var (key, to) in new[] { (Key.Right, 1), (Key.Down, 4), (Key.Left, 3), (Key.Up, 0), (Key.End, 5), (Key.Up, 2), (Key.Home, 0), (Key.Left, 0) })
                {
                    Press(key);
                    if (At() != to) return $"{key} went to {At()}, not {to}";
                }

                Press(Key.Down);
                Press(Key.Enter);
                if (!pressed.SequenceEqual(new[] { 3 })) return "Enter pressed " + string.Join(",", pressed);
                if (At() != 3) return $"after Enter the focus is on {At()}, not on the new tile 3";
                Press(Key.Right);
                Press(Key.Space);
                if (!pressed.SequenceEqual(new[] { 3, 4 }) || At() != 4) return $"Space pressed {string.Join(",", pressed)}, focus on {At()}";
                var peer = UIElementAutomationPeer.CreatePeerForElement((UIElement)wrap.Children[2]);
                if (peer.GetName() != "tile 2" || peer.GetAutomationControlType() != AutomationControlType.RadioButton) return $"a screen reader hears '{peer.GetName()}' as {peer.GetAutomationControlType()}";
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                if (pressed.Last() != 2) return "Invoke pressed " + pressed.Last();
                FocusManager.SetFocusedElement(window, row);
                Press(Key.Left);
                Press(Key.Right);
                if (folded != 1) return $"a closed row was opened {folded} times by Left and Right";
                return string.Empty;
            }
            finally
            {
                window.Close();
            }
        }
    }
}
