using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-evolvent] Involute gears drawn as solids (an outline extruded), no gear relation between them: their teeth meet
    /// as drawn and the ratio comes from the contact. An outside tester found self-drawn gears pressed into each other and
    /// jammed: the convex decomposition closed the tooth spaces.
    /// </summary>
    public class EvolventGearTests
    {
        private readonly ITestOutputHelper _out;

        public EvolventGearTests(ITestOutputHelper output) => _out = output;

        private const double Module = 0.002, Thickness = 0.006;

        /// <summary>A gear's solid: its involute outline (GearGeometry) extruded, its faces fanned from the axis.</summary>
        private static MeshModel Gear(int teeth)
        {
            var outline = GearGeometry.Outline(Module, teeth);
            var m = new MeshModel { Name = "gear" };
            int n = outline.Count;
            foreach (var (x, y) in outline) m.AddVertex(new Vec3(x, y, 0));
            foreach (var (x, y) in outline) m.AddVertex(new Vec3(x, y, Thickness));
            m.AddVertex(new Vec3(0, 0, 0));
            m.AddVertex(new Vec3(0, 0, Thickness));
            for (int k = 0; k < n; k++)
            {
                int next = (k + 1) % n;
                m.AddTriangle(2 * n + 1, n + k, n + next);   // top, counter-clockwise from +z
                m.AddTriangle(2 * n, next, k);               // bottom
                m.AddTriangle(k, next, n + next);            // the side, outwards
                m.AddTriangle(k, n + next, n + k);
            }

            return m;
        }

        [Theory]
        [InlineData(12)]
        [InlineData(20)]
        [InlineData(60)]
        public void TheDecompositionLeavesTheToothSpacesOpen(int teeth)
        {
            var mesh = Gear(teeth);
            var pieces = ConvexDecomposition.Decompose(mesh);
            double solid = MassProperties.FromMesh(mesh, 1).Volume;
            double hulls = pieces.Sum(p => MassProperties.FromMesh(ConvexHull.Compute(p).ToMesh(), 1).Volume);
            _out.WriteLine($"{teeth} teeth: {pieces.Count} convex pieces, their hulls {hulls / solid:P3} of the solid");
            Assert.True(pieces.Count > teeth, "a piece a tooth at least");
            Assert.InRange(hulls / solid, 0.999, 1.001);   // nothing of the spaces filled
        }

        [Fact]
        public void TwoDrawnGearsTurnAtTheirTeethsRatio()
        {
            const int za = 20, zb = 30;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            double z0 = 0.1, apart = Module * (za + zb) / 2;
            var a = SceneBody.FromMesh("a", Gear(za), null, 0.05, "steel", new Vec3(0, 0, z0), concave: true);
            var b = SceneBody.FromMesh("b", Gear(zb), null, 0.1, "steel", new Vec3(apart, 0, z0), concave: true);
            // B turned so that its space sits on A's tooth where the pitch circles touch (A's tooth 0 points at B)
            b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, Math.PI + GearGeometry.MeshTurn(za, 0, zb, 0));
            s.AddBody(a);
            s.AddBody(b);
            var ja = s.AddJoint(JointKind.Hinge, a, null, a.Position, Vec3.UnitZ, "a");
            var jb = s.AddJoint(JointKind.Hinge, b, null, b.Position, Vec3.UnitZ, "b");
            ja.Drive = JointDrive.Velocity;
            ja.TargetSpeed = 3;       // rad/s
            ja.MaxTorque = 2;
            jb.Friction = 0.02;       // N·m: a load, so the teeth stay in contact
            double turnA = 0, turnB = 0, deepest = 0;
            for (int i = 0; i < 1500; i++)
            {
                s.Step(1e-3);
                if (i < 300) continue;   // up to speed
                turnA += a.AngularVelocity.Z * 1e-3;
                turnB += b.AngularVelocity.Z * 1e-3;
                deepest = Math.Max(deepest, s.DeepestPenetration);
            }

            double ratio = turnB / turnA;
            _out.WriteLine($"A turned {turnA:F3} rad, B {turnB:F3} rad: {ratio:F4} (teeth {-(double)za / zb:F4}); deepest overlap {deepest * 1000:F3} mm, {s.ContactCount} contacts");
            Assert.True(turnA > 0.9 * 3 * 1.2, "A turns at its speed: the teeth do not jam");
            Assert.InRange(ratio / (-(double)za / zb), 0.99, 1.01);
            Assert.True(deepest < 0.1e-3, "the teeth do not press into each other");
        }
    }
}
