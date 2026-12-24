using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] The sensors of a run in this process.</summary>
    internal sealed class RunnerSensing : IEngineSensing
    {
        private readonly WorldRunner _run;
        private readonly WorldSensing _sensing;
        private readonly List<SensorReading> _kept = new List<SensorReading>();
        private bool _keeps;

        public RunnerSensing(WorldRunner run, WorldSensing sensing) => (_run, _sensing) = (run, sensing);

        private double Now => _run.Simulator?.Time ?? 0;

        public IReadOnlyList<SensorReading> Readings => _sensing.Sensors.All;
        public SensorReading? Of(string objectId) => _sensing.Sensors[objectId];
        public double RoomLux => _sensing.RoomLux;

        public bool Keeps
        {
            get => _keeps;
            set
            {
                if (_keeps == value) return;
                _keeps = value;
                if (value) _sensing.Sensors.Published += Keep;
                else _sensing.Sensors.Published -= Keep;
            }
        }

        private void Keep(SensorReading reading)
        {
            if (!(reading is CameraReading)) _kept.Add(reading);
        }

        public IReadOnlyList<SensorReading> TakeKept()
        {
            if (_kept.Count == 0) return Array.Empty<SensorReading>();
            var taken = _kept.ToArray();
            _kept.Clear();
            return taken;
        }

        public IReadOnlyList<CameraView> Cameras => _sensing.Cameras.Select(ViewOf).ToList();

        private CameraView ViewOf(CameraUnit cam)
        {
            var (eye, forward, up, _) = _sensing.CameraFrame(cam);
            return new CameraView(cam.Object.Id, eye, forward, up, cam.Width, cam.Height, cam.HorizontalFovDeg, cam.VerticalFovDeg);
        }

        public bool PictureDue
        {
            get
            {
                double now = Now;
                foreach (var cam in _sensing.Cameras)
                    if (cam.Due(now)) return true;
                return false;
            }
        }

        public IReadOnlyList<CameraShot> DuePictures(bool all = false)
        {
            double now = Now;
            return _sensing.Cameras.Where(c => all ? c.Powered : c.Due(now)).Select(c => new CameraShot(now, ViewOf(c), _sensing.TurnOf(c))).ToList();
        }

        public void Submit(CameraShot shot, byte[] bgra)
        {
            var view = shot.View;
            if (_sensing.Cameras.FirstOrDefault(c => c.Object.Id == view.Id) is { } cam) _sensing.Submit(cam, bgra, view.Width, view.Height, shot.Time, shot.Motion);
        }

        public IReadOnlyList<SoundReading> Sounds =>
            _sensing.SoundSources().Select(s => new SoundReading(s.Key, s.Object.Id, s.Kind, s.At, s.Tones, s.Pascal)).ToList();

        public IReadOnlyList<RingReading> RingsAfter(double time) =>
            _sensing.ImpactRings.Where(r => r.Time > time).Select(r => new RingReading(r.Time, r.At, r.Pascal, r.Hz, r.Decay)).ToList();
    }
}
