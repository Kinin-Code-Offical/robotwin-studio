using System;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d4-11] The parts' convection (WorldPhysics.SolidConvection: Churchill–Chu in still air, Churchill–Bernstein in a
    /// draught, over the part's middle size as a horizontal cylinder) against the measurement-based tables it should agree
    /// with: Morgan 1975 for natural convection from horizontal cylinders, Hilpert 1933 (Incropera, table 7.2) for air
    /// across a cylinder. A vertical plate, whose own correlation (Churchill–Chu over its height) the model does not use,
    /// is written out as the model's limit.
    /// </summary>
    public class ConvectionMeasurementTests
    {
        private readonly ITestOutputHelper _out;

        public ConvectionMeasurementTests(ITestOutputHelper output) => _out = output;

        private static (double K, double Nu, double Alpha, double Pr) Air(double tf)
        {
            double rho = RobotTwin.CoreSim.Sdk.Atmosphere.Density(tf, 101325, 0);
            double k = 0.0241 + 7.6e-5 * tf, nu = RobotTwin.CoreSim.Sdk.Atmosphere.Viscosity(tf) / rho, alpha = k / (rho * 1006);
            return (k, nu, alpha, nu / alpha);
        }

        private static double Morgan(double ra) => ra < 1e-2 ? 0.675 * Math.Pow(ra, 0.058) : ra < 1e2 ? 1.02 * Math.Pow(ra, 0.148) : ra < 1e4 ? 0.850 * Math.Pow(ra, 0.188) : ra < 1e7 ? 0.480 * Math.Pow(ra, 0.25) : 0.125 * Math.Pow(ra, 1.0 / 3);

        private static double Hilpert(double re, double pr)
        {
            var (c, m) = re < 4 ? (0.989, 0.330) : re < 40 ? (0.911, 0.385) : re < 4000 ? (0.683, 0.466) : re < 40000 ? (0.193, 0.618) : (0.027, 0.805);
            return c * Math.Pow(re, m) * Math.Cbrt(pr);
        }

        [Theory]
        [InlineData(0.003, 60)]
        [InlineData(0.01, 30)]
        [InlineData(0.01, 60)]
        [InlineData(0.03, 30)]
        [InlineData(0.05, 60)]
        public void StillAirMatchesMorgansMeasurements(double d, double rise)
        {
            double ts = 20 + rise, tf = 20 + rise / 2;
            var (k, nu, alpha, _) = Air(tf);
            double ra = 9.81 * rise / (tf + 273.15) * d * d * d / (nu * alpha);
            double morgan = Morgan(ra) * k / d;
            WorldPhysics.SolidConvection(d, ts, 20, 0, 101325, 0, out double model);
            _out.WriteLine($"Ø{d * 1000:0} mm, +{rise:0} K: Ra {ra:0.0E0}, model {model:F2} W/m²K, Morgan {morgan:F2} ({100 * (model / morgan - 1):+0.0;-0.0} %)");
            Assert.InRange(model / morgan, 0.80, 1.10);   // Churchill–Chu runs 6–18 % under Morgan, most at small Ra
        }

        [Theory]
        [InlineData(0.005, 1)]
        [InlineData(0.01, 3)]
        [InlineData(0.03, 3)]
        [InlineData(0.05, 10)]
        public void ADraughtMatchesHilpertsMeasurements(double d, double v)
        {
            double ts = 40, tf = 30;
            var (k, nu, _, pr) = Air(tf);
            double re = v * d / nu, hilpert = Hilpert(re, pr) * k / d;
            double model = WorldPhysics.SolidConvection(d, ts, 20, v, 101325, 0, out _);
            _out.WriteLine($"Ø{d * 1000:0} mm in {v:0} m/s: Re {re:0}, model {model:F2} W/m²K (natural folded in), Hilpert {hilpert:F2} ({100 * (model / hilpert - 1):+0.0;-0.0} %)");
            Assert.InRange(model / hilpert, 0.85, 1.20);
        }

        [Fact]
        public void AVerticalPlatesOwnCorrelationIsTheModelsLimit()
        {
            // a 100 mm tall vertical plate, 30 K over the room: Churchill–Chu for a vertical plate over its height
            double l = 0.1, rise = 30, tf = 35;
            var (k, nu, alpha, pr) = Air(tf);
            double ra = 9.81 * rise / (tf + 273.15) * l * l * l / (nu * alpha);
            double root = 0.825 + 0.387 * Math.Pow(ra, 1.0 / 6) / Math.Pow(1 + Math.Pow(0.492 / pr, 9.0 / 16), 8.0 / 27);
            double plate = root * root * k / l;
            WorldPhysics.SolidConvection(l, 20 + rise, 20, 0, 101325, 0, out double model);   // the model over the same 100 mm
            _out.WriteLine($"vertical plate 100 mm, +30 K: model {model:F2} W/m²K, vertical-plate correlation {plate:F2} ({100 * (model / plate - 1):+0.0;-0.0} %)");
            Assert.InRange(model / plate, 0.7, 1.3);   // the model's limit, written on the validation page
        }
    }
}
