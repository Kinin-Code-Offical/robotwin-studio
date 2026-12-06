using System;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [fem] The mesh's quality is measured element by element (YOL_HARITASI d5-2): a regular tetrahedron reads 1 on every
    /// measure, the grid's own Kuhn tetrahedra a little worse, and the meshes of round and holed parts, whose boundary
    /// nodes are moved onto the true surface, are checked for the slivers that move can make. A mesh of needle-thin cells
    /// is called poor and says where. [fem-ag-iyilestirme] The quality map gives each node its worst element's measure.
    /// </summary>
    public class MeshQualityTests
    {
        private readonly ITestOutputHelper _out;

        public MeshQualityTests(ITestOutputHelper output) => _out = output;

        private MeshQuality Show(string name, TetMesh mesh)
        {
            var q = mesh.Quality();
            _out.WriteLine($"{name}: {q.Elements} T{(mesh.Order == 2 ? 10 : 4)}, aspect mean {q.MeanAspect:F2} worst {q.WorstAspect:F2}, scaled Jacobian {q.WorstScaledJacobian:F3}, Jacobian ratio {q.WorstJacobianRatio:F3}, poor {q.Poor}");
            if (q.Warning != null) _out.WriteLine("  " + q.Warning);
            return q;
        }

        [Fact]
        public void ARegularTetrahedronReadsOneOnEveryMeasure()
        {
            var mesh = new TetMesh();
            mesh.Nodes.Add(new Vec3(1, 1, 1));
            mesh.Nodes.Add(new Vec3(1, -1, -1));
            mesh.Nodes.Add(new Vec3(-1, 1, -1));
            mesh.Nodes.Add(new Vec3(-1, -1, 1));
            mesh.Elements.Add(new[] { 0, 1, 2, 3 });
            var q = Show("regular", mesh);
            ValidationRecord.Cells("fem.regular-tet", ValidationRecord.Cell.Of("1 / 1"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1}", "{0} / {1}", ValidationRecord.Num(q.WorstAspect, "0.000"), ValidationRecord.Num(q.WorstScaledJacobian, "0.000")),
                new ValidationRecord.Cell(Math.Max(Math.Abs(q.WorstAspect - 1), Math.Abs(q.WorstScaledJacobian - 1)), "+0"), new ValidationRecord.Cell(0, "+0", "", true));
            Assert.Equal(1, q.WorstAspect, 9);
            Assert.Equal(1, q.WorstScaledJacobian, 9);
            mesh.Elements[0] = new[] { 0, 2, 1, 3 };   // the other way round: the same shape
            Assert.Equal(1, mesh.Quality().WorstScaledJacobian, 9);
        }

        [Fact]
        public void TheGridsOwnMeshesAreWellShaped()
        {
            var box = Show("box 6 × 4 × 3", TetMesh.Box(Vec3.Zero, new Vec3(0.06, 0.04, 0.03), 6, 4, 3));
            Assert.Equal(0, box.Poor);
            Assert.Null(box.Warning);

            var wheel = new CylinderSolid(Vec3.Zero, 0.0325, 0.013);
            var w = Show("wheel", TetMesh.FromSolid(wheel, Math.Pow(Math.PI * 0.0325 * 0.0325 * 0.026 / 1500, 1.0 / 3), 2));
            var sphere = Show("sphere", TetMesh.FromSolid(Solid.Sphere(0.02), 0.003, 2));
            var plate = Solid.Box(new Vec3(0, 0, 0), new Vec3(0.025, 0.04, 0.001)).Minus(Solid.CylinderAt(Vec3.Zero, 0.005, 1));
            var holed = Show("holed plate", TetMesh.FromSolid(plate, 0.0008, 2));
            ValidationRecord.Cells("fem.round-meshes", ValidationRecord.Cell.Of("0"),   // [d21-1b] wheel, sphere, holed plate
                ValidationRecord.Text("{0} / {1} / {2}; {3} / {4} / {5}", "{0} / {1} / {2}; {3} / {4} / {5}",
                    (w.Poor.ToString(), w.Poor.ToString()), (sphere.Poor.ToString(), sphere.Poor.ToString()), (holed.Poor.ToString(), holed.Poor.ToString()),
                    ValidationRecord.Num(w.WorstScaledJacobian, "0.00"), ValidationRecord.Num(sphere.WorstScaledJacobian, "0.00"), ValidationRecord.Num(holed.WorstScaledJacobian, "0.00")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            foreach (var q in new[] { w, sphere, holed })
            {
                Assert.True(q.WorstScaledJacobian > 0, "no element is inverted");
                Assert.True(q.WorstJacobianRatio > 0, "no curved element is folded");
            }
        }

        [Fact]
        public void TheQualityMapGivesEachNodeItsWorstElement()
        {
            var mesh = TetMesh.FromSolid(Solid.Box(Vec3.Zero, new Vec3(0.03, 0.02, 0.01)).Minus(Solid.CylinderAt(new Vec3(0.015, 0.01, 0), 0.004, 1)), 0.002);
            var q = Show("holed plate", mesh);
            var map = q.NodeQuality(mesh);
            Assert.Equal(q.Elements, q.Element.Length);
            Assert.Equal(mesh.Nodes.Count, map.Length);
            Assert.Equal(Math.Min(q.WorstScaledJacobian, q.WorstJacobianRatio), System.Linq.Enumerable.Min(q.Element), 12);
            for (int e = 0; e < mesh.Elements.Count; e++)
                foreach (int n in mesh.Elements[e]) Assert.True(map[n] <= q.Element[e]);
            for (int n = 0; n < map.Length; n++) Assert.InRange(map[n], -1, 1);
            // a node's value is one of its elements' own
            Assert.Equal(System.Linq.Enumerable.Min(q.Element), System.Linq.Enumerable.Min(map), 12);
            var slivers = TetMesh.Box(Vec3.Zero, new Vec3(0.02, 0.02, 0.002), 1, 1, 4);
            var sq = slivers.Quality();
            Assert.All(sq.NodeQuality(slivers), v => Assert.True(v < MeshQuality.PoorScaledJacobian));
        }

        [Fact]
        public void NeedleThinCellsArePoorAndSaidWhere()
        {
            // 20 × 20 × 0.5 mm cells: every tetrahedron a sliver
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(0.02, 0.02, 0.002), 1, 1, 4);
            var q = Show("slivers", mesh);
            Assert.Equal(q.Elements, q.Poor);
            Assert.NotNull(q.Warning);
            Assert.Contains("kötü biçimli", q.Warning);
            Assert.True(q.WorstAspect > MeshQuality.PoorAspect);
        }
    }
}
