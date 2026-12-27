using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-aktuator] A thermoelectric module in the world's heat network: its two faces are nodes of their own (the hot
    /// face its +Z side), each joined to the part on its side. On 12 V a TEC1-12706 glued between two aluminium blocks cools
    /// the one under it below the room and heats the one over it, by the heat it pumps (Q_c out of the cold face, Q_h = Q_c
    /// + V·I into the hot one); swapped round, the other block cools. Its faces' temperatures go back into it, so its pumping
    /// falls as the difference across it grows.
    /// </summary>
    public class PeltierHeatTests
    {
        private readonly ITestOutputHelper _out;

        public PeltierHeatTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private static (double Below, double Above, double Qc, double Dt) Run(bool upsideDown)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var tec = w.AddComponent(Lib, "tec1-12706", new WorldPose { Z = 0.1, Roll = upsideDown ? 180 : 0 });
            tec.IsStatic = true;
            var below = w.AddBody("box", 0.04, 0.04, 0.01, new WorldPose { Z = 0.085 }, "ALÜMİNYUM");
            var above = w.AddBody("box", 0.04, 0.04, 0.01, new WorldPose { Z = 0.115 }, "ALÜMİNYUM");
            foreach (var b in new[] { below, above })
            {
                b.IsStatic = true;
                b.MassKg = 2700 * 0.04 * 0.04 * 0.01;
                w.Joints.Add(new WorldJoint { Id = "j" + b.Id, Kind = WorldJointKind.Fixed, ObjectA = tec.Id, ObjectB = b.Id, Fastening = "epoksi" });
            }

            var psu = w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.2 });
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = tec.Id, Pin = "+" }, 16);
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "-" }, new CableEnd { ObjectId = tec.Id, Pin = "-" }, 16);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, wc);
            var device = wc.Compiled.DevicesOf(wc.ComponentRef(tec.Id)!).OfType<Peltier>().Single();
            for (int i = 0; i < 30000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            return (p.TemperatureOf(below.Id), p.TemperatureOf(above.Id), device.ColdHeat, device.HotC - device.ColdC);
        }

        /// <summary>
        /// [peltier-yuz] [sabit-isi] Glued on both faces between two blocks, against the same module as four temperatures of their own: each block behind its glue
        /// (epoxy, 2000 W/m²K over seven tenths of 16 cm²), each face half of the module's 22 g at 600 J/kgK. Its cold face stood behind 4 mm of
        /// plastic, eleven times the resistance of its hot one, and a module held in place weighed a box of plastic's 6 g.
        /// </summary>
        [Fact]
        public void AModuleGluedBetweenTwoBlocksGoesAsItsFourTemperaturesDo() => Glued(0, 1, 10, 0.6, 1.0, 1.5);

        /// <summary>
        /// [peltier-darbe] The same on a supply switched on and off (a MOSFET and PWM): its faces take what its current carried over the whole of each
        /// period and the heat of its square. The world looked at its current once a millisecond, just where a period of 100, 490 or
        /// 1000 Hz ends: it drew 300 to 500 J from its supply and neither cooled nor warmed.
        /// </summary>
        [Theory]
        [InlineData(490.0, 0.3)]
        [InlineData(100.0, 0.5)]
        [InlineData(1000.0, 0.7)]
        public void AModuleSwitchedOnAndOffPumpsWhatItsCurrentCarries(double hertz, double duty) => Glued(hertz, duty, 4, 0.1, 0.1, 0.8);

        private void Glued(double hertz, double duty, int every, double underOff, double overOff, double hotOff)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var below = w.AddBody("box", 0.04, 0.04, 0.01, new WorldPose { Z = 0.05 }, "ALÜMİNYUM");
            var tec = w.AddComponent(Lib, "tec1-12706", new WorldPose { Z = 0.06 });
            var above = w.AddBody("box", 0.04, 0.04, 0.01, new WorldPose { Z = 0.0639 }, "ALÜMİNYUM");
            foreach (var o in new[] { below, tec, above }) o.IsStatic = true;
            foreach (var b in new[] { below, above })
                w.Joints.Add(new WorldJoint { Id = "j" + b.Id, Kind = WorldJointKind.Fixed, ObjectA = tec.Id, ObjectB = b.Id, Fastening = "epoksi" });
            var psu = w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.2 });
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = tec.Id, Pin = "+" }, 16);
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "-" }, new CableEnd { ObjectId = tec.Id, Pin = "-" }, 16);
            using var r = new Automation.WorldRunner(w, new Automation.RunnerOptions { Clock = 0 });
            if (hertz > 0)
                foreach (var v in r.Simulator!.Circuit.Devices.OfType<VoltageSource>().Where(v => v is not Ammeter)) v.Waveform = new PulseWaveform(0, 12, 1 / hertz, duty / hertz, 0, 1e-6, 1e-6);
            r.RestartEnergy();

            var (s, cool, k, warmer) = Peltier.FromDatasheet(14.4, 6.4, 66, 50, 25);
            const double area = 0.04 * 0.04, glue = 0.7 * 2000 * area, face = 0.022 * 600 / 2, block = 2700 * area * 0.01 * 900, air = 0.05, dt = 1e-3;
            double a = 25, c = 25, h = 25, b2 = 25, t = 0;
            for (int second = every; second <= 3 * every; second += every)
            {
                r.Step(every);
                for (; t < second - dt / 2; t += dt)
                {
                    double ohm = cool * (1 + warmer * ((h + c) / 2 - 25)), on = (12 - s * (h - c)) / (ohm + 0.03), off = -s * (h - c) / (ohm + 0.03);   // (its leads and their terminals: 30 mΩ)
                    double i = duty * on + (1 - duty) * off, squared = duty * on * on + (1 - duty) * off * off;
                    double qc = s * i * (c + 273.15) - squared * ohm / 2 - k * (h - c), qh = s * i * (h + 273.15) + squared * ohm / 2 - k * (h - c);
                    double fromBelow = glue * (a - c), toAbove = glue * (h - b2);
                    a -= dt * (fromBelow + air * (a - 25)) / block;
                    b2 += dt * (toAbove - air * (b2 - 25)) / block;
                    c += dt * (fromBelow - qc) / face;
                    h += dt * (qh - toAbove) / face;
                }

                double under = r.Physics!.TemperatureOf(below.Id), over = r.Physics.TemperatureOf(above.Id), hot = r.Physics.TemperatureOf(tec.Id);
                _out.WriteLine($"{second} s: under it {under:F2} °C ({a:F2}), over it {over:F2} ({b2:F2}), its hot face {hot:F2} ({h:F2})");
                Assert.InRange(under, a - underOff, a + underOff);
                Assert.InRange(over, b2 - overOff, b2 + overOff);
                Assert.InRange(hot, h - hotOff, h + hotOff);
            }

            var told = r.CircuitEnergy();
            double given = told.Sum(x => x.Given), spent = told.Sum(x => x.Heat + (double.IsNaN(x.Work) ? 0 : x.Work));
            _out.WriteLine($"the circuit's books: given {given:F2} J, heat and work {spent:F2}");
            Assert.InRange(spent / given, 0.995, 1.005);
        }

        /// <summary>[sabit-isi] Held in place a part takes as much heat to warm as let go: a module, a board's worth of parts, a printed block.</summary>
        [Theory]
        [InlineData("tec1-12706")]
        [InlineData("servo-sg90")]
        [InlineData("psu-12v")]
        [InlineData("box")]
        [InlineData("cylinder")]
        public void APartHeldInPlaceWarmsAsMuchAsOneLetGo(string what)
        {
            double Warmed(bool held)
            {
                var w = new WorldDocument();
                w.Environment.AmbientC = 25;
                w.Environment.Gravity = 0;
                var pose = new WorldPose { Z = 1 };
                var o = what is "box" or "cylinder" ? w.AddBody(what, 0.03, 0.03, 0.03, pose, "PLA") : w.AddComponent(Lib, what, pose);
                if (what == "box") o.Infill = 0.2;   // (a printed block, a fifth full)
                o.IsStatic = held;
                o.Parameters["heat.w"] = "5";
                using var r = new Automation.WorldRunner(w, new Automation.RunnerOptions { Clock = 0 });
                r.Step(2);
                return r.Physics!.TemperatureOf(o.Id) - 25;
            }

            double held = Warmed(true), free = Warmed(false);
            _out.WriteLine($"{what}: {held:F3} K held, {free:F3} K let go");
            Assert.True(free > 0.05, $"{free}");
            Assert.InRange(held, free * 0.98, free * 1.02);
        }

        [Fact]
        public void APeltierCoolsThePartUnderItsColdFaceAndHeatsTheOneOverItsHotFace()
        {
            var up = Run(false);
            var down = Run(true);
            _out.WriteLine($"30 s on 12 V, the room at 25 °C: the block under it {up.Below:F1} °C, over it {up.Above:F1} °C (Q_c {up.Qc:F1} W, ΔT across it {up.Dt:F1} K); " +
                           $"turned over: under {down.Below:F1} °C, over {down.Above:F1} °C");
            Assert.True(up.Below < 20, "its cold face cools the block under it below the room");
            Assert.True(up.Above > 35, "its hot face heats the block over it");
            Assert.True(up.Dt > 10, "the difference across it grows");
            Assert.True(up.Qc < 45, "and its pumping falls below its Qmax as it does");
            Assert.True(down.Above < 20 && down.Below > 35, "turned over, the other block cools");
        }
    }
}
