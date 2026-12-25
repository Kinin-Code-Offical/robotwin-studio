using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>What a run tells its cameras: which there are, whose they are, where each looks from and what becomes of its picture.</summary>
    internal interface ICameraCarrier
    {
        IReadOnlyList<CameraUnit> Cameras { get; }

        /// <summary>The camera a board's sketch reads; null: none.</summary>
        CameraUnit? CameraFor(string board);

        /// <summary>Where a camera's lens is this moment and how it is turned (it looks along +X, +Z up).</summary>
        (Vec3 Eye, Quat Turned) LensOf(CameraUnit camera);

        /// <summary>Gives the camera its drawn picture, in the light there and as it turns.</summary>
        void Take(CameraUnit camera, byte[] bgra, double time);

        /// <summary>What the picture leaves out: the vehicle that carries the camera; null: nothing.</summary>
        string? CarrierOf(CameraUnit camera);
    }

    /// <summary>
    /// [esp-kamera] The cameras an ESP32's sketch reads (esp_camera.h) in a run without a window: the board's requests reach the
    /// run's camera as in the app, and a sketch that waits for a picture gets one, at most as often as the camera makes them.
    /// Only the frames a sketch takes are drawn (a camera makes tens a second, a sketch looks at a few), so a camera no sketch
    /// reads costs nothing. [arac-kamera] A world, a vehicle and a bare circuit all run this one.
    /// </summary>
    internal sealed class RunnerCameras
    {
        /// <summary>How far a camera sees (m).</summary>
        private const double Reach = 50;

        private readonly SimRunner _runner;
        private readonly ICameraCarrier _carrier;

        // What the driver said, on the sketch's thread: an event at the next step.
        private readonly ConcurrentQueue<(CameraUnit Camera, int Result)> _starts = new ConcurrentQueue<(CameraUnit, int)>();

        public RunnerCameras(SimRunner runner, ICameraCarrier carrier) => (_runner, _carrier) = (runner, carrier);

        /// <summary>The frames drawn so far.</summary>
        public long Frames { get; private set; }

        /// <summary>A run begins: its boards' camera requests go to the run's cameras.</summary>
        public void Attach()
        {
            while (_starts.TryDequeue(out _))
            {
            }

            Frames = 0;
            if (_carrier.Cameras.Count == 0) return;
            foreach (var board in _runner.Boards)
            {
                if (!(board.Esp is { } cosim)) continue;
                string id = board.ObjectId;
                var bridge = new Esp32CameraBridge(cosim.Radio, () => _carrier.CameraFor(id));
                bridge.Initialized += (camera, result) => _starts.Enqueue((camera, result));
                cosim.Radio = bridge;
            }
        }

        /// <summary>The pictures the sketches wait for, of this moment.</summary>
        public void Draw()
        {
            if (_runner.Simulator == null || _carrier.Cameras.Count == 0) return;
            double time = _runner.Simulator.Time;
            while (_starts.TryDequeue(out var said))
            {
                var cam = said.Camera;
                string fps = cam.TargetFps.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
                _runner.AddEvent(said.Result == 0
                    ? new RunnerEvent(time, cam.Name, RunnerEventKind.Info, $"esp_camera_init tamam ({cam.Width}×{cam.Height} {cam.Format}, en çok {fps} fps)")
                        { Code = EventCodes.FirmwareLog, English = $"esp_camera_init done ({cam.Width}×{cam.Height} {cam.Format}, at most {fps} fps)" }
                    : new RunnerEvent(time, cam.Name, RunnerEventKind.Warning, "esp_camera_init başarısız (kamerada besleme yok)")
                        { Code = EventCodes.FirmwareLog, English = "esp_camera_init failed (the camera has no supply)" });
            }

            if (!_runner.Options.DrawsCameras) return;   // [per-surec] the host's own scene draws them
            foreach (var cam in _carrier.Cameras)
                if (cam.DriverActive && cam.Wanted && cam.Due(time)) Shoot(cam, time);
        }

        /// <summary>
        /// [arac-kamera] A camera's picture for one who reads it from outside, as a Pi reads its own: a new one when the camera
        /// has one by now; the last its sketch took where a sketch reads it (one reads a camera, and looking on changes nothing).
        /// </summary>
        public CameraReading? Picture(CameraUnit cam)
        {
            if (!cam.Powered) return new CameraReading { ObjectId = cam.Id, Name = cam.Name, Model = cam.Spec.Name, Time = _runner.Simulator?.Time ?? 0, Powered = false };
            if (!cam.DriverActive && _runner.Options.DrawsCameras && _runner.Simulator is { } sim && cam.Due(sim.Time)) Shoot(cam, sim.Time);
            return cam.Latest;
        }

        private void Shoot(CameraUnit cam, double time)
        {
            var (eye, q) = _carrier.LensOf(cam);
            // (just in front of the lens: the camera's own body is not in the picture)
            var picture = RayCamera.Render(_runner, eye + q.Rotate(Vec3.UnitX) * 0.001, q, cam.Width, cam.Height, cam.HorizontalFovDeg, Reach, CameraOutput.Rgb,
                _carrier.CarrierOf(cam), cam.Name, shadows: true);
            _carrier.Take(cam, Bgra(Convert.FromBase64String(picture["data"]!.GetValue<string>())), time);
            Frames++;
        }

        private static byte[] Bgra(byte[] rgb)
        {
            var b = new byte[rgb.Length / 3 * 4];
            for (int i = 0, k = 0; i + 2 < rgb.Length; i += 3, k += 4) (b[k], b[k + 1], b[k + 2], b[k + 3]) = (rgb[i + 2], rgb[i + 1], rgb[i], 255);
            return b;
        }
    }
}
