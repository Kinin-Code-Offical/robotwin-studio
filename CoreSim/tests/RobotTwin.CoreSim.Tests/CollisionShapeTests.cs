using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [carpisma-sekli] A part told how to collide ("collision.shape"): as nothing, as its model's hull, as its bounding box or in
    /// convex pieces. A ball let go over it shows which: in a tray's hollow, on its filled hull, on a round part's box where its hull
    /// is not, or through it to the floor. Its mass is its model's whichever it is.
    /// </summary>
    public class CollisionShapeTests
    {
        private readonly ITestOutputHelper _out;

        public CollisionShapeTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 60 × 40 × 30 mm tray with 2.5 mm walls and floor, opening up, its bottom at z = 0.</summary>
        private static MeshModel Tray() =>
            Csg.Difference(PrimitiveBuilder.Box(60, 40, 30).Translate(new Vec3(0, 0, 15)), PrimitiveBuilder.Box(55, 35, 30).Translate(new Vec3(0, 0, 17.5))).ToMeshModel();

        /// <summary>An upright Ø40 × 30 mm cylinder, its bottom at z = 0.</summary>
        private static MeshModel Drum() => PrimitiveBuilder.Cylinder(20, 30, 48).Translate(new Vec3(0, 0, 15)).ToMeshModel();

        /// <summary>Where a 10 mm ball let go 60 mm up comes to rest over the part (its lowest point's height, mm), and the part's mass (g).</summary>
        private static (double BallMm, double MassG) Drop(MeshModel mesh, string? shape, double x, double y)
        {
            var w = new WorldDocument();
            var part = w.AddModel(mesh, "parca.stl", new WorldPose());
            part.IsStatic = true;
            if (shape != null) part.Parameters[WorldPhysics.CollisionShapeKey] = shape;
            var ball = w.AddBody("sphere", 0.01, 0.01, 0.01, new WorldPose { X = x, Y = y, Z = 0.06 }, "ÇELİK");
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Step(1.5);
            Assert.True(r.TryGetBody(ball.Id, out var b));
            return (b.Position.Z * 1000, r.Physics!.Scene.Bodies.First(s => s.Id == part.Id).Mass * 1000);
        }

        /// <summary>
        /// [kutu-yonu] A point that all but touches a box's side is off that side, however near it is. Within a millionth of a micrometre it was told
        /// the way off the box's top: what pressed on a wall with 100 N·s, wedged against it, was given that upwards, and flew off at 700 m/s.
        /// </summary>
        [Fact]
        public void APointAllButTouchingAFaceIsOffThatFaceHoweverNearItIs()
        {
            var box = CollisionShape.Box(new Vec3(0.7, 0.1, 3));
            var hull = CollisionShape.ConvexHull(box.Verts);
            var half = box.HalfExtents;
            int off = 0;
            double worst = 0;
            foreach (var shape in new[] { box, hull })
                for (int face = 0; face < 6; face++)
                    for (int e = -16; e <= -4; e++)
                        foreach (double gap in new[] { Math.Pow(10, e), -Math.Pow(10, e), 3 * Math.Pow(10, e) })
                        {
                            double side = face < 3 ? 1 : -1;
                            var n = face % 3 == 0 ? new Vec3(side, 0, 0) : face % 3 == 1 ? new Vec3(0, side, 0) : new Vec3(0, 0, side);
                            var q = new Vec3(0.013, -0.011, 0.4);   // (over the face, off its middle)
                            q += n * (Math.Abs(n.Dot(half)) + gap - q.Dot(n));
                            Assert.True(shape.SignedDistance(q, 1e-3, out double d, out var way));
                            worst = Math.Max(worst, Math.Abs(d - gap));
                            if (way.Dot(n) > 0.999) continue;
                            off++;
                            _out.WriteLine($"{shape.Kind}, {gap:E1} m off ({n.X}, {n.Y}, {n.Z}): told ({way.X}, {way.Y}, {way.Z})");
                        }

            _out.WriteLine($"{off} told another way, the distance off by {worst:E1} m at most");
            Assert.Equal(0, off);
            Assert.True(worst < 1e-14);
        }

        [Fact]
        public void ATrayHoldsABallInItsHollowOnItsHullOrNotAtAllAsItIsTold()
        {
            var asItIs = Drop(Tray(), null, 0, 0);
            var pieces = Drop(Tray(), "pieces", 0, 0);
            var hull = Drop(Tray(), "hull", 0, 0);
            var none = Drop(Tray(), "none", 0, 0);
            _out.WriteLine($"ball's foot (mm): as it is {asItIs.BallMm:F2}, pieces {pieces.BallMm:F2}, hull {hull.BallMm:F2}, none {none.BallMm:F2}; tray {asItIs.MassG:F2} / {hull.MassG:F2} / {none.MassG:F2} g");
            Assert.InRange(asItIs.BallMm, 2.3, 2.7);   // on the tray's floor, 2.5 mm thick
            Assert.InRange(pieces.BallMm, 2.3, 2.7);
            Assert.InRange(hull.BallMm, 29.8, 30.2);   // on top of what its hull fills
            Assert.InRange(none.BallMm, -0.2, 0.2);   // through it, on the floor
            Assert.Equal(asItIs.MassG, hull.MassG, 9);   // its mass is its model's
            Assert.Equal(asItIs.MassG, none.MassG, 9);
        }

        [Fact]
        public void ARoundPartToldToBeItsBoxHoldsABallOverItsCorner()
        {
            // 17 mm out along both: 24 mm from the axis, past the drum's 20 mm and inside its box's corner
            var hull = Drop(Drum(), "hull", 0.017, 0.017);
            var box = Drop(Drum(), "box", 0.017, 0.017);
            var onTop = Drop(Drum(), "hull", 0, 0);
            _out.WriteLine($"ball's foot (mm): over the corner, hull {hull.BallMm:F2}, box {box.BallMm:F2}; over the middle, hull {onTop.BallMm:F2}; drum {hull.MassG:F2} / {box.MassG:F2} g");
            Assert.InRange(onTop.BallMm, 29.8, 30.2);
            Assert.InRange(hull.BallMm, -0.2, 1.0);   // past the round side, down at the floor
            Assert.InRange(box.BallMm, 29.8, 30.2);   // on the box's top
            Assert.Equal(hull.MassG, box.MassG, 9);
        }
    }
}
