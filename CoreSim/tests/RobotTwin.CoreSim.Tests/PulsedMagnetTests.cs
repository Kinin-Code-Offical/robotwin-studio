using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [darbe-cekme] What a pulsed current pulls and what field it makes go by the whole of the pulse, not by the place of it the bodies' steps end on. On a
    /// 1 kHz supply every 1 ms step ended on the same place: an electromagnet pulled with 0 to 2.4 times what it should, by the pulse's phase alone.
    /// </summary>
    public class PulsedMagnetTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public PulsedMagnetTests(ITestOutputHelper output) => _out = output;

        private static (WorldRunner Runner, VoltageSource Source, WorldObject Load) World(string preset, WorldPose pose)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var supply = w.AddComponent(Lib, "psu-12v", new WorldPose { X = 0.5, Z = 0.02 });
            supply.IsStatic = true;
            var load = w.AddComponent(Lib, preset, pose);
            load.IsStatic = true;
            var pins = Lib.Get(load.PartId!)!.Pins;
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "+" }, new CableEnd { ObjectId = load.Id, Pin = pins[0].Name });
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "-" }, new CableEnd { ObjectId = load.Id, Pin = pins[1].Name });
            if (preset.StartsWith("electromagnet", StringComparison.Ordinal) || preset.StartsWith("solenoid", StringComparison.Ordinal))
            {
                var top = new ApproximateGeometry(w, Lib).GeometryOf(load).Max.Z;
                var steel = w.AddBody("box", 0.04, 0.04, 0.02, new WorldPose { Z = pose.Z + top + 0.0115 }, "ÇELİK");
                steel.MassKg = 50;
                var stand = w.AddBody("box", 0.04, 0.04, 0.05, new WorldPose { X = 0.045, Z = pose.Z + top + 0.0115 }, "ABS");
                stand.IsStatic = true;
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = steel.Id, ObjectB = stand.Id });
            }

            var r = new WorldRunner(w, new RunnerOptions { Library = Lib, Firmware = false, CableRopes = true });
            return (r, r.Compiled!.Circuit.Devices.OfType<VoltageSource>().First(), load);
        }

        private static PulseWaveform Pulses(double hz, double phase) => new PulseWaveform(0, 12, 1 / hz, 0.5 / hz, phase / hz, 1e-6, 1e-6);

        [Theory]
        [InlineData("electromagnet-p20-12v", 1000)]
        [InlineData("electromagnet-p20-12v", 5000)]
        [InlineData("solenoid-b12-12v", 1000)]
        [InlineData("solenoid-b12-12v", 490)]
        public void AnElectromagnetPullsByTheMeanSquareOfItsCurrent(string preset, double hz)
        {
            double Steady(double amps)
            {
                var (r, source, load) = World(preset, new WorldPose { Z = 0.1 });
                using (r)
                {
                    var coil = r.Compiled!.DevicesOf(r.Circuit!.ComponentRef(load.Id)!).OfType<Coil>().Single();
                    source.Waveform = new DcWaveform(amps * coil.Resistance);
                    r.Step(0.4);
                    double k = r.Physics!.MagneticPull(load.Id)!.Value.Pull / (coil.Current * coil.Current);
                    return k * amps * amps;
                }
            }

            foreach (double phase in new[] { 0.1, 0.35, 0.6, 0.85 })
            {
                var (r, source, load) = World(preset, new WorldPose { Z = 0.1 });
                using (r)
                {
                    source.Waveform = Pulses(hz, phase);
                    var coil = r.Compiled!.DevicesOf(r.Circuit!.ComponentRef(load.Id)!).OfType<Coil>().Single();
                    r.Step(0.2);
                    double square = 0, time = 0, was = coil.Current, pull = 0;
                    r.Simulator!.StepTaken += (_, h, _, _) =>
                    {
                        square += 0.5 * (was * was + coil.Current * coil.Current) * h;
                        was = coil.Current;
                        time += h;
                    };
                    for (int i = 0; i < 200; i++)
                    {
                        r.Step(1e-3);
                        pull += r.Physics!.MagneticPull(load.Id)!.Value.Pull / 200;
                    }

                    double rms = Math.Sqrt(square / time), should = Steady(rms);
                    _out.WriteLine(FormattableString.Invariant($"{preset} {hz} Hz, phase {phase}: {rms * 1000:0.0} mA rms, {pull * 1000:0.00} mN for {should * 1000:0.00}"));
                    Assert.InRange(pull / should, 0.97, 1.03);
                }
            }
        }

        /// <summary>A wire's field, which a compass beside it reads, is its mean current's: a resistor on a half-on supply gives half the field.</summary>
        [Fact]
        public void AWiresFieldIsItsMeanCurrents()
        {
            var at = new Vec3(0.25, 0, 0.03);
            double Field(Waveform wave)
            {
                var (r, source, _) = World("res-10R-2W", new WorldPose { Z = 0.02 });
                using (r)
                {
                    source.Waveform = wave;
                    r.Step(0.05);
                    double sum = 0;
                    for (int i = 0; i < 50; i++)
                    {
                        r.Step(1e-3);
                        sum += r.Physics!.MagneticSourcesAt(at).Length / 50;
                    }

                    return sum;
                }
            }

            double whole = Field(new DcWaveform(12));
            foreach (double phase in new[] { 0.1, 0.35, 0.6, 0.85 })
            {
                double half = Field(Pulses(1000, phase));
                _out.WriteLine(FormattableString.Invariant($"phase {phase}: {half * 1e6:0.0000} µT of {whole * 1e6:0.0000}"));
                Assert.InRange(half / whole, 0.48, 0.52);
            }
        }
    }
}
