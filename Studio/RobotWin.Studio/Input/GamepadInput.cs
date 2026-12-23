using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Sandbox.Radio;

namespace RobotWin.Studio.Input
{
    /// <summary>A controller the Studio can read: a real pad on the PC or the on-screen virtual pad.</summary>
    public interface IGamepadSource : IDisposable
    {
        /// <summary>Stable id ("xinput:0", "sony:&lt;device path&gt;", "virtual").</summary>
        string Id { get; }

        /// <summary>Shown to the user ("DualSense (Bluetooth)", "Xbox kumanda (XInput 1)").</summary>
        string Name { get; }

        /// <summary>"dualsense", "dualshock4", "xinput" or "virtual".</summary>
        string Kind { get; }

        bool IsConnected { get; }

        /// <summary>Copies the latest report into <paramref name="into"/> (Bluepad32 units). False when the pad is gone.</summary>
        bool Read(GamepadState into);

        /// <summary>Lightbar / player LEDs / rumble the ESP32 asked for (best effort on real hardware).</summary>
        void SetFeedback(GamepadFeedback feedback, double simulationTime);
    }

    /// <summary>The on-screen pad: whatever <see cref="VirtualGamepad"/> controls (mouse / keyboard) write.</summary>
    public sealed class VirtualGamepadSource : IGamepadSource
    {
        public static VirtualGamepadSource Instance { get; } = new VirtualGamepadSource();

        /// <summary>Current state; written by the virtual pad control on the UI thread.</summary>
        public GamepadState State { get; } = new GamepadState();

        /// <summary>Last feedback from the paired ESP32 (the control draws the lightbar from it).</summary>
        public GamepadFeedback Feedback { get; } = new GamepadFeedback();

        public string Id => "virtual";
        public string Name => "Sanal kumanda (ekran / klavye)";
        public string Kind => "virtual";
        public bool IsConnected => true;

        public event Action? FeedbackChanged;

        public bool Read(GamepadState into)
        {
            into.CopyFrom(State);
            return true;
        }

        public void SetFeedback(GamepadFeedback f, double simulationTime)
        {
            Feedback.Red = f.Red;
            Feedback.Green = f.Green;
            Feedback.Blue = f.Blue;
            Feedback.ColorSet = f.ColorSet;
            Feedback.PlayerLeds = f.PlayerLeds;
            Feedback.WeakMotor = f.Rumbling(simulationTime) ? f.WeakMotor : (byte)0;
            Feedback.StrongMotor = f.Rumbling(simulationTime) ? f.StrongMotor : (byte)0;
            FeedbackChanged?.Invoke();
        }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Finds controllers connected to this PC without extra packages: XInput (xinput1_4.dll)
    /// for Xbox-style pads and raw HID (hid.dll / setupapi.dll) for Sony DualSense /
    /// DualShock 4 over USB or Bluetooth. Rescans at most every two seconds.
    /// </summary>
    public static class GamepadInputs
    {
        private static readonly List<IGamepadSource> Sources = new List<IGamepadSource>();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static double _lastScan = double.NegativeInfinity;

        public static string? LastError { get; private set; }

        /// <summary>Real controllers found on the PC (not including the virtual pad).</summary>
        public static IReadOnlyList<IGamepadSource> Connected
        {
            get
            {
                Rescan(false);
                lock (Sources) return Sources.Where(s => s.IsConnected).ToList();
            }
        }

        private static readonly object Scanning = new object();
        private static int _scanAsked;

        /// <summary>
        /// Looks for controllers plugged in or pulled out. <paramref name="force"/>: now, on the caller's thread (someone
        /// pressed a button for it). Otherwise at most every two seconds, and [kumanda-tarama] in the background: a world with
        /// no real controller asks at every frame whether one has come, and the look itself (every HID device of the PC, four
        /// XInput places) took 11 ms, at times 63, on the thread that draws, with the run waiting for it. The first look of
        /// all is the caller's own, so whoever asks first is told what is there.
        /// </summary>
        public static void Rescan(bool force)
        {
            double now = Clock.Elapsed.TotalSeconds;
            if (!force && now - _lastScan < 2.0) return;
            bool first = double.IsNegativeInfinity(_lastScan);
            _lastScan = now;
            if (force || first)
            {
                Scan();
                return;
            }

            if (System.Threading.Interlocked.Exchange(ref _scanAsked, 1) != 0) return;   // one is on its way
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    Scan();
                }
                finally
                {
                    System.Threading.Volatile.Write(ref _scanAsked, 0);
                }
            });
        }

        private static void Scan()
        {
            lock (Scanning)   // one look at a time; the list itself is held only to read it and to change it
            {
                try
                {
                    List<IGamepadSource> known;
                    lock (Sources) known = Sources.ToList();
                    var gone = known.Where(s => !s.IsConnected).ToList();
                    foreach (var dead in gone) known.Remove(dead);
                    var come = new List<IGamepadSource>();
                    foreach (var path in SonyHidGamepad.Enumerate())
                    {
                        if (known.Any(s => s.Id == "sony:" + path.Path)) continue;
                        var pad = SonyHidGamepad.Open(path.Path, path.ProductId);
                        if (pad != null) come.Add(pad);
                    }

                    for (int i = 0; i < 4; i++)
                    {
                        if (known.Any(s => s.Id == "xinput:" + i)) continue;
                        if (XInputGamepad.IsPresent(i)) come.Add(new XInputGamepad(i));
                    }

                    lock (Sources)
                    {
                        foreach (var dead in gone) Sources.Remove(dead);
                        Sources.AddRange(come);
                    }

                    foreach (var dead in gone) dead.Dispose();
                    LastError = null;
                }
                catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is System.ComponentModel.Win32Exception || ex is System.IO.IOException)
                {
                    LastError = Shell.Lang.Of(ex);
                }
            }
        }

        /// <summary>
        /// The source for a controller object's "source" parameter: "sanal" = virtual pad,
        /// "dualsense" = first Sony pad, "xinput" = first XInput pad, "otomatik" = Sony, then XInput, then virtual.
        /// </summary>
        public static IGamepadSource Resolve(string? source)
        {
            string s = (source ?? "otomatik").Trim().ToLowerInvariant();
            if (s == "sanal" || s == "virtual") return VirtualGamepadSource.Instance;
            var real = Connected;
            IGamepadSource? pick = s switch
            {
                "dualsense" or "sony" or "dualshock4" => real.FirstOrDefault(r => r.Kind == "dualsense" || r.Kind == "dualshock4"),
                "xinput" or "xbox" => real.FirstOrDefault(r => r.Kind == "xinput"),
                _ => real.FirstOrDefault(r => r.Kind == "dualsense" || r.Kind == "dualshock4") ?? real.FirstOrDefault()
            };
            return pick ?? VirtualGamepadSource.Instance;
        }

        /// <summary>Stick deadzone + rescale (-1…1).</summary>
        internal static double Dead(double v, double zone)
        {
            double a = Math.Abs(v);
            if (a <= zone) return 0;
            return Math.Sign(v) * Math.Min(1.0, (a - zone) / (1.0 - zone));
        }
    }
}
