using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [topoloji] SIMP in 3D: the trilinear hexahedron's stiffness is exact for a uniform strain and moves rigidly for free;
    /// the MBB beam's half as a slab two elements thick (its mid-plane held in z by symmetry, the free faces in plane stress)
    /// optimises to within 1 % of the 2D code's published compliance per unit thickness (214.54 against 216.81, Andreassen and others 2011; the filter's cone also reaches across the thickness); and a 3D
    /// cantilever loaded on its mid-plane comes out mirror-symmetric through it.
    /// </summary>
    public class Topology3DTests
    {
        private readonly ITestOutputHelper _out;

        public Topology3DTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheHexahedronIsExactForAUniformStrain()
        {
            double nu = 0.3, lam = nu / ((1 + nu) * (1 - 2 * nu)), mu = 1 / (2 * (1 + nu));
            var k = Simp3D.ElementStiffness(nu);
            for (int i = 0; i < 24; i++)
                for (int j = 0; j < 24; j++) Assert.Equal(k[i, j], k[j, i], 12);
            var uni = new double[24];
            var shift = new double[24];
            for (int c = 0; c < 8; c++)
            {
                uni[3 * c] = Simp3D.Corner(c).X;   // u = (x, 0, 0): ε_xx = 1
                shift[3 * c + 1] = 1;
            }

            double energy = 0, rigid = 0;
            for (int i = 0; i < 24; i++)
                for (int j = 0; j < 24; j++)
                {
                    energy += 0.5 * uni[i] * k[i, j] * uni[j];
                    rigid += shift[i] * k[i, j] * shift[j];
                }

            Assert.Equal(0.5 * (lam + 2 * mu), energy, 12);
            Assert.Equal(0, rigid, 12);
        }

        [Fact]
        public void AnMbbSlabMeetsThePublishedPlaneCompliance()
        {
            const int nx = 60, ny = 20, nz = 2;
            var simp = new Simp3D(nx, ny, nz, 0.5, 3, 2.4, false);
            for (int z = 0; z <= nz; z++)
            {
                simp.Force[simp.Dof(0, ny, z, 1)] = z == 1 ? -1 : -0.5;   // −1 a unit of thickness at the top-left corner
                simp.Fixed[simp.Dof(nx, 0, z, 1)] = true;                  // the bottom-right corner
                for (int y = 0; y <= ny; y++) simp.Fixed[simp.Dof(0, y, z, 0)] = true;   // the symmetry line
            }

            for (int x = 0; x <= nx; x++)
                for (int y = 0; y <= ny; y++) simp.Fixed[simp.Dof(x, y, 1, 2)] = true;   // the mid-plane: z by symmetry
            simp.Optimise();
            double perThickness = simp.Compliance / 2;   // twice the load over twice the thickness
            _out.WriteLine($"MBB slab {nx}×{ny}×{nz}: c {simp.Compliance:F2}, {perThickness:F2} a unit of thickness (published 2D 216.81), {simp.Iterations} iterations, volume {simp.Physical.Average():F4}");
            Assert.InRange(perThickness / 216.81, 0.97, 1.03);
            Assert.InRange(simp.Physical.Average(), 0.499, 0.501);
        }

        [Fact]
        public void ACantileverLoadedOnItsMidPlaneComesOutSymmetric()
        {
            const int nx = 24, ny = 8, nz = 6;
            var simp = new Simp3D(nx, ny, nz, 0.2, 3, 1.5, true);
            for (int z = 0; z <= nz; z++)
                for (int y = 0; y <= ny; y++)
                    for (int d = 0; d < 3; d++) simp.Fixed[simp.Dof(0, y, z, d)] = true;   // the wall
            simp.Force[simp.Dof(nx, ny / 2, nz / 2, 1)] = -1;   // the free end's middle, down
            simp.Optimise(0.01, 60);
            double worst = 0;
            for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                        worst = Math.Max(worst, Math.Abs(simp.Physical[simp.Element(x, y, z)] - simp.Physical[simp.Element(x, y, nz - 1 - z)]));
            _out.WriteLine($"cantilever {nx}×{ny}×{nz}: c {simp.Compliance:F3}, {simp.Iterations} iterations, asymmetry {worst:E1}");
            Assert.True(worst < 1e-4, worst.ToString());   // round-off, carried through the iterations
            Assert.InRange(simp.Physical.Average(), 0.199, 0.201);
        }
    }
}
