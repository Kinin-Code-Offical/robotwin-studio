using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-temas] Contact with Coulomb friction: a block pressed on a rigid floor and pushed along it, tied back by a soft
    /// spring, holds while the push is under μ·N and slides past it, the floor then taking μ·N exactly and the spring the
    /// rest. (Cattaneo's partial slip is not yet passed: fizik-0.14.md, fem-temas.)
    /// </summary>
    public class FrictionContactTests
    {
        private const double S = 0.01, P = 1e6, Mu = 0.3, Spring = 1e5;
        private readonly ITestOutputHelper _out;

        public FrictionContactTests(ITestOutputHelper output) => _out = output;

        private static StructuralMaterial Steel => new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Density = 7850 };

        [Theory]
        [InlineData(0.5)]
        [InlineData(1.5)]
        public void ABlockPushedAlongTheFloorHoldsUnderMuNAndSlidesPastIt(double push)
        {
            var mesh = TetMesh.Box(new Vec3(0, 0, 0), new Vec3(S, S, S), 3, 3, 3, 2);
            var model = new ElasticModel(mesh, Steel);
            model.Assemble();
            model.AddSupport(p => p.X < 1e-9, Spring / (S * S));   // its back face tied by a soft spring, every way
            var f = new double[model.DofCount];
            double n = P * S * S, q = push * Mu * n;
            model.AddTraction(f, p => p.Z > S - 1e-9, new Vec3(q / (S * S), 0, -P));
            var pair = new ContactPair { PlanePoint = Vec3.Zero, PlaneNormal = Vec3.UnitZ, Friction = Mu };
            pair.Slaves.AddRange(Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].Z < 1e-9));
            var sol = model.SolveContact(f, new bool[model.DofCount], new[] { pair });
            var bottom = pair.Slaves;
            double shift = bottom.Average(i => sol.Displacement[3 * i]);
            _out.WriteLine($"push {q:F1} N on {n:F1} N (μN {Mu * n:F1} N): floor {sol.TotalNormal:F3} N up, friction {sol.TotalTangential.X:F4} N; the bottom moved {shift * 1e6:F3} µm; {sol.Sliding} sliding, {sol.Sticking} sticking; {sol.Iterations} Newton iterations, residual {sol.Residual:E2}, converged {sol.Converged}");
            Assert.True(sol.Converged);
            Assert.InRange(sol.TotalNormal, n * 0.999, n * 1.001);
            if (push < 1)
            {
                // it holds: the floor takes the push (the spring hardly stretches)
                Assert.InRange(-sol.TotalTangential.X, q * 0.99, q * 1.001);
                Assert.True(shift < 1e-6, $"{shift * 1e6:F3} µm");
            }
            else
            {
                // it slides: the floor takes μ·N exactly, the spring the rest
                Assert.Equal(0, sol.Sticking);
                Assert.InRange(-sol.TotalTangential.X, Mu * n * 0.999, Mu * n * 1.001);
                double stretch = (q - Mu * n) / Spring;
                Assert.InRange(shift, stretch * 0.97, stretch * 1.03);
            }
        }
    }
}
