using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [malzeme-sicaklik] Properties that change with temperature: published curves read where they are given, a
    /// warm plastic beam bending by its modulus' fall, and a steel bar's steady temperature with its k(T) against the
    /// Kirchhoff transform's closed form.
    /// </summary>
    public class MaterialTemperatureTests
    {
        private readonly ITestOutputHelper _out;

        public MaterialTemperatureTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void PublishedCurvesAreReadAtTheirPointsAndBetween()
        {
            var al = StructuralMaterial.For("ALÜMİNYUM");
            // 6061-T6 after 10 000 h: 103 MPa at 204 °C, 214 MPa at 149 °C (ASM); 200 °C lies between, straight
            Assert.InRange(al.Yield * al.YieldFactor(204), 102.9e6, 103.1e6);
            double at200 = al.Yield * al.YieldFactor(200);
            double between = 103e6 + (214e6 - 103e6) * 4 / 55;
            _out.WriteLine($"6061-T6 yield at 200 °C {at200 / 1e6:F1} MPa (table between 149 and 204 °C: {between / 1e6:F1})");
            ValidationRecord.Row("mat.al-yield-200", between / 1e6, at200 / 1e6, "MPa", 1, 2);
            Assert.InRange(at200, between * 0.999, between * 1.001);
            Assert.False(al.OutsideTables(200));
            Assert.True(al.OutsideTables(450));   // past the table: its end value, and a warning

            // structural steel (EN 1993-1-2): E at 500 °C is 60 %, the yield at 600 °C 47 %, k and c_p from the formulas
            var steel = StructuralMaterial.For("ÇELİK");
            Assert.Equal(0.6, steel.ModulusFactor(500), 9);
            Assert.Equal(0.47, steel.YieldFactor(600), 9);
            Assert.InRange(steel.ConductivityAt(400) / (steel.Conductivity * (54 - 3.33e-2 * 400) / (54 - 3.33e-2 * 20)), 0.9999, 1.0001);
            double Cp(double t) => 425 + 0.773 * t - 1.69e-3 * t * t + 2.22e-6 * t * t * t;
            Assert.InRange(steel.SpecificHeatAt(300) / (steel.SpecificHeat * Cp(300) / Cp(20)), 0.9999, 1.0001);
            // its thermal strain from 20 to 400 °C is the Eurocode's elongation over that range, scaled to its own α
            double Elong(double t) => 1.2e-5 * t + 0.4e-8 * t * t;
            double eurocode = (Elong(400) - Elong(20)) * steel.Alpha / (1.2e-5 + 0.8e-8 * 20);
            Assert.InRange(steel.FreeStrain(20, 400) / eurocode, 0.99999, 1.00001);
            // a plastic's modulus falls by an order of magnitude through its glass transition
            var pla = StructuralMaterial.For("PLA");
            Assert.True(pla.ModulusFactor(70) < 0.1 * pla.ModulusFactor(40));
        }

        [Fact]
        public void AWarmPlasticBeamBendsByItsModulusFall()
        {
            // 100 × 10 × 5 mm PLA cantilever, 1 N at its tip, at 20 and at 50 °C
            const double L = 0.1, b = 0.01, h = 0.005;
            var mat = StructuralMaterial.For("PLA");
            double Deflection(double temp)
            {
                var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, b, h), 20, 2, 2);
                var m = new ElasticModel(mesh, mat);
                m.SetTemperature(_ => temp);
                m.FixNodes(p => p.X < 1e-9);
                double Tip(double load)
                {
                    var lc = new FemLoadCase { InertiaRelief = false };
                    lc.Loads.Add(new PointLoad(new Vec3(L, b / 2, h / 2), new Vec3(0, 0, -load)));
                    var sol = m.Solve(lc);
                    int tip = m.NearestNode(new Vec3(L, b / 2, h / 2));
                    return sol.Displacement[3 * tip + 2];
                }

                return Tip(1) - Tip(0);   // the load's own bending (the warm beam also grows)
            }

            double cold = Deflection(20), warm = Deflection(50);
            double ratio = mat.ModulusFactor(20) / mat.ModulusFactor(50);
            _out.WriteLine($"tip {cold * 1000:F4} mm at 20 °C, {warm * 1000:F4} mm at 50 °C: ×{warm / cold:F4}, E(20)/E(50) {ratio:F4}");
            ValidationRecord.Row("mat.pla-warm-beam", ratio, warm / cold, "×", 4, 3);
            Assert.InRange(warm / cold / ratio, 0.999, 1.001);
        }

        [Fact]
        public void ASteelBarsTemperatureFollowsItsConductivitysFall()
        {
            // 100 mm steel bar, 20 °C at one end and 600 °C at the other, insulated sides: with k = k0·(54 − 0.0333·θ)/53.33
            // the Kirchhoff transform U = ∫k dθ is linear along it: 54θ − 0.01665θ² goes straight from one end to the other
            const double L = 0.1, a = 0.01;
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, a, a), 20, 1, 1);
            var m = new ElasticModel(mesh, StructuralMaterial.For("ÇELİK"));
            var t = m.SolveTemperature(new ThermalBoundary { Held = p => p.X < 1e-9 ? 20 : p.X > L - 1e-9 ? 600 : null });
            double U(double th) => 54 * th - 0.01665 * th * th;
            double Theta(double u) => (54 - Math.Sqrt(54 * 54 - 4 * 0.01665 * u)) / (2 * 0.01665);
            double mid = Theta((U(20) + U(600)) / 2);
            double sim = t[m.NearestNode(new Vec3(L / 2, a / 2, a / 2))];
            _out.WriteLine($"middle {sim:F3} °C, Kirchhoff {mid:F3} °C (constant k would give 310)");
            ValidationRecord.Row("mat.steel-kirchhoff", mid, sim, "°C", 2, 3);
            Assert.InRange(sim - mid, -0.2, 0.2);
        }

        [Fact]
        public void AHotSteelPartStoresItsHeatAlongItsSpecificHeatCurve()
        {
            // a 2 cm steel cube heated by 3 kW for 3 s: c_p grows with it (EN 1993-1-2), the energy books count ∫c_p dT
            var w = new RobotTwin.CoreSim.Sandbox.WorldDocument();
            var cube = w.AddBody("box", 0.02, 0.02, 0.02, new RobotTwin.CoreSim.Sandbox.WorldPose(), "ÇELİK");
            cube.Parameters["heat.w"] = "3000";
            using var r = new RobotTwin.CoreSim.Automation.WorldRunner(w, new RobotTwin.CoreSim.Automation.RunnerOptions { Firmware = false });
            for (int i = 0; i < 3000; i++) r.Step(1e-3);
            var p = r.Physics!;
            double t = p.TemperatureOf(cube.Id);
            var thermal = p.EnergyBalance().Single(a => a.Account == RobotTwin.CoreSim.Sandbox.EnergyAccount.Thermal);
            var steel = StructuralMaterial.For("ÇELİK");
            double mean = steel.SpecificHeatCurve!.Integral(20, t) / (t - 20);
            _out.WriteLine($"{t:F1} °C, its c_p on average ×{mean:F3} of 20 °C's; heat stored {thermal.Store:F1} J, unbooked {thermal.Unaccounted:F3} J of {thermal.In:F1} J in");
            Assert.True(t > 250, "it got hot");
            Assert.True(mean > 1.1, "its c_p grew with it");
            Assert.InRange(Math.Abs(thermal.Unaccounted), 0, 0.005 * thermal.In);
        }

        /// <summary>[isi-kosesi] Where a heat step ends on a curve, ∫c_p dT = given − lost·T: for random steps up and down, over corners and past both ends.</summary>
        [Fact]
        public void AHeatStepEndsWhereItsCurveHoldsWhatItWasGiven()
        {
            var cp = StructuralMaterial.For("ÇELİK").SpecificHeatCurve!;
            var r = new Random(1);
            double worst = 0;
            for (int k = 0; k < 20000; k++)
            {
                double from = r.Next(5) == 0 ? cp.Points[r.Next(cp.Points.Count)].T : -100 + 1500 * r.NextDouble(), lost = r.Next(3) == 0 ? 0 : r.NextDouble();
                double given = lost * from + (r.NextDouble() - 0.5) * Math.Pow(10, 4 * r.NextDouble()), t = cp.After(from, given, lost);
                worst = Math.Max(worst, Math.Abs(cp.Integral(from, t) + lost * t - given) / (1 + Math.Abs(given)));
            }

            _out.WriteLine($"off by {worst:E1} of what was given at most");
            Assert.InRange(worst, 0, 1e-9);
            Assert.Equal(300, cp.After(300, 0, 0));
        }

        /// <summary>
        /// [isi-kosesi] Steel blocks of 13.6 g quenched through the Curie peak (their c_p is eleven times the room's at 735 °C):
        /// what they give up is the area under their c_p. With the c_p at the step's middle the corners of the curve lost joules.
        /// </summary>
        [Theory]
        [InlineData(760)]
        [InlineData(732)]
        public void SteelQuenchedThroughItsCuriePeakGivesUpTheHeatItHeld(double hot)
        {
            var w = new RobotTwin.CoreSim.Sandbox.WorldDocument();
            foreach (var (x, watts) in new[] { (0.0, -300), (0.1, -700), (0.2, -1500) })
            {
                var block = w.AddBody("box", 0.012, 0.012, 0.012, new RobotTwin.CoreSim.Sandbox.WorldPose { X = x }, "steel");
                block.Parameters["temperature"] = hot.ToString(System.Globalization.CultureInfo.InvariantCulture);
                block.Parameters["heat.w"] = watts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            using var r = new RobotTwin.CoreSim.Automation.WorldRunner(w, new RobotTwin.CoreSim.Automation.RunnerOptions { Firmware = false });
            (double Out, double Off) Books()
            {
                var t = r.Physics!.EnergyBalance().Single(a => a.Account == RobotTwin.CoreSim.Sandbox.EnergyAccount.Thermal);
                return (t.Out, Math.Abs(t.Unaccounted));
            }

            r.Step(1e-3);
            double worst = 0;
            for (int i = 0; i < 1500; i++)
            {
                r.Step(1e-3);
                worst = Math.Max(worst, Books().Off);
            }

            _out.WriteLine($"{string.Join(", ", w.Objects.Select(o => $"{r.Physics!.TemperatureOf(o.Id):F1} °C"))}; {Books().Out:F1} J given off, {worst:E1} J unbooked at most");
            Assert.True(Books().Out > 1000, "they cool");
            Assert.InRange(worst, 0, 1e-6);
        }
    }
}
