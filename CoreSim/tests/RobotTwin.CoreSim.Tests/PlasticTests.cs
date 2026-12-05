using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kalici-sekil-olcum] Loaded past its yield and let go (J2 plasticity, radial return, initial stiffness): a steel bar
    /// pulled to 1.5 × its yield stretches σ/E + (σ − σy)/H and keeps (σ − σy)/H of it; one pulled below its yield keeps
    /// nothing; the plastic work is σ̄·εp over its volume.
    /// </summary>
    public class PlasticTests
    {
        private readonly ITestOutputHelper _out;

        public PlasticTests(ITestOutputHelper output) => _out = output;

        private (double Loaded, double Permanent, PlasticSolution Sol, StructuralMaterial M) Pull(double stressOverYield)
        {
            const double L = 0.1, W = 0.01;
            var m = new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Ultimate = 400e6, Elongation = 0.2, Density = 7850 };
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, W, W), 8, 2, 2, 2);
            var model = new ElasticModel(mesh, m);
            // its three symmetry planes held: it pulls along x and narrows freely
            model.FixNodes(p => p.X < 1e-9, x: true, y: false, z: false);
            model.FixNodes(p => p.Y < 1e-9, x: false, y: true, z: false);
            model.FixNodes(p => p.Z < 1e-9, x: false, y: false, z: true);
            model.Assemble();
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.X > L - 1e-9, new Vec3(stressOverYield * m.Yield, 0, 0));
            var sol = model.SolvePlastic(f, model.Fixed, 10);
            double End(double[] u)
            {
                var ends = Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].X > L - 1e-9).ToList();
                return ends.Average(i => u[3 * i]);
            }

            return (End(sol.Loaded), End(sol.Permanent), sol, m);
        }

        [Fact]
        public void ABarPulledPastItsYieldKeepsItsPlasticStretch()
        {
            const double L = 0.1;
            var (loaded, permanent, sol, m) = Pull(1.5);
            double sigma = 1.5 * m.Yield, ep = (sigma - m.Yield) / m.Hardening;
            double theoryLoaded = (sigma / m.E + ep) * L, theoryPermanent = ep * L;
            _out.WriteLine($"steel bar at 1.5 × yield: {loaded * 1e6:F2} µm under load (σ/E + (σ − σy)/H: {theoryLoaded * 1e6:F2}), {permanent * 1e6:F2} µm kept ({theoryPermanent * 1e6:F2}); εp {sol.MaxPlasticStrain * 100:F4} % ({ep * 100:F4} %); plastic work {sol.PlasticWork * 1000:F3} mJ; {sol.Iterations} iterations, converged {sol.Converged}");
            ValidationRecord.Row("fem.plastic-set", theoryPermanent * 1e6, permanent * 1e6, "µm", 2, 2);
            Assert.True(sol.Converged);
            Assert.InRange(loaded, theoryLoaded * 0.99, theoryLoaded * 1.01);
            Assert.InRange(permanent, theoryPermanent * 0.99, theoryPermanent * 1.01);
            double work = (m.Yield + m.Hardening * ep / 2) * ep * (0.1 * 0.01 * 0.01);
            Assert.InRange(sol.PlasticWork, work * 0.98, work * 1.02);
        }

        [Fact]
        public void ABarPulledBelowItsYieldKeepsNothing()
        {
            var (loaded, permanent, sol, _) = Pull(0.8);
            _out.WriteLine($"at 0.8 × yield: {loaded * 1e6:F3} µm under load, {permanent * 1e9:F3} nm kept, εp {sol.MaxPlasticStrain:E2}");
            Assert.Equal(0, sol.MaxPlasticStrain);
            Assert.True(Math.Abs(permanent) < 1e-9);
        }

        /// <summary>
        /// [malzeme-editor] A material with a measured stress–strain curve hardens along it: a bar pulled to a stress on its
        /// plastic part stretches as the curve says there (its true stress and strain), and keeps all but σ/E of it.
        /// </summary>
        [Theory]
        [InlineData(300e6)]
        [InlineData(360e6)]
        [InlineData(395e6)]
        public void ABarWithAMeasuredCurveStretchesAlongIt(double sigma)
        {
            const double L = 0.1, W = 0.01;
            var m = new StructuralMaterial
            {
                Name = "ölçülmüş çelik", E = 200e9, Nu = 0.3, Yield = 250e6, Ultimate = 410e6, Elongation = 0.08, Density = 7850,
                StressStrain = new[] { (0.0, 0.0), (0.00125, 250e6), (0.005, 300e6), (0.01, 340e6), (0.02, 380e6), (0.04, 400e6), (0.08, 410e6) }
            };
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, W, W), 8, 2, 2, 2);
            var model = new ElasticModel(mesh, m);
            model.FixNodes(p => p.X < 1e-9, x: true, y: false, z: false);
            model.FixNodes(p => p.Y < 1e-9, x: false, y: true, z: false);
            model.FixNodes(p => p.Z < 1e-9, x: false, y: false, z: true);
            model.Assemble();
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.X > L - 1e-9, new Vec3(sigma, 0, 0));
            var sol = model.SolvePlastic(f, model.Fixed, 20);
            double End(double[] u) => Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].X > L - 1e-9).Average(i => u[3 * i]);
            // the curve's true strain at this stress (small strains: the bar's force over its area is its true stress)
            var curve = m.TrueStressStrain()!;
            int k = 1;
            while (curve[k].Stress < sigma) k++;
            double strain = curve[k - 1].Strain + (curve[k].Strain - curve[k - 1].Strain) * (sigma - curve[k - 1].Stress) / (curve[k].Stress - curve[k - 1].Stress);
            double loaded = End(sol.Loaded) / L, permanent = End(sol.Permanent) / L;
            _out.WriteLine($"σ {sigma / 1e6:F0} MPa: strain {loaded * 100:F4} % (the curve's {strain * 100:F4} %), kept {permanent * 100:F4} % (less σ/E: {(strain - sigma / m.E) * 100:F4} %), {sol.Iterations} iterations");
            if (sigma == 360e6) ValidationRecord.Row("fem.measured-curve", strain * 100, loaded * 100, "%", 4, 2);
            Assert.True(sol.Converged);
            Assert.InRange(loaded / strain, 0.98, 1.02);
            Assert.InRange(permanent / (strain - sigma / m.E), 0.97, 1.03);
        }
    }
}
