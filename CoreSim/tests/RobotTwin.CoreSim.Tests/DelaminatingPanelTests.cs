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

        /// <summary>
        /// The end-notched flexure beam built of shells (ASTM D7905; the lower layer on the supports, the upper pushed at
        /// mid-span; in the starter crack the layers press on each other and slide freely): its stiffness, its peak force and
        /// the force while the crack runs stably toward the load follow the beam model's (<see cref="CohesiveEnf"/>), and the
        /// energy taken and the crack's length too. (Where the crack starts it runs 2 to 3 mm a step and the last six steps do
        /// not stand within their 60 iterations; what they keep is still on the beam's curve. Followed by the energy its
        /// interface takes every step stands: <see cref="AnEndNotchedFlexureFollowedByItsDissipationStandsEveryStep"/>.)
        /// </summary>
        [Fact]
        public void AnEndNotchedFlexureOfShellsSlidesAsTheBeamModel()
        {
            var beam = new CohesiveEnf();
            var ply = new Lamina { Name = "arm", E1 = beam.Modulus, E2 = 10e9, G12 = 5e9, G13 = 1e13, G23 = 1e13, Nu12 = 0, Xt = 1e9, Xc = 1e9, Yt = 1e8, Yc = 1e8, S = 1e8 };
            var arm = new Laminate().Ply(ply, 90, beam.ArmThickness);
            const int along = 400;
            var panel = new DelaminatingPanel(arm, arm, beam.Width, 2 * beam.HalfSpan, 1, along) { ToughnessII = beam.Toughness, StrengthII = beam.Strength, ToughnessI = beam.Toughness, StrengthI = beam.Strength, Penalty = beam.Penalty };
            panel.Unbond((x, y) => y < beam.InitialCrack - 1e-9);
            for (int i = 0; i <= 1; i++)
            {
                panel.Set(panel.Node(i, 0), 2, 0);   // the lower layer on its supports
                panel.Set(panel.Node(i, along), 2, 0);
                panel.Set(panel.Node(i, along), 1, 0);   // still along the strip at one
            }

            panel.Set(panel.Node(0, 0), 0, 0);
            panel.Set(panel.Node(0, 0), 5, 0);
            double reach = beam.LefmCritical(beam.HalfSpan) * beam.Compliance(beam.HalfSpan);
            const int steps = 60;
            var reference = beam.Run(0.98 * reach, steps);
            double worst = 0, peak = 0, peakBeam = 0, stiffness = 0;
            var unsettled = new System.Collections.Generic.List<int>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int s = 1; s <= steps; s++)
            {
                var r = reference[s - 1];
                for (int i = 0; i <= 1; i++) panel.Set(panel.Node(i, along / 2), 7, -r.Deflection);
                panel.Solve();
                double force = -(panel.Reactions[panel.Node(0, along / 2) * DelaminatingPanel.Dofs + 7] + panel.Reactions[panel.Node(1, along / 2) * DelaminatingPanel.Dofs + 7]);
                if (s == 1) stiffness = force / r.Deflection;
                peak = Math.Max(peak, force);
                peakBeam = Math.Max(peakBeam, r.Force);
                bool growing = r.Crack > beam.InitialCrack + 0.005 && r.Crack < beam.HalfSpan - 0.003;
                if (growing) worst = Math.Max(worst, Math.Abs(force / r.Force - 1));
                if (!panel.Stood) unsettled.Add(s);
                if (s % 6 == 0) _out.WriteLine($"δ {r.Deflection * 1000:F3} mm: {force:F2} N (beam {r.Force:F2}, LEFM {beam.LefmLoad(r.Deflection):F2}), failed {panel.Failed() / beam.Width * 1000:F1} mm past the starter (beam's crack {(r.Crack - beam.InitialCrack) * 1000:F1}), taken {panel.Dissipated() * 1000:F3} mJ (beam {r.Dissipated * 1000:F3}), {panel.Iterations} iterations");
            }

            var last = reference[steps - 1];
            double run = panel.Failed() / beam.Width, energy = panel.Dissipated();
            _out.WriteLine($"stiffness {stiffness:F1} N/m (beam theory {1 / beam.Compliance(beam.InitialCrack):F1}); peak {peak:F2} N (beam {peakBeam:F2}, LEFM {beam.LefmCritical(beam.InitialCrack):F2}); growing, at most {worst:P2} off the beam; {watch.Elapsed.TotalSeconds:F1} s; steps that did not stand: {string.Join(",", unsettled)}");
            Assert.InRange(stiffness * beam.Compliance(beam.InitialCrack), 0.99, 1.01);
            Assert.InRange(peak / peakBeam, 0.97, 1.03);
            Assert.True(worst < 0.03, $"{worst:P2}");
            Assert.InRange(energy / last.Dissipated, 0.97, 1.03);
            Assert.InRange(run - (last.Crack - beam.InitialCrack), -0.002, 0.002);
        }

        /// <summary>
        /// [kompozit-2] The same end-notched flexure loaded by a force at mid-span and followed by the energy its interface takes
        /// (dissipation-controlled arc length) once a node softens: every step stands, where the crack starts and runs to the
        /// load as well, and the force at each deflection is the beam model's.
        /// </summary>
        [Fact]
        public void AnEndNotchedFlexureFollowedByItsDissipationStandsEveryStep()
        {
            var beam = new CohesiveEnf();
            var ply = new Lamina { Name = "arm", E1 = beam.Modulus, E2 = 10e9, G12 = 5e9, G13 = 1e13, G23 = 1e13, Nu12 = 0, Xt = 1e9, Xc = 1e9, Yt = 1e8, Yc = 1e8, S = 1e8 };
            var arm = new Laminate().Ply(ply, 90, beam.ArmThickness);
            const int along = 400;
            var panel = new DelaminatingPanel(arm, arm, beam.Width, 2 * beam.HalfSpan, 1, along) { ToughnessII = beam.Toughness, StrengthII = beam.Strength, ToughnessI = beam.Toughness, StrengthI = beam.Strength, Penalty = beam.Penalty };
            panel.Unbond((x, y) => y < beam.InitialCrack - 1e-9);
            for (int i = 0; i <= 1; i++)
            {
                panel.Set(panel.Node(i, 0), 2, 0);
                panel.Set(panel.Node(i, along), 2, 0);
                panel.Set(panel.Node(i, along), 1, 0);
                panel.Load(panel.Node(i, along / 2), 7, -0.5);   // a newton down in all: the load factor is the force
            }

            panel.Set(panel.Node(0, 0), 0, 0);
            panel.Set(panel.Node(0, 0), 5, 0);
            double reach = beam.LefmCritical(beam.HalfSpan) * beam.Compliance(beam.HalfSpan);
            var reference = beam.Run(0.98 * reach, 120);
            double Deflection() => -(panel.W(panel.Node(0, along / 2), 1) + panel.W(panel.Node(1, along / 2), 1)) / 2;
            double BeamForce(double d)
            {
                for (int k = 1; k < reference.Count; k++)
                    if (reference[k].Deflection >= d)
                    {
                        var (lo, hi) = (reference[k - 1], reference[k]);
                        return lo.Force + (hi.Force - lo.Force) * (d - lo.Deflection) / (hi.Deflection - lo.Deflection);
                    }

                return double.NaN;
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            panel.LoadFactor = 1;
            panel.Solve();
            double onset = 1 / panel.OnsetRatio();
            int steps = 0, unsettled = 0;
            double worst = 0, peak = 0, step = beam.Toughness * beam.Width * 0.0005;   // what a row of elements takes
            panel.LoadFactor = 0;
            panel.Solve();
            while (panel.Failed() / beam.Width < beam.HalfSpan - beam.InitialCrack - 0.003 && steps < 400)
            {
                bool stood = panel.Advance(onset / 5, step);
                steps++;
                if (!stood) unsettled++;
                double d = Deflection(), force = panel.LoadFactor, run = panel.Failed() / beam.Width;
                peak = Math.Max(peak, force);
                double expected = BeamForce(d);
                if (run > 0.005 && run < beam.HalfSpan - beam.InitialCrack - 0.003 && !double.IsNaN(expected)) worst = Math.Max(worst, Math.Abs(force / expected - 1));
                if (steps % 5 == 0 || !stood) _out.WriteLine($"step {steps} ({(panel.ByEnergy ? "energy" : "load")}): δ {d * 1000:F3} mm, {force:F2} N (beam {expected:F2}), failed {run * 1000:F1} mm, taken {panel.Dissipated() * 1000:F2} mJ, {panel.Iterations} iterations{(stood ? "" : ", did not stand")}");
            }

            double peakBeam = reference.Max(r => r.Force);
            _out.WriteLine($"onset {onset:F1} N; peak {peak:F2} N (beam {peakBeam:F2}); growing, at most {worst:P2} off the beam; {steps} steps, {unsettled} did not stand; {watch.Elapsed.TotalSeconds:F1} s");
            Assert.Equal(0, unsettled);
            Assert.InRange(peak / peakBeam, 0.97, 1.03);
            Assert.True(worst < 0.03, $"{worst:P2}");
        }
    }
}
