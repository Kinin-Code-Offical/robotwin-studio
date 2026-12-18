using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [sense] World sensors in a running world: <see cref="WorldSensing"/> samples line sensors,
    /// LiDARs, GPS, IMUs, compasses and encoders after every step; GPS NMEA goes to the UART of the
    /// board its TX is wired to; ESP32 boards get their camera through the esp_camera bridge.
    /// </summary>
    public sealed partial class WorldSession
    {
        private readonly List<(string FullRef, Hmc5883l Device, string? HardIron)> _compassDevices = new List<(string, Hmc5883l, string?)>();
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _senseNotes = new System.Collections.Concurrent.ConcurrentQueue<string>();

        /// <summary>Sensor sampling of the running world (null when stopped). <c>Sensing.Sensors</c> is the read API for bridges.</summary>
        public WorldSensing? Sensing { get; private set; }

        // [d15-2] Camera frames in lockstep with the simulation: when a camera's next frame is due, the simulation thread
        // stops at that simulated instant until the frame has been drawn, so what a camera sees (and what the code does
        // with it) no longer depends on how fast the computer draws. A view that cannot draw (minimised) lets the world
        // go on after half a second, the frame then late as before.
        private volatile bool _cameraHold;
        private long _cameraHoldSince;

        private bool CameraDue()
        {
            var sensing = Sensing;
            var sim = Simulator;
            if (sensing == null || sim == null || sensing.Cameras.Count == 0) return false;
            double t = sim.Time;
            foreach (var cam in sensing.Cameras)
                if (cam.Due(t)) return true;
            return false;
        }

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

        /// <summary>Raised when sensing (re)starts with a new world.</summary>
        public event Action<WorldSensing>? SensingStarted;

        private void StartSense()
        {
            Sensing = null;
            if (World == null || Circuit == null) return;
            try
            {
                Sensing = WorldSensing.Build(World, Circuit, Physics);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is NullReferenceException)
            {
                AddLog(new SimLogEntry(0, "sensör", "Sensörler kurulamadı: " + ex.Message, AnalogEventKind.Warning));
                return;
            }

            // IMUs and compasses that a board talks to over I²C get the real motion and field of their object.
            var bound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _i2c)
            {
                string objectId = kv.Key.Split('/')[0];
                if (kv.Value is Mpu6050 mpu && bound.Add(objectId + ":imu")) Sensing.BindMpu6050(objectId, mpu);
            }

            foreach (var (fullRef, dev, hi) in _compassDevices)
            {
                string objectId = fullRef.Split('/')[0];
                if (bound.Add(objectId + ":mag")) Sensing.BindCompass(objectId, dev, hi);
            }

            // Stand-alone modules nobody reads still report their values (sensor panel, external bridges).
            foreach (var o in World.Objects.Where(o => o.Kind == WorldObjectKind.Component))
            {
                if (o.PartId == "mpu6050" && bound.Add(o.Id + ":imu")) Sensing.BindMpu6050(o.Id, new Mpu6050());
                if (o.PartId == SensingParts.CompassId && bound.Add(o.Id + ":mag")) Sensing.BindCompass(o.Id, new Hmc5883l(), o.Parameters.TryGetValue("hardiron", out var h) ? h : null);
            }

            // [uart-pins] a GPS's NMEA goes out on its TX pin bit by bit: the UART RX it is wired to reads it from the wire
            int n = Sensing.Cameras.Count;
            if (n > 0) AddLog(new SimLogEntry(0, "kamera", $"{n} kamera: dünya kendi çözünürlük ve kare hızlarıyla çiziliyor", AnalogEventKind.StateChange));
            _rosLink?.AttachSensors(Sensing?.Sensors);   // [ros-sense]
            if (Sensing != null) SensingStarted?.Invoke(Sensing);
        }

        private void AdvanceSense(double dt)
        {
            if (Sensing != null && Simulator != null)
            {
                if (Sensing.ReadsBodies) Physics?.WaitBodies();   // [yan-yana] the readings are the bodies' own
                Sensing.Advance(Simulator.Time, dt, Simulator);
            }
            while (_senseNotes.TryDequeue(out var note)) AddLog(new SimLogEntry(Time, "kamera", note, AnalogEventKind.StateChange));
        }

        private void StopSense()
        {
            Sensing = null;
            _compassDevices.Clear();
        }

        /// <summary>I²C protocol models of the sensing parts (called from AttachI2c for parts it does not know).</summary>
        private II2cDevice? SenseI2c(string partId, IReadOnlyDictionary<string, string> parameters, byte address, string fullRef)
        {
            if (partId != SensingParts.CompassId) return null;
            var dev = new Hmc5883l(address == 0 ? (byte)0x1E : address);
            _compassDevices.Add((fullRef, dev, parameters.TryGetValue("hardiron", out var h) ? h : null));
            return dev;
        }

        /// <summary>ESP32 camera requests (esp_camera.h) go to the camera whose "host" is this board, or the first free one.</summary>
        private void AttachCamera(Esp32CoSimulation cosim, WorldProgrammable prog)
        {
            string board = prog.ObjectId;
            var bridge = new Esp32CameraBridge(cosim.Radio, () =>
            {
                var cams = Sensing?.Cameras;
                if (cams == null) return null;
                var mine = cams.FirstOrDefault(c => string.Equals(c.Host, board, StringComparison.OrdinalIgnoreCase));
                if (mine != null) return mine;
                var free = cams.FirstOrDefault(c => c.Host == null && c.Spec.Interface == "DVP") ?? cams.FirstOrDefault(c => c.Host == null);
                if (free != null) free.Host = board;
                return free;
            });
            // Called on the sketch thread: the message is logged on the next step.
            bridge.Initialized += (cam, rc) => _senseNotes.Enqueue(rc == 0
                ? $"{cam.Object.Name}: esp_camera_init tamam ({cam.Width}×{cam.Height} {cam.Format}, en çok {cam.TargetFps:0.#} fps)"
                : $"{cam.Object.Name}: esp_camera_init başarısız (kamerada besleme yok)");
            cosim.Radio = bridge;
        }
    }
}
