using System;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [sunme] Creep in the finite elements: a bar under a constant tension creeps Norton–Bailey's closed form
    /// A·σⁿ·t^(m+1)/(m + 1) throughout and lengthens by it; a beam under a constant moment relaxes from the elastic stress
    /// line to the steady creep profile σ(y) = M·y^(1/n)/I_n, I_n = 2b·(h/2)^(2 + 1/n)/(2 + 1/n), its surface stress falling
    /// to (2n + 1)/(3n) of the elastic one, and stays there (the creep strain kept at the stiffness's integration points: held
    /// constant in each quadratic element it drifted on past the steady profile).
    /// </summary>
    public class CreepFemTests
    {
        private readonly ITestOutputHelper _out;

        public CreepFemTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ABarInTensionCreepsItsClosedForm()
        {
            const double l = 0.1, a = 0.01, sigma = 50e6, e = 70e9;
            var law = new NortonBailey(1e-40, 4.5, -0.4);
            var mesh = TetMesh.Box(new Vec3(0, 0, 0), new Vec3(l, a, a), 10, 2, 2, 2);
            var model = new ElasticModel(mesh, new StructuralMaterial { E = e, Nu = 0.33 });
            model.Assemble();
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.X > l - 1e-9, new Vec3(sigma, 0, 0));
            var held = new bool[model.DofCount];
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                var p = mesh.Nodes[i];
                if (p.X < 1e-9) held[3 * i] = true;                              // the end face slides on its plane
                if (p.X < 1e-9 && p.Y < 1e-9) held[3 * i + 1] = true;
                if (p.X < 1e-9 && p.Z < 1e-9) held[3 * i + 2] = true;
            }

            var creep = new CreepFem(model, law, f, held);
            double t = 3600;
            creep.Advance(t);
            double exact = law.StrainAt(sigma, t), worst = 0, tip = 0;
            for (int pt = 0; pt < creep.Equivalent.Length; pt++) worst = Math.Max(worst, Math.Abs(creep.CreepStrain[6 * pt] / exact - 1));
            for (int i = 0; i < mesh.Nodes.Count; i++)
                if (mesh.Nodes[i].X > l - 1e-9) tip = Math.Max(tip, creep.Displacement[3 * i]);
            double expected = (sigma / e + exact) * l;
            _out.WriteLine($"creep strain {exact:E4} (closed form), worst point {worst:P3}; end {tip * 1e6:F3} µm (expected {expected * 1e6:F3}); {creep.Steps} steps");
            Assert.True(worst < 0.01, worst.ToString());
            Assert.InRange(tip / expected, 0.995, 1.005);
        }

        [Fact]
        public void ABeamUnderAMomentRelaxesToTheSteadyCreepProfile()
        {
            const double l = 0.2, b = 0.01, h = 0.02, e = 200e9, n = 5, moment = 20;
            var law = new NortonBailey(1e-45, n);
            int ny = 10;
            var mesh = TetMesh.Box(new Vec3(0, -h / 2, 0), new Vec3(l, h / 2, b), 20, ny, 2, 2);
            var model = new ElasticModel(mesh, new StructuralMaterial { E = e, Nu = 0.3 });
            model.Assemble();
            var f = new double[model.DofCount];
            // the moment at x = l as a traction linear through the depth, 12·M·y/(b·h³) (the elastic line; St Venant away from it)
            double c = 12 * moment / (b * h * h * h);
            for (int k = 0; k < ny; k++)
            {
                double y0 = -h / 2 + k * h / ny, y1 = y0 + h / ny, ym = 0.5 * (y0 + y1);
                model.AddTraction(f, p => p.X > l - 1e-9 && p.Y > y0 && p.Y < y1, new Vec3(c * ym, 0, 0));
            }

            var held = new bool[model.DofCount];
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                var p = mesh.Nodes[i];
                if (p.X < 1e-9) held[3 * i] = true;                                    // the symmetry face in x
                if (p.X < 1e-9 && Math.Abs(p.Y) < 1e-9) held[3 * i + 1] = true;
                if (p.X < 1e-9 && Math.Abs(p.Y) < 1e-9 && p.Z < 1e-9) held[3 * i + 2] = true;
            }

            var creep = new CreepFem(model, law, f, held);
            double Surface()
            {
                // the mean σ_xx of the outer row of elements at mid-span, and the profile there
                double s = 0;
                int count = 0;
                for (int el = 0; el < mesh.Elements.Count; el++)
                {
                    var centre = Vec3.Zero;
                    foreach (int node in mesh.Elements[el]) centre += mesh.Nodes[node];
                    centre /= mesh.Elements[el].Length;
                    if (Math.Abs(centre.X - l / 2) > l / 20 || centre.Y < h / 2 - h / ny) continue;
                    s += creep.Stress[6 * el];
                    count++;
                }

                return s / count;
            }

            double before = Surface();
            creep.Advance(2e5);   // the creep strain some ten times the elastic: the stresses settled
            double mid = Surface();
            creep.Advance(8e5);
            double after = Surface();
            _out.WriteLine($"at 2e5 s {mid / 1e6:F3} MPa, at 1e6 s {after / 1e6:F3}");
            // the steady profile averaged over the outer row y ∈ [h/2 − h/ny, h/2]
            // the rows' constant tractions carry (1 − 1/ny²) of the moment (the midpoint rule on y²)
            double applied = moment * (1 - 1.0 / (ny * ny));
            double ya = h / 2 - h / ny, yb = h / 2, inN = 2 * b * Math.Pow(h / 2, 2 + 1 / n) / (2 + 1 / n);
            double steady = applied / inN * (Math.Pow(yb, 1 + 1 / n) - Math.Pow(ya, 1 + 1 / n)) / ((1 + 1 / n) * (yb - ya));
            double elastic = c * (1 - 1.0 / (ny * ny)) * 0.5 * (ya + yb);
            _out.WriteLine($"outer row σ_xx: elastic {before / 1e6:F3} MPa (beam {elastic / 1e6:F3}), after creep {after / 1e6:F3} (steady {steady / 1e6:F3}); {creep.Steps} steps, t {creep.Time:E2} s");
            Assert.InRange(before / elastic, 0.99, 1.01);
            Assert.InRange(after / steady, 0.99, 1.01);
            Assert.InRange(after / mid, 0.995, 1.005);   // settled: no drift once steady
        }
    }
}
