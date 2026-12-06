using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Audio
{
    /// <summary>
    /// Turns the running simulation into sound: motors whine with their speed and load,
    /// servos buzz while their gear train moves, active buzzers beep, relays click when
    /// their contacts change over, hot parts sizzle and failing parts pop, bang or spark.
    /// One instance per simulation session; voices are keyed by device id under a prefix.
    /// [objs] With <see cref="Locate"/> and <see cref="Listener"/> set, every sound is heard
    /// from where its device is in the 3D world, relative to the camera.
    /// </summary>
    public sealed class SimSounds
    {
        private readonly string _prefix;
        private readonly Dictionary<string, bool> _relays = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _servoAngles = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> _active = new HashSet<string>(StringComparer.Ordinal);
        private DateTime _lastShot;

        public SimSounds(string prefix)
        {
            _prefix = prefix;
        }

        /// <summary>[objs] Where a device (or object) is in the world and how fast it moves; null = not placed (centred).</summary>
        public Func<string, (Vec3 Position, Vec3 Velocity)?>? Locate { get; set; }

        /// <summary>[objs] The ears (3D camera); null = everything centred, as before.</summary>
        public AudioListener? Listener { get; set; }

        /// <summary>[objs] Device or object id the overheating sizzle comes from.</summary>
        public string? HotSource { get; set; }

        /// <summary>[objs] How a sound from this device/object reaches the listener.</summary>
        public SpatialMix MixFor(string? source)
        {
            if (source == null || Locate == null || Listener is not { } ear) return SpatialMix.Centre;
            var at = Locate(source);
            return at is { } a ? SpatialAudio.Compute(ear, a.Position, a.Velocity) : SpatialMix.Centre;
        }

        private void Place(string key, string? source)
        {
            if (Locate == null || Listener == null) return;
            Engine.SetSpatial(key, MixFor(source));
        }

        private static SoundEngine Engine => SoundEngine.Shared;

        private static bool On
        {
            get
            {
                var s = AppSettings.Current;
                Engine.Enabled = s.Sound;
                Engine.Volume = Math.Max(0, Math.Min(1, s.Volume));
                return s.Sound && s.Volume > 0;
            }
        }

        /// <summary>
        /// [ses] The pressure that plays at full scale (Pa rms): 0.2 Pa, 80 dB, a loud room. A world source plays at its
        /// pressure half a metre away (the spatial mix's reference distance) over this, and falls as 1/r from there.
        /// </summary>
        public const double FullScale = 0.2;

        /// <summary>[ses] The most world sources heard at once (the loudest).</summary>
        public const int MostSources = 12;

        private readonly HashSet<string> _worldActive = new HashSet<string>(StringComparer.Ordinal);
        private double _ringsHeardTo = double.NegativeInfinity;

        /// <summary>
        /// [ses] The world's own sound, as the core makes it (Sandbox/Sensing/WorldSensing.Sound.cs): every source's tones at
        /// their pressure, heard from where they are, and the rings of impacts since the last frame. Called once a frame, after
        /// <see cref="Update"/> with <c>world: true</c> (the circuit's motors and buzzers are among these sources then).
        /// </summary>
        public void UpdateWorld(WorldSensing? sensing, double speed)
        {
            if (!On || sensing == null)
            {
                Engine.Silence(_prefix + "src:");
                return;
            }

            double pitch = Math.Max(0.25, Math.Min(2.0, speed));
            _worldActive.Clear();
            foreach (var s in sensing.SoundSources().OrderByDescending(x => x.Pascal).Take(MostSources))
            {
                if (s.Tones.Count == 0) continue;
                string key = _prefix + "src:" + s.Key;
                double gain = s.Pascal / SpatialAudio.ReferenceDistance / FullScale;
                var weights = s.Tones.Select(t => t.Pascal).ToArray();
                var timbre = s.Kind is "propeller" or "fan" ? Timbre.Blade : Timbre.Tones;
                Engine.SetTones(key, timbre, s.Tones[0].Hz * pitch, gain, weights);
                if (Listener is { } ear) Engine.SetSpatial(key, SpatialAudio.Compute(ear, s.At, Locate?.Invoke(s.Object.Id)?.Velocity ?? default));
                _worldActive.Add(key);
            }

            Engine.Silence(_prefix + "src:", _worldActive);

            double newest = _ringsHeardTo;
            foreach (var ring in sensing.ImpactRings)
            {
                if (ring.Time <= _ringsHeardTo) continue;
                newest = Math.Max(newest, ring.Time);
                double gain = ring.Pascal / SpatialAudio.ReferenceDistance / FullScale;
                if (gain < 1e-3) continue;
                var mix = Listener is { } ear ? SpatialAudio.Compute(ear, ring.At) : SpatialMix.Centre;
                Engine.Ring(ring.Hz * pitch, ring.Decay / pitch, gain, mix);
            }

            _ringsHeardTo = newest;
        }

        /// <summary>Updates continuous voices from the device states (called once per rendered frame).</summary>
        /// <param name="devices">Every device of the running circuit.</param>
        /// <param name="speed">Simulation speed (sound pitch follows sim time).</param>
        /// <param name="hottestC">Hottest part temperature, or NaN.</param>
        /// <param name="world">[ses] In a world: its motors and buzzers sound from the world's sources (<see cref="UpdateWorld"/>).</param>
        public void Update(IEnumerable<AnalogDevice> devices, double speed, double hottestC = double.NaN, bool world = false)
        {
            if (!On)
            {
                Silence();
                return;
            }

            _active.Clear();
            int motors = 0, servos = 0, buzzers = 0, arcs = 0;
            double pitch = Math.Max(0.25, Math.Min(2.0, speed));
            foreach (var d in devices)
            {
                string key = _prefix + d.Id;
                switch (d)
                {
                    case DcMotor m when !world && !m.IsFailed && motors < 6:
                    {
                        double rpm = Math.Abs(m.AngularVelocity) * 60 / (2 * Math.PI);
                        if (rpm < 60) break;
                        // Commutator frequency: 3 slots × 2 brushes per motor revolution.
                        double f = rpm / 60.0 * 6.0 * pitch;
                        double load = Math.Min(1, Math.Abs(m.Current) / 0.8);
                        double gain = Math.Min(0.5, 0.12 + 0.35 * Math.Min(1, rpm / 12000)) * (0.7 + 0.3 * load);
                        Engine.SetVoice(key, Timbre.Motor, f, gain, load);
                        Place(key, d.Id);   // [objs]
                        _active.Add(key);
                        motors++;
                        break;
                    }

                    case Servo s when !s.IsFailed && servos < 6:
                    {
                        double prev = _servoAngles.TryGetValue(d.Id, out var a) ? a : s.AngleDeg;
                        _servoAngles[d.Id] = s.AngleDeg;
                        bool moving = Math.Abs(s.AngleDeg - prev) > 0.05 || s.SupplyCurrent > s.MovingCurrent * 0.6;
                        if (!moving) break;
                        double load = Math.Min(1, s.SupplyCurrent / Math.Max(1e-3, s.StallCurrent));
                        Engine.SetVoice(key, Timbre.Gear, (180 + 220 * load) * pitch, 0.18 + 0.2 * load, load);
                        Place(key, d.Id);   // [objs]
                        _active.Add(key);
                        servos++;
                        break;
                    }

                    case Buzzer b when !world && !b.IsFailed && buzzers < 4:
                        if (b.Loudness <= 0) break;
                        Engine.SetVoice(key, Timbre.Square, 2400, 0.25 * b.Loudness);
                        Place(key, d.Id);   // [objs]
                        _active.Add(key);
                        buzzers++;
                        break;

                    // [tel-isinma] an arc across a melted wire, a fuse, a filament or opening contacts
                    case RobotTwin.CoreSim.Analog.Devices.HeatedWire { Arcing: true } w when arcs < 4:
                        ArcVoice(key, w.Current, d.Id);
                        arcs++;
                        break;
                    case RobotTwin.CoreSim.Analog.Devices.Switch { Arcing: true } sw when arcs < 4:
                        ArcVoice(key, sw.Current, d.Id);
                        arcs++;
                        break;

                    case Relay r:
                    {
                        bool on = r.Energized;
                        if (_relays.TryGetValue(d.Id, out var was) && was != on) Shot(OneShot.Click, on ? 0.9 : 0.6, d.Id);
                        _relays[d.Id] = on;
                        break;
                    }
                }
            }

            if (!double.IsNaN(hottestC) && hottestC > 110)
            {
                string key = _prefix + "~sizzle";
                Engine.SetVoice(key, Timbre.Sizzle, 900, Math.Min(0.35, (hottestC - 110) / 200.0));
                Place(key, HotSource);   // [objs]
                _active.Add(key);
            }

            // Fade voices whose device went quiet this frame.
            Engine.Silence(_prefix, _active);
        }

        /// <summary>An arc's voice, louder and harsher with its current.</summary>
        private void ArcVoice(string key, double amps, string id)
        {
            double load = Math.Min(1, Math.Abs(amps) / 20);
            Engine.SetVoice(key, Timbre.Arc, 100, Math.Min(0.6, 0.25 + 0.35 * load), load);
            Place(key, id);
            _active.Add(key);
        }

        /// <summary>One-shot for a simulation event (part failure, contact, impact).</summary>
        public void OnEvent(AnalogEventKind kind, string deviceId, string message, AnalogDevice? device = null)
        {
            if (kind != AnalogEventKind.Failure || !On) return;
            string text = message.ToLowerInvariant();
            if (deviceId.StartsWith("cable:", StringComparison.Ordinal) || text.Contains("kablo") || text.Contains("sigorta"))
            {
                Shot(OneShot.Spark, 0.9, deviceId);
                Shot(OneShot.Hiss, 0.5, deviceId);
            }
            else if (device is Capacitor || text.Contains("kondansat") || text.Contains("patla") || text.Contains("dielektrik"))
            {
                Shot(OneShot.Bang, 1.0, deviceId);
                Shot(OneShot.Hiss, 0.6, deviceId);
            }
            else
            {
                Shot(OneShot.Pop, 0.9, deviceId);
                Shot(OneShot.Crackle, 0.5, deviceId);
            }
        }

        /// <summary>A mechanical knock (impact of the given strength in g).</summary>
        public void Impact(double g, string? source = null)
        {
            if (!On) return;
            Shot(OneShot.Click, Math.Min(1, 0.25 + g / 120), source);
        }

        public void Silence()
        {
            Engine.Silence(_prefix);
            _servoAngles.Clear();
        }

        public void Reset()
        {
            Silence();
            _relays.Clear();
            _ringsHeardTo = double.NegativeInfinity;
        }

        private void Shot(OneShot kind, double gain, string? source = null)
        {
            // Many parts failing in the same instant would otherwise add up to a wall of noise.
            var now = DateTime.UtcNow;
            if ((now - _lastShot).TotalMilliseconds < 25 && kind != OneShot.Hiss && kind != OneShot.Crackle) return;
            _lastShot = now;
            Engine.Play(kind, gain, MixFor(source));   // [objs] heard from where it happened
        }
    }
}
