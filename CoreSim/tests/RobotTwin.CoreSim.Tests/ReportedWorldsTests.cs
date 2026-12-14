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
    /// <summary>
    /// [bildirilen-dunyalar] Worlds an independent trial of 0.15.1 found wrong, built anew: a Jenga tower (blocks 3.1 mm inside
    /// each other) and a sliding door run into something off its rail's line (77.5 mm in, 32 mm off the rail, its books open).
    /// </summary>
    public class ReportedWorldsTests
    {
        private readonly ITestOutputHelper _out;

        public ReportedWorldsTests(ITestOutputHelper output) => _out = output;

        /// <summary>Eighteen layers of three blocks, each layer across the one below; it stands, one is drawn from the middle, it stands.</summary>
        [Fact]
        public void AJengaTowerStandsAndLosesABlock()
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            s.AddBody(SceneBody.Box("table", new Vec3(1, 1, 0.05), 10, new Vec3(0, 0, -0.025), "wood")).IsStatic = true;
            const double l = 0.075, w = 0.025, h = 0.015;
            var blocks = new List<SceneBody>();
            for (int layer = 0; layer < 18; layer++)
            for (int k = -1; k <= 1; k++)
            {
                bool along = layer % 2 == 0;
                var at = new Vec3(along ? 0 : k * w, along ? k * w : 0, h * (layer + 0.5));
                var b = s.AddBody(SceneBody.Box($"b{layer}{"abc"[k + 1]}", along ? new Vec3(l, w, h) : new Vec3(w, l, h), 0.016, at, "wood"));
                b.DragArea = Vec3.Zero;
                blocks.Add(b);
            }

            var list = new List<ContactSample>();
            double Deepest()
            {
                list.Clear();
                s.CopyContacts(list);
                return list.Count == 0 ? 0 : list.Max(c => c.Penetration);
            }

            double deep = 0;
            for (int i = 0; i < 3000; i++)
            {
                s.Step(1e-3);
                deep = Math.Max(deep, Deepest());
            }

            var top = blocks[^2];
            double drift = new Vec3(top.Position.X, top.Position.Y, 0).Length, sunk = h * 17.5 - top.Position.Z;
            // the middle block of the ninth layer drawn along itself 
            var drawn = blocks[8 * 3 + 1];
            double pulled = 0;
            for (int i = 0; i < 2500; i++)
            {
                // (by a spring whose hand moves off at 50 mm/s)
                drawn.AddForce(new Vec3(400 * (5e-5 * i - drawn.Position.X) - 2 * drawn.Velocity.X, 0, 0));
                s.Step(1e-3);
                pulled = Math.Max(pulled, Deepest());
            }

            double out1 = drawn.Position.X, after = new Vec3(top.Position.X, top.Position.Y, 0).Length;
            _out.WriteLine($"54 blocks for 3 s: deepest {deep * 1e6:F1} um, the top {drift * 1e6:F1} um aside and {sunk * 1e6:F1} um lower; a block drawn {out1 * 1000:F0} mm out: deepest {pulled * 1e6:F0} um, the top {after * 1000:F2} mm aside");
            Assert.True(deep < 1e-4, $"a block is {deep * 1000:F3} mm in another");
            Assert.True(drift < 2e-4, $"the top crept {drift * 1000:F3} mm");
            Assert.True(out1 > 0.08, "the block comes out");
            Assert.True(pulled < 5e-4, $"a block is {pulled * 1000:F3} mm in another as one is drawn");
            Assert.True(top.Position.Z > h * 17, "the tower stands");
        }

        /// <summary>A 20 kg door on a level rail runs at a mass standing off the rail's line, in front of its edge, and on to its stop.</summary>
        [Theory]
        [InlineData(5, 1.0)]
        [InlineData(50, 1.0)]
        [InlineData(500, 1.0)]
        [InlineData(50, 3.0)]
        public void ASlidingDoorRunsIntoAMassOffItsRail(double mass, double speed)
        {
            var world = new WorldDocument { Title = "door" };
            var frame = world.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = -1.2, Z = 2.2 }, "steel");
            frame.IsStatic = true;
            var door = world.AddBody("box", 0.9, 0.04, 2.0, new WorldPose { X = 0, Z = 0.02 }, "wood");
            door.MassKg = 20;
            // in front of the door's leading edge, low and to one side of the rail's plane
            var load = world.AddBody("box", 0.3, 0.3, 0.3, new WorldPose { X = 0.75, Y = 0.12 }, "steel");
            load.MassKg = mass;
            world.Joints.Add(new WorldJoint { Id = world.NextId("J"), Kind = WorldJointKind.Slider, ObjectA = door.Id, ObjectB = frame.Id, AnchorX = 0, AnchorZ = 2.0, AxisX = 1, AxisY = 0, AxisZ = 0, Lower = -0.5, Upper = 0.6 });
            var p = WorldPhysics.Build(world, new ApproximateGeometry(world, PartLibrary.Default).GeometryOf, null);
            p.EnergyBalance();
            var body = p.BodiesOf(door.Id).First();
            var pushed = p.BodiesOf(load.Id).First();
            body.Velocity = new Vec3(speed, 0, 0);
            double start = body.KineticEnergy, deep = 0, off = 0, turned = 0, gain = 0;
            var from = body.Position;
            var list = new List<ContactSample>();
            for (int i = 0; i < 2000; i++)
            {
                p.Advance(1e-3, null);
                list.Clear();
                p.Scene.CopyContacts(list);
                if (list.Count > 0) deep = Math.Max(deep, list.Max(c => c.Penetration));
                var d = body.Position - from;
                off = Math.Max(off, new Vec3(0, d.Y, d.Z).Length);
                turned = Math.Max(turned, 2 * Math.Acos(Math.Min(1, Math.Abs(body.Orientation.W))));
                gain = Math.Max(gain, (body.KineticEnergy + pushed.KineticEnergy) / start - 1);
            }

            double open = p.EnergyBalance().Max(x => Math.Abs(x.Unaccounted)) / (p.Energy.TotalFlow + start);
            _out.WriteLine($"{mass} kg at {speed} m/s: deepest {deep * 1000:F3} mm, off the rail {off * 1000:F3} mm, turned {turned * 180 / Math.PI:F3} deg, gain {gain:P3}, books open {open:P3}, the mass moved {(pushed.Position.X - 0.75) * 1000:F0} mm, the door at {(body.Position.X - from.X) * 1000:F0} mm");
            Assert.True(deep < 1e-3, $"{deep * 1000:F2} mm in");
            Assert.True(off < 2e-3, $"{off * 1000:F2} mm off the rail");
            Assert.True(gain < 1e-3, $"energy gained {gain:P2}");
            Assert.True(open < 0.01, $"books open by {open:P2}");
        }
    }
}
