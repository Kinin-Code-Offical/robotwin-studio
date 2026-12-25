using System;
using System.Linq;
using System.Reflection;
using System.Windows.Input;

namespace RobotWin.Studio.Simulation
{
    // [kare-beklemez] The window's input and the gate. A click, a key, the wheel hold it while they are handled, as they may
    // change the run. The pointer's moves come a hundred times a second and more, and each says all there is to say: where the
    // pointer is now. One that would have to wait for a step under way is dropped, and one is raised again as soon as the step
    // is over. Waiting for every one of them, a pointer that only crossed the window held the frames of a heavy world up.
    // [tekerlek-beklemez] The wheel over a view, and the button that turns or pans it, move its camera and nothing in the run:
    // they do not wait either.
    internal static partial class SimThread
    {
        /// <summary>How long a move of the pointer waits for the gate (seconds): the usual piece of a run that keeps up.</summary>
        private const double MoveWait = 0.001;

        private static readonly object Free = new object();   // on an input that is handled without the gate
        private static readonly object Act = new object();    // on one that is, as it moves a view's camera and nothing else
        private static readonly Action Moved = RaiseMove;
        private static int _acts;                             // those of them being handled now
        private static bool _moveOwed;
        private static StylusDevice? _movedPen;

        /// <summary>Whether the pointer's moves turn or pan a view's camera and do nothing else now (the app says how it is known).</summary>
        public static Func<bool>? TurnsCamera { get; set; }

        /// <summary>[tekerlek-beklemez] What the mouse does to a view's camera: nears it, takes hold of it, lets it go.</summary>
        internal enum CameraAct
        {
            Wheel,
            Press,
            Release
        }

        /// <summary>[tekerlek-beklemez] Whether the wheel or a button does that and nothing else now (the app says how it is known).</summary>
        public static Func<CameraAct, bool>? OnlyCamera { get; set; }

        /// <summary>
        /// Whether an input is one of those. Taking hold of a camera takes the pointer for the view, and letting it go gives it back:
        /// WPF tells of that in the middle of the button's own event, as inputs of their own, and they go with that one.
        /// </summary>
        private static bool MovesCamera(InputEventArgs input) =>
            _acts > 0 && (input.RoutedEvent == Mouse.GotMouseCaptureEvent || input.RoutedEvent == Mouse.LostMouseCaptureEvent
                || Says(input) is var says && says != 0 && (says & ~(_moves | _hold)) == 0)
            || OnlyCamera != null && ActOf(input) is { } act && OnlyCamera(act);

        /// <summary>What an input would do to a camera; null for what no camera follows (the left button, a key, several things in one report).</summary>
        private static CameraAct? ActOf(InputEventArgs input)
        {
            var what = input.RoutedEvent;
            if (what == Mouse.PreviewMouseWheelEvent || what == Mouse.MouseWheelEvent) return CameraAct.Wheel;
            if (input is MouseButtonEventArgs { ChangedButton: MouseButton.Middle or MouseButton.Right })
                return what == Mouse.PreviewMouseDownEvent || what == Mouse.MouseDownEvent || what == Mouse.PreviewMouseDownOutsideCapturedElementEvent ? CameraAct.Press
                    : what == Mouse.PreviewMouseUpEvent || what == Mouse.MouseUpEvent || what == Mouse.PreviewMouseUpOutsideCapturedElementEvent ? CameraAct.Release : null;
            int says = Says(input);
            return says == 0 || (says & ~(_moves | _wheel | _press | _release)) != 0 ? null
                : (says & ~_moves) == _wheel ? CameraAct.Wheel
                : (says & (_wheel | _release)) == 0 && (says & _press) != 0 ? CameraAct.Press
                : (says & (_wheel | _press)) == 0 && (says & _release) != 0 ? CameraAct.Release : null;
        }

        private static void WatchInput(InputManager manager)
        {
            manager.PreNotifyInput += (_, e) =>
            {
                var item = e.StagingItem;
                if (MovesCamera(item.Input))
                {
                    item.SetData(Free, Act);
                    _acts++;
                    return;
                }

                if (GoesFree(item.Input, out var hold))
                {
                    item.SetData(Free, Free);   // (said here for its end too: a handler may end the drag)
                    return;
                }

                // (an input that follows from another carries what was said of that one: a button let go, of the free report it came in)
                if (item.GetData(Free) != null) item.SetData(Free, null);
                if (_profiling && _operations + _inputs == 0) _holder = "girdi";
                Busy(ref _inputs, +1);
                hold.Dispose();   // (the input's own hold stays)
                // what comes after a move is handled after it: a part let go is where the pointer let it go
                if (_moveOwed && !IsMove(item.Input))
                {
                    Turns.Paid(Moved);
                    RaiseMove();
                }
            };
            manager.PostNotifyInput += (_, e) =>
            {
                object? free = e.StagingItem.GetData(Free);
                if (free == null) Busy(ref _inputs, -1);
                else if (ReferenceEquals(free, Act)) _acts--;
            };
        }

        private static bool IsMove(InputEventArgs input) => input.RoutedEvent == Mouse.PreviewMouseMoveEvent || input.RoutedEvent == Mouse.MouseMoveEvent;

        /// <summary>
        /// Whether an input is handled without the gate: the window's own report of a move and the question for the cursor, in which
        /// the app only lights up what the pointer comes over; a move while a view's camera is dragged, which the frame reads for
        /// itself; and a move that found a step under way, which goes no further. Of one that got the gate, <paramref name="hold"/> is it.
        /// </summary>
        private static bool GoesFree(InputEventArgs input, out Holding hold)
        {
            hold = default;
            if (input.RoutedEvent == Mouse.QueryCursorEvent || ReportsMove(input)) return true;
            if (!IsMove(input)) return false;
            if (TurnsCamera?.Invoke() == true) return true;
            if (_operations + _inputs > 0) return false;   // held already
            if (TryHold(false, MoveWait, out hold, "SimThread", "girdi")) return false;
            input.Handled = true;
            _movedPen = (input as MouseEventArgs)?.StylusDevice;
            _moveOwed = true;
            Turns.Owe(Moved, false);
            return true;
        }

        /// <summary>The pointer's move that was dropped, to where it is now (with the gate held).</summary>
        private static void RaiseMove()
        {
            _moveOwed = false;
            InputManager.Current.ProcessInput(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount, _movedPen) { RoutedEvent = Mouse.PreviewMouseMoveEvent });
        }

        // The window's raw reports are WPF's own: what one says is read by its names, and one that cannot be read holds the gate.
        // (the self-test asks it of reports it makes: another version of WPF may name them otherwise)
        private static PropertyInfo? _report, _actions;
        private static int _moves, _wheel, _press, _release, _hold;

        internal static bool ReportsMove(InputEventArgs input) => Says(input) is var says && says != 0 && (says & ~_moves) == 0;

        /// <summary>What a report of the mouse says, as WPF's flags; 0 for any other input.</summary>
        private static int Says(InputEventArgs input)
        {
            if (input.RoutedEvent?.Name is not ("PreviewInputReport" or "InputReport")) return 0;
            try
            {
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                if (_report?.DeclaringType != input.GetType()) _report = input.GetType().GetProperty("Report", any);
                if (_report?.GetValue(input) is not { } report || report.GetType().Name != "RawMouseInputReport") return 0;
                if (_actions == null)
                {
                    _actions = report.GetType().GetProperty("Actions", any);
                    int Flags(params string[] names) => _actions == null ? 0 : names.Aggregate(0, (all, name) => all | Convert.ToInt32(Enum.Parse(_actions.PropertyType, name)));
                    _moves = Flags("AbsoluteMove", "RelativeMove", "VirtualDesktopMove", "QueryCursor");
                    _hold = Flags("CancelCapture", "Activate", "Deactivate");   // the window has the pointer, or no longer
                    _wheel = Flags("VerticalWheelRotate");
                    _press = Flags("Button2Press", "Button3Press");   // (the right and the middle one)
                    _release = Flags("Button2Release", "Button3Release");
                }

                return Convert.ToInt32(_actions?.GetValue(report));
            }
            catch (Exception ex) when (ex is ArgumentException or TargetInvocationException or AmbiguousMatchException or OverflowException)
            {
                return 0;
            }
        }
    }
}
