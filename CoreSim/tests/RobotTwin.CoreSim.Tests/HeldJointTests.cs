using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tutulan-eklem] A door shut against its stop and held by its drive rides with the cart it hangs on as one rigid body; pushed
    /// shut harder it stays so, pulled open past its drive's torque it is let go and swings open as a door would.
    /// </summary>
    public class HeldJointTests
    {
        private readonly ITestOutputHelper _out;

        public HeldJointTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneBody Cart, SceneBody Door, SceneJoint Hinge) Cart()
        {
            var scene = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var cart = SceneBody.Box("cart", new Vec3(0.3, 0.2, 0.05), 1, new Vec3(0, 0, 0.5));
            var door = SceneBody.Box("door", new Vec3(0.004, 0.15, 0.08), 0.05, new Vec3(0.155, 0.075, 0.5));
            scene.AddBody(cart);
            scene.AddBody(door);
            scene.NoCollide.Add((cart, door));
            var hinge = scene.AddJoint(JointKind.Hinge, cart, door, new Vec3(0.155, 0, 0.5), Vec3.UnitZ, "door");
            hinge.Lower = -1.5;   // it opens outward, the other way it is shut against its stop
            hinge.Upper = 0;
            hinge.Drive = JointDrive.Velocity;   // a drive holding it where it is
            hinge.TargetSpeed = 0;
            hinge.MaxTorque = 0.01;
            return (scene, cart, door, hinge);
        }

        private static void Run(PhysicsScene scene, SceneBody door, Vec3 push, double seconds)
        {
            for (int i = 0; i < (int)Math.Round(seconds / 1e-3); i++)
            {
                if (push.LengthSquared > 0) door.AddForceAtPoint(push, door.Position + door.Orientation.Rotate(new Vec3(0, 0.075, 0)));   // at its free edge
                scene.Step(1e-3);
            }
        }

        [Fact]
        public void AShutDoorRidesWithItsCartAndIsLetGoWhenPulledPastItsDrive()
        {
            var (scene, cart, door, hinge) = Cart();
            Run(scene, door, Vec3.Zero, 0.2);
            Assert.True(hinge.Held, "standing still against its stop, held");
            cart.Velocity = new Vec3(0.3, 0.2, 0);   // the cart carries it off, turning
            cart.AngularVelocity = new Vec3(0, 0, 0.5);
            Run(scene, door, Vec3.Zero, 0.2);
            Assert.True(hinge.Held);
            Assert.InRange(hinge.Angle, -1e-6, 1e-6);
            Run(scene, door, new Vec3(-0.5, 0, 0), 0.1);   // pushed shut: 0.075 N·m into its stop
            Assert.True(hinge.Held, "pushed against its stop, still held");
            Run(scene, door, new Vec3(0.5, 0, 0), 0.1);   // pulled open: 0.075 N·m against a drive of 0.01
            _out.WriteLine($"pulled open: {hinge.Angle * 180 / Math.PI:F1}°, held {hinge.Held}");
            Assert.False(hinge.Held);
            Assert.True(hinge.Angle < -0.1, $"{hinge.Angle} rad");
        }

        [Fact]
        public void AHeldDoorTurnsWithItsCartAsTheSolvedOneDoes()
        {
            // the same cart turned and pulled with the door held and with every joint solved each substep: the same path
            Vec3 Path(bool hold)
            {
                var (scene, cart, door, _) = Cart();
                scene.HoldJoints = hold;
                for (int i = 0; i < 400; i++)
                {
                    cart.AddForce(new Vec3(0.5, 0.2, 0));
                    cart.AddTorque(new Vec3(0, 0, 0.002));
                    scene.Step(1e-3);
                }

                return door.Position;
            }

            var held = Path(true);
            var solved = Path(false);
            _out.WriteLine($"held {held.X:F6} {held.Y:F6}, solved {solved.X:F6} {solved.Y:F6}");
            Assert.True((held - solved).Length < 1e-4, $"{(held - solved).Length * 1000:F3} mm apart");
        }

        /// <summary>
        /// [kablo-tasima] A wire lying a millimetre from a shut door inside a moving cart is carried with the cart while the door is held:
        /// the door moves with the cart as one body. Solved on its hinge every substep, the door counts as another part beside the
        /// wire, and the wire is stepped. [tel-neden] Stepped, the wire says why and names the door: how far its face is from the
        /// wire's line, and where along the wire.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AWireBesideAHeldDoorIsCarriedWithItsCart(bool hold)
        {
            var (scene, cart, door, _) = Cart();
            scene.HoldJoints = hold;
            var rope = new CableRope("w", new RopeEnd { Body = cart, Local = new Vec3(0.1518, -0.06, 0.03) }, new RopeEnd { Body = cart, Local = new Vec3(0.1518, 0.06, 0.03) }, 0.125, 26)
            {
                InternalTo = new HashSet<SceneBody> { cart },
            };
            cart.Velocity = new Vec3(0.2, 0, 0);
            for (int i = 0; i < 800; i++)
            {
                rope.Step(scene, 1e-3, true);
                scene.Step(1e-3);
            }

            Assert.Equal(hold, rope.CarriedNow);
            var (gap, along) = rope.SteppedGap;
            _out.WriteLine($"door {(hold ? "held" : "on its hinge")}: stepped because \"{rope.SteppedBecause}\", by {rope.SteppedBy?.Id ?? "nothing"}, {gap * 1000:F2} mm at {along:F2} of its length");
            if (hold)
            {
                Assert.Equal(string.Empty, rope.SteppedBecause);
                Assert.Null(rope.SteppedBy);
                return;
            }

            Assert.Equal("part-near", rope.SteppedBecause);
            Assert.Same(door, rope.SteppedBy);
            Assert.InRange(gap, 0.0008, 0.0016);   // the door's face 1.2 mm from the wire's line
            Assert.InRange(along, 0.0, 1.0);
        }
    }
}
