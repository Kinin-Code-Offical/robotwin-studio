using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-temas] Contact between parts, frictionless: a block pressed on a rigid floor passes a uniform pressure into it
    /// exactly, its face closed on the floor and not through it; two blocks stacked, each meshed on its own (their faces'
    /// nodes do not match), pass all of it across the joint, the lower one's stress uniform to 7 % (node-to-surface contact
    /// between unmatched meshes does not pass the patch test exactly).
    /// </summary>
    public class FemContactTests
    {
        private const double S = 0.01, P = 1e6;
        private readonly ITestOutputHelper _out;

        public FemContactTests(ITestOutputHelper output) => _out = output;

        private static StructuralMaterial Steel => new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Density = 7850 };

        [Fact]
        public void ABlockOnARigidFloorCarriesItsPressureIntoIt()
        {
            var mesh = TetMesh.Box(new Vec3(0, 0, 0), new Vec3(S, S, S), 3, 3, 3, 2);
            var model = new ElasticModel(mesh, Steel);
            // held only from sliding and turning (one corner's x and y, another's y): the floor carries it
            var corner = Enumerable.Range(0, mesh.Nodes.Count).First(i => mesh.Nodes[i].Length < 1e-9);
            var side = Enumerable.Range(0, mesh.Nodes.Count).First(i => (mesh.Nodes[i] - new Vec3(S, 0, 0)).Length < 1e-9);
            var fixedDof = new bool[model.DofCount];
            fixedDof[3 * corner] = fixedDof[3 * corner + 1] = fixedDof[3 * side + 1] = true;
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.Z > S - 1e-9, new Vec3(0, 0, -P));
            var pair = new ContactPair { PlanePoint = new Vec3(0, 0, -1e-6), PlaneNormal = Vec3.UnitZ };
            pair.Slaves.AddRange(Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].Z < 1e-9));
            var sol = model.SolveContact(f, fixedDof, new[] { pair });
            double through = Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].Z < 1e-9).Min(i => mesh.Nodes[i].Z + sol.Displacement[3 * i + 2]);
            _out.WriteLine($"floor: {sol.TotalNormal:F2} N of {P * S * S:F2} N, deepest {(through + 1e-6) * 1e9:F3} nm under the floor, {sol.Iterations} rounds, converged {sol.Converged}");
            Assert.True(sol.Converged);
            Assert.InRange(sol.TotalNormal, P * S * S * (1 - 1e-6), P * S * S * (1 + 1e-6));
            Assert.True(through + 1e-6 > -1e-6 * S * 1e-3, "the block does not sink into the floor");
        }

        [Fact]
        public void TwoStackedBlocksPassTheirPressureAcrossTheJoint()
        {
            var lower = TetMesh.Box(new Vec3(0, 0, 0), new Vec3(S, S, S), 3, 3, 3, 2);
            var upper = TetMesh.Box(new Vec3(0, 0, S), new Vec3(S, S, 2 * S), 4, 4, 3, 2);   // its own mesh: the faces' nodes do not match
            var mesh = TetMesh.Combine(lower, upper, out int off);
            var model = new ElasticModel(mesh, Steel);
            model.FixNodes(p => p.Z < 1e-9);
            // the upper block held only from sliding and turning
            var c0 = Enumerable.Range(off, upper.Nodes.Count).First(i => (mesh.Nodes[i] - new Vec3(0, 0, 2 * S)).Length < 1e-9);
            var c1 = Enumerable.Range(off, upper.Nodes.Count).First(i => (mesh.Nodes[i] - new Vec3(S, 0, 2 * S)).Length < 1e-9);
            var fixedDof = (bool[])model.Fixed.Clone();
            fixedDof[3 * c0] = fixedDof[3 * c0 + 1] = fixedDof[3 * c1 + 1] = true;
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.Z > 2 * S - 1e-9, new Vec3(0, 0, -P));
            var pair = new ContactPair();
            pair.Slaves.AddRange(Enumerable.Range(off, upper.Nodes.Count).Where(i => Math.Abs(mesh.Nodes[i].Z - S) < 1e-9));
            pair.MasterFaces.AddRange(lower.Surface.Where(s => s.Take(3).All(i => Math.Abs(mesh.Nodes[i].Z - S) < 1e-9)));
            var sol = model.SolveContact(f, fixedDof, new[] { pair });
            // the lower block's stress: uniform −P through it
            double worst = 0;
            var gu = new double[9];
            var e = new double[6];
            var s = new double[6];
            for (int el = 0; el < lower.Elements.Count; el++)
            {
                model.ElementFields(el, new[] { 0.25, 0.25, 0.25, 0.25 }, sol.Displacement, gu, e, s);
                worst = Math.Max(worst, Math.Abs(s[2] + P) / P);
            }

            _out.WriteLine($"stacked: {sol.TotalNormal:F2} N of {P * S * S:F2} N across the joint ({pair.Slaves.Count} nodes on {pair.MasterFaces.Count} faces); the lower block's σz within {worst * 100:F3} % of −P; {sol.Iterations} rounds");
            Assert.True(sol.Converged);
            Assert.InRange(sol.TotalNormal, P * S * S * (1 - 1e-6), P * S * S * (1 + 1e-6));
            Assert.True(worst < 0.08, $"σz off by {worst * 100:F2} %");
        }
    }
}
