using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [kompozit] An end-notched flexure beam (ASTM D7905) delaminating in shear along a bilinear cohesive interface: it starts
    /// on beam theory's compliance (2L³ + 3a³)/(8Ebh³) for its starter crack; the crack runs at 0.95 of fracture mechanics'
    /// load 4b/(3a₀)·√(Eh³G_IIc) (the cohesive zone's soft root, as in mode I), the peak on LEFM's curve; past a₀ = 0.75·L the
    /// growth is stable, the force following LEFM's curve as the crack grows toward the load; the interface absorbs G_IIc for
    /// every square metre the crack runs, and the work done is what the beam holds plus what the interface absorbed.
    /// </summary>
    public class DelaminationEnfTests
    {
        private readonly ITestOutputHelper _out;

        public DelaminationEnfTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void AnEndNotchedFlexureBeamDelaminatesInShearAsFractureMechanicsSays()
        {
            var enf = new CohesiveEnf();   // carbon/epoxy arms: E₁₁ 150 GPa, 1.98 mm, 20 mm wide; span 200 mm, a₀ 75 mm; G_IIc 800 J/m², 60 MPa
            double a0 = enf.InitialCrack, reachL = enf.LefmCritical(enf.HalfSpan) * enf.Compliance(enf.HalfSpan);
            var run = enf.Run(0.98 * reachL, 60);
            var peak = run.OrderByDescending(p => p.Force).First();
            _out.WriteLine($"stiffness {run[0].Force / run[0].Deflection:F1} N/m (beam theory {1 / enf.Compliance(a0):F1}); peak {peak.Force:F2} N at δ {peak.Deflection * 1000:F3} mm (LEFM at a₀ {enf.LefmCritical(a0):F2} N, on its curve {enf.LefmLoad(peak.Deflection):F2}); {enf.Iterations} iterations");
            foreach (var p in run.Where((_, i) => i % 6 == 5))
                _out.WriteLine($"δ {p.Deflection * 1000:F3} mm: P {p.Force:F2} N (LEFM {enf.LefmLoad(p.Deflection):F2}), crack {p.Crack * 1000:F2} mm, absorbed {p.Dissipated * 1000:F3} mJ");

            Assert.InRange(run[0].Force / run[0].Deflection * enf.Compliance(a0), 0.99, 1.01);
            Assert.InRange(peak.Force / enf.LefmCritical(a0), 0.9, 1.0);
            Assert.InRange(peak.Force / enf.LefmLoad(peak.Deflection), 0.97, 1.03);

            var growing = run.Where(p => p.Crack > a0 + 0.005 && p.Crack < enf.HalfSpan - 0.003).ToList();
            Assert.True(growing.Count >= 3, growing.Count.ToString());
            foreach (var p in growing) Assert.InRange(p.Force / enf.LefmLoad(p.Deflection), 0.98, 1.02);

            // the zone ahead of the crack moves on with it: between two growing states the interface absorbed G_IIc·b·Δa
            var (first, last) = (growing[0], growing[^1]);
            double absorbed = last.Dissipated - first.Dissipated, opened = enf.Toughness * enf.Width * (last.Crack - first.Crack);
            _out.WriteLine($"crack {first.Crack * 1000:F2} → {last.Crack * 1000:F2} mm: absorbed {absorbed * 1000:F2} mJ, G_IIc·b·Δa {opened * 1000:F2} mJ");
            Assert.InRange(absorbed / opened, 0.97, 1.03);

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
    }
}
