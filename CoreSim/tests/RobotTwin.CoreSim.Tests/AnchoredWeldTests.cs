using System;
using RobotTwin.CoreSim.Mechanics;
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
        /// A block of half a kilogram set down near the lid's free edge: on a soft joint to the fixed box the lid gave under it
        /// (milliradians); fixed, it stands, the block rests on it, and the weld carries both weights.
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
            var soft = Under(false);
            _out.WriteLine($"fixed: tilt {held.Tilt * 1e3:F6} mrad, sink {held.Sink * 1e6:F4} µm, weld {held.Force:F3} N, block at {held.Speed:E1} m/s; "
                           + $"on a soft joint: tilt {soft.Tilt * 1e3:F4} mrad, sink {soft.Sink * 1e6:F2} µm, weld {soft.Force:F3} N");
            Assert.True(held.Tilt < 1e-9, $"{held.Tilt} rad");
            Assert.InRange(held.Force, 5.39, 5.40);
            Assert.True(held.Speed < 1e-3, $"{held.Speed} m/s");
            Assert.True(soft.Tilt > 1e-5, $"on a soft joint it gave {soft.Tilt} rad");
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
    }
}
