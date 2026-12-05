using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [montaj-ortami] The assembly environment's contracts (docs/gelistirici/tasarim/montaj-ortami.md): the mate solver's
    /// report per mate and per part, a part held by the caller, an over-defined mate, the mass of an assembly, and its
    /// mates as joints.
    /// </summary>
    public class AssemblyContractTests
    {
        private readonly ITestOutputHelper _out;

        public AssemblyContractTests(ITestOutputHelper output) => _out = output;

        private static MateFeature Face(WorldObject o, double x, double y, double z, double nx, double ny, double nz) =>
            new MateFeature { Object = o.Id, Kind = MateFeatureKind.Plane, X = x, Y = y, Z = z, DX = nx, DY = ny, DZ = nz };

        private static (WorldDocument W, WorldObject Table, WorldObject Cube) Table()
        {
            var w = new WorldDocument { IsAssembly = true };
            var table = w.AddBody("box", 0.4, 0.3, 0.02, new WorldPose { Z = 0.01 });
            table.IsStatic = true;
            var cube = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.1, Y = 0.05, Z = 0.2 });
            return (w, table, cube);
        }

        [Fact]
        public void TheSolverReportsEachMateAndEachPartsFreedom()
        {
            var (w, table, cube) = Table();
            w.Mates = new() { new WorldMate { Id = "M1", Kind = MateKind.Mate, A = Face(table, 0, 0, 0.01, 0, 0, 1), B = Face(cube, 0, 0, -0.025, 0, 0, -1) } };
            var r = MateSolver.Solve(w);
            _out.WriteLine($"solved {r.Solved}; {string.Join(", ", r.Mates.Select(m => $"{m.MateId} {m.State}"))}; cube freedom {r.Objects[cube.Id].Freedom}, at z {cube.Pose.Z:F4}");
            Assert.True(r.Solved);
            Assert.Equal(MateSolveState.Satisfied, r.Mates.Single().State);
            Assert.Equal(3, r.Objects[cube.Id].Freedom);
            Assert.Equal(0.045, cube.Pose.Z, 6);
            // the same face held twice repeats itself
            w.Mates.Add(new WorldMate { Id = "M2", Kind = MateKind.Mate, A = Face(table, 0, 0, 0.01, 0, 0, 1), B = Face(cube, 0, 0, -0.025, 0, 0, -1) });
            var twice = MateSolver.Solve(w);
            Assert.Contains(twice.Mates, m => m.State == MateSolveState.OverDefined);
        }

        [Fact]
        public void APartTheCallerHoldsStaysWhereItIs()
        {
            var (w, table, cube) = Table();
            table.IsStatic = false;
            w.Mates = new() { new WorldMate { Id = "M1", Kind = MateKind.Mate, A = Face(table, 0, 0, 0.01, 0, 0, 1), B = Face(cube, 0, 0, -0.025, 0, 0, -1) } };
            var r = MateSolver.Solve(w, new System.Collections.Generic.HashSet<string> { cube.Id });
            Assert.True(r.Solved);
            Assert.Equal(0.2, cube.Pose.Z, 9);   // the table came up to it
            Assert.False(cube.IsStatic);   // held for the solve only
            Assert.Equal(0.2 - 0.025 - 0.01, table.Pose.Z, 6);
        }

        [Fact]
        public void AnAssemblysMassIsItsPartsAtTheirMiddles()
        {
            var w = new WorldDocument { IsAssembly = true };
            var a = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 0 }, "PLA");
            a.MassKg = 1;
            var b = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 0.4 }, "PLA");
            b.MassKg = 3;
            var m = AssemblyMass.Of(w);
            var centreA = m.CentreOfMass;
            _out.WriteLine($"{m.MassKg} kg, centre ({centreA.X:F4}, {centreA.Y:F4}, {centreA.Z:F4}), Iyy {m.Inertia.M11:F5} kg·m²");
            Assert.Equal(4, m.MassKg, 9);
            // the parts' middles 0.4 m apart along x: the centre three quarters of the way to the heavier
            var ga = a.Pose.Position + new Vec3(0.05, 0.05, 0.05);
            Assert.InRange(m.CentreOfMass.X - ga.X, 0.3 - 0.06, 0.3 + 0.06);
            // about y: each cube's own m·(a² + a²)/12 plus m·d² to the centre
            double own = (1 + 3) * (0.01 + 0.01) / 12, apart = 1 * 0.3 * 0.3 + 3 * 0.1 * 0.1;
            Assert.InRange(m.Inertia.M11, (own + apart) * 0.8, (own + apart) * 1.2);
        }
    }
}
