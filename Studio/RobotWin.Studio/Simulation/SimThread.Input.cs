using System;
using System.Reflection;
using System.Windows.Input;

namespace RobotWin.Studio.Simulation
{
    // [kare-beklemez] The window's input and the gate. A click, a key, the wheel hold it while they are handled, as they may
    // change the run. The pointer's moves come a hundred times a second and more, and each says all there is to say: where the
    // pointer is now. One that would have to wait for a step under way is dropped, and one is raised again as soon as the step
    // is over. Waiting for every one of them, a pointer that only crossed the window held the frames of a heavy world up.
    internal static partial class SimThread
    {
        /// <summary>How long a move of the pointer waits for the gate (seconds): the usual piece of a run that keeps up.</summary>
        private const double MoveWait = 0.001;

        private static readonly object Free = new object();   // on an input that is handled without the gate
        private static readonly Action Moved = RaiseMove;
        private static bool _moveOwed;
        private static StylusDevice? _movedPen;

        /// <summary>Whether the pointer's moves turn or pan a view's camera and do nothing else now (the app says how it is known).</summary>
        public static Func<bool>? TurnsCamera { get; set; }

        private static void WatchInput(InputManager manager)
        {
            manager.PreNotifyInput += (_, e) =>
            {
                var item = e.StagingItem;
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
                if (e.StagingItem.GetData(Free) == null) Busy(ref _inputs, -1);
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
        private static int _moves;

        internal static bool ReportsMove(InputEventArgs input)
        {
            if (input.RoutedEvent?.Name is not ("PreviewInputReport" or "InputReport")) return false;
            try
            {
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                if (_report?.DeclaringType != input.GetType()) _report = input.GetType().GetProperty("Report", any);
                if (_report?.GetValue(input) is not { } report || report.GetType().Name != "RawMouseInputReport") return false;
                if (_actions == null)
                {
                    _actions = report.GetType().GetProperty("Actions", any);
                    foreach (string name in new[] { "AbsoluteMove", "RelativeMove", "VirtualDesktopMove", "QueryCursor" })
                        if (_actions != null) _moves |= Convert.ToInt32(Enum.Parse(_actions.PropertyType, name));
                }

                int says = Convert.ToInt32(_actions?.GetValue(report));
                return says != 0 && (says & ~_moves) == 0;
            }
            catch (Exception ex) when (ex is ArgumentException or TargetInvocationException or AmbiguousMatchException or OverflowException)
            {
                return false;
            }
        }
    }
}
