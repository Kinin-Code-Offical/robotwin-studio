using System;
using System.Diagnostics;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Sandbox.Sensing;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [sense] The running world's cameras as the page draws them: the run stands at the instant a camera's frame is due
    /// until it is drawn.
    /// </summary>
    public sealed partial class WorldSession
    {
        // [d15-2] Camera frames in lockstep with the simulation: when a camera's next frame is due, the simulation thread
        // stops at that simulated instant until the frame has been drawn, so what a camera sees (and what the code does
        // with it) no longer depends on how fast the computer draws. A view that cannot draw (minimised) lets the world
        // go on after half a second, the frame then late as before.
        private volatile bool _cameraHold;
        private long _cameraHoldSince;

        private bool CameraDue() => !Windowless && Engine?.Sensing is { PictureDue: true };

        /// <summary>On the simulation thread: holds the world when a frame is due.</summary>
        private bool HoldForCamera()
        {
            if (!CameraDue()) return false;
            _cameraHoldSince = Stopwatch.GetTimestamp();
            _cameraHold = true;
            return true;
        }

        private bool CameraHeld()
        {
            if (!_cameraHold) return false;
            if ((Stopwatch.GetTimestamp() - _cameraHoldSince) / (double)Stopwatch.Frequency < 0.5) return true;
            _cameraHold = false;   // nothing drew it: the world goes on
            return false;
        }

        /// <summary>The scene drew the due camera frames: the simulation goes on.</summary>
        public void CamerasDrawn()
        {
            _cameraHold = false;
            SimThread.Kick();
        }

        /// <summary>A run with sensors begins, before its first step.</summary>
        public event Action? SensingStarted;

        /// <summary>[sensorlog] Every reading of the run's sensors but its cameras' pictures, after the step that made it, on the thread that steps the world.</summary>
        public event Action<SensorReading>? SensorRead;

        private void TellReadings()
        {
            if (Engine?.Sensing is not { } sensing) return;
            sensing.Keeps = SensorRead != null;
            if (!sensing.Keeps) return;
            foreach (var reading in sensing.TakeKept()) SensorRead?.Invoke(reading);
        }

        /// <summary>The run's sensors stand: the page's views of them, the connection to ROS.</summary>
        private void SensingBegins()
        {
            if (Engine?.Sensing is not { } sensing) return;
            int n = sensing.Cameras.Count;
            if (n > 0) AddLog(new SimLogEntry(0, "kamera", $"{n} kamera: dünya kendi çözünürlük ve kare hızlarıyla çiziliyor", AnalogEventKind.StateChange));
            SensingStarted?.Invoke();
            TellReadings();   // a log begun just now has the first step too
        }
    }
}
