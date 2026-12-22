using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [alan-dunya] A robot project's arena when the project is put together in a world: the ramp was an 80 mm block, the ball and the
    /// loose carton were fixed boxes, and an arena of one's own lost its models and its sloping ground.
    /// </summary>
    public class ArenaInWorldTests
    {
        private static WorldDocument Built(string arena, WorldSpec? own = null)
        {
            var sch = VehicleTemplates.ObstacleAvoider(PartLibrary.Default);
            sch.Assembly!.Arena = arena;
            sch.Assembly.World = own;
            sch.Assembly.StartX = sch.Assembly.StartY = sch.Assembly.StartYaw = null;
            return ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, PartLibrary.Default);
        }

        /// <summary>Where cubes let go just over the given places lie after a while.</summary>
        private static List<Vec3> Rest(WorldDocument w, double seconds, params (double X, double Y, double Z)[] at)
        {
            var cubes = at.Select(p => w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { X = p.X, Y = p.Y, Z = p.Z }, "KAUÇUK")).ToList();
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Step(seconds);
            return cubes.Select(c => r.TryGetBody(c.Id, out var s) ? s.Position : throw new InvalidOperationException(c.Name)).ToList();
        }

        [Fact]
        public void TheRampRisesAndTheLooseThingsAreLoose()
        {
            var w = Built("ramps");
            var ball = w.Objects.Single(o => o.Shape == "sphere" && o.MassKg == 0.058);
            var carton = w.Objects.Single(o => o.MassKg == 0.15);
            Assert.Equal((0.065, 1.2, -0.8, false), (ball.SizeX, ball.Pose.X, ball.Pose.Y, ball.IsStatic));
            Assert.False(carton.IsStatic);
            Assert.Empty(w.Environment.Obstacles);

            // the wedge rises 80 mm over 600 mm along +x, from x = −0.6 on, and the platform after it is level with its top
            var lies = Rest(w, 0.5, (-0.5, 0, 0.03), (-0.3, 0, 0.055), (-0.1, 0, 0.08), (0.3, 0, 0.095));
            for (int i = 0; i < 3; i++) Assert.InRange(lies[i].Z, 0.08 * (lies[i].X + 0.6) / 0.6 - 0.002, 0.08 * (lies[i].X + 0.6) / 0.6 + 0.003);
            Assert.Equal(0.08, lies[3].Z, 3);
        }

        [Fact]
        public void AnArenaOfOnesOwnKeepsItsModelsItsShapesAndItsGround()
        {
            var own = new WorldSpec { Width = 4, Depth = 3, Walls = false, Terrain = new WorldTerrain { Kind = "slope", SlopeDeg = 4, DirectionDeg = 90 } };
            own.Obstacles.Add(new WorldObstacle { X = 1, Y = 0, SizeX = 0.4, SizeY = 0.2, Height = 0.05, Elevation = 0.2, Yaw = 90, Material = "steel" });
            own.Obstacles.Add(new WorldObstacle { X = -1.5, Y = 0, SizeX = 0.2, SizeY = 0.2, Height = 0.1 });
            var block = MeshModel.CreateBox(new Vec3(0.3, 0.3, 0.12));
            own.MeshObstacles.Add(new WorldMeshObstacle { Name = "Blok", Mesh = block.ToEmbedded(), X = 0, Y = 1 });
            var w = Built("custom", own);
            double Ground(double y) => y * Math.Tan(4 * Math.PI / 180);
            var lies = Rest(w, 0.5, (1, 0.15, 0.28), (0, 1, Ground(1) + 0.15), (0.6, -1, Ground(-1) + 0.02), (-1.5, 0, 0.13));
            Assert.Equal(0.25, lies[0].Z, 2);   // over 0.1 m aside: the board is turned a quarter
            Assert.InRange(lies[1].Z, Ground(1) + 0.10, Ground(1) + 0.135);
            Assert.InRange(lies[2].Z, Ground(-1) - 0.004, Ground(-1) + 0.006);   // the ground falls away towards −y
            Assert.Equal(0.1, lies[3].Z, 2);
            // the robot stands on the slope, not in it
            var plate = w.Objects.Single(o => o.Shape == "plate");
            Assert.True(plate.Pose.Z > Ground(plate.Pose.Y));
        }

        [Fact]
        public void ABoxOnTheFloorStaysAnObstacle()
        {
            var w = Built("obstacles");
            Assert.Equal(4, w.Environment.Obstacles.Count);
            Assert.DoesNotContain(w.Objects, o => o.IsStatic);
        }
    }
}
