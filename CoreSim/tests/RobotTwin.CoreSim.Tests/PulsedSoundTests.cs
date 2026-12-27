using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [darbe-ses] A motor, a fan and a buzzer on a pulsed supply make the noise of their mean power. The world heard them once a step, at one
    /// place of a pulse of 1 kHz: a fan at half its duty was silent or as loud as at full, a motor anything from 18 to 53 dB, by the pulse's phase.
    /// </summary>
    public class PulsedSoundTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public PulsedSoundTests(ITestOutputHelper output) => _out = output;

        /// <summary>The part's sound power relative to a pascal at one metre, squared: its mean, least and most over 0.2 s, and the electric power it took (W).</summary>
        private static (double Mean, double Least, double Most, double Watts) Sound(string preset, string plus, string minus, Waveform wave)
        {
            var w = new WorldDocument();
            var part = w.AddComponent(Lib, preset, new WorldPose { Z = 0.3 });
            var psu = w.AddComponent(Lib, "psu-5v", new WorldPose { X = -0.3, Z = 0.3 });
            part.IsStatic = psu.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = part.Id, Pin = plus });
            w.Connect(new CableEnd { ObjectId = part.Id, Pin = minus }, new CableEnd { ObjectId = psu.Id, Pin = "-" });
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, Clock = 0 });
            r.Compiled!.DevicesOf(r.Circuit!.ComponentRef(psu.Id)!).OfType<VoltageSource>().First().Waveform = wave;
            var device = r.Compiled.DevicesOf(r.Circuit.ComponentRef(part.Id)!).First(d => d is DcMotor or Fan or Buzzer);
            for (int i = 0; i < 40; i++) r.Step(0.02);
            double joules = 0;
            r.Simulator!.StepTaken += (_, h, _, _) => joules += h * device switch
            {
                DcMotor m => m.Voltage * m.Current,
                Fan f => f.Voltage * f.Current,
                Buzzer b => b.LoudNow,
                _ => 0
            };
            double sum = 0, least = double.MaxValue, most = 0;
            for (int i = 0; i < 20; i++)
            {
                r.Step(0.01);
                double p = r.Sensing!.SoundSources().Where(x => x.Object.Id == part.Id).Sum(x => x.Pascal * x.Pascal);
                (sum, least, most) = (sum + p / 20, Math.Min(least, p), Math.Max(most, p));
            }

            return (sum, least, most, joules / 0.2);
        }

        private static double Db(double square) => 10 * Math.Log10(Math.Max(1e-20, square) / (20e-6 * 20e-6));

        [Theory]
        [InlineData("motor-tt", "A", "B")]
        [InlineData("fan-4010-5v", "+", "-")]
        public void AMotorsNoiseGoesByItsMeanPowerWhateverThePulsesPhase(string preset, string plus, string minus)
        {
            var full = Sound(preset, plus, minus, new DcWaveform(5));
            foreach (double hz in new[] { 490.0, 1000, 20000 })
                foreach (double phase in new[] { 0.1, 0.6 })
                {
                    double period = 1 / hz;
                    var s = Sound(preset, plus, minus, new PulseWaveform(0, 5, period, 0.5 * period - 2e-7, phase * period, 1e-7, 1e-7));
                    double due = full.Mean * s.Watts / full.Watts;
                    _out.WriteLine(FormattableString.Invariant($"{preset} {hz:0} Hz at {phase}: {Db(s.Mean):0.0} dB ({Db(s.Least):0.0} … {Db(s.Most):0.0}), {s.Watts:0.000} W; its power's share of {Db(full.Mean):0.0} dB at {full.Watts:0.000} W is {Db(due):0.0} dB"));
                    Assert.InRange(Db(s.Mean), Db(due) - 0.5, Db(due) + 0.5);
                    Assert.True(Db(s.Most) - Db(s.Least) < 2.5, "it sounds evenly");
                }
        }

        /// <summary>A buzzer's pressure goes by its mean drive.</summary>
        [Fact]
        public void ABuzzerOnAPulseIsHeardByItsShareOfTheTime()
        {
            double full = Math.Sqrt(Sound("buzzer-5v", "+", "-", new DcWaveform(5)).Mean);
            foreach (double hz in new[] { 490.0, 1000, 20000 })
                foreach (double duty in new[] { 0.3, 0.7 })
                    foreach (double phase in new[] { 0.1, 0.6 })
                    {
                        double period = 1 / hz;
                        var s = Sound("buzzer-5v", "+", "-", new PulseWaveform(0, 5, period, duty * period - 2e-7, phase * period, 1e-7, 1e-7));
                        double share = Math.Sqrt(s.Mean) / full;
                        _out.WriteLine(FormattableString.Invariant($"{hz:0} Hz, duty {duty}, at {phase}: {share:0.000} of its loudest"));
                        Assert.InRange(share, duty - 0.03, duty + 0.03);
                    }
        }

        /// <summary>Steady, it is as loud as before, at once; switched off it is still within a few hundredths of a second.</summary>
        [Fact]
        public void ASteadyBuzzerIsAsLoudAsItsSheetSays()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a");
            var source = new VoltageSource("V1", a, 0, 5.0);
            var buzzer = new Buzzer("BZ1", a, 0, 5.0, 0.03);
            c.Add(source);
            c.Add(buzzer);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            sim.Step(1e-3);
            Assert.Equal(1.0, buzzer.Loudness, 6);
            source.Waveform = new DcWaveform(0);
            sim.Step(0.01);
            Assert.InRange(buzzer.Loudness, 0.05, 0.25);   // e⁻²
            Assert.Equal(0, buzzer.LoudNow);
            sim.Step(0.1);
            Assert.Equal(0, buzzer.Loudness);
        }
    }
}
