using System;
using System.Linq;
using RobotTwin.CoreSim.Aero;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d3-6] Stall of a finite wing along its span (the lifting line, nonlinear in each strip's section polar), against what
    /// wind tunnels show: an unswept wing of aspect ratio 5 or more reaches about 0.9 of its section's maximum lift
    /// (Raymer, eq. 12.15, from tests); a rectangular wing stalls first at its root and a strongly tapered one out toward
    /// its tips (Anderson, Fundamentals of Aerodynamics, 5.3, from tuft and flow visualisation); the finite wing stalls at a
    /// larger geometric angle than its section, by the induced angle; past stall the lift falls and the stalled part of
    /// the span grows.
    /// </summary>
    public class AeroFiniteWingStallTests
    {
        private readonly ITestOutputHelper _out;

        public AeroFiniteWingStallTests(ITestOutputHelper output) => _out = output;

        private const double V = 30, Rho = 1.225;

        private static (double Cl, double FirstStallY, double Stalled) At(LiftingSurface wing, double deg)
        {
            double a = deg * Math.PI / 180, q = 0.5 * Rho * V * V;
            double cl = 0;
            // settle the lifting line's induced angles at this angle (they iterate from the last evaluation)
            for (int k = 0; k < 30; k++)
            {
                var l = wing.Evaluate(new AeroState(new Vec3(V * Math.Cos(a), 0, -V * Math.Sin(a)), Vec3.Zero, Rho, 343, 1.81e-5));
                var flow = new Vec3(-Math.Cos(a), 0, Math.Sin(a));
                cl = (l.Force - flow * l.Force.Dot(flow)).Length * Math.Sign(l.Force.Z) / (q * wing.Area);
            }

            var strips = wing.StripStates().ToList();
            double half = wing.Span / 2, first = double.NaN, stalledArea = 0, area = 0;
            foreach (var s in strips)
            {
                area += s.Area;
                if (!s.Stalled) continue;
                stalledArea += s.Area;
                double y = Math.Abs(s.Point.Y) / half;
                if (double.IsNaN(first) || y < first) first = y;
            }

            return (cl, first, stalledArea / Math.Max(1e-12, area));
        }

        private static (double ClMax, double AlphaMax, double FirstStallY, double FirstStallAlpha) Sweep(LiftingSurface wing)
        {
            double best = 0, bestA = 0, firstY = double.NaN, firstA = double.NaN;
            for (double deg = 0; deg <= 24; deg += 0.25)
            {
                var (cl, y, frac) = At(wing, deg);
                if (cl > best)
                {
                    best = cl;
                    bestA = deg;
                }

                if (double.IsNaN(firstA) && frac > 0)
                {
                    firstA = deg;
                    firstY = y;
                }
            }

            return (best, bestA, firstY, firstA);
        }

        private static (double ClMax, double Alpha) Section()
        {
            double best = 0, at = 0, re = V * 0.2 / 1.5e-5;
            for (double deg = 0; deg <= 24; deg += 0.05)
            {
                double cl = ParametricAirfoil.Naca0012.Evaluate(deg * Math.PI / 180, 0, re).Cl;
                if (cl > best)
                {
                    best = cl;
                    at = deg;
                }
            }

            return (best, at);
        }

        [Theory]
        [InlineData(6.0)]
        [InlineData(8.0)]
        public void AnUnsweptWingReachesNineTenthsOfItsSectionsMaximumLift(double aspectRatio)
        {
            double chord = 0.2;
            var wing = new LiftingSurface { Span = aspectRatio * chord, RootChord = chord, TipChord = chord, Airfoil = ParametricAirfoil.Naca0012, StripsPerSide = 16, Oswald = 1.0 };
            var (clMax, aMax, y, a1) = Sweep(wing);
            var (sec, secA) = Section();
            _out.WriteLine($"AR {aspectRatio}: C_L,max {clMax:0.000} at {aMax:0.0}° (section {sec:0.000} at {secA:0.0}°, ratio {clMax / sec:0.000}); first stall at {a1:0.0}°, {100 * y:0} % of the half-span");
            ValidationRecord.Gather("aero.finite", aspectRatio, 2, (Ratio: clMax / sec, At: aMax, Section: secA), r =>   // [d21-1b] AR 6, then 8
            {
                ValidationRecord.Cells("aero.finite-clmax", ValidationRecord.Cell.Of("≈ 0,9", "≈ 0.9"), ValidationRecord.Nums("0.000", "", " / ", r[0].Ratio, r[1].Ratio));
                ValidationRecord.Cells("aero.finite-stall-angle", ValidationRecord.Text("> {0}°", "> {0}°", ValidationRecord.Num(r[0].Section, "0.0")), ValidationRecord.Nums("0.0", "°", " / ", r[0].At, r[1].At));
            });
            Assert.InRange(clMax / sec, 0.82, 0.98);
            Assert.True(aMax > secA, "the finite wing stalls at a larger angle than its section");
        }

        [Fact]
        public void ARectangularWingStallsAtItsRootAndATaperedOneOutboard()
        {
            var rect = new LiftingSurface { Span = 1.2, RootChord = 0.2, TipChord = 0.2, Airfoil = ParametricAirfoil.Naca0012, StripsPerSide = 16, Oswald = 1.0 };
            var taper = new LiftingSurface { Span = 1.2, RootChord = 0.32, TipChord = 0.08, Airfoil = ParametricAirfoil.Naca0012, StripsPerSide = 16, Oswald = 1.0 };
            var r = Sweep(rect);
            var t = Sweep(taper);
            _out.WriteLine($"rectangular: first stall at {r.FirstStallAlpha:0.0}°, {100 * r.FirstStallY:0} % of the half-span; taper 0.25: at {t.FirstStallAlpha:0.0}°, {100 * t.FirstStallY:0} %");
            ValidationRecord.Cells("aero.first-stall", ValidationRecord.Cell.Of("kök / uçlara yakın", "root / near the tips"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1}", "{0} / {1}", ValidationRecord.Pct(100 * r.FirstStallY, "0"), ValidationRecord.Pct(100 * t.FirstStallY, "0")));
            Assert.True(r.FirstStallY < 0.35, "the rectangular wing should stall at its root first");
            Assert.True(t.FirstStallY > 0.5, "the tapered wing should stall outboard first");

            // past the stall the lift falls and the stalled part of the span grows
            var a = At(rect, r.AlphaMax + 4);
            var b = At(rect, r.AlphaMax);
            _out.WriteLine($"rectangular at {r.AlphaMax:0.0}°: C_L {b.Cl:0.000}, stalled {100 * b.Stalled:0} %; at {r.AlphaMax + 4:0.0}°: C_L {a.Cl:0.000}, stalled {100 * a.Stalled:0} %");
            ValidationRecord.Cells("aero.post-stall", ValidationRecord.Cell.Of("düşer, büyür", "falls, grows"),   // [d21-1b]
                ValidationRecord.Text("{0} → {1}; {2} → {3}", "{0} → {1}; {2} → {3}", ValidationRecord.Num(b.Cl, "0.000"), ValidationRecord.Num(a.Cl, "0.000"), ValidationRecord.Pct(100 * b.Stalled, "0"), ValidationRecord.Pct(100 * a.Stalled, "0")));
            Assert.True(a.Cl < b.Cl);
            Assert.True(a.Stalled > b.Stalled);
        }
    }
}
