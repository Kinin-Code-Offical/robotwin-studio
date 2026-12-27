using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>[ses] One tone of a sound source: its frequency (Hz) and its rms pressure one metre away (Pa).</summary>
    public readonly struct SoundTone
    {
        public SoundTone(double hz, double pascal)
        {
            Hz = hz;
            Pascal = pascal;
        }

        public double Hz { get; }

        public double Pascal { get; }
    }

    /// <summary>[ses] A source of sound in the world now: its object, what it is, where, and its tones at one metre.</summary>
    public sealed class SoundSource
    {
        internal SoundSource(string key, WorldObject obj, string kind, Vec3 at, IReadOnlyList<SoundTone> tones)
        {
            Key = key;
            Object = obj;
            Kind = kind;
            At = at;
            Tones = tones;
        }

        /// <summary>The source's own key (its object's id, a device's id after it), the same from step to step.</summary>
        public string Key { get; }

        public WorldObject Object { get; }

        /// <summary>motor, brushless, stepper, fan, propeller, gears or buzzer.</summary>
        public string Kind { get; }

        public Vec3 At { get; }

        public IReadOnlyList<SoundTone> Tones { get; }

        /// <summary>All its tones together (rms Pa at one metre).</summary>
        public double Pascal => Math.Sqrt(Tones.Sum(t => t.Pascal * t.Pascal));
    }

    /// <summary>[ses] An impact's ring: the struck part's own bending mode, dying away from when it was struck.</summary>
    public sealed class ImpactRing
    {
        internal ImpactRing(WorldObject obj, Vec3 at, double time, double pascal, double hz, double decay, double energy)
        {
            Object = obj;
            At = at;
            Time = time;
            Pascal = pascal;
            Hz = hz;
            Decay = decay;
            Energy = energy;
        }

        public WorldObject Object { get; }

        public Vec3 At { get; }

        /// <summary>When it was struck (s, simulation time).</summary>
        public double Time { get; }

        /// <summary>Its rms pressure one metre away as it is struck (Pa).</summary>
        public double Pascal { get; }

        public double Hz { get; }

        /// <summary>The time its sound energy falls by e (s); its pressure falls by e in twice that.</summary>
        public double Decay { get; }

        /// <summary>The sound energy it gives (J).</summary>
        public double Energy { get; }

        /// <summary>Its rms pressure one metre away at a time (Pa).</summary>
        public double PascalAt(double time) => time < Time ? 0 : Pascal * Math.Exp(-(time - Time) / (2 * Decay));
    }

    /// <summary>
    /// [ses] The world's sound (docs/gelistirici/tasarim/ses.md): every source turns a small share of its own power to sound
    /// (its acoustic efficiency), at the frequencies its mechanism makes; an impact a share of its kinetic energy, ringing at the
    /// struck part's own bending mode. Spread in free field, the pressure falls as 1/r. The microphone module hears the wave
    /// itself; the app plays the same sources from the camera. The physics never reads it.
    /// </summary>
    public sealed partial class WorldSensing
    {
        /// <summary>The acoustic efficiency of electric motors and fans (sound power per watt they draw).</summary>
        public const double MotorAcoustic = 1e-6;

        /// <summary>The acoustic efficiency of a propeller (sound power per watt of shaft power).</summary>
        public const double PropellerAcoustic = 1e-5;

        /// <summary>The acoustic efficiency of a gear pair (sound power per watt it passes).</summary>
        public const double GearAcoustic = 1e-7;

        /// <summary>
        /// The share of an impact's kinetic energy left ringing in the struck part, and the loss factor of its ringing to sound
        /// (radiation): the share of the impact that is heard is α·η_rad / (η_rad + η), η the material's own loss factor.
        /// Metals give 1.3·10⁻³, wood 1.8·10⁻⁴, printed plastics 6.5·10⁻⁵, rubber 2·10⁻⁵ (E. J. Richards: 10⁻⁵…10⁻²).
        /// </summary>
        public const double RingShare = 2e-3, RadiationLoss = 1e-3;

        /// <summary>Its rms pressure one metre away (Pa) from a sound power (W), spread over a sphere in the room's air.</summary>
        public double PascalAtMetre(double watts) => Math.Sqrt(Math.Max(0, AirImpedance * watts / (4 * Math.PI)));

        /// <summary>The room's air's characteristic impedance ρc (Pa·s/m): 413 at 20 °C.</summary>
        public double AirImpedance
        {
            get
            {
                double t = _world.Environment.AmbientC;
                return Sdk.Atmosphere.Density(t, Sdk.Atmosphere.PressureIn(_world.Sdk?.Atmosphere)) * Sdk.Atmosphere.SpeedOfSound(t);
            }
        }

        private sealed class Sounder
        {
            public WorldObject Object = null!;
            public Analog.AnalogDevice Device = null!;
            public int PolePairs;

            // a stepper's mean speed (rad/s) over the last window: its rotor rings round each step, the instant speed is no pitch
            public double MeanSpeed, LastAngle = double.NaN, Turned, WindowStart;
        }

        /// <summary>The window a stepper's speed is averaged over (s): its rotor rings round each step at its own natural frequency.</summary>
        public const double StepperWindow = 0.1;

        private readonly List<Sounder> _sounders = new List<Sounder>();
        private readonly List<WorldObject> _soundProps = new List<WorldObject>();
        private readonly List<ImpactRing> _rings = new List<ImpactRing>();
        private readonly List<PhysicsScene.HeardImpact> _heardBuffer = new List<PhysicsScene.HeardImpact>();
        private readonly Dictionary<string, (double Hz, double Loss)> _ringOf = new Dictionary<string, (double, double)>(StringComparer.Ordinal);
        private double _soundTime;

        /// <summary>The most impact rings kept ringing at once (the oldest go first).</summary>
        public const int RingsKept = 64;

        /// <summary>Impacts still ringing (the oldest first).</summary>
        public IReadOnlyList<ImpactRing> ImpactRings => _rings;

        private void BindSound(WorldObject o, Dictionary<string, string> p, Analog.AnalogDevice d)
        {
            switch (d)
            {
                case DcMotor:
                    int poles = p.TryGetValue("poles", out var text) && int.TryParse(text, out int n) ? n : 0;
                    _sounders.Add(new Sounder { Object = o, Device = d, PolePairs = Math.Max(0, poles / 2) });
                    break;
                case StepperMotor:
                case Fan:
                    _sounders.Add(new Sounder { Object = o, Device = d });
                    break;
            }
        }

        /// <summary>After every part is bound: the propellers the physics spins, and the impacts heard from now on.</summary>
        private void BindWorldSound()
        {
            if (_physics == null) return;
            foreach (var o in _world.Objects)
                if (_physics.PropDisk(o.Id) != null) _soundProps.Add(o);
            _physics.Scene.HearImpacts = true;
        }

        /// <summary>Every source sounding now, with its tones at one metre.</summary>
        public IReadOnlyList<SoundSource> SoundSources()
        {
            var list = new List<SoundSource>();
            var tones = new List<SoundTone>();

            void Add(string key, WorldObject o, string kind, Vec3 at, double watts, double fundamental, params (double Harmonic, double Share)[] shares)
            {
                if (!(watts > 0) || !(fundamental > 0)) return;
                double pa = PascalAtMetre(watts);
                tones = new List<SoundTone>(shares.Length);
                foreach (var (h, share) in shares) tones.Add(new SoundTone(fundamental * h, pa * Math.Sqrt(share)));
                list.Add(new SoundSource(key, Carrier(o), kind, at, tones));
            }

            foreach (var s in _sounders)
            {
                var at = CentreOf(s.Object, PoseOf(s.Object).Position);
                string key = s.Object.Id + "/" + s.Device.Id;
                switch (s.Device)
                {
                    case DcMotor m when !m.IsFailed:
                    {
                        double turns = Math.Abs(m.AngularVelocity) / (2 * Math.PI);
                        if (turns < 0.5) break;
                        double watts = MotorAcoustic * Math.Abs(m.Voltage * m.Current);
                        if (s.PolePairs > 0)   // a brushless motor: its electrical frequency, and six-step commutation's ripple
                            Add(key, s.Object, "brushless", at, watts, s.PolePairs * turns, (1, 0.5), (6, 0.5));
                        else   // a brushed one: six commutations a turn (three slots, two brushes)
                            Add(key, s.Object, "motor", at, watts, 6 * turns, (1, 0.7), (2, 0.3));
                        break;
                    }

                    case StepperMotor st when !st.IsFailed:
                    {
                        double w = Math.Abs(s.MeanSpeed), turns = w / (2 * Math.PI);
                        if (turns < 0.05) break;
                        double i2 = st.CurrentA * st.CurrentA + st.CurrentB * st.CurrentB;
                        double watts = MotorAcoustic * (st.Resistance * i2 + st.TorqueConstant * w * Math.Sqrt(i2));
                        // its full-step rate: 4 steps an electrical turn, N electrical turns a turn (TI SLVAES8: the step
                        // frequency is the spectrum's largest peak, its harmonics run on through it)
                        Add(key, s.Object, "stepper", at, watts, 4 * st.RotorTeeth * turns, (1, 0.6), (2, 0.25), (3, 0.15));
                        break;
                    }

                    case Fan f when !f.IsFailed:
                    {
                        double turns = Math.Abs(f.Speed) / (2 * Math.PI);
                        if (turns < 0.5) break;
                        Add(key, s.Object, "fan", at, MotorAcoustic * Math.Abs(f.Voltage * f.Current), 7 * turns, (1, 0.8), (2, 0.2));   // seven blades
                        break;
                    }
                }
            }

            if (_physics != null)
            {
                foreach (var o in _soundProps)
                {
                    if (_physics.PropReadout(o.Id) is not { } r) continue;
                    double turns = Math.Abs(r.Rpm) / 60;
                    if (turns < 0.5) continue;
                    // two blades: the blade-passing frequency and its harmonics
                    Add(o.Id, o, "propeller", CentreOf(o, PoseOf(o).Position), PropellerAcoustic * r.Power, 2 * turns, (1, 0.6), (2, 0.25), (3, 0.15));
                }

                foreach (var id in _physics.GearCouplings)
                {
                    if (_physics.GearNoise(id) is not { } g || g.MeshHz < 1) continue;
                    var a = _world.Find(g.GearA);
                    var b = _world.Find(g.GearB);
                    if (a == null || b == null) continue;
                    var at = (CentreOf(a, PoseOf(a).Position) + CentreOf(b, PoseOf(b).Position)) * 0.5;
                    Add("gears:" + id, b, "gears", at, GearAcoustic * g.Power, g.MeshHz, (1, 0.7), (2, 0.3));
                }
            }

            foreach (var (o, buzzer) in _buzzers)
            {
                double loud = buzzer.IsFailed ? 0 : buzzer.Loudness;
                if (loud <= 0) continue;
                list.Add(new SoundSource(o.Id + "/" + buzzer.Id, Carrier(o), "buzzer", CentreOf(o, PoseOf(o).Position),
                    new[] { new SoundTone(BuzzerHz, BuzzerPascalAtMetre * loud) }));
            }

            return list;
        }

        /// <summary>A buzzer's rms pressure one metre away at full loudness: 85 dB at 10 cm (Pa).</summary>
        public static readonly double BuzzerPascalAtMetre = 20e-6 * Math.Pow(10, BuzzerSpl10cm / 20) * 0.1;

        /// <summary>The sound at a point now: its level (dB SPL) and every tone there (Hz, rms Pa), the loudest first.</summary>
        public (double Db, IReadOnlyList<SoundTone> Tones) SoundAt(Vec3 p)
        {
            var tones = new List<SoundTone>();
            foreach (var s in SoundSources())
            {
                double r = Math.Max(0.02, (s.At - p).Length);
                foreach (var t in s.Tones) tones.Add(new SoundTone(t.Hz, t.Pascal / r));
            }

            foreach (var ring in _rings)
            {
                double pa = ring.PascalAt(_soundTime) / Math.Max(0.02, (ring.At - p).Length);
                if (pa > 0) tones.Add(new SoundTone(ring.Hz, pa));
            }

            tones.Sort((a, b) => b.Pascal.CompareTo(a.Pascal));
            double sum = tones.Sum(t => t.Pascal * t.Pascal);
            return (sum > 0 ? 10 * Math.Log10(sum / (20e-6 * 20e-6)) : double.NegativeInfinity, tones);
        }

        /// <summary>Sound pressure (Pa rms) at a point: every source's tones and every ring, falling 6 dB per doubling of distance.</summary>
        public double SoundPressureAt(Vec3 p) => Math.Sqrt(SoundAt(p).Tones.Sum(t => t.Pascal * t.Pascal));

        /// <summary>The impacts heard since the last step become rings; rings long quiet are let go.</summary>
        private void AdvanceSound(double time)
        {
            _soundTime = time;
            foreach (var s in _sounders)
            {
                if (s.Device is not StepperMotor st) continue;
                if (double.IsNaN(s.LastAngle))
                {
                    s.LastAngle = st.Angle;
                    s.WindowStart = time;
                    continue;
                }

                // in a world the rotor's angle is its hinge's, within a turn: unwrapped step by step
                s.Turned += Math.IEEERemainder(st.Angle - s.LastAngle, 2 * Math.PI);
                s.LastAngle = st.Angle;
                if (time - s.WindowStart >= StepperWindow)
                {
                    s.MeanSpeed = s.Turned / (time - s.WindowStart);
                    s.Turned = 0;
                    s.WindowStart = time;
                }
            }

            if (_physics == null) return;
            _heardBuffer.Clear();
            _physics.Scene.TakeHeardImpacts(_heardBuffer);
            foreach (var h in _heardBuffer)
            {
                double kinetic = 0.5 * h.Mass * h.Speed * h.Speed;
                bool both = h.Other != null && !h.Other.IsStatic;
                Ring(h.Body.Id, h.Point, h.Time, both ? kinetic / 2 : kinetic);
                if (both) Ring(h.Other!.Id, h.Point, h.Time, kinetic / 2);
            }

            _rings.RemoveAll(r => time - r.Time > 10 * r.Decay);
            if (_rings.Count > RingsKept) _rings.RemoveRange(0, _rings.Count - RingsKept);
        }

        private void Ring(string bodyId, Vec3 at, double time, double kinetic)
        {
            if (ObjectOfBody(bodyId) is not { } o || !(kinetic > 0)) return;
            var (hz, loss) = RingOf(o);
            double energy = RingShare * RadiationLoss / (RadiationLoss + loss) * kinetic;
            double decay = 1 / (2 * Math.PI * hz * (loss + RadiationLoss));
            // the contacts of one blow (a box's four corners, a step's substeps) are one ring: the hardest is kept
            for (int i = _rings.Count - 1; i >= 0 && time - _rings[i].Time < 5e-3; i--)
            {
                if (!ReferenceEquals(_rings[i].Object, o)) continue;
                if (_rings[i].Energy >= energy) return;
                _rings.RemoveAt(i);
                break;
            }

            _rings.Add(new ImpactRing(o, at, time, PascalAtMetre(energy / decay), hz, decay, energy));
        }

        /// <summary>
        /// A part's ringing: its first bending mode as a plate's, f ≈ 0.47·h/L²·√(E/(ρ(1−ν²))) with h its thinnest side and L its
        /// longest, held to 100 Hz…12 kHz, and its material's loss factor.
        /// </summary>
        private (double Hz, double Loss) RingOf(WorldObject o)
        {
            if (_ringOf.TryGetValue(o.Id, out var known)) return known;
            var box = BoundsOf(o);
            var size = box.Max - box.Min;
            double h = Math.Max(1e-4, Math.Min(size.X, Math.Min(size.Y, size.Z)));
            double l = Math.Max(h, Math.Max(size.X, Math.Max(size.Y, size.Z)));
            var m = StructuralMaterial.For(o.Material);
            double wave = Math.Sqrt(m.E / (Math.Max(1, m.Density) * (1 - m.Nu * m.Nu)));
            double hz = Math.Max(100, Math.Min(12000, 0.47 * h / (l * l) * wave));
            return _ringOf[o.Id] = (hz, StructuralMaterial.LossFactorOf(o.Material));
        }

        /// <summary>The object a physics body belongs to: its own id, or the id before a piece's or a part's suffix.</summary>
        private WorldObject? ObjectOfBody(string bodyId)
        {
            if (_world.Find(bodyId) is { } o) return o;
            int k = bodyId.IndexOfAny(new[] { ':', '#', '/', '@', '|' });
            return k > 0 ? _world.Find(bodyId.Substring(0, k)) : null;
        }
    }
}
