using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [acik-kabuk-sivi] A liquid in a part drawn as an open surface (a model with a triangle left out, not watertight): it meets
    /// the surface itself, as a wire does, not the hull other bodies meet it as. The hull filled the tray's hollow: water poured
    /// into it was thrown out of it.
    /// </summary>
    public class OpenModelLiquidTests
    {
        private readonly ITestOutputHelper _out;

        public OpenModelLiquidTests(ITestOutputHelper output) => _out = output;

        /// <summary>60 × 40 × 30 mm tray with 2.5 mm walls, opening up, bottom at z = 0 (metres); <paramref name="open"/>: one triangle left out.</summary>
        private static MeshModel Tray(bool open)
        {
            var m = PrimitiveBuilder.RoundedBox(60, 40, 30, 0, 1, false).Translate(new Vec3(0, 0, 15));
            int top = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).Z > 0.9);
            MeshEdit.DeleteFaces(m, new[] { top });
            MeshCut.Solidify(m, 2.5);
            var mesh = m.ToMeshModel();
            if (!open) return mesh;
            var holed = mesh.Clone();
            holed.Indices.RemoveRange(0, 3);
            return holed;
        }

        /// <summary>Water 15 mm deep let go in the tray for 0.5 s: the share of it still in the tray's hollow, and its level there (m).</summary>
        private (double Kept, double Level, bool Hull) Poured(bool open)
        {
            var scene = new PhysicsScene();
            var tray = scene.AddBody(SceneBody.FromMesh("tray", Tray(open), null, 0.05, "pla", default, 32, concave: true));
            tray.IsStatic = true;
            const double s = 2e-3;
            var water = new LiquidBody("w", LiquidKind.Water, s) { CompressionTolerance = 0.005 };
            // the hollow inside the walls is 55 × 35 mm from the floor at 2.5 mm up
            water.Add(LiquidBody.Lattice(new Vec3(-0.026, -0.016, 0.0025 + s / 2), new Vec3(0.026, 0.016, 0.0175), s, _ => true));
            int count = water.Count;
            for (int i = 0; i < 500; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
            }

            var inside = Enumerable.Range(0, water.Count).Select(water.Position)
                .Where(p => Math.Abs(p.X) < 0.0275 && Math.Abs(p.Y) < 0.0175 && p.Z > 0.0025 && p.Z < 0.03).ToList();
            double level = inside.Count == 0 ? 0 : inside.Select(p => p.Z).OrderBy(z => z).ElementAt((int)(0.95 * (inside.Count - 1)));
            return ((double)inside.Count / count, level, tray.HullOfOpenModel);
        }

        [Fact]
        public void WaterPouredIntoAnOpenModelsHollowStaysThereAsInTheClosedModels()
        {
            var open = Poured(true);
            var closed = Poured(false);
            _out.WriteLine($"open tray (its hull for bodies: {open.Hull}): {open.Kept:P1} kept, level {open.Level * 1000:F1} mm; closed: {closed.Kept:P1}, level {closed.Level * 1000:F1} mm");
            Assert.True(open.Hull, "a model with a triangle left out is an open surface: bodies meet its hull");
            Assert.False(closed.Hull);
            Assert.True(closed.Kept > 0.99, "the closed tray holds its water");
            Assert.True(open.Kept > 0.99, "the open tray holds it too");
            Assert.InRange(open.Level - closed.Level, -1e-3, 1e-3);
        }
    }
}
