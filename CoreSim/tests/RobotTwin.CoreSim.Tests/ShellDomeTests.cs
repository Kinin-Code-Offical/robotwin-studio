using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d2-13] A doubly curved shell: a sheet laid on a sphere keeps that shape as its rest (its springs' lengths and its
    /// hinges' turns as laid), so it carries load as a dome does, by its membrane as much as by bending. Pressed at its
    /// apex by a point load P, a shallow spherical shell of radius R and thickness t sinks by Reissner's
    /// δ = P·R·√(3(1 − ν²)) / (4·E·t²) (a cap wide against √(R·t), held at its rim).
    /// </summary>
    public class ShellDomeTests
    {
        private readonly ITestOutputHelper _out;

        public ShellDomeTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ADomePressedAtItsApexSinksAsReissnerSays()
        {
            const double R = 0.5, T = 1e-3, Half = 0.08, E = 200e9, Nu = 0.3;
            int n = 33;
            var sheet = new SheetStiffness(E * T, E * T, E / (2 * (1 + Nu)) * T, E * T * T * T / (12 * (1 - Nu * Nu)), E * T * T * T / (12 * (1 - Nu * Nu)), 7850 * T, Nu);
            Vec3 At(int i, int j)
            {
                double x = -Half + 2 * Half * i / (n - 1), y = -Half + 2 * Half * j / (n - 1);
                return new Vec3(x, y, Math.Sqrt(R * R - x * x - y * y) - R);   // on the sphere, its apex at the origin
            }

            var dome = new ClothSheet("dome", n, n, 2 * Half, 2 * Half, T, sheet, At, "steel");
            dome.Damping = 200;
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero };
            for (int i = 0; i < n; i++)
                foreach (int k in new[] { dome.Index(i, 0), dome.Index(i, n - 1), dome.Index(0, i), dome.Index(n - 1, i) }) dome.Pin(k, null);
            int apex = dome.Index(n / 2, n / 2);
            double load = 2, z0 = dome.Positions[apex].Z;
            dome.Push(apex, new Vec3(0, 0, -load));
            double sunk = 0;
            for (int s = 0; s < 400; s++)
            {
                dome.Step(scene, 1e-3);
                sunk = z0 - dome.Positions[apex].Z;
            }

            double reissner = load * R * Math.Sqrt(3 * (1 - Nu * Nu)) / (4 * E * T * T);
            _out.WriteLine($"{n}×{n} particles, √(R·t) {Math.Sqrt(R * T) * 1000:F1} mm, cell {2 * Half / (n - 1) * 1000:F1} mm: apex sank {sunk * 1e6:F2} µm under {load} N (Reissner {reissner * 1e6:F2} µm); cg {dome.LastIterations}, res {dome.LastResidual:E1}");
            ValidationRecord.Row("shell.dome-point", reissner * 1e6, sunk * 1e6, "µm", 2, 1);
            Assert.InRange(sunk, 0.85 * reissner, 1.15 * reissner);
        }
    }
}
