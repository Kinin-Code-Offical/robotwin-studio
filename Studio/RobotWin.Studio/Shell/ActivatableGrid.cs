using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [u2-u3] A drawn button (a rail pad, a tool row, a card's header): it takes the keyboard (Tab reaches it, Enter or Space
    /// presses it, the app's focus ring shows it) and a screen reader hears it as a button by its name (UI Automation's
    /// Invoke), where a plain panel with a mouse handler was there for the mouse only.
    /// </summary>
    public class ActivatableGrid : Grid
    {
        public ActivatableGrid()
        {
            Focusable = true;
            KeyboardNavigation.SetIsTabStop(this, true);
            SetResourceReference(FocusVisualStyleProperty, "FocusRing");
            MouseLeftButtonUp += (_, _) => Activate?.Invoke();
        }

        /// <summary>What a click, Enter, Space or a screen reader's Invoke does.</summary>
        public Action? Activate { get; set; }

        /// <summary>The name a screen reader says (and the hint after it).</summary>
        public void Describe(string name, string? hint = null)
        {
            AutomationProperties.SetName(this, Lang.T(name));
            if (hint != null) AutomationProperties.SetHelpText(this, Lang.T(hint));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // Enter or Space on itself (not on a box or a button inside it)
            if (!e.Handled && ReferenceEquals(e.OriginalSource, this) && (e.Key == Key.Enter || e.Key == Key.Space) && Activate != null)
            {
                Activate();
                e.Handled = true;
            }

            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ActivatablePeer(this, () => Activate);
    }

    /// <summary>[u2-u3] The same for a row laid out as a dock panel (a component card's header: name, switch, ⋮).</summary>
    public class ActivatableDock : DockPanel
    {
        public ActivatableDock()
        {
            Focusable = true;
            KeyboardNavigation.SetIsTabStop(this, true);
            SetResourceReference(FocusVisualStyleProperty, "FocusRing");
        }

        /// <summary>What Enter, Space or a screen reader's Invoke does (a click is the owner's own: it may skip its buttons).</summary>
        public Action? Activate { get; set; }

        public void Describe(string name, string? hint = null)
        {
            AutomationProperties.SetName(this, Lang.T(name));
            if (hint != null) AutomationProperties.SetHelpText(this, Lang.T(hint));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!e.Handled && ReferenceEquals(e.OriginalSource, this) && (e.Key == Key.Enter || e.Key == Key.Space) && Activate != null)
            {
                Activate();
                e.Handled = true;
            }

            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ActivatablePeer(this, () => Activate);
    }

    /// <summary>[u2-u3] A drawn button to UI Automation: a Button with Invoke, its name from AutomationProperties.</summary>
    internal sealed class ActivatablePeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        private readonly Func<Action?> _action;

        public ActivatablePeer(FrameworkElement owner, Func<Action?> action) : base(owner) => _action = action;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => Owner.GetType().Name;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

        public void Invoke()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            _action()?.Invoke();
        }
    }
}
