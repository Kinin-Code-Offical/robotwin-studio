using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [kompozit] A double cantilever beam (ASTM D5528) delaminating along a bilinear cohesive interface: its starter crack
    /// runs on linear elastic fracture mechanics' curve, at 0.94 of its load √(b·EI·G_c)/a₀ for a₀ (the cohesive zone's soft
    /// root makes the crack 3.5 mm longer in effect, as corrected beam theory has it); the force then follows LEFM's P = √(⅔)·(b·G_c)^¾·(EI)^¼/√δ
    /// as the crack grows, the interface has absorbed G_c for every square metre the crack opened, and the work done on the
    /// arms is what they hold plus what the interface absorbed.
    /// </summary>
    public class DelaminationTests
    {
        private readonly ITestOutputHelper _out;

        public DelaminationTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ADoubleCantileverBeamDelaminatesAsFractureMechanicsSays()
        {
            var dcb = new CohesiveDcb();   // carbon/epoxy: E₁₁ 150 GPa, arms 1.98 mm, 20 mm wide, a₀ 55 mm, G_c 352 J/m², 30 MPa
            var run = dcb.Run(0.012, 240);
            var peak = run.OrderByDescending(p => p.Force).First();
            _out.WriteLine($"peak {peak.Force:F2} N at δ {peak.Opening * 1000:F2} mm (LEFM {dcb.LefmCritical:F2} N)");
            foreach (var p in run.Where((_, i) => i % 30 == 29))
                _out.WriteLine($"δ {p.Opening * 1000:F2} mm: P {p.Force:F2} N (LEFM {dcb.LefmLoad(p.Opening):F2}), crack {p.Crack * 1000:F1} mm, absorbed {p.Dissipated * 1000:F3} mJ");
            // the peak sits on LEFM's propagation curve; below its a₀ load, as the cohesive zone softens the root (a longer crack in effect)
            Assert.InRange(peak.Force / dcb.LefmLoad(peak.Opening), 0.97, 1.03);
            Assert.InRange(peak.Force / dcb.LefmCritical, 0.9, 1.0);

            var late = run.Where(p => p.Crack > dcb.InitialCrack + 0.01).ToList();
            Assert.NotEmpty(late);
            foreach (var p in late) Assert.InRange(p.Force / dcb.LefmLoad(p.Opening), 0.97, 1.03);

            var last = run[^1];
            double opened = dcb.Toughness * dcb.Width * (last.Crack - dcb.InitialCrack);
            Assert.InRange(last.Dissipated / opened, 1.0, 1.15);   // and the process zone ahead of the crack, partly spent

            // the work on the arms (∫P dδ) is the arms' elastic energy (½·P·δ) and what the interface absorbed
            double work = 0;
            for (int i = 0; i < run.Count; i++)
            {
                double d0 = i == 0 ? 0 : run[i - 1].Opening, p0 = i == 0 ? 0 : run[i - 1].Force;
                work += 0.5 * (p0 + run[i].Force) * (run[i].Opening - d0);
            }

            double held = 0.5 * last.Force * last.Opening + last.Dissipated;
            _out.WriteLine($"work {work * 1000:F3} mJ, stored + absorbed {held * 1000:F3} mJ");
            Assert.InRange(work / held, 0.98, 1.02);
        }
    }
}
