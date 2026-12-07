using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [kompozit] A mixed-mode bending beam (ASTM D6671) delaminating along a mixed-mode cohesive interface (Camanho and
    /// Dávila's law, Benzeggagh and Kenane's toughness): for a lever giving a mode II share B, it starts on beam theory's
    /// compliance (Reeder and Crews); past the stable crack length its load follows fracture mechanics' curve for the toughness
    /// G_c(B); the interface fails at the share the lever sets and absorbs G_c(B) for every square metre the crack runs; the
    /// work done is what the beam holds plus what the interface absorbed.
    /// </summary>
    public class DelaminationMmbTests
    {
        private readonly ITestOutputHelper _out;

        public DelaminationMmbTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.2)]
        [InlineData(0.5)]
        [InlineData(0.8)]
        public void AMixedModeBendingBeamDelaminatesAtBenzeggaghKenanesToughness(double mixity)
        {
            var mmb = new CohesiveMmb { Lever = CohesiveMmb.LeverFor(mixity, 0.1) };   // carbon/epoxy arms as the DCB's and ENF's; G_Ic 352, G_IIc 800 J/m², η 2
            Assert.InRange(mmb.Mixity, mixity - 1e-12, mixity + 1e-12);
            double a0 = mmb.InitialCrack, reachL = mmb.LefmCritical(mmb.HalfSpan) * mmb.Compliance(mmb.HalfSpan);
            var run = mmb.Run(0.98 * reachL, 60);
            var peak = run.OrderByDescending(p => p.Force).First();
            _out.WriteLine($"B {mixity}: c {mmb.Lever * 1000:F2} mm, G_c {mmb.Toughness(mixity):F1} J/m², stable from {mmb.StableFrom * 1000:F1} mm; stiffness {run[0].Force / run[0].Deflection:F1} N/m (beam theory {1 / mmb.Compliance(a0):F1}); peak {peak.Force:F2} N (LEFM at a₀ {mmb.LefmCritical(a0):F2}, on its curve {mmb.LefmLoad(peak.Deflection):F2}); {mmb.Iterations} iterations");
            foreach (var p in run.Where((_, i) => i % 6 == 5))
                _out.WriteLine($"δ {p.Deflection * 1000:F3} mm: P {p.Force:F2} N (LEFM {mmb.LefmLoad(p.Deflection):F2}), crack {p.Crack * 1000:F2} mm, absorbed {p.Dissipated * 1000:F3} mJ");

            Assert.InRange(run[0].Force / run[0].Deflection * mmb.Compliance(a0), 0.97, 1.03);
            Assert.InRange(peak.Force / mmb.LefmCritical(a0), 0.85, 1.0);

            var growing = run.Where(p => p.Crack > a0 + 0.005 && p.Crack < mmb.HalfSpan - 0.003).ToList();
            Assert.True(growing.Count >= 3, growing.Count.ToString());
            foreach (var p in growing) Assert.InRange(p.Force / mmb.LefmLoad(p.Deflection), 0.97, 1.03);

            // as the crack runs steadily, the interface absorbs G_c(B) for each square metre, B of it in shear
            var (first, last) = (growing[0], growing[^1]);
            double absorbed = last.Dissipated - first.Dissipated, opened = mmb.Toughness(mixity) * mmb.Width * (last.Crack - first.Crack);
            double shear = last.ShearWork - first.ShearWork, across = last.OpeningWork - first.OpeningWork, share = shear / (shear + across);
            _out.WriteLine($"crack {first.Crack * 1000:F2} → {last.Crack * 1000:F2} mm: absorbed {absorbed * 1000:F2} mJ, G_c·b·Δa {opened * 1000:F2} mJ; shear's share of the interface's work {share:F4}");
            Assert.InRange(absorbed / opened, 0.97, 1.03);
            Assert.InRange(share, mixity - 0.02, mixity + 0.02);

            double work = 0;
            for (int i = 0; i < run.Count; i++)
            {
                double d0 = i == 0 ? 0 : run[i - 1].Deflection, p0 = i == 0 ? 0 : run[i - 1].Force;
                work += 0.5 * (p0 + run[i].Force) * (run[i].Deflection - d0);
            }

            double held = 0.5 * run[^1].Force * run[^1].Deflection + run[^1].Dissipated;
            _out.WriteLine($"work {work * 1000:F2} mJ, stored + absorbed {held * 1000:F2} mJ");
            Assert.InRange(work / held, 0.98, 1.02);
        }

        [Fact]
        public void AtAThirdOfTheHalfSpanTheLeverIsTheEndNotchedFlexureTest()
        {
            // c = L/3: the hinge's lift is a quarter of the saddle's push, which cancels mode I; the saddle carries 4P/3
            var mmb = new CohesiveMmb { Lever = 0.1 / 3, InitialCrack = 0.075 };
            var enf = new CohesiveEnf { InitialCrack = 0.075 };
            Assert.InRange(mmb.Mixity, 1 - 1e-12, 1 + 1e-12);
            Assert.InRange(mmb.Compliance(0.075) / (enf.Compliance(0.075) * 16 / 9), 1 - 1e-12, 1 + 1e-12);
            Assert.InRange(mmb.LefmCritical(0.075) / (enf.LefmCritical(0.075) * 3 / 4), 1 - 1e-12, 1 + 1e-12);
        }
    }
}
