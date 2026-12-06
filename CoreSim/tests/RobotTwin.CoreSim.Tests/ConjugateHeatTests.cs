using System;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cht] Conjugate heat transfer on the flow grid. Through a solid layer and a still fluid layer between a hot and a cold
    /// wall the heat flux is ΔT over the two resistances in series, L_s/k_s + L_f/k_f, and the temperature at the interface
    /// is where they meet. In laminar flow between two plates held at one temperature, once the flow and its temperature
    /// are fully developed, the Nusselt number on the hydraulic diameter 2H is 7.54 (Shah and London 1978).
    /// </summary>
    public class ConjugateHeatTests
    {
        private readonly ITestOutputHelper _out;

        public ConjugateHeatTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ASolidAndAStillFluidConductInSeries()
        {
            const int nx = 4, ny = 40;
            var flow = new Lbm2D(nx, ny, 0.8, 0);
            for (int x = 0; x < nx; x++)
                for (int y = 0; y < 20; y++) flow.Solid[flow.Index(x, y)] = true;
            flow.Initialise(0, 0);
            const double af = 0.02, aS = 0.2;   // the solid conducts ten times better
            var heat = new LbmThermal2D(flow, af, aS) { Left = ThermalSide.Periodic, Right = ThermalSide.Periodic, Bottom = ThermalSide.Fixed, BottomT = 1, Top = ThermalSide.Fixed, TopT = 0 };
            heat.Initialise(0.5);
            heat.Step(60000);
            double q = 1 / (20 / aS + 20 / af), meet = q * 20 / af;
            double gradF = (heat.Temperature[heat.Index(1, 25)] - heat.Temperature[heat.Index(1, 35)]) / 10;
            double gradS = (heat.Temperature[heat.Index(1, 5)] - heat.Temperature[heat.Index(1, 15)]) / 10;
            double atInterface = heat.Temperature[heat.Index(1, 20)] + 0.5 * gradF;   // the face half a cell below the first fluid cell
            _out.WriteLine($"flux in the fluid {af * gradF:E5}, in the solid {aS * gradS:E5} (series {q:E5}); interface {atInterface:0.0000} (series {meet:0.0000})");
            Assert.InRange(af * gradF / q, 0.98, 1.02);
            Assert.InRange(aS * gradS / q, 0.98, 1.02);
            Assert.InRange(atInterface, meet - 0.01, meet + 0.01);
        }

        [Fact]
        public void FullyDevelopedFlowBetweenHotPlatesHasNusselt754()
        {
            const int nx = 400, ny = 21;
            const double umean = 0.04, alpha = 0.02;   // Péclet U·H/α 42
            var flow = new Lbm2D(nx, ny, 0.8, 0) { Bottom = LbmBoundary.Wall, Top = LbmBoundary.Wall, Smagorinsky = 0, Right = LbmBoundary.Pressure };
            flow.InletProfile = y => { double eta = (y + 0.5) / ny; return 6 * umean * eta * (1 - eta); };
            flow.Initialise(0, 0);
            flow.Step(25000);
            var heat = new LbmThermal2D(flow, alpha, alpha) { Left = ThermalSide.Fixed, LeftT = 0, Right = ThermalSide.Outflow, Bottom = ThermalSide.Fixed, BottomT = 1, Top = ThermalSide.Fixed, TopT = 1 };
            heat.Step(60000);
            // the heat the walls give is what the flow carries on: d(Σu·T)/dx = 2·q_w, and h = q_w/(Tw − Tb), Nu = h·2H/α
            double Carried(int x)
            {
                double f = 0;
                for (int y = 0; y < ny; y++)   // carried by the flow, less what conducts back along the channel (a Péclet of 42)
                    f += flow.Ux[flow.Index(x, y)] * heat.Temperature[heat.Index(x, y)] - alpha * (heat.Temperature[heat.Index(x + 1, y)] - heat.Temperature[heat.Index(x - 1, y)]) / 2;
                return f;
            }

            double tb = heat.BulkTemperature(200), qw = (Carried(250) - Carried(150)) / 100 / 2, nu = qw / (1 - tb) * 2 * ny / alpha;
            double tWall = heat.Temperature[heat.Index(200, 0)], qWall = alpha * (1 - tWall) / 0.5, nuWall = qWall / (1 - tb) * 2 * ny / alpha;
            _out.WriteLine($"bulk at x 200 {tb:0.0000}; Nu {nu:0.000} from the heat carried, {nuWall:0.000} from the wall's gradient (Shah and London 7.54)");
            Assert.InRange(nuWall, 7.54 * 0.96, 7.54 * 1.04);
            Assert.InRange(nu, 7.54 * 0.95, 7.54 * 1.07);   // the lattice's slight compressibility: Σu falls 6 % along the channel, which the balance reads as heat
        }

        /// <summary>
        /// [cht] A solid layer at 1 beside a still fluid layer at 0, sealed all round: the heat it holds stays, and they settle at
        /// the heat-capacity-weighted mean R/(R + 1), R = ρc_s/ρc_f (not ½, which a common ρc would give); the steady flux
        /// between fixed walls does not change with R.
        /// </summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(3.0)]
        [InlineData(10.0)]
        public void ASealedSolidAndFluidSettleAtTheirHeatCapacitiesMean(double ratio)
        {
            const int nx = 4, ny = 40;
            var flow = new Lbm2D(nx, ny, 0.8, 0);
            for (int x = 0; x < nx; x++)
                for (int y = 0; y < 20; y++) flow.Solid[flow.Index(x, y)] = true;
            flow.Initialise(0, 0);
            var heat = new LbmThermal2D(flow, 0.05, 0.05) { SolidHeatCapacityRatio = ratio, Left = ThermalSide.Periodic, Right = ThermalSide.Periodic, Bottom = ThermalSide.Insulated, Top = ThermalSide.Insulated };
            heat.Initialise(0);
            for (int x = 0; x < nx; x++)
                for (int y = 0; y < 20; y++) heat.Temperature[heat.Index(x, y)] = 1;
            heat = Reseed(heat, flow, ratio);
            double h0 = heat.Enthalpy();
            heat.Step(80000);
            double expected = ratio / (ratio + 1), t = heat.Temperature[heat.Index(1, 30)];
            _out.WriteLine($"ρc ratio {ratio}: settles at {t:0.00000} ({expected:0.00000}), heat held {heat.Enthalpy() / h0:0.0000000} of the start");
            Assert.InRange(t, expected - 0.002, expected + 0.002);
            Assert.InRange(heat.Enthalpy() / h0, 0.9999, 1.0001);
        }

        private static LbmThermal2D Reseed(LbmThermal2D heat, Lbm2D flow, double ratio)
        {
            // a fresh field whose populations start in equilibrium with the solid at 1 and the fluid at 0
            var t = (double[])heat.Temperature.Clone();
            var fresh = new LbmThermal2D(flow, 0.05, 0.05) { SolidHeatCapacityRatio = ratio, Left = heat.Left, Right = heat.Right, Bottom = heat.Bottom, Top = heat.Top };
            fresh.Initialise(t);
            return fresh;
        }
    }
}
