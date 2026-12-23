using System;
using System.Collections.Concurrent;
using System.Linq;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [esp-kamera] The cameras an ESP32's sketch reads (esp_camera.h) in a run without a window: the board's requests reach the
    /// world's camera as in the app, and a sketch that waits for a picture gets one, at most as often as the camera makes them.
    /// Only the frames a sketch takes are drawn (a camera makes tens a second, a sketch looks at a few), so a camera no sketch
    /// reads costs nothing.
    /// </summary>
    public sealed partial class WorldRunner
    {
        /// <summary>How far a camera sees (m).</summary>
        private const double CameraReach = 50;

        // What the driver said, on the sketch's thread: an event at the next step.
        private readonly ConcurrentQueue<(CameraUnit Camera, int Result)> _cameraStarts = new ConcurrentQueue<(CameraUnit, int)>();

        /// <summary>The frames drawn for the sketches so far.</summary>
        public long CameraFrames { get; private set; }

        private void AttachCameras()
        {
            while (_cameraStarts.TryDequeue(out _))
            {
            }

            CameraFrames = 0;
            if (Sensing is not { } sensing || sensing.Cameras.Count == 0) return;
            foreach (var board in Boards)
            {
                if (!(board.Esp is { } cosim)) continue;
                string id = board.ObjectId;
                var bridge = new Esp32CameraBridge(cosim.Radio, () => Sensing?.CameraFor(id));
                bridge.Initialized += (camera, result) => _cameraStarts.Enqueue((camera, result));
                cosim.Radio = bridge;
            }
        }

        private void DrawCameras()
        {
            if (Sensing is not { } sensing || Simulator == null || sensing.Cameras.Count == 0) return;
            double time = Simulator.Time;
            while (_cameraStarts.TryDequeue(out var said))
            {
                var cam = said.Camera;
                string fps = cam.TargetFps.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
                AddEvent(said.Result == 0
                    ? new RunnerEvent(time, cam.Object.Name, RunnerEventKind.Info, $"esp_camera_init tamam ({cam.Width}×{cam.Height} {cam.Format}, en çok {fps} fps)")
                        { Code = EventCodes.FirmwareLog, English = $"esp_camera_init done ({cam.Width}×{cam.Height} {cam.Format}, at most {fps} fps)" }
                    : new RunnerEvent(time, cam.Object.Name, RunnerEventKind.Warning, "esp_camera_init başarısız (kamerada besleme yok)")
                        { Code = EventCodes.FirmwareLog, English = "esp_camera_init failed (the camera has no supply)" });
            }

            if (!Options.DrawsCameras) return;   // [per-surec] the host's own scene draws them
            foreach (var cam in sensing.Cameras)
            {
                if (!cam.DriverActive || !cam.Wanted || !cam.Due(time)) continue;
                Physics?.WaitBodies();   // [yan-yana] the picture is of this moment
                var (eye, forward, _, q) = sensing.CameraFrame(cam);
                var turn = q.InverseRotate(sensing.Motion(cam.Object).Item2);
                // (just in front of the lens: the camera's own body is not in the picture)
                var picture = RayCamera.Render(this, eye + forward * 0.001, q, cam.Width, cam.Height, cam.HorizontalFovDeg, CameraReach, CameraOutput.Rgb, null, cam.Object.Name, shadows: true);
                cam.Submit(Bgra(Convert.FromBase64String(picture["data"]!.GetValue<string>())), cam.Width, cam.Height, time,
                    new CameraMotion { Yaw = turn.Z, Pitch = turn.Y, Roll = turn.X }, sensing.RoomLux, sensing.Sensors, sensing.CameraDepth(cam, cam.Width, cam.Height));
                CameraFrames++;
            }
        }

        private static byte[] Bgra(byte[] rgb)
        {
            var b = new byte[rgb.Length / 3 * 4];
            for (int i = 0, k = 0; i + 2 < rgb.Length; i += 3, k += 4) (b[k], b[k + 1], b[k + 2], b[k + 3]) = (rgb[i + 2], rgb[i + 1], rgb[i], 255);
            return b;
        }
    }
}
