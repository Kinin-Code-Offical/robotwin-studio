using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hareketli-yuz] What stands on a thing that goes steadily stands as on one at rest (Galileo): cloths and wires carried by a
    /// part moved by hand, which the scene holds as a standing body with a speed, and what lies on a running belt.
    /// </summary>
    public class CarriedAlongTests
    {
        private static readonly SheetStiffness Cotton = new SheetStiffness(5000, 5000, 50, 1e-4, 1e-4, 0.15);

        private readonly ITestOutputHelper _out;

        public CarriedAlongTests(ITestOutputHelper output) => _out = output;

        private static SceneBody Cart(PhysicsScene scene) => scene.AddBody(new SceneBody
        {
            Shape = CollisionShape.Box(new Vec3(0.4, 0.4, 0.02)), Position = new Vec3(0, 0, 0.5), IsStatic = true, IsKinematic = true, Material = "wood",
        });

        /// <summary>Brought up to its speed gently: 1.6 m/s² at the most, with no jerk.</summary>
        private static double Way(double speed, double t) => speed * (0.5 - 0.5 * Math.Cos(Math.PI * Math.Min(1, t / Math.Max(1, speed))));

        /// <summary>A curtain hung by its top edge from a cart, no air about: at 1 m/s it folded under its rail and hung 14 degrees askew, at 12 m/s 25.</summary>
        [Theory]
        [InlineData(1, 1e-3)]
        [InlineData(12, 1e-3)]
        [InlineData(12, 4e-3)]
        public void ACurtainOnACartHangsPlumb(double speed, double dt)
        {
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var cart = Cart(scene);
            var cloth = new ClothSheet("c", 9, 9, 0.2, 0.2, 3e-4, Cotton, (i, j) => new Vec3(0, -0.1 + i * 0.025, 0.45 - j * 0.025), "fabric") { Damping = 1 };
            for (int i = 0; i < 9; i++) cloth.Pin(cloth.Index(i, 0), cart);
            double lean = 0;
            int n = 0;
            for (int i = 0; i < (int)(20 / dt); i++)
            {
                cart.Velocity = new Vec3(Way(speed, i * dt), 0, 0);
                scene.Step(dt);
                cloth.Step(scene, dt);
                if (i * dt < 16) continue;
                n++;
                lean += Enumerable.Range(0, 9).Average(k => cloth.Positions[cloth.Index(k, 8)].X) - cart.Position.X;
            }

            double low = cloth.Positions.Min(p => p.Z);
            _out.WriteLine($"{speed} m/s, {dt * 1e3} ms: its hem {lean / n * 1e3:F2} mm along from under its rail, {(0.45 - low) * 1e3:F1} mm below it");
            Assert.InRange(lean / n, -5e-4, 5e-4);
            Assert.InRange(low, 0.249, 0.251);
        }

        /// <summary>A cloth held by its four corners sags the same on a cart that goes: 12 and 19 mm off its shape at 5 and 12 m/s before.</summary>
        [Fact]
        public void AClothHeldByItsCornersSagsTheSame()
        {
            Vec3[] At(double speed)
            {
                var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var cart = Cart(scene);
                var cloth = new ClothSheet("c", 9, 9, 0.2, 0.2, 3e-4, Cotton, (i, j) => new Vec3(-0.1 + i * 0.025, -0.1 + j * 0.025, 0.62), "fabric");
                foreach (int i in new[] { 0, 8 })
                    foreach (int j in new[] { 0, 8 })
                        cloth.Pin(cloth.Index(i, j), cart);
                for (int i = 0; i < 16000; i++)
                {
                    cart.Velocity = new Vec3(Way(speed, i * 1e-3), 0, 0);
                    scene.Step(1e-3);
                    cloth.Step(scene, 1e-3);
                }

                return cloth.Positions.Select(p => p - cart.Position).ToArray();
            }

            var still = At(0);
            foreach (double speed in new[] { 5.0, 12 })
            {
                double off = At(speed).Zip(still, (a, b) => (a - b).Length).Max();
                _out.WriteLine($"{speed} m/s: {off * 1e3:F3} mm off the standing one's shape");
                Assert.InRange(off, 0, 1e-4);
            }
        }

        /// <summary>A wire lying loose on a table moved by hand, or on a belt that runs, goes at the speed of the face under it: it lay still.</summary>
        [Theory]
        [InlineData(false, 0.05)]
        [InlineData(false, 0.5)]
        [InlineData(true, 0.05)]
        [InlineData(true, 0.5)]
        public void AWireGoesWithTheFaceItLiesOn(bool belt, double speed)
        {
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var table = scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(3, 0.6, 0.02)), Position = new Vec3(0, 0, 0.5), IsStatic = true, IsKinematic = !belt, Material = "rubber" });
            if (belt) table.SurfaceVelocity = new Vec3(speed, 0, 0);
            else table.Velocity = new Vec3(speed, 0, 0);
            var wire = new CableRope("w", new RopeEnd { Local = new Vec3(0, -0.05, 0.5115) }, new RopeEnd { Local = new Vec3(0, 0.05, 0.5115) }, 0.1, 22);
            wire.Detach(wire.A);
            wire.Detach(wire.B);
            void Run(int ms)
            {
                for (int i = 0; i < ms; i++)
                {
                    scene.Step(1e-3);
                    wire.Step(scene, 1e-3, true);
                }
            }

            Run(1000);
            double x = wire.Points.Average(p => p.X);
            Run(500);
            double goes = (wire.Points.Average(p => p.X) - x) / 0.5;
            _out.WriteLine($"{(belt ? "belt" : "table")} at {speed} m/s: the wire goes at {goes:F4} m/s");
            Assert.InRange(goes / speed, 0.98, 1.02);
        }

        /// <summary>Water asleep in a glass wakes as the glass sets off and goes along: it slept on in the air, the glass gone from about it.</summary>
        [Theory]
        [InlineData(0.1, 0)]
        [InlineData(0, 0.1)]
        [InlineData(0, -0.1)]
        public void SleepingWaterWakesAsItsGlassSetsOff(double along, double up)
        {
            var w = new WorldDocument();
            var glass = w.AddBody("cylinder", 0.07, 0.07, 0.1, new WorldPose { Z = 1 }, "CAM");
            glass.Parameters["tube.wall"] = "0.003";
            glass.Parameters["tube.bottom"] = "0.003";
            glass.Parameters[WorldPhysics.KinematicKey] = "1";
            var fill = w.AddBody("cylinder", 0.064, 0.064, 0.04, new WorldPose { Z = 1.003 });
            fill.Parameters["liquid"] = "water";
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.First(b => b.Tag == glass);
            var water = p.Liquids[0].Body;
            for (int i = 0; i < 4000 && !water.Asleep; i++) p.Advance(1e-3, null);
            Assert.True(water.Asleep);
            var off = water.CentreOfMass() - body.Position;
            body.Velocity = new Vec3(along, 0, up);
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            double behind = (water.CentreOfMass() - body.Position - off).Length;
            _out.WriteLine($"({along}, {up}) m/s: the water {behind * 1e3:F2} mm behind its glass after 100");
            Assert.InRange(behind, 0, 1e-3);
        }

        /// <summary>A hot plate moved through still air cools as one standing in that wind: it met no air at all.</summary>
        [Fact]
        public void APlateMovedByHandMeetsTheAir()
        {
            double After5Seconds(bool moved)
            {
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                var plate = w.AddBody("box", 0.1, 0.1, 0.004, new WorldPose { Z = 1 }, "ALÜMİNYUM");
                plate.Parameters["temperature"] = "120";
                if (moved)
                {
                    plate.Parameters[WorldPhysics.KinematicKey] = "1";
                    plate.Parameters[WorldPhysics.KinematicVelocityKey] = "10,0,0";
                }
                else plate.IsStatic = true;
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
                if (!moved) p.Scene.Wind = new Vec3(-10, 0, 0);
                for (int i = 0; i < 5000; i++) p.Advance(1e-3, null);
                _out.WriteLine($"{(moved ? "moved at 10 m/s" : "standing in a wind of 10 m/s")}: air over it {p.AirSpeedOver(plate.Id):F2} m/s, {p.TemperatureOf(plate.Id):F3} °C after 5 s");
                return p.TemperatureOf(plate.Id);
            }

            Assert.Equal(After5Seconds(false), After5Seconds(true), 1);
        }
    }
}
