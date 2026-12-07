using System;
using System.Linq;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [e-radyo-engel] Obstacles shadow the radios by Fresnel–Kirchhoff diffraction of their own outline: the Fresnel integrals are
    /// right; the shadow of a metal plate's edge follows ITU-R P.526's knife edge within 1 dB; a 1 cm rod across a 2.4 GHz link
    /// barely weakens it while a 30 cm plate weakens it strongly; a ball shadows less than the box round it; a wide wall loses its
    /// own penetration loss and a narrow door less, the waves bending round its edges. A propeller shadows by its blades, not
    /// its disc, and balsa as lightly as a foam.
    /// </summary>
    public sealed class RadioDiffractionTests
    {
        private readonly ITestOutputHelper _out;

        public RadioDiffractionTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void FresnelIntegralsMatchTables()
        {
            var (c1, s1) = Fresnel.Integrals(1.0);
            Assert.Equal(0.7798934, c1, 6);
            Assert.Equal(0.4382591, s1, 6);
            var (c2, s2) = Fresnel.Integrals(2.5);
            Assert.Equal(0.4574130, c2, 6);
            Assert.Equal(0.6191818, s2, 6);
            var (c3, s3) = Fresnel.Integrals(-4.0);   // asymptotic branch, odd
            Assert.Equal(-0.4984260, c3, 5);
            Assert.Equal(-0.4205158, s3, 5);
            var (c4, s4) = Fresnel.Integrals(3.0);
            var (c5, s5) = Fresnel.Integrals(3.0000001);   // the two branches meet
            Assert.Equal(c4, c5, 5);
            Assert.Equal(s4, s5, 5);
        }

        [Fact]
        public void AMetalEdgeFollowsTheKnifeEdgeOfP526()
        {
            var p = new RadioPropagation { HasGround = false, ShadowingSigmaDb = 0 };
            Vec3 a = new Vec3(0, 0, 1), b = new Vec3(10, 0, 1);
            double lambda = RadioPropagation.SpeedOfLight / p.FrequencyHz;
            double k = Math.Sqrt(2 * 10 / (lambda * 5 * 5));
            double worst = 0;
            for (double nu = -0.7; nu <= 3.0001; nu += 0.1)
            {
                // a metal half-plane rising from below to nu/k above the ray (below it for nu < 0), 100 m wide, 50 m tall, opaque
                double h = nu / k;
                var plate = new RadioObstacle(new Vec3(5, 0, 1 + h - 25), new Vec3(0.001, 50, 25), 0, 200);
                p.Obstacles.Clear();
                p.Obstacles.Add(plate);
                double ours = p.ObstacleLossDb(a, b, out _);
                double itu = RadioPropagation.KnifeEdgeDb(nu);
                _out.WriteLine($"ν {nu:F1}: {ours:F2} dB, P.526 {itu:F2} dB");
                worst = Math.Max(worst, Math.Abs(ours - itu));
            }

            Assert.True(worst < 1.0, "within 1 dB of P.526: " + worst);
        }

        [Fact]
        public void AThinRodBarelyWeakensALinkAndAPlateStrongly()
        {
            var p = new RadioPropagation { ShadowingSigmaDb = 0 };
            Vec3 a = new Vec3(0, 0, 0.5), b = new Vec3(2, 0, 0.5);
            // a steel rod 1 cm thick standing across the ray, and a steel plate 30 cm square held across it
            p.Obstacles.Add(new RadioObstacle(new Vec3(1, 0, 0.5), new Vec3(0.005, 0.005, 0.5), 0, 20, true, "rod", RadioObstacleShape.Cylinder));
            double rod = p.ObstacleLossDb(a, b, out int crossed);
            Assert.Equal(1, crossed);
            p.Obstacles.Clear();
            // the plate held 10 cm in front of the receiving radio (in mid-path it would leave a bright Arago spot on the axis)
            p.Obstacles.Add(new RadioObstacle(new Vec3(1.9, 0, 0.5), new Vec3(0.001, 0.15, 0.15), 0, 20, true, "plate"));
            double plate = p.ObstacleLossDb(a, b, out _);
            p.Obstacles.Clear();
            p.Obstacles.Add(new RadioObstacle(new Vec3(1, 0, 0.5), new Vec3(0.15, 0.15, 0.15), 0, 20, true, "ball", RadioObstacleShape.Sphere));
            double ball = p.ObstacleLossDb(a, b, out _);
            p.Obstacles.Clear();
            p.Obstacles.Add(new RadioObstacle(new Vec3(1, 0, 0.5), new Vec3(0.15, 0.15, 0.15), 0, 20, true, "cube"));
            double cube = p.ObstacleLossDb(a, b, out _);
            _out.WriteLine($"1 cm rod {rod:F2} dB, 30 cm plate {plate:F2} dB, 30 cm ball {ball:F2} dB, cube {cube:F2} dB");
            Assert.InRange(rod, 0.05, 1.5);
            Assert.InRange(plate, 6, 20);
            Assert.True(ball < cube, "a ball covers less of the Fresnel zone than the cube round it");
            // a 1 cm rod beside the ray, out of the first Fresnel zone's heart, takes less still
            p.Obstacles.Clear();
            p.Obstacles.Add(new RadioObstacle(new Vec3(1, 0.3, 0.5), new Vec3(0.005, 0.005, 0.5), 0, 20, true, "rod", RadioObstacleShape.Cylinder));
            Assert.True(p.ObstacleLossDb(a, b, out crossed) < rod);
            Assert.Equal(0, crossed);
        }

        [Fact]
        public void AWideWallLosesItsOwnLossANarrowDoorLess()
        {
            var p = new RadioPropagation { ShadowingSigmaDb = 0 };
            Vec3 a = new Vec3(0, -3, 1), b = new Vec3(0, 3, 1);
            p.Obstacles.Add(new RadioObstacle(new Vec3(0, 0, 1.5), new Vec3(10, 0.1, 1.5), 0, 20));   // a wall 20 m wide, 3 m tall
            double wall = p.ObstacleLossDb(a, b, out _);
            p.Obstacles.Clear();
            p.Obstacles.Add(new RadioObstacle(new Vec3(0, 0, 1.0), new Vec3(0.4, 0.02, 1.0), 0, 20));   // a steel door 80 cm wide
            double door = p.ObstacleLossDb(a, b, out _);
            _out.WriteLine($"wall {wall:F2} dB, door {door:F2} dB");
            Assert.InRange(wall, 17, 21);
            Assert.InRange(door, 8, wall - 1);
        }

        [Fact]
        public void APropellerShadowsByItsBladesAndBalsaAsAFoam()
        {
            var w = new RobotTwin.CoreSim.Sandbox.WorldDocument();
            var prop = RobotTwin.CoreSim.Sandbox.ReadyParts.Add(w, "prop-8045-ccw", new RobotTwin.CoreSim.Sandbox.WorldPose());
            var screw = RobotTwin.CoreSim.Sandbox.ReadyParts.Add(w, "prop-b3-40-ccw", new RobotTwin.CoreSim.Sandbox.WorldPose());
            var balsa = w.AddBody("box", 0.15, 1, 0.012, new RobotTwin.CoreSim.Sandbox.WorldPose(), "BALSA");
            double air = WorldRadio.RadioLossDb(prop), marine = WorldRadio.RadioLossDb(screw), wing = WorldRadio.RadioLossDb(balsa);
            // two blades of 6.4 % of the disc each, ABS (2 dB a blade): 1 − 0.128·(1 − 10^(−0.1))
            double expected = -20 * Math.Log10(1 - 0.128 * (1 - Math.Pow(10, -0.1)));
            _out.WriteLine($"8045 prop {air:F3} dB (blades {expected:F3}), B3-50 screw {marine:F3} dB, balsa wing {wing:F1} dB");
            Assert.Equal(expected, air, 9);
            Assert.InRange(marine, air, 2);   // half its disc is blade
            Assert.Equal(1.0, wing, 9);
        }

        /// <summary>The model's own surface for its object, the box round it as its size (as the app's geometry gives a model).</summary>
        private sealed class ModelGeometry : RobotTwin.CoreSim.Automation.IWorldGeometry
        {
            private readonly MeshModel _mesh;

            public ModelGeometry(MeshModel mesh) => _mesh = mesh;

            public WorldBodyGeometry GeometryOf(WorldObject o)
            {
                var b = _mesh.Bounds;
                return new WorldBodyGeometry { Min = b.Min, Max = b.Max, Mesh = _mesh, Shape = "mesh", MassKg = 2 };
            }

            public double CableLength(WorldCable cable) => 0;
        }

        /// <summary>
        /// [e-radyo-engel] A steel U from a model file, two plates 40 cm wide and 60 cm apart on a base: as its convex pieces it lets
        /// a 2.4 GHz link through the gap between them (the waves bend in a little from their edges) and shadows one through a plate,
        /// where the box round it (the shadow an imported model gets without the physics) blocks both.
        /// </summary>
        [Fact]
        public void AModelShadowsWithItsPiecesNotItsBox()
        {
            // plates 400 mm wide, 20 mm thick, 600 mm tall, 600 mm apart (inside), on a 20 mm base; the model's frame at its base's middle
            var u = Csg.Union(Csg.Union(
                PrimitiveBuilder.Box(1400, 20, 20).Translate(new Vec3(0, 0, 10)),
                PrimitiveBuilder.Box(400, 20, 600).Translate(new Vec3(-500, 0, 320))),
                PrimitiveBuilder.Box(400, 20, 600).Translate(new Vec3(500, 0, 320))).ToMeshModel(0.001);
            var mesh = u;
            var world = new WorldDocument();
            var steel = world.AddModel(mesh, "u.stl", new WorldPose(), "steel");
            steel.IsStatic = true;
            using var runner = new RobotTwin.CoreSim.Automation.WorldRunner(world, new RobotTwin.CoreSim.Automation.RunnerOptions { Firmware = false }, new ModelGeometry(mesh));
            var pieces = runner.Physics!.ConvexPieces(steel.Id);
            _out.WriteLine($"{pieces.Count} convex pieces: " + string.Join("; ", pieces.Select(x => $"centre {x.Centre.X * 1000:F0} {x.Centre.Y * 1000:F0} {x.Centre.Z * 1000:F0} mm, half {x.Half.X * 1000:F0} {x.Half.Y * 1000:F0} {x.Half.Z * 1000:F0} mm")));
            Assert.True(pieces.Count >= 3, "the base and two posts at least");

            var radio = WorldRadio.Build(world, null, runner.Library, o => runner.Physics.PoseOf(o.Id)?.Position ?? o.Pose.Position, o => runner.Physics.PoseOf(o.Id)?.Orientation ?? o.Pose.Orientation, runner.Physics);
            var boxed = WorldRadio.Build(world, null, runner.Library);   // without the physics: the box round it
            Assert.Equal(pieces.Count, radio.Propagation.Obstacles.Count);
            Assert.Single(boxed.Propagation.Obstacles);
            Vec3 a = new Vec3(0, -1, 0.35), b = new Vec3(0, 1, 0.35);   // across the gap, at the plates' middle height
            Vec3 pa = new Vec3(-0.5, -1, 0.35), pb = new Vec3(-0.5, 1, 0.35);   // across a plate
            double gap = radio.Propagation.ObstacleLossDb(a, b, out _), post = radio.Propagation.ObstacleLossDb(pa, pb, out _);
            double boxGap = boxed.Propagation.ObstacleLossDb(a, b, out _);
            _out.WriteLine($"through the gap {gap:F2} dB (its box {boxGap:F2} dB), through a plate {post:F2} dB");
            Assert.InRange(gap, 0, 3);
            Assert.True(boxGap > 10, "the box round the U blocks the gap: " + boxGap);
            Assert.True(post > 10, "a plate shadows its path: " + post);
        }
    }
}
