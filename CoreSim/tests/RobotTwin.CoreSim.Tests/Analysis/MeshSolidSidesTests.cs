using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [ic-ice] A model drawn as several bodies that run through each other is one part: a place is inside it where it is inside any of them, however
    /// near a face of another it lies, and it is meshed whole. In a car's front panel one place in twenty-five of its material had read as outside.
    /// </summary>
    public class MeshSolidSidesTests
    {
        private readonly ITestOutputHelper _out;

        public MeshSolidSidesTests(ITestOutputHelper output) => _out = output;

        private sealed class Block
        {
            public Vec3 Size, At;
            public Quat Turn = Quat.Identity;
            public bool Hollow;

            /// <summary>1 in a body, −1 in a hollow, 0 outside.</summary>
            public int Round(Vec3 p)
            {
                var q = Turn.InverseRotate(p - At);
                return Math.Abs(q.X) < Size.X / 2 && Math.Abs(q.Y) < Size.Y / 2 && Math.Abs(q.Z) < Size.Z / 2 ? Hollow ? -1 : 1 : 0;
            }

            public MeshModel Mesh()
            {
                var m = MeshModel.CreateBox(Size).Transform(Turn, At);
                if (!Hollow) return m;
                var turned = new MeshModel();
                foreach (var v in m.Vertices) turned.Vertices.Add(v);
                for (int t = 0; t < m.TriangleCount; t++) turned.AddTriangle(m.Indices[3 * t], m.Indices[3 * t + 2], m.Indices[3 * t + 1]);
                return turned;
            }
        }

        private static MeshSolid One(IEnumerable<Block> blocks)
        {
            var all = new MeshModel();
            foreach (var b in blocks) all.Append(b.Mesh());
            return new MeshSolid(all, Vec3.Zero);
        }

        [Fact]
        public void APlaceIsInsideWhereAnyOfTheBodiesHoldsIt()
        {
            int places = 0, within = 0, beside = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var r = new Random(seed);
                double Of(double lo, double hi) => lo + (hi - lo) * r.NextDouble();
                var blocks = new List<Block> { new Block { Size = new Vec3(Of(0.05, 0.1), Of(0.05, 0.1), Of(0.05, 0.1)) } };
                int more = 1 + seed % 4;
                for (int i = 0; i < more; i++)
                    blocks.Add(new Block
                    {
                        Size = new Vec3(Of(0.01, 0.12), Of(0.01, 0.04), Of(0.01, 0.04)), At = new Vec3(Of(-0.05, 0.05), Of(-0.05, 0.05), Of(-0.05, 0.05)),
                        Turn = seed % 3 == 0 ? Quat.Identity : Quat.FromAxisAngle(new Vec3(Of(-1, 1), Of(-1, 1), Of(-1, 1)).Normalized(), Of(0, 3)),
                    });
                if (seed % 2 == 1) blocks.Add(new Block { Size = blocks[0].Size * 0.6, Hollow = true });

                var solid = One(blocks);
                for (int i = 0; i < 3000; i++)
                {
                    var p = new Vec3(Of(-0.06, 0.06), Of(-0.06, 0.06), Of(-0.06, 0.06));
                    bool inside = blocks.Sum(b => b.Round(p)) != 0;
                    double d = solid.Distance(p);
                    if (Math.Abs(d) < 1e-9) continue;
                    places++;
                    if (inside) within++;
                    if (blocks.Count(b => b.Round(p) > 0) > 1) beside++;
                    Assert.True(d < 0 == inside, $"seed {seed}, place {i}: {(inside ? "inside" : "outside")} the part, its distance {d * 1000:F3} mm");
                }
            }

            _out.WriteLine($"{places} places, {within} inside, {beside} of them in two bodies or more");
            Assert.True(beside > 2000);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(0.3)]
        public void BarsThroughEachOtherAreMeshedWhole(double turn)
        {
            // two bars of 100 × 10 × 10 mm crossed, and a peg of 4 × 4 × 30 mm through both of them
            var about = Quat.FromAxisAngle(Vec3.UnitZ, turn);
            var blocks = new[]
            {
                new Block { Size = new Vec3(0.1, 0.01, 0.01), Turn = about },
                new Block { Size = new Vec3(0.01, 0.1, 0.01), Turn = about },
                new Block { Size = new Vec3(0.004, 0.004, 0.03), Turn = about },
            };
            const double volume = 2 * 1e-5 - 1e-6 + 0.004 * 0.004 * 0.02;
            var mesh = TetMesh.FromSolid(One(blocks), 0.0025, 1);
            _out.WriteLine($"{mesh.Elements.Count} elements, {mesh.Volume() * 1e9:F2} mm³ of {volume * 1e9:F2}");
            Assert.InRange(mesh.Volume() / volume, 0.99, 1.01);
        }

        [Fact]
        public void TheMeshIsTheSameOnOneCoreAndOnAll()
        {
            var blocks = new[] { new Block { Size = new Vec3(0.1, 0.02, 0.012) }, new Block { Size = new Vec3(0.02, 0.09, 0.02), Turn = Quat.FromAxisAngle(Vec3.UnitX, 0.4) } };
            var body = MeshModel.CreateCylinder(0.03, 0.02, 24);
            foreach (var b in blocks) body.Append(b.Mesh());
            TetMesh Made() => TetMesh.FromSolid(new MeshSolid(body, Vec3.Zero), 0.008);
            TetMesh? alone = null;
            var one = new System.Threading.Tasks.ConcurrentExclusiveSchedulerPair(System.Threading.Tasks.TaskScheduler.Default, 1).ExclusiveScheduler;
            System.Threading.Tasks.Task.Factory.StartNew(() => alone = Made(), default, System.Threading.Tasks.TaskCreationOptions.None, one).GetAwaiter().GetResult();
            var shared = Made();
            Assert.Equal(alone!.Nodes, shared.Nodes);
            Assert.Equal(alone.Elements.Count, shared.Elements.Count);
            for (int e = 0; e < shared.Elements.Count; e++) Assert.Equal(alone.Elements[e], shared.Elements[e]);
        }
    }
}
