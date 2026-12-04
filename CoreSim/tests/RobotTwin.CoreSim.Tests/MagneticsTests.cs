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
    /// [cf-manyetik] Magnetic pull against datasheets, and in the world.
    /// A neodymium disc on a thick steel plate (Mechanics/Magnetics.cs): K&amp;J Magnetics' Case 1 pulls of two N42 discs.
    /// A Ledex B12 box-frame solenoid: its four duty-cycle curves (178, 251, 355, 561 ampere-turns) read from its datasheet
    /// chart, where the chart reads to 1 oz or more. In the world a magnet lifts a steel cube off the floor and leaves an
    /// aluminium one; a 12 V solenoid pulls its steel plunger in, and does nothing unpowered.
    /// </summary>
    public class MagneticsTests
    {
        private readonly ITestOutputHelper _out;

        public MagneticsTests(ITestOutputHelper output) => _out = output;

        private const double Inch = 0.0254, Oz = 0.27801;

        [Theory]
        [InlineData(0.25, 0.0, 48.4)]     // D84: 1/2" × 1/4", 10.88 lb
        [InlineData(0.125, 0.0, 28.6)]    // D82: 1/2" × 1/8", 6.44 lb
        [InlineData(0.125, 0.03, 13.3)]   // D82 through 0.03" of paper: 3 lb
        public void ANeodymiumDiscPullsAsItsDatasheetSays(double thicknessIn, double gapIn, double datasheet)
        {
            double f = Magnetics.MagnetPull(Magnetics.Remanence("N42"), 0.25 * Inch, thicknessIn * Inch, gapIn * Inch);
            _out.WriteLine($"Ø12.7 × {thicknessIn * 25.4:0.00} mm at {gapIn * 25.4:0.00} mm: {f:0.0} N (datasheet {datasheet} N, {100 * (f / datasheet - 1):+0.0;-0.0} %)");
            ValidationRecord.Cells(thicknessIn == 0.25 ? "mag.d84" : gapIn == 0 ? "mag.d82" : "mag.d82-paper",   // [d21-1b]
                new ValidationRecord.Cell(datasheet, "0.0", "N"), new ValidationRecord.Cell(f, "0.0", "N"), new ValidationRecord.Cell((f / datasheet - 1) * 100, "+0.0", "", true));
            Assert.InRange(f / datasheet, 0.90, 1.10);
        }

        [Fact]
        public void ThePullFallsWithTheGapAndGrowsWithTheGrade()
        {
            double r = 0.005, l = 0.005;
            double near = Magnetics.MagnetPull(1.29, r, l, 0.0005), far = Magnetics.MagnetPull(1.29, r, l, 0.005);
            Assert.True(near > 3 * far, $"{near} vs {far}");
            double n52 = Magnetics.MagnetPull(Magnetics.Remanence("N52"), r, l, 0.001), n35 = Magnetics.MagnetPull(Magnetics.Remanence("N35"), r, l, 0.001);
            Assert.InRange(n52 / n35, 1.4, 1.6);   // as Br²: (1.45 / 1.19)² = 1.48
        }

        [Fact]
        public void ASolenoidPullsAsItsDatasheetCurvesSay()
        {
            double[] strokeIn = { 0.025, 0.050, 0.075, 0.100, 0.125, 0.150, 0.200 };
            var curves = new (double AmpereTurns, double[] Oz)[]
            {
                (561, new[] { 10.3, 7.2, 5.3, 3.8, 2.6, 1.9, 1.1 }),
                (355, new[] { 6.1, 3.5, 2.1, 1.4, 1.0, 0.7, 0.3 }),
                (251, new[] { 3.1, 1.6, 1.0, 0.8, 0.6, 0.45, 0.25 }),
                (178, new[] { 1.6, 0.7, 0.4, 0.3, 0.2, 0.15, 0.1 }),
            };
            var b12 = Magnetics.CoilCircuit.LedexB12();
            double worst = 0, signedWorst = 0;
            foreach (var (ni, oz) in curves)
            {
                for (int i = 0; i < strokeIn.Length; i++)
                {
                    if (oz[i] < 1.0) continue;   // the chart's 0.2 oz lines: below 1 oz it reads no better than ±20 %
                    double f = b12.Pull(ni, strokeIn[i] * Inch), sheet = oz[i] * Oz;
                    double err = f / sheet - 1;
                    if (Math.Abs(err) > Math.Abs(signedWorst)) signedWorst = err;   // [d21-1b]
                    worst = Math.Max(worst, Math.Abs(err));
                    _out.WriteLine($"{ni} At, {strokeIn[i] * 25.4:0.00} mm: {f:0.000} N, datasheet {sheet:0.000} N ({100 * err:+0.0;-0.0} %)");
                }
            }

            _out.WriteLine($"worst {100 * worst:0.0} %");
            ValidationRecord.Cells("mag.ledex-b12", ValidationRecord.Cell.Of("veri sayfası", "datasheet"), ValidationRecord.Cell.Of("—"),   // [d21-1b]
                ValidationRecord.Text("en çok {0} %", "at most {0} %", ValidationRecord.Num(signedWorst * 100, "+0.0")));
            Assert.True(worst < 0.12, $"worst {100 * worst:0.0} %");
            // the more current, the more pull; at the stop it holds more than it pulls in at full stroke
            Assert.True(b12.Pull(561, 0.002) > b12.Pull(178, 0.002));
            Assert.True(b12.Pull(178, 0) > b12.Pull(178, 0.005));
        }

        [Fact]
        public void AHoldingElectromagnetHoldsItsRatedForceAtItsRatedCurrent()
        {
            var em = Magnetics.CoilCircuit.Holding(0.020, 0.17 * 800, 25);
            Assert.InRange(em.Pull(0.17 * 800, 0), 24, 26);
            Assert.True(em.Pull(0.17 * 800, 0.001) < 0.5 * em.Pull(0.17 * 800, 0));   // a millimetre of air halves it at least
            Assert.Equal(0, em.Pull(0, 0));
        }

        private static PartLibrary Lib => PartLibrary.Default;

        [Fact]
        public void AMagnetLiftsSteelAndLeavesAluminium()
        {
            var w = new WorldDocument();
            var magnet = w.AddBody("box", 0.0127, 0.0127, 0.00635, new WorldPose { X = 0, Z = 0.013 }, "PLA");
            magnet.IsStatic = true;
            magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
            var steel = w.AddBody("box", 0.005, 0.005, 0.005, new WorldPose { X = 0, Z = 0 }, "ÇELİK");
            var alu = w.AddBody("box", 0.005, 0.005, 0.005, new WorldPose { X = 0.05, Z = 0 }, "ALÜMİNYUM");
            var magnet2 = w.AddBody("box", 0.0127, 0.0127, 0.00635, new WorldPose { X = 0.05, Z = 0.013 }, "PLA");
            magnet2.IsStatic = true;
            magnet2.Parameters[WorldPhysics.MagnetKey] = "N42";
            var geo = new ApproximateGeometry(w, Lib);
            var p = WorldPhysics.Build(w, geo.GeometryOf, null);
            double steel0 = p.PoseOf(steel.Id)!.Value.Position.Z, alu0 = p.PoseOf(alu.Id)!.Value.Position.Z;
            for (int i = 0; i < 500; i++) p.Advance(1e-3, null);
            double steel1 = p.PoseOf(steel.Id)!.Value.Position.Z, alu1 = p.PoseOf(alu.Id)!.Value.Position.Z;
            var pull = p.MagneticPull(magnet.Id);
            _out.WriteLine($"steel {1000 * steel0:0.0} → {1000 * steel1:0.0} mm, aluminium {1000 * alu0:0.0} → {1000 * alu1:0.0} mm, pull {pull?.Pull:0.00} N at {1000 * pull?.Gap:0.00} mm");
            Assert.True(steel1 - steel0 > 0.005, "the steel cube stays on the floor");
            Assert.True(Math.Abs(alu1 - alu0) < 0.0005, "the aluminium cube moved");
            Assert.True(pull is { Pull: > 0.05 } && pull.Value.Gap < 0.0005, "the steel is not held at the magnet");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ASolenoidPullsItsPlungerInOnlyWhenPowered(bool powered)
        {
            var w = new WorldDocument();
            // on its side, its stop face toward +X, 2 mm from the plunger's end
            var sol = w.AddComponent(Lib, "solenoid-b12-12v", new WorldPose { X = 0, Z = 0.001, Pitch = 90 });
            sol.IsStatic = true;
            var plunger = w.AddBody("box", 0.010, 0.004, 0.004, new WorldPose { X = 0.016 + 0.002 + 0.005, Z = 0.003 }, "ÇELİK");
            if (powered)
            {
                var psu = w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.2 });
                w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = sol.Id, Pin = "+" }, 22);
                w.Connect(new CableEnd { ObjectId = sol.Id, Pin = "-" }, new CableEnd { ObjectId = psu.Id, Pin = "-" }, 22);
            }

            var geo = new ApproximateGeometry(w, Lib);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            double x0 = p.PoseOf(plunger.Id)!.Value.Position.X;
            for (int i = 0; i < 300; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            double x1 = p.PoseOf(plunger.Id)!.Value.Position.X;
            var coil = wc.Compiled.DevicesOf(wc.ComponentRef(sol.Id)!).OfType<Resistor>().Single();
            _out.WriteLine($"powered {powered}: plunger {1000 * x0:0.00} → {1000 * x1:0.00} mm, coil {1000 * Math.Abs(coil.Current):0.0} mA, pull {p.MagneticPull(sol.Id)?.Pull:0.000} N");
            if (powered)
            {
                Assert.InRange(Math.Abs(coil.Current), 0.095, 0.115);   // 12 V over 110.8 Ω (and the cable)
                Assert.True(x0 - x1 > 0.0015, "the plunger was not pulled in");
            }
            else Assert.True(Math.Abs(x1 - x0) < 0.0002, "the plunger moved unpowered");
        }
    }
}
