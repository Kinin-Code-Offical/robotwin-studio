using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-temas] [fem-ag-iyilestirme] Hertz: a steel sphere (R 10 mm) pressed on a rigid flat by F touches it over a circle
    /// of radius a = (3FR/(4E*))^⅓ (E* = E/(1 − ν²)) under the pressure p₀√(1 − r²/a²), p₀ = 3F/(2πa²). A quarter of its
    /// lower half (symmetry planes), meshed at 2 mm and bisected to 0.15 mm under its pole, its flat top pushed down by the
    /// pressure that makes F. The contact radius from its nodes' forces' second moment (∫p·r²dA/∫p dA = (2/5)·a² for Hertz's
    /// pressure, so it does not hang on where the patch's edge falls between nodes), and the peak from it.
    /// </summary>
    public class HertzContactTests
    {
        private readonly ITestOutputHelper _out;

        public HertzContactTests(ITestOutputHelper output) => _out = output;

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ASpherePressedOnAFlatTouchesAsHertzSays()
        {
            const double R = 0.01, aTarget = 0.0015;
            var steel = new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Density = 7850 };
            double estar = steel.E / (1 - steel.Nu * steel.Nu), force = 4 * estar * aTarget * aTarget * aTarget / (3 * R);
            Solid quarter = new SphereSolid(Vec3.Zero, R);
            quarter = new DifferenceSolid(quarter, new BoxSolid(new Vec3(-2 * R, -2 * R, 0), new Vec3(2 * R, 2 * R, 2 * R)));
            quarter = new DifferenceSolid(quarter, new BoxSolid(new Vec3(-2 * R, -2 * R, -2 * R), new Vec3(0, 2 * R, 2 * R)));
            quarter = new DifferenceSolid(quarter, new BoxSolid(new Vec3(-2 * R, -2 * R, -2 * R), new Vec3(2 * R, 0, 2 * R)));
            var mesh = TetMesh.FromSolidLocal(quarter, 0.002, new[] { new RefineRegion(new Vec3(0, 0, -R - 0.001), new Vec3(0.0026, 0.0026, -R + 0.0008), 0.00015) });
            var model = new ElasticModel(mesh, steel);
            model.FixNodes(p => p.X < 1e-9, x: true, y: false, z: false);
            model.FixNodes(p => p.Y < 1e-9, x: false, y: true, z: false);
            var f = new double[model.DofCount];
            var applied = model.AddTraction(f, p => p.Z > -1e-9, new Vec3(0, 0, -(force / 4) / (Math.PI * R * R / 4)));
            var pair = new ContactPair { PlanePoint = new Vec3(0, 0, -R), PlaneNormal = Vec3.UnitZ };
            pair.Slaves.AddRange(mesh.SurfaceNodes.Where(n => mesh.Nodes[n].Z < -R + 0.0015));
            var sol = model.SolveContact(f, model.Fixed, new[] { pair });
            // the nodes' forces on the quarter: their second moment about the pole
            double sum = 0, moment = 0;
            foreach (var (node, normal) in sol.Forces)
            {
                if (normal <= 0) continue;
                var p = mesh.Nodes[node];
                sum += normal;
                moment += normal * (p.X * p.X + p.Y * p.Y);
            }

            double a = Math.Sqrt(2.5 * moment / sum), aHertz = Math.Pow(3 * force * R / (4 * estar), 1.0 / 3);
            double p0 = 3 * force / (2 * Math.PI * a * a), p0Hertz = 3 * force / (2 * Math.PI * aHertz * aHertz);
            _out.WriteLine($"{mesh.Elements.Count} elements, finest {mesh.MinElementSize * 1000:F3} mm; F {force / 1000:F2} kN (on the quarter {-applied.Z:F1} N, its contact {sum:F1} N): a {a * 1000:F4} mm (Hertz {aHertz * 1000:F4}), p₀ {p0 / 1e9:F3} GPa (Hertz {p0Hertz / 1e9:F3}); {sol.Iterations} rounds, converged {sol.Converged}");
            Assert.True(sol.Converged);
            Assert.InRange(sum, -applied.Z * 0.999, -applied.Z * 1.001);
            Assert.InRange(a, 0.95 * aHertz, 1.05 * aHertz);
            Assert.InRange(p0, 0.95 * p0Hertz, 1.05 * p0Hertz);
            ValidationRecord.Row("fem.hertz", p0Hertz / 1e9, p0 / 1e9, "GPa", 2, 1);
        }
    }
}
