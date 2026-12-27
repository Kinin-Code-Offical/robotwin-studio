using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[mil-kutle] A motor's shaft is a part of the motor: with it the motor weighs what it weighs, whatever the shaft carries.</summary>
    public class ShaftMassTests
    {
        private readonly ITestOutputHelper _out;

        public ShaftMassTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void EveryPartWithAShaftWeighsWhatItWeighs()
        {
            var library = PartLibrary.Default;
            var wrong = new List<string>();
            int parts = 0;
            foreach (string id in library.Parts.Select(p => p.Id).Concat(library.Presets.Select(p => p.Id)).Distinct())
            {
                foreach (string load in new[] { "alone", "arm", "wheel-tt-65", "prop-55-ccw" })
                {
                    var world = new WorldDocument();
                    var motor = world.AddComponent(library, id, new WorldPose { Z = 1 });
                    var shapes = new ApproximateGeometry(world, library);
                    var g = shapes.GeometryOf(motor);
                    if (g.PortName == null) break;
                    if (load == "alone") parts++;
                    WorldObject? carried = null;
                    if (load == "arm")
                    {
                        carried = new WorldObject { Id = world.NextId("O"), Name = "arm", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.05, SizeY = 0.01, SizeZ = 0.01, MassKg = 0.02 };
                        var at = motor.Pose.ToWorld(g.PortPivot);
                        (carried.Pose.X, carried.Pose.Y, carried.Pose.Z) = (at.X, at.Y, at.Z);
                        world.Objects.Add(carried);
                        world.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = carried.Id, ObjectB = motor.Id, PortB = g.PortName, Anchor = at });
                    }
                    else if (load != "alone")
                    {
                        carried = ReadyParts.Add(world, load, new WorldPose());
                        ReadyParts.AttachToPort(world, carried, motor, g.PortName, g.PortPivot, g.PortAxis);
                    }

                    var physics = WorldPhysics.Build(world, new ApproximateGeometry(world, library).GeometryOf, null);
                    double own = g.MassKg > 0 ? g.MassKg : motor.MassKg ?? double.NaN;
                    double both = physics.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass) - (carried == null ? 0 : physics.BodiesOf(carried.Id).Sum(b => b.Mass));
                    double told = physics.MassesOf(motor.Id).Sum(b => b.Mass);
                    double read = new PhysicsView(physics).BodyOf(motor.Id)!.Mass;   // [vurgu-kutle] what the app says it weighs
                    if (Math.Abs(read - own) > 1e-9 * own) wrong.Add($"{id} ({load}): {read * 1000:F2} g read");
                    if (Math.Abs(told - both) > 1e-9 * own) wrong.Add($"{id} ({load}): {told * 1000:F2} g told");
                    if (!(Math.Abs(both - own) <= 1e-9 * own)) wrong.Add($"{id} ({load}): {own * 1000:F2} g, {both * 1000:F2} g in the world");
                }
            }

            foreach (var line in wrong.Take(20)) _out.WriteLine(line);
            _out.WriteLine($"{parts} parts with a shaft, {wrong.Count} wrong weights");
            Assert.True(parts > 20);
            Assert.Empty(wrong);
        }
    }
}
