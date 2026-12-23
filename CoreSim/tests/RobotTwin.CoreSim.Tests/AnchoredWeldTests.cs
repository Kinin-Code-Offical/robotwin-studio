using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [duran-kaynak] A part fixed for good to one that cannot move stands with it: it does not give under a load, the weld
    /// carries what hangs on it, and what is hinged to it turns on a part that stands still.
    /// </summary>
    public class AnchoredWeldTests
    {
        private readonly ITestOutputHelper _out;

        public AnchoredWeldTests(ITestOutputHelper output) => _out = output;

        /// <summary>A fixed box with a lid of 50 g screwed on at one edge, the lid reaching 0.1 m out from it.</summary>
        private static (PhysicsScene Scene, SceneBody Box, SceneBody Lid, SceneJoint Weld) Lidded(bool anchor)
        {
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0, AnchorWelds = anchor };
            var box = scene.AddBody(SceneBody.Box("box", new Vec3(0.12, 0.08, 0.04), 1, new Vec3(0, 0, 0.5)));
            box.IsStatic = true;
            var lid = scene.AddBody(SceneBody.Box("lid", new Vec3(0.12, 0.08, 0.003), 0.05, new Vec3(0.12, 0, 0.5215)));
            scene.NoCollide.Add((box, lid));
            var weld = scene.AddJoint(JointKind.Fixed, box, lid, new Vec3(0.06, 0, 0.5215), Vec3.UnitZ, "screws");
            weld.Weld = true;
            return (scene, box, lid, weld);
        }

        private static void Load(PhysicsScene scene, SceneBody lid, double newtons, double seconds)
        {
            for (int i = 0; i < (int)Math.Round(seconds / 1e-3); i++)
            {
                lid.AddForceAtPoint(new Vec3(0, 0, -newtons), lid.Position + lid.Orientation.Rotate(new Vec3(0.05, 0, 0)));   // 0.11 m from the screws
                scene.Step(1e-3);
            }
        }

        /// <summary>
        /// Half a kilogram pulling at the lid's free edge: the lid does not tilt or sink, and the weld carries the load and the
        /// lid's weight, 4.905 + 0.4905 N, and their moments about the screws, 0.5396 + 0.0294 N·m.
        /// </summary>
        [Fact]
        public void APartFixedToOneThatCannotMoveStandsAndItsWeldCarriesItsLoad()
        {
            var (scene, _, lid, weld) = Lidded(true);
            var q0 = lid.Orientation;
            double z0 = lid.Position.Z;
            Load(scene, lid, 4.905, 0.5);
            var dq = q0.Conjugate * lid.Orientation;
            double tilt = 2 * Math.Acos(Math.Min(1, Math.Abs(dq.W))), sink = z0 - lid.Position.Z;
            _out.WriteLine($"tilt {tilt * 1e3:F6} mrad, sink {sink * 1e6:F4} µm, weld {weld.ReactionForce.Z:F4} N, {weld.ReactionTorque.Y:F5} N·m");
            Assert.True(tilt < 1e-9, $"{tilt} rad");
            Assert.True(Math.Abs(sink) < 1e-12, $"{sink} m");
            Assert.Equal(4.905 + 0.4905, weld.ReactionForce.Z, 4);
            Assert.Equal(4.905 * 0.11 + 0.4905 * 0.06, Math.Abs(weld.ReactionTorque.Y), 4);
        }

        /// <summary>
        /// A block of half a kilogram set down near the lid's free edge: fixed, the lid stands, the block rests on it, and the weld carries both
        /// weights. [zincir-kati] The same with the weld solved as a joint each step, which gave under it by milliradians while joints were soft.
        /// </summary>
        [Fact]
        public void ABlockSetOnAFixedLidRestsOnAPartThatDoesNotGive()
        {
            (double Tilt, double Sink, double Force, double Speed) Under(bool anchor)
            {
                var (scene, _, lid, weld) = Lidded(anchor);
                var block = scene.AddBody(SceneBody.Box("block", new Vec3(0.03, 0.03, 0.03), 0.5, new Vec3(0.16, 0, 0.5215 + 0.0015 + 0.015)));
                var q0 = lid.Orientation;
                double z0 = lid.Position.Z, worst = 0;
                for (int i = 0; i < 1000; i++)
                {
                    scene.Step(1e-3);
                    var dq = q0.Conjugate * lid.Orientation;
                    if (i >= 500) worst = Math.Max(worst, 2 * Math.Acos(Math.Min(1, Math.Abs(dq.W))));
                }

                return (worst, z0 - lid.Position.Z, weld.ReactionForce.Z, block.Velocity.Length);
            }

            var held = Under(true);
            var solved = Under(false);
            _out.WriteLine($"fixed: tilt {held.Tilt * 1e3:F6} mrad, sink {held.Sink * 1e6:F4} µm, weld {held.Force:F3} N, block at {held.Speed:E1} m/s; "
                           + $"as a joint: tilt {solved.Tilt * 1e3:E1} mrad, sink {solved.Sink * 1e6:F4} µm, weld {solved.Force:F3} N");
            Assert.True(held.Tilt < 1e-9, $"{held.Tilt} rad");
            Assert.InRange(held.Force, 5.39, 5.40);
            Assert.True(held.Speed < 1e-3, $"{held.Speed} m/s");
            Assert.True(solved.Tilt < 1e-6, $"as a joint it gave {solved.Tilt} rad");
            Assert.InRange(solved.Force, 5.39, 5.40);
        }

        /// <summary>A door hinged to the fixed lid swings as a pendulum on a part that stands still, and the lid does not move with it.</summary>
        [Fact]
        public void WhatIsHingedToAFixedPartSwingsOnAPartThatStandsStill()
        {
            var (scene, _, lid, _) = Lidded(true);
            var door = scene.AddBody(SceneBody.Box("door", new Vec3(0.004, 0.06, 0.08), 0.02, new Vec3(0.18, 0, 0.48)));
            scene.NoCollide.Add((lid, door));
            var hinge = scene.AddJoint(JointKind.Hinge, lid, door, new Vec3(0.18, 0, 0.52), Vec3.UnitY, "hinge");
            door.AngularVelocity = new Vec3(0, 2, 0);
            door.Velocity = new Vec3(0, 2, 0).Cross(door.Position - new Vec3(0.18, 0, 0.52));
            var at = lid.Position;
            double swing = 0;
            for (int i = 0; i < 1000; i++)
            {
                scene.Step(1e-3);
                swing = Math.Max(swing, Math.Abs(hinge.Angle));
            }

            _out.WriteLine($"door swung {swing * 180 / Math.PI:F1}°, lid moved {(lid.Position - at).Length * 1e9:F3} nm");
            Assert.True(swing > 0.05, $"{swing} rad");
            Assert.True((lid.Position - at).Length < 1e-12, "the lid stands");
        }

        /// <summary>The screws taken out, the lid falls; put in again where it then is, it stands there.</summary>
        [Fact]
        public void AWeldTakenOutFreesThePartAndPutInAgainHoldsItWhereItIs()
        {
            var (scene, _, lid, weld) = Lidded(true);
            Load(scene, lid, 0, 0.1);
            double z0 = lid.Position.Z;
            weld.Enabled = false;
            Load(scene, lid, 0, 0.1);
            double fell = z0 - lid.Position.Z;
            weld.Enabled = true;
            scene.Step(1e-3);
            double z1 = lid.Position.Z;
            Load(scene, lid, 0, 0.1);
            _out.WriteLine($"fell {fell * 1000:F2} mm in 0.1 s (free fall 49.05); held again it moved {(z1 - lid.Position.Z) * 1e6:F3} µm, speed {lid.Velocity.Length:E1} m/s");
            Assert.InRange(fell, 0.045, 0.052);
            Assert.True(lid.Velocity.Length < 1e-9, "it stands again");
        }

        /// <summary>
        /// A drive on a part of 20 g fixed to what cannot move, holding 170 g with 10 N on it. On a soft joint the light part between
        /// the two sent the scene off to no number within a few hundred steps; it stands with what it is fixed to, as it is unless asked otherwise.
        /// </summary>
        [Fact]
        public void ADriveOnALightPartFixedToWhatStandsHoldsItsLoad()
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero };
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(-0.025, 0, 0)));
            block.IsStatic = true;
            var root = s.AddBody(SceneBody.Box("root", new Vec3(0.02, 0.01, 0.012), 0.02, new Vec3(0.01, 0, 0)));
            var tip = s.AddBody(SceneBody.Box("tip", new Vec3(0.18, 0.01, 0.012), 0.17, new Vec3(0.11, 0, 0)));
            foreach (var b in new[] { root, tip }) b.Collides = false;
            var weld = s.AddJoint(JointKind.Fixed, block, root, Vec3.Zero, Vec3.UnitY, "J1");
            weld.Weld = true;
            var hinge = s.AddJoint(JointKind.Hinge, root, tip, new Vec3(0.02, 0, 0), Vec3.UnitY, "drive");
            hinge.Drive = JointDrive.Position;
            hinge.Stiffness = 5000;
            hinge.Damping = 50;
            for (int i = 0; i < 400; i++)
            {
                tip.Force = new Vec3(0, 0, -10);
                s.Step(1e-3);
            }

            _out.WriteLine($"weld {weld.ReactionForce.Z:F4} N, {weld.ReactionTorque.Y:F4} N·m; the drive's part at {tip.Position.Z * 1e6:F1} µm");
            Assert.Equal(10, weld.ReactionForce.Z, 3);
            Assert.Equal(10 * 0.11, Math.Abs(weld.ReactionTorque.Y), 3);
            Assert.InRange(-tip.Position.Z, 0, 2 * 0.09 * 10 * 0.09 / 5000);   // the drive's spring gives M/k over its arm
        }

        /// <summary>A clamped steel bar bends at its root under a load at its tip: what holds the bent bar carries the load and its moment, as before it bent.</summary>
        [Fact]
        public void WhatHoldsABentBarCarriesItsLoad()
        {
            const double l = 0.2, b = 0.01, h = 0.012;
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", l, b, h, new WorldPose { X = l / 2, Z = 1 - h / 2 }, "ÇELİK");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            double force = 1.65 * StructuralMaterial.For("ÇELİK").Yield * b * h * h / 6 / l;
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -force, Start = 0, Duration = 2, Rise = 0.8, At = new[] { l / 2, 0, h } } };
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            while (p.Scene.Time < 1.2) p.Advance(p.Step, null);

            var bend = Assert.Single(p.Bends);
            var held = p.Scene.Joints.Single(j => j.Kind == JointKind.Fixed && (ReferenceEquals(j.ChildBody, bend.Near) || ReferenceEquals(j.ParentBody, bend.Near)) && (j.ParentBody is not { IsStatic: false } || j.ChildBody.IsStatic));
            double arm = l * Math.Cos(Math.Abs(bend.Angle));
            _out.WriteLine($"bent {bend.Angle * 180 / Math.PI:F1}°: {held.ReactionForce.Z:F1} N of {force:F1}, {held.ReactionTorque.Y:F1} N·m of {force * arm:F1}");
            Assert.InRange(Math.Abs(held.ReactionForce.Z) / force, 0.999, 1.001);
            Assert.InRange(Math.Abs(held.ReactionTorque.Y) / (force * arm), 0.97, 1.03);
        }
    }
}
