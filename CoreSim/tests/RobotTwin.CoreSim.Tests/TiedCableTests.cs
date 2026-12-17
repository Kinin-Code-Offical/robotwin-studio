using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bagli-tasima] A wire held along its way with cable ties rides with the rigid body it lies in whatever the body does: it is
    /// carried without waiting to lie still, through accelerations that let a loose wire swing, and is let move only when
    /// something that is not its body reaches it.
    /// </summary>
    public class TiedCableTests
    {
        private readonly ITestOutputHelper _out;

        public TiedCableTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneBody Cart, CableRope Rope) Rig(bool tied)
        {
            var scene = new PhysicsScene { AirDensity = 0 };
            var cart = scene.AddBody(SceneBody.Box("cart", new Vec3(0.4, 0.2, 0.06), 0.5, new Vec3(0, 0, 0.03)));
            var rope = new CableRope("w", new RopeEnd { Body = cart, Local = new Vec3(0.15, -0.06, 0.03) }, new RopeEnd { Body = cart, Local = new Vec3(0.15, 0.06, 0.03) }, 0.125, 26)
            {
                InternalTo = new HashSet<SceneBody> { cart },
                HeldAlong = tied,
            };
            return (scene, cart, rope);
        }

        private static void Step(PhysicsScene scene, CableRope rope)
        {
            rope.Step(scene, 1e-3, true);
            scene.Step(1e-3);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATiedWireRidesThroughAPushThatLetsALooseOneSwing(bool tied)
        {
            var (scene, cart, rope) = Rig(tied);
            int carriedAfter = -1;
            for (int i = 0; i < 600; i++)
            {
                Step(scene, rope);
                if (carriedAfter < 0 && rope.CarriedNow) carriedAfter = i + 1;
            }

            Assert.True(rope.CarriedNow, "at rest on its cart it is carried");
            int stepped = 0;
            for (int i = 0; i < 400; i++)
            {
                cart.AddForce(new Vec3(4.5, 0, 0));   // against the floor's friction: about 4 m/s², 0.4 g
                Step(scene, rope);
                if (!rope.CarriedNow) stepped++;
            }

            _out.WriteLine($"{(tied ? "tied" : "loose")}: carried from step {carriedAfter}; pushed to {cart.Velocity.X:F2} m/s in 0.4 s, stepped in {stepped} of the 400 steps");
            Assert.True(cart.Velocity.X > 0.8, $"the cart is pushed: {cart.Velocity.X:F2} m/s");
            if (tied)
            {
                Assert.True(carriedAfter <= 2, $"a tied wire is not waited for: carried from step {carriedAfter}");
                Assert.Equal(0, stepped);
            }
            else
            {
                Assert.True(carriedAfter >= 200, $"a loose wire lies still for 0.2 s first: carried from step {carriedAfter}");
                Assert.True(stepped > 0, "the push lets a loose wire swing");
            }
        }

        [Fact]
        public void ATiedWireIsLetMoveWhenSomethingElseReachesIt()
        {
            var (scene, cart, rope) = Rig(true);
            // a small block resting on the cart 15 mm beside the wire: not the wire's body, and not touching it
            var block = scene.AddBody(SceneBody.Box("block", new Vec3(0.01, 0.01, 0.01), 0.002, new Vec3(0.17, 0, 0.065)));
            for (int i = 0; i < 300; i++) Step(scene, rope);
            bool beside = rope.CarriedNow;
            var mid = rope.Points[rope.Points.Count / 2];
            block.Position = mid;   // put onto the wire (its arch stands over the cart, as it was laid)
            block.Velocity = Vec3.Zero;
            for (int i = 0; i < 50; i++) Step(scene, rope);
            // a wire that is only carried pushes nothing: the block would fall straight through it. Let move, it pushes the block off
            // (and, nothing at it any more, is carried again at once)
            double aside = Math.Sqrt((block.Position.X - mid.X) * (block.Position.X - mid.X) + (block.Position.Y - mid.Y) * (block.Position.Y - mid.Y));
            _out.WriteLine($"with a block 15 mm beside it carried: {beside}; the block put on it is pushed {aside * 1000:F2} mm aside in 50 ms; carried again: {rope.CarriedNow}");
            Assert.True(beside, "a part beside it that does not reach it leaves it carried");
            Assert.True(aside > 0.002, $"a part put onto it is met by the wire: pushed {aside * 1000:F2} mm aside");
        }
    }
}
