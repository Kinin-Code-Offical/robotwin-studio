using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ses] The world's sound (docs/gelistirici/tasarim/ses.md): a stepper's tone follows its step rate, a brushed motor's its
    /// commutation, an impact's strength the speed it struck at; the microphone module's output carries the tone.
    /// </summary>
    public class WorldSoundTests
    {
        private readonly ITestOutputHelper _out;

        public WorldSoundTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private sealed class Rig
        {
            public WorldCircuit Circuit = null!;
            public AnalogSimulator Sim = null!;
            public WorldPhysics Physics = null!;
            public WorldSensing Sensing = null!;

            public void Run(double seconds, double dt, Action? each = null)
            {
                int n = (int)Math.Round(seconds / dt);
                for (int i = 0; i < n; i++)
                {
                    Sim.Step(dt);
                    Physics.Advance(dt, Sim);
                    Sensing.Advance(Sim.Time, dt, Sim);
                    each?.Invoke();
                }
            }

            public double Volts(WorldObject o, string pin, string gnd = "GND") =>
                Circuit.Compiled.PinVoltage(Sim, Circuit.ComponentRef(o.Id)!, pin) - Circuit.Compiled.PinVoltage(Sim, Circuit.ComponentRef(o.Id)!, gnd);
        }

        private static Rig Build(WorldDocument w)
        {
            var wc = WorldCompiler.Compile(w, Lib, c => 0.2);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
            return new Rig { Circuit = wc, Sim = sim, Physics = p, Sensing = WorldSensing.Build(w, wc, p) };
        }

        private static void Wire(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb) =>
            w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb }, 24);

        /// <summary>A tone's amplitude in a sampled signal (Goertzel, mean removed).</summary>
        private static double Amplitude(IReadOnlyList<double> x, double dt, double hz)
        {
            double mean = x.Average(), w = 2 * Math.PI * hz * dt, re = 0, im = 0;
            for (int i = 0; i < x.Count; i++)
            {
                re += (x[i] - mean) * Math.Cos(w * i);
                im -= (x[i] - mean) * Math.Sin(w * i);
            }

            return 2 * Math.Sqrt(re * re + im * im) / x.Count;
        }

        [Fact]
        public void AStepperSingsAtItsStepRateAndTheMicrophoneHearsIt()
        {
            // the z-axis template's NEMA 17 on its A4988, stepped by its square wave; a microphone module 6 cm from the motor
            var peaks = new List<double>();
            foreach (double rate in new[] { 200.0, 400.0 })   // (150 is the rotor's own swing: full steps throw it off)
            {
                var w = StepperWorldTests.ZAxis(rate);
                DriveAssembly.Assemble(w);
                var supply = w.Objects.Single(o => o.Name == "5 V");
                var motor = w.Objects.Single(o => o.PresetId == "nema17-17hs4401");
                var mic = w.AddComponent(Lib, "sound-sensor", new WorldPose { X = motor.Pose.X + 0.06, Y = motor.Pose.Y });
                Wire(w, supply, "+", mic, "VCC");
                Wire(w, supply, "-", mic, "GND");
                using var runner = new WorldRunner(WorldDocument.FromJson(w.ToJson()), new RunnerOptions { Firmware = false });
                while (runner.Time < 0.5 - 1e-6) runner.Step(0.01);
                var source = runner.Sensing!.SoundSources().Single(x => x.Kind == "stepper");
                double tone = source.Tones[0].Hz;
                var samples = new List<double>();
                const double dt = 5e-5;
                string micRef = runner.Circuit!.ComponentRef(mic.Id)!;
                for (int i = 0; i < 4000; i++)
                {
                    runner.Step(dt);
                    samples.Add(runner.Circuit.Compiled.PinVoltage(runner.Simulator!, micRef, "OUT") - runner.Circuit.Compiled.PinVoltage(runner.Simulator!, micRef, "GND"));
                }

                double at = Amplitude(samples, dt, rate), beside = Math.Max(Amplitude(samples, dt, rate * 0.7), Amplitude(samples, dt, rate * 1.37));
                var (db, _) = runner.Sensing.SoundAt(runner.Physics!.PoseOf(mic.Id)!.Value.Position);
                _out.WriteLine($"{rate} full steps/s: source tone {tone:F1} Hz ({20 * Math.Log10(source.Pascal / 20e-6):F1} dB at 1 m), {db:F1} dB at the mic, "
                    + $"its output {at * 1000:F3} mV at the step rate, {beside * 1000:F3} mV beside it");
                Assert.InRange(tone, rate * 0.95, rate * 1.05);   // the tone follows the step rate
                Assert.True(at > 5 * beside, "the microphone's spectrum peaks at the step rate");
                peaks.Add(tone);
            }

            Assert.InRange(peaks[1] / peaks[0], 1.9, 2.1);   // twice the step rate, twice the pitch
        }

        [Fact]
        public void ABrushedMotorsToneIsItsCommutation()
        {
            var w = new WorldDocument();
            var motor = w.AddComponent(Lib, "motor-tt", new WorldPose());
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = 0.2 });
            Wire(w, bat, "+", motor, "A");
            Wire(w, bat, "-", motor, "B");
            var r = Build(w);
            r.Run(0.5, 1e-4);
            var device = r.Circuit.Compiled.DevicesOf(r.Circuit.ComponentRef(motor.Id)!).OfType<Analog.Devices.DcMotor>().First();
            double turns = Math.Abs(device.AngularVelocity) / (2 * Math.PI);
            var source = r.Sensing.SoundSources().Single(s => s.Kind == "motor");
            double db30 = 20 * Math.Log10(source.Pascal / 0.3 / 20e-6);
            _out.WriteLine($"TT motor: {turns * 60:F0} rpm at the shaft, tone {source.Tones[0].Hz:F0} Hz, {db30:F1} dB at 30 cm");
            Assert.InRange(source.Tones[0].Hz, 6 * turns * 0.99, 6 * turns * 1.01);
            Assert.InRange(db30, 35, 75);   // a small motor's hum, not silence and not a siren
        }

        [Fact]
        public void AnImpactRingsLouderTheFasterItStrikes()
        {
            var levels = new List<(double Speed, double Pascal, double Hz)>();
            foreach (double height in new[] { 0.05, 0.2 })
            {
                var w = new WorldDocument();
                var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { Z = height + 0.01 }, "ÇELİK");
                var r = Build(w);
                ImpactRing? first = null;
                r.Run(0.4, 1e-4, () => first ??= r.Sensing.ImpactRings.FirstOrDefault(x => x.Object == ball));
                Assert.NotNull(first);
                double speed = Math.Sqrt(2 * 9.81 * height);
                levels.Add((speed, first!.Pascal, first.Hz));
                _out.WriteLine($"steel ball from {height * 100:F0} cm ({speed:F2} m/s): {20 * Math.Log10(first.Pascal / 20e-6):F1} dB at 1 m, rings at {first.Hz:F0} Hz for {first.Decay * 1000:F1} ms");
            }

            double ratio = levels[1].Pascal / levels[0].Pascal, expected = levels[1].Speed / levels[0].Speed;
            Assert.InRange(ratio, expected * 0.9, expected * 1.1);   // pressure ∝ speed: energy ∝ v²
        }

        [Fact]
        public void TheSoundLeavesThePhysicsAsItWas()
        {
            // hearing the impacts reads the contacts and keeps them aside: two runs, one heard and one not, fall alike
            double Fall(bool hear)
            {
                var w = new WorldDocument();
                var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { Z = 0.15 }, "ÇELİK");
                var r = Build(w);
                r.Physics.Scene.HearImpacts = hear;
                r.Run(0.5, 1e-4);
                return r.Physics.PoseOf(ball.Id)!.Value.Position.Z;
            }

            Assert.Equal(Fall(false), Fall(true));
        }
    }
}
