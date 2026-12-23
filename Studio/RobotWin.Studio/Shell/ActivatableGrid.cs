using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [u2-u3] [b63-klavye] Something drawn that a click does something on (a rail pad, a tool row, a card, a colour): it takes the
    /// keyboard (Tab reaches it, Enter or Space presses it, the app's focus ring shows it) and a screen reader hears it as
    /// a button by its name (UI Automation's Invoke), where a plain panel with a mouse handler was there for the mouse
    /// only. Many of a kind go in one <see cref="ArrowGroup"/>. A mouse handler on a plain element fails MouseOnlyTests.
    /// </summary>
    public interface IActivatable
    {
        /// <summary>What a click, Enter, Space or a screen reader's Invoke does.</summary>
        Action? Activate { get; }

        /// <summary>One of several to choose from: whether it is the chosen one (null: a plain button).</summary>
        bool? Chosen => null;

        /// <summary>A tree's row that opens: whether it is open, and what opens or closes it (Right and Left).</summary>
        (bool Open, Action Toggle)? Fold => null;
    }

    /// <summary>[b63-klavye] What every <see cref="IActivatable"/> does the same way.</summary>
    internal static class Pressing
    {
        /// <summary>In the Tab order with the app's focus ring.</summary>
        public static void Ready(FrameworkElement e)
        {
            e.Focusable = true;
            KeyboardNavigation.SetIsTabStop(e, true);
            e.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "FocusRing");
        }

        /// <summary>A click on it (one on a button or a box inside it is that one's own).</summary>
        public static void Click(FrameworkElement e, MouseButtonEventArgs a)
        {
            if (a.Handled || ((IActivatable)e).Activate is not { } act) return;
            act();
            a.Handled = true;
        }

        /// <summary>Enter or Space on itself (not on a box or a button inside it).</summary>
        public static void Key(FrameworkElement e, KeyEventArgs a)
        {
            if (a.Handled || !ReferenceEquals(a.OriginalSource, e) || a.Key is not (System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space) || ((IActivatable)e).Activate is not { } act) return;
            KeepFocus(e, act);
            a.Handled = true;
        }

        /// <summary>
        /// Does <paramref name="act"/> and gives the focus back to the same thing: what a press changes is often built again (a
        /// list, a panel, the page of the themes), and the focus fell out of the window's order with the old one.
        /// </summary>
        public static void KeepFocus(FrameworkElement e, Action act)
        {
            var root = PresentationSource.FromVisual(e)?.RootVisual;
            string name = NameOf(e);
            int index = root != null ? Stops(root).IndexOf(e) : -1;
            var holders = new List<(Panel Panel, int Index)>();
            for (DependencyObject? p = VisualTreeHelper.GetParent(e); p != null; p = VisualTreeHelper.GetParent(p))
                if (p is Panel panel) holders.Add((panel, Stops(panel).IndexOf(e)));
            act();
            if (root == null || index < 0) return;
            e.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (e.IsKeyboardFocused || Keyboard.FocusedElement is FrameworkElement other && other is not Window && !ReferenceEquals(other, e) && Lives(other, root)) return;   // the press put it somewhere itself
                if (Lives(e, root))
                {
                    e.Focus();
                    return;
                }

                var now = Stops(root);
                var same = now.Where(x => x.GetType() == e.GetType() && NameOf(x) == name).OrderBy(x => Math.Abs(now.IndexOf(x) - index)).FirstOrDefault();
                if (same == null && holders.FirstOrDefault(h => Lives(h.Panel, root)) is { Panel: { } holder } at && Stops(holder) is { Count: > 0 } left)
                    same = left[Math.Clamp(at.Index, 0, left.Count - 1)];
                same?.Focus();
            }), DispatcherPriority.Input);
        }

        private static bool Lives(FrameworkElement e, Visual root) => e.IsVisible && PresentationSource.FromVisual(e)?.RootVisual == root;

        /// <summary>What the keyboard can stand on under <paramref name="d"/>, in the order it is drawn.</summary>
        public static List<FrameworkElement> Stops(DependencyObject d)
        {
            var found = new List<FrameworkElement>();
            void Walk(DependencyObject x)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(x); i++)
                {
                    var c = VisualTreeHelper.GetChild(x, i);
                    if (c is UIElement { IsVisible: false } or UIElement { IsEnabled: false }) continue;
                    if (c is FrameworkElement { Focusable: true } f && KeyboardNavigation.GetIsTabStop(f)) found.Add(f);
                    Walk(c);
                }
            }

            Walk(d);
            return found;
        }

        /// <summary>Its given name, or the words on it, or its tooltip.</summary>
        public static string NameOf(FrameworkElement e)
        {
            string given = AutomationProperties.GetName(e);
            if (given.Length > 0) return given;
            var words = new List<string>();
            void Walk(DependencyObject d)
            {
                if (d is TextBlock { Text.Length: > 0 } t) words.Add(t.Text);
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d) && words.Count < 4; i++) Walk(VisualTreeHelper.GetChild(d, i));
            }

            Walk(e);
            return words.Count > 0 ? string.Join(" · ", words) : e.ToolTip as string ?? string.Empty;
        }

        /// <summary>
        /// Whether the focused control has the key (Enter, Space, Tab, an arrow), and not the page's own shortcut: when the keyboard
        /// brought the focus there. A button clicked with the mouse keeps the focus too, and there the page's keys go on.
        /// </summary>
        public static bool Owns(KeyEventArgs a) =>
            _byKeys && Keyboard.FocusedElement is IActivatable or System.Windows.Controls.Primitives.ButtonBase or ComboBox or ListBoxItem or TreeViewItem or Slider or TabItem
            && a.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space or System.Windows.Input.Key.Tab or System.Windows.Input.Key.Left or System.Windows.Input.Key.Right
                or System.Windows.Input.Key.Up or System.Windows.Input.Key.Down or System.Windows.Input.Key.Home or System.Windows.Input.Key.End
            && (Keyboard.Modifiers & ~ModifierKeys.Shift) == ModifierKeys.None;

        private static bool _byKeys;

        static Pressing() =>
            EventManager.RegisterClassHandler(typeof(Window), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => _byKeys = InputManager.Current.MostRecentInputDevice is KeyboardDevice), true);

        public static void Describe(FrameworkElement e, string name, string? hint)
        {
            AutomationProperties.SetName(e, Lang.T(name));
            if (hint != null) AutomationProperties.SetHelpText(e, Lang.T(hint));
        }
    }

    /// <summary>[u2-u3] A drawn button on a grid.</summary>
    public class ActivatableGrid : Grid, IActivatable
    {
        public ActivatableGrid()
        {
            Pressing.Ready(this);
            MouseLeftButtonUp += (_, e) => { if (!OwnClick) Pressing.Click(this, e); };
        }

        public Action? Activate { get; set; }

        /// <summary>A click is the owner's own (a double click means something else there, a drag starts on it).</summary>
        public bool OwnClick { get; set; }

        public bool? Chosen { get; set; }

        public (bool Open, Action Toggle)? Fold { get; set; }

        /// <summary>The name a screen reader says (and the hint after it).</summary>
        public void Describe(string name, string? hint = null) => Pressing.Describe(this, name, hint);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Pressing.Key(this, e);
            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ActivatablePeer(this);
    }

    /// <summary>[u2-u3] The same for a row laid out as a dock panel (a component card's header: name, switch, ⋮).</summary>
    public class ActivatableDock : DockPanel, IActivatable
    {
        public ActivatableDock()
        {
            Pressing.Ready(this);
            MouseLeftButtonUp += (_, e) => Pressing.Click(this, e);
        }

        public Action? Activate { get; set; }

        public void Describe(string name, string? hint = null) => Pressing.Describe(this, name, hint);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Pressing.Key(this, e);
            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ActivatablePeer(this);
    }

    /// <summary>[b63-klavye] The same for a card, a tile or a row in a border.</summary>
    public class ActivatableBorder : Border, IActivatable
    {
        public ActivatableBorder()
        {
            Pressing.Ready(this);
            MouseLeftButtonUp += (_, e) => { if (!OwnClick) Pressing.Click(this, e); };
        }

        public Action? Activate { get; set; }

        /// <summary>A click is the owner's own.</summary>
        public bool OwnClick { get; set; }

        public bool? Chosen { get; set; }

        public void Describe(string name, string? hint = null) => Pressing.Describe(this, name, hint);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Pressing.Key(this, e);
            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ActivatablePeer(this);
    }

    /// <summary>[b63-klavye] The same for things one under another (a cable's facts).</summary>
    public class ActivatableStack : StackPanel, IActivatable
    {
        public ActivatableStack()
        {
            Pressing.Ready(this);
            MouseLeftButtonUp += (_, e) => Pressing.Click(this, e);
        }

        public Action? Activate { get; set; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Pressing.Key(this, e);
            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ActivatablePeer(this);
    }

    /// <summary>[b63-klavye] The same for a line of text that goes somewhere; without an action it is plain text.</summary>
    public class ActivatableText : TextBlock, IActivatable
    {
        private Action? _activate;

        public ActivatableText()
        {
            MouseLeftButtonUp += (_, e) => Pressing.Click(this, e);
        }

        public Action? Activate
        {
            get => _activate;
            set
            {
                _activate = value;
                Cursor = value != null ? Cursors.Hand : null;
                if (value != null) Pressing.Ready(this);
                else Focusable = false;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Pressing.Key(this, e);
            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => _activate != null ? new ActivatablePeer(this) : base.OnCreateAutomationPeer();
    }

    /// <summary>
    /// [b63-klavye] Many alike in one panel (theme tiles, colours, a tree's rows, a palette): one stop of the Tab order, the arrow
    /// keys go between them as they lie on the screen, Home and End to the first and the last. Coming in, the focus lands
    /// on the chosen one. On a tree's row Right opens it and Left closes it.
    /// </summary>
    public static class ArrowGroup
    {
        /// <summary>shell:ArrowGroup.On="True" in a page's XAML; <see cref="Attach{T}"/> in code.</summary>
        public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(ArrowGroup), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not Panel group || !(bool)e.NewValue) return;
            KeyboardNavigation.SetTabNavigation(group, KeyboardNavigationMode.Once);
            group.KeyDown += OnKey;
            group.GotKeyboardFocus += OnEnter;
        }));

        /// <summary>Whether the arrow keys go about inside it (KeyboardAudit: what is in it is reached).</summary>
        public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);

        public static void SetOn(DependencyObject d, bool on) => d.SetValue(OnProperty, on);

        public static T Attach<T>(T group) where T : Panel
        {
            SetOn(group, true);
            return group;
        }

        private static void OnEnter(object sender, KeyboardFocusChangedEventArgs e)
        {
            var group = (Panel)sender;
            if (e.OldFocus is DependencyObject old && Inside(old, group) || !(Keyboard.IsKeyDown(Key.Tab))) return;
            if (Pressing.Stops(group).FirstOrDefault(x => x is IActivatable { Chosen: true }) is { } chosen && !ReferenceEquals(chosen, e.NewFocus)) chosen.Focus();
        }

        private static bool Inside(DependencyObject d, DependencyObject group)
        {
            for (DependencyObject? p = d; p != null; p = p is Visual ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
                if (ReferenceEquals(p, group)) return true;
            return false;
        }

        private static void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not FrameworkElement at || at is TextBox or ComboBox or Slider) return;
            var group = (Panel)sender;
            if (at is IActivatable { Fold: { } fold } && (e.Key == Key.Right && !fold.Open || e.Key == Key.Left && fold.Open))
            {
                Pressing.KeepFocus(at, fold.Toggle);
                e.Handled = true;
                return;
            }

            var next = Next(group, Pressing.Stops(group), at, e.Key);
            if (next == null) return;
            next.Focus();
            next.BringIntoView();
            e.Handled = true;
        }

        /// <summary>Where a key goes from <paramref name="at"/>: along the order for Left and Right, to the nearest in the next line for Up and Down.</summary>
        internal static FrameworkElement? Next(Visual group, IReadOnlyList<FrameworkElement> stops, FrameworkElement at, Key key)
        {
            int i = -1;
            for (int k = 0; k < stops.Count; k++)
                if (ReferenceEquals(stops[k], at)) i = k;
            if (i < 0) return null;
            if (key == Key.Home) return stops[0];
            if (key == Key.End) return stops[stops.Count - 1];
            if (key is Key.Left or Key.Right)
            {
                int j = i + (key == Key.Right ? 1 : -1);
                return j >= 0 && j < stops.Count ? stops[j] : null;
            }

            if (key is not (Key.Up or Key.Down)) return null;
            Rect Place(FrameworkElement x) => x.TransformToAncestor(group).TransformBounds(new Rect(x.RenderSize));
            var here = Place(at);
            double sign = key == Key.Down ? 1 : -1, midX = here.X + here.Width / 2, midY = here.Y + here.Height / 2;
            // the nearest line above or below, and in it the one straight over or under this one
            var there = stops.Select(x => (Stop: x, At: Place(x))).Where(x => sign * (x.At.Y + x.At.Height / 2 - midY) > Math.Min(here.Height, x.At.Height) / 2).ToList();
            if (there.Count == 0) return null;
            double line = there.Min(x => sign * (x.At.Y + x.At.Height / 2 - midY));
            return there.Where(x => sign * (x.At.Y + x.At.Height / 2 - midY) < line + Math.Max(4, x.At.Height / 2))
                .OrderBy(x => Math.Abs(x.At.X + (at is IActivatable && x.At.Width >= here.Width ? Math.Min(x.At.Width, here.Width) : x.At.Width) / 2 - midX)).First().Stop;
        }
    }

    /// <summary>[u2-u3] A drawn button to UI Automation: a Button with Invoke, or one of a choice; its name from AutomationProperties or the words on it.</summary>
    internal sealed class ActivatablePeer : FrameworkElementAutomationPeer, IInvokeProvider, ISelectionItemProvider
    {
        private readonly IActivatable _it;

        public ActivatablePeer(FrameworkElement owner) : base(owner) => _it = (IActivatable)owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => _it.Chosen != null ? AutomationControlType.RadioButton : AutomationControlType.Button;

        protected override string GetClassNameCore() => Owner.GetType().Name;

        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : Pressing.NameOf((FrameworkElement)Owner);

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke || patternInterface == PatternInterface.SelectionItem && _it.Chosen != null ? this : base.GetPattern(patternInterface);

        public void Invoke()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            _it.Activate?.Invoke();
        }

        bool ISelectionItemProvider.IsSelected => _it.Chosen == true;

        IRawElementProviderSimple? ISelectionItemProvider.SelectionContainer => null;

        void ISelectionItemProvider.Select() => Invoke();

        void ISelectionItemProvider.AddToSelection() => Invoke();

        void ISelectionItemProvider.RemoveFromSelection() => throw new InvalidOperationException();
    }
}
