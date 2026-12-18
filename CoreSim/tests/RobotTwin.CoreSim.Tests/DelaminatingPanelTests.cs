using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kompozit-2] Delamination in a panel's mesh: two shell layers bonded by a cohesive interface, against the beam model of the same
    /// test (<see cref="CohesiveDcb"/>, ASTM D5528) and linear elastic fracture mechanics.
    /// </summary>
    public class DelaminatingPanelTests
    {
        private readonly ITestOutputHelper _out;

        public DelaminatingPanelTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// The double cantilever beam built of shells (a strip along y, its fibres along it; no Poisson's or shear give, as the
        /// beam model has none): its peak force, the force while the crack runs, the energy taken and the crack's length follow
        /// the beam model's. (Where the crack starts the two part: the shells' crack runs 3 mm at once at 4.5 mm opening, the
        /// beam's 0.9, by 5.5 mm they are together again; 0.25 mm elements run the same.)
        /// </summary>
        [Fact]
        public void ADoubleCantileverOfShellsOpensAsTheBeamModel()
        {
            var beam = new CohesiveDcb();
            var ply = new Lamina { Name = "arm", E1 = beam.Modulus, E2 = 10e9, G12 = 5e9, G13 = 1e13, G23 = 1e13, Nu12 = 0, Xt = 1e9, Xc = 1e9, Yt = 1e8, Yc = 1e8, S = 1e8 };
            var arm = new Laminate().Ply(ply, 90, beam.ArmThickness);
            const int along = 300;
            var panel = new DelaminatingPanel(arm, arm, beam.Width, beam.Length, 1, along) { ToughnessI = beam.Toughness, StrengthI = beam.Strength, Penalty = beam.Penalty, ToughnessII = 3 * beam.Toughness, StrengthII = 2 * beam.Strength };
            panel.Unbond((x, y) => y < beam.InitialCrack - 1e-9);
            int far = along;
            for (int i = 0; i <= 1; i++)
            {
                panel.Set(panel.Node(i, far), 1, 0);   // the far end: along the strip
                panel.Set(panel.Node(i, far), 6, 0);
            }

            panel.Set(panel.Node(0, 0), 0, 0);
            panel.Set(panel.Node(0, 0), 5, 0);
            const double most = 0.01;
            const int steps = 40;
            var reference = beam.Run(most, steps);
            double worst = 0, peak = 0, peakBeam = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int s = 1; s <= steps; s++)
            {
                double opening = most * s / steps;
                for (int i = 0; i <= 1; i++)
                {
                    panel.Set(panel.Node(i, 0), 2, -opening / 2);
                    panel.Set(panel.Node(i, 0), 7, opening / 2);
                }

                panel.Solve();
                double force = panel.Reactions[panel.Node(0, 0) * DelaminatingPanel.Dofs + 7] + panel.Reactions[panel.Node(1, 0) * DelaminatingPanel.Dofs + 7];
                var r = reference[s - 1];
                peak = Math.Max(peak, force);
                peakBeam = Math.Max(peakBeam, r.Force);
                if (opening >= 0.0055 - 1e-12) worst = Math.Max(worst, Math.Abs(force / r.Force - 1));   // the crack running (past 5 mm in both)
                if (s % 5 == 0 || s >= 15 && s <= 22) _out.WriteLine($"opening {opening * 1000:F2} mm: {force:F2} N (beam {r.Force:F2}, LEFM {beam.LefmLoad(opening):F2}), failed {panel.Failed() / beam.Width * 1000:F1} mm past the starter (beam's crack {(r.Crack - beam.InitialCrack) * 1000:F1}), taken {panel.Dissipated():E3} J (beam {r.Dissipated:E3}), {panel.Iterations} iterations");
            }

            var last = reference[steps - 1];
            double run = panel.Failed() / beam.Width, energy = panel.Dissipated();
            _out.WriteLine($"peak {peak:F2} N (beam {peakBeam:F2}, LEFM {beam.LefmCritical:F2}); running, at most {worst:P2} off the beam; {watch.Elapsed.TotalSeconds:F1} s");
            Assert.InRange(peak / peakBeam, 0.97, 1.03);
            Assert.True(worst < 0.03, $"{worst:P2}");
            Assert.InRange(energy / last.Dissipated, 0.97, 1.03);
            Assert.InRange(run - (last.Crack - beam.InitialCrack), -0.001, 0.001);
        }
    }
}
