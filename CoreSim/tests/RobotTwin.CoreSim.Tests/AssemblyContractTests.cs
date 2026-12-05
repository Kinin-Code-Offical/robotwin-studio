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

        private static MateFeature Axis(WorldObject o, double x, double y, double z, double dx, double dy, double dz) =>
            new MateFeature { Object = o.Id, Kind = MateFeatureKind.Axis, X = x, Y = y, Z = z, DX = dx, DY = dy, DZ = dz };

        private static bool Along(System.Collections.Generic.IEnumerable<Vec3> list, Vec3 d) => list.Any(v => Math.Abs(Math.Abs(v.Normalized().Dot(d)) - 1) < 1e-6);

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

        [Fact]
        public void APartsFreeAxesAreTheMotionsItsMatesLeave()
        {
            // a cube on a table slides two ways and turns about the vertical
            var (w, table, cube) = Table();
            w.Mates = new() { new WorldMate { Id = "M1", Kind = MateKind.Mate, A = Face(table, 0, 0, 0.01, 0, 0, 1), B = Face(cube, 0, 0, -0.025, 0, 0, -1) } };
            var f = MateSolver.Solve(w).Objects[cube.Id];
            _out.WriteLine($"cube: {f.Freedom} free, slides {string.Join(" ", f.Slides)}, turns {string.Join(" ", f.Turns)}");
            Assert.Equal(2, f.Slides.Count);
            Assert.True(Along(f.Slides, Vec3.UnitX) || Along(f.Slides, Vec3.UnitY));
            Assert.All(f.Slides, s => Assert.InRange(Math.Abs(s.Z), 0, 1e-6));
            Assert.Single(f.Turns);
            Assert.True(Along(f.Turns, Vec3.UnitZ));

            // a shaft in a fixed bearing's bore (its axis along y through x = 0.1, z = 0.2): it slides along it and turns about it
            var w2 = new WorldDocument { IsAssembly = true };
            var bearing = w2.AddBody("box", 0.03, 0.02, 0.03, new WorldPose { X = 0.1, Z = 0.2 });
            bearing.IsStatic = true;
            var shaft = w2.AddBody("cylinder", 0.008, 0.1, 0.008, new WorldPose { X = 0.13, Y = 0.02, Z = 0.25, Yaw = 10 });
            w2.Mates = new() { new WorldMate { Id = "C1", Kind = MateKind.Concentric, A = Axis(bearing, 0, 0, 0, 0, 1, 0), B = Axis(shaft, 0, 0, 0, 0, 1, 0) } };
            var r = MateSolver.Solve(w2);
            var s2 = r.Objects[shaft.Id];
            var axisPoint = bearing.Pose.Position;
            _out.WriteLine($"shaft: {s2.Freedom} free, slides {string.Join(" ", s2.Slides)}, turns {string.Join(" ", s2.Turns)} through {string.Join(" ", s2.TurnPoints)}");
            Assert.Equal(2, s2.Freedom);
            Assert.True(Along(s2.Slides, Vec3.UnitY));
            Assert.True(Along(s2.Turns, Vec3.UnitY));
            var off = s2.TurnPoints[0] - axisPoint;
            Assert.InRange(Math.Sqrt(off.X * off.X + off.Z * off.Z), 0, 1e-6);   // its turn's axis is the bore's
        }

        [Fact]
        public void ADraggedPartMovesOnlyAsItsMatesAllow()
        {
            // pulled up and across, a cube on a table only slides across it
            var (w, table, cube) = Table();
            w.Mates = new() { new WorldMate { Id = "M1", Kind = MateKind.Mate, A = Face(table, 0, 0, 0.01, 0, 0, 1), B = Face(cube, 0, 0, -0.025, 0, 0, -1) } };
            MateSolver.Solve(w);
            var r = MateSolver.Drag(w, cube.Id, new Vec3(0.15, -0.02, 0.4));
            _out.WriteLine($"cube dragged to ({cube.Pose.X:F4}, {cube.Pose.Y:F4}, {cube.Pose.Z:F4})");
            Assert.True(r.Solved);
            Assert.Equal(0.045, cube.Pose.Z, 6);
            Assert.Equal(0.15, cube.Pose.X, 4);
            Assert.Equal(-0.02, cube.Pose.Y, 4);

            // a plate on a pin (its hole's axis on the pin's, its face on the post's) swings round it to the dragged side
            var w2 = new WorldDocument { IsAssembly = true };
            var post = w2.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.3 });
            post.IsStatic = true;
            var plate = w2.AddBody("box", 0.1, 0.02, 0.005, new WorldPose { X = 0.05, Z = 0.3125 });
            w2.Mates = new()
            {
                new WorldMate { Id = "C1", Kind = MateKind.Concentric, A = Axis(post, 0, 0, 0, 0, 0, 1), B = Axis(plate, -0.05, 0, 0, 0, 0, 1) },
                new WorldMate { Id = "M1", Kind = MateKind.Mate, A = Face(post, 0, 0, 0.01, 0, 0, 1), B = Face(plate, 0, 0, -0.0025, 0, 0, -1) }
            };
            MateSolver.Solve(w2);
            var pin = post.Pose.Position;
            double radius = (plate.Pose.Position - pin).Length;
            var dragged = MateSolver.Drag(w2, plate.Id, pin + new Vec3(0, 0.3, 0.1));
            var now = plate.Pose.Position - pin;
            _out.WriteLine($"plate at ({plate.Pose.X:F4}, {plate.Pose.Y:F4}, {plate.Pose.Z:F4}), {now.Length * 1000:F2} mm from the pin (was {radius * 1000:F2}); {dragged.Objects[plate.Id].Freedom} free");
            Assert.True(dragged.Solved);
            Assert.Equal(radius, now.Length, 5);   // on its circle
            Assert.True(now.Y > 0.9 * radius, "swung round towards the drag");
            Assert.Equal(1, dragged.Objects[plate.Id].Freedom);
        }
    }
}
