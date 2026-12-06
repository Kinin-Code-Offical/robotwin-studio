using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-yorulma] The part study's life map against the Goodman diagram: a steel (σu 360 MPa, endurance 180 MPa) lives
    /// for ever under a load reversed up to 180 MPa and under one repeated from nothing up to 2·Se·σu/(Se + σu) = 240 MPa,
    /// and not above; in a bent bar the pulled fibre wears faster than the pressed one when the load only comes and goes,
    /// alike when it reverses.
    /// </summary>
    public class LifeMapTests
    {
        private readonly ITestOutputHelper _out;

        public LifeMapTests(ITestOutputHelper output) => _out = output;

        private static double[] Uniaxial(double sigma) => new[] { sigma, 0, 0, 0, 0, 0 };

        [Fact]
        public void TheEnduranceEdgeIsGoodmansForBothCycles()
        {
            var steel = StructuralMaterial.For("ÇELİK");
            double se = steel.FatigueStrength, su = steel.Ultimate, pulsatingEdge = 2 * se * su / (se + su);
            _out.WriteLine($"Se {se / 1e6:0} MPa, σu {su / 1e6:0} MPa: reversed edge {se / 1e6:0} MPa, 0 → peak edge {pulsatingEdge / 1e6:0.0} MPa");
            Assert.True(double.IsPositiveInfinity(Fatigue.LifeMap(steel, Uniaxial(0.999 * se), false)[0]));
            Assert.True(Fatigue.LifeMap(steel, Uniaxial(1.001 * se), false)[0] < 1.1e7);
            Assert.True(double.IsPositiveInfinity(Fatigue.LifeMap(steel, Uniaxial(0.999 * pulsatingEdge), true)[0]));
            Assert.True(Fatigue.LifeMap(steel, Uniaxial(1.001 * pulsatingEdge), true)[0] < 1.1e7);
            // a load that only presses gets no credit for its mean: its amplitude alone, half the peak
            Assert.Equal(Fatigue.CyclesToFailure(steel, 150e6), Fatigue.LifeMap(steel, Uniaxial(-300e6), true)[0]);
        }

        /// <summary>
        /// A 100 × 10 × 10 mm steel bar held at one end and pushed down by 700 N at the other: about 294 MPa 30 mm from the
        /// fixture, past the reversed edge and, where it pulls, past the 0 → peak one too. The shortest life is where the stress is highest; the pulled top fibre
        /// wears faster than the pressed bottom one under a load that comes and goes, as fast under one that reverses.
        /// </summary>
        [Fact]
        public void ABentBarWearsOutAtItsPulledRoot()
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            int root = Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).X < -0.9);
            int tip = Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).X > 0.9);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Force, Magnitude = 700, X = 0, Y = 0, Z = -1 });
            var r = PartStudyRunner.Run(bar, study);
            var steel = StructuralMaterial.For("ÇELİK");
            Assert.Equal(r.Nodes.Length, r.LifePulsating.Length);
            Assert.Equal(r.Nodes.Length, r.LifeReversed.Length);

            // a third of the way along: away from the fixture's corner and the load, plain bending
            double x0 = r.Nodes.Min(p => p.X), z0 = r.Nodes.Min(p => p.Z), z1 = r.Nodes.Max(p => p.Z);
            var section = Enumerable.Range(0, r.Nodes.Length).Where(i => Math.Abs(r.Nodes[i].X - x0 - 0.03) < 1e-6).ToArray();
            int top = section.OrderByDescending(i => r.Nodes[i].Z).ThenBy(i => Math.Abs(r.Nodes[i].Y)).First();
            int bottom = section.OrderBy(i => r.Nodes[i].Z).ThenBy(i => Math.Abs(r.Nodes[i].Y)).First();
            _out.WriteLine($"x = 30 mm: top σ {r.VonMises[top] / 1e6:0} MPa, life 0 → peak {r.LifePulsating[top]:0.##e0}, ± {r.LifeReversed[top]:0.##e0}; bottom σ {r.VonMises[bottom] / 1e6:0} MPa, 0 → peak {r.LifePulsating[bottom]:0.##e0}, ± {r.LifeReversed[bottom]:0.##e0}");
            Assert.True(r.LifePulsating[top] < r.LifePulsating[bottom], "the pulled fibre wears faster");
            Assert.InRange(r.LifeReversed[top] / r.LifeReversed[bottom], 0.5, 2);
            Assert.True(r.LifePulsating[top] > r.LifeReversed[top], "a load that only comes and goes is milder than one that reverses");

            // the shortest life where the stress is highest (the fixture's sharp edge, singular)
            Assert.Equal(Fatigue.CyclesToFailure(steel, r.VonMises.Max()), r.LifeReversed.Min());
        }
    }
}
