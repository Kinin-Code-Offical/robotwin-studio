using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-plastik] Plasticity along a load path against the theory it stands on: a bar pulled past its yield and pushed
    /// back yields again 2σy below the stress it reached when its hardening is kinematic (Bauschinger), only at minus that
    /// stress when it is isotropic; a bar bent past its yield by end moments springs back by M/(EI) and keeps the curvature
    /// and the residual stress of elastic–perfectly plastic beam theory.
    /// </summary>
    public class SpringbackTests
    {
        private readonly ITestOutputHelper _out;

        public SpringbackTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A 100 × 10 × 10 mm bar pulled to 1.5σy and pushed to −1.5σy. Kinematic: it flows again from −0.5σy and ends at
        /// −1.5σy/E − 0.5σy/H; isotropic: it does not flow back and ends at −1.5σy/E + 0.5σy/H.
        /// </summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(0.0)]
        public void ABarPushedBackYieldsWhereItsHardeningSays(double kinematic)
        {
            const double L = 0.1, W = 0.01;
            var m = new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Ultimate = 400e6, Elongation = 0.2, Density = 7850, KinematicShare = kinematic };
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, W, W), 4, 1, 1, 2);
            var model = new ElasticModel(mesh, m);
            model.FixNodes(p => p.X < 1e-9, x: true, y: false, z: false);
            model.FixNodes(p => p.Y < 1e-9, x: false, y: true, z: false);
            model.FixNodes(p => p.Z < 1e-9, x: false, y: false, z: true);
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.X > L - 1e-9, new Vec3(1.5 * m.Yield, 0, 0));
            var ends = Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].X > L - 1e-9).ToArray();
            double End(double[] u) => ends.Average(i => u[3 * i]);

            // the stress at which it first flows on the way back: where an increment stretches more than E alone allows
            const int steps = 60;
            double last = 0, lastFactor = 0, reverseYield = double.NaN;
            bool back = false;
            var sol = model.SolvePlastic(f, model.Fixed, new[] { 1.0, -1.0 }, steps, (factor, u) =>
            {
                double end = End(u);
                if (back && double.IsNaN(reverseYield))
                {
                    double elastic = (factor - lastFactor) * 1.5 * m.Yield / m.E * L;
                    if (Math.Abs(end - last) > 1.02 * Math.Abs(elastic)) reverseYield = lastFactor * 1.5 * m.Yield;
                }

                if (factor >= 1 - 1e-12) back = true;
                last = end;
                lastFactor = factor;
            });

            double h = m.Hardening, sy = m.Yield;
            double theoryEnd = (-1.5 * sy / m.E + (kinematic > 0.5 ? -0.5 : 0.5) * sy / h) * L;
            _out.WriteLine($"kinematic share {kinematic}: flows back from {reverseYield / 1e6:0.#} MPa (σmax − 2σy {(1.5 * sy - 2 * sy) / 1e6:0.#}); ends at {End(sol.Permanent) * 1e6:0.00} µm (theory {theoryEnd * 1e6:0.00}); converged {sol.Converged}");
            Assert.True(sol.Converged);
            Assert.InRange(End(sol.Permanent), theoryEnd - 0.01 * Math.Abs(theoryEnd), theoryEnd + 0.01 * Math.Abs(theoryEnd));
            // the increment it starts flowing in begins at most a step (0.05σy) and a part of one above −0.5σy
            if (kinematic > 0.5) Assert.InRange(reverseYield, -0.51 * sy, -0.39 * sy);
            else Assert.True(double.IsNaN(reverseYield) || reverseYield <= -1.44 * sy, $"isotropic flowed back at {reverseYield / 1e6:0.#} MPa");
        }

        /// <summary>
        /// A 100 × 10 × 10 mm steel bar (its hardening a thousandth of E's, nearly perfectly plastic) bent by end moments of
        /// about 1.4 times the first yield's My = σy·b·h²/6, put on its end faces as the very stress beam theory gives (σy
        /// in the outer fibres, linear in the elastic core: so the ends do not yield on their own), and let go. Beam theory:
        /// its elastic core is ye/c = √(3 − 2m) of the half-height, its curvature κy·c/ye (κy = 2σy/(E·h)); it springs back
        /// by M/(EI), keeping the rest; the outer fibre keeps σy − m·σy.
        /// </summary>
        [Fact]
        public void ABarBentPastItsYieldSpringsBackAsBeamTheorySays()
        {
            const double L = 0.1, b = 0.01, hh = 0.01, c = hh / 2;
            var m = new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Ultimate = 250e6 + 0.2e6, Elongation = 0.2, Density = 7850 };
            Assert.InRange(m.Hardening, 0, 1e-3 * m.E);
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, b, hh), 20, 1, 6, 2);
            var model = new ElasticModel(mesh, m);
            model.Assemble();

            // end moments as beam theory's stress at 1.4·My: σy·clamp((z − c)/ye), opposite at the two ends
            double ye0 = Math.Sqrt(3 - 2 * 1.4) * c;
            var f = new double[model.DofCount];
            foreach (var s in mesh.Surface)
            {
                var pa = mesh.Nodes[s[0]];
                var pb = mesh.Nodes[s[1]];
                var pc = mesh.Nodes[s[2]];
                var mid = (pa + pb + pc) / 3;
                bool far = mid.X > L - 1e-9, near = mid.X < 1e-9;
                if (!far && !near) continue;
                double area = 0.5 * (pb - pa).Cross(pc - pa).Length;
                // each mid-edge node takes a third of its share of the face, the traction at its own height (corners none: quadratic)
                for (int k = 3; k < 6; k++)
                {
                    double t = m.Yield * Math.Max(-1, Math.Min(1, (mesh.Nodes[s[k]].Z - c) / ye0));
                    f[3 * s[k]] += (far ? 1 : -1) * t * area / 3;
                }
            }

            double moment = Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].X > L - 1e-9).Sum(i => f[3 * i] * (mesh.Nodes[i].Z - c));
            double my = m.Yield * b * hh * hh / 6, ratio = moment / my, ei = m.E * b * hh * hh * hh / 12, ky = 2 * m.Yield / (m.E * hh);
            double core = Math.Sqrt(3 - 2 * ratio), kLoaded = ky / core, kKept = kLoaded - moment / ei;
            var sol = model.SolvePlastic(f, model.ThreeTwoOne(), new[] { 1.0, 0.0 }, 8);

            // the curvature over the middle 40 mm, from the axis's sag: w = κx²/2 + …, a least-squares parabola
            var axis = Enumerable.Range(0, mesh.Nodes.Count)
                .Where(i => Math.Abs(mesh.Nodes[i].Y - b / 2) < 1e-9 && Math.Abs(mesh.Nodes[i].Z - c) < 1e-9 && Math.Abs(mesh.Nodes[i].X - L / 2) <= 0.02 + 1e-9).ToArray();
            double Curvature(double[] u)
            {
                // fit w = a0 + a1 x + a2 x²
                double[,] n = new double[3, 3];
                double[] r = new double[3];
                foreach (int i in axis)
                {
                    double x = mesh.Nodes[i].X - L / 2, w = u[3 * i + 2];
                    double[] p = { 1, x, x * x };
                    for (int j = 0; j < 3; j++)
                    {
                        r[j] += p[j] * w;
                        for (int k = 0; k < 3; k++) n[j, k] += p[j] * p[k];
                    }
                }

                // Gaussian elimination
                for (int col = 0; col < 3; col++)
                for (int row = col + 1; row < 3; row++)
                {
                    double q = n[row, col] / n[col, col];
                    for (int k = col; k < 3; k++) n[row, k] -= q * n[col, k];
                    r[row] -= q * r[col];
                }

                double a2 = r[2] / n[2, 2];
                return Math.Abs(2 * a2);
            }

            double loaded = Curvature(sol.Loaded), kept = Curvature(sol.Permanent);
            // the outer fibres' residual σxx in the middle, both faces
            var top = Enumerable.Range(0, mesh.Nodes.Count).Where(i => Math.Abs(mesh.Nodes[i].Z - hh) < 1e-9 && Math.Abs(mesh.Nodes[i].X - L / 2) <= 0.01 + 1e-9).ToArray();
            var bottom = Enumerable.Range(0, mesh.Nodes.Count).Where(i => Math.Abs(mesh.Nodes[i].Z) < 1e-9 && Math.Abs(mesh.Nodes[i].X - L / 2) <= 0.01 + 1e-9).ToArray();
            double resTop = top.Average(i => sol.ResidualStress[6 * i]), resBottom = bottom.Average(i => sol.ResidualStress[6 * i]);
            double theoryRes = m.Yield - ratio * m.Yield;
            _out.WriteLine($"M/My {ratio:0.000}: curvature under load {loaded:0.000} 1/m (theory {kLoaded:0.000}), kept {kept:0.000} (theory {kKept:0.000}); residual σxx top {resTop / 1e6:0.0} MPa, bottom {resBottom / 1e6:0.0} MPa (theory ∓{Math.Abs(theoryRes) / 1e6:0.0}); {sol.Iterations} iterations, converged {sol.Converged}");
            Assert.True(sol.Converged);
            Assert.InRange(loaded, 0.97 * kLoaded, 1.03 * kLoaded);
            Assert.InRange(kept, 0.96 * kKept, 1.04 * kKept);
            Assert.InRange(resTop, theoryRes - 0.04 * m.Yield, theoryRes + 0.04 * m.Yield);
            Assert.InRange(resBottom, -theoryRes - 0.04 * m.Yield, -theoryRes + 0.04 * m.Yield);
            ValidationRecord.Row("fem.springback", kKept, kept, "1/m", 3, 1);
        }

        /// <summary>
        /// The strength analysis's plastic kind: a 100 × 10 × 10 mm S235 bar held at one end and pushed sideways at the
        /// other by 500 N (its root's outer fibre past the yield, M/My 1.28) keeps a set and a residual stress, its stress
        /// under the load held near the yield (an elastic solution gives 1.3 times it); at 100 N it keeps nothing.
        /// </summary>
        [Theory]
        [InlineData(500, true)]
        [InlineData(100, false)]
        public void APlasticStudyKeepsTheSetOfALoadPastTheYield(double force, bool yields)
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            int root = Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).X < -0.9);
            int tip = Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).X > 0.9);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 5, Kind = PartStudy.Plastic };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Force, Magnitude = force, X = 0, Y = 0, Z = -1 });
            var r = PartStudyRunner.Run(bar, study);
            var steel = StructuralMaterial.For("ÇELİK");
            _out.WriteLine($"{force} N: tip {r.MaxDisplacement * 1e3:0.000} mm under load, {r.MaxPermanentDisplacement * 1e3:0.0000} mm kept; εp {r.MaxPlasticStrain * 100:0.###} %; σ under load {r.MaxVonMises / 1e6:0} MPa, residual {r.MaxResidualVonMises / 1e6:0} MPa");
            Assert.Equal(r.Displacement.Length, r.PermanentDisplacement.Length);
            if (yields)
            {
                Assert.True(r.MaxPlasticStrain > 0);
                Assert.True(r.MaxPermanentDisplacement > 1e-3 * r.MaxDisplacement);
                Assert.True(r.MaxResidualVonMises > 0.02 * steel.Yield);
                // the Gauss points stay on the yield surface; the nodes, the linear field through them, may pass it near the root's edge
                Assert.True(r.MaxVonMises < 1.3 * steel.Yield, "the stress under the load held near the yield");
            }
            else
            {
                Assert.Equal(0, r.MaxPlasticStrain);
                Assert.True(r.MaxPermanentDisplacement < 1e-6 * r.MaxDisplacement + 1e-12);
            }
        }
    }
}
