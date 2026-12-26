using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// What goes on hundreds of metres away changes nothing here, not in the last bit. Islands that cannot meet take substeps of their own (Mechanics/PhysicsScene.MultiRate.cs), and while
    /// one goes the others wait: what they push with, rub with and go by is theirs still when their turn comes. A ball falling half a kilometre off used to change half of the machines here:
    /// a wire over a wheel had no pull to begin its substep with, a gear's teeth rubbed ten times too little after a blow, a chain of joints had forgotten how its last pass went.
    /// </summary>
    public class OthersFarAwayTests
    {
        private readonly ITestOutputHelper _output;

        public OthersFarAwayTests(ITestOutputHelper output) => _output = output;

        [Theory]
        [InlineData(1, false)]
        [InlineData(3, false)]
        [InlineData(4, true)]
        [InlineData(8, false)]
        [InlineData(14, true)]
        [InlineData(22, false)]
        [InlineData(24, true)]
        [InlineData(26, false)]
        public void AMachineDoesNotKnowOfWhatIsFarAway(int seed, bool spins) => GoesAsAlone(seed, seed + 1, spins, 200);

        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(25, false)]
        [InlineData(45, true)]
        [InlineData(65, false)]
        [InlineData(85, true)]
        public void NoMachineKnowsOfWhatIsFarAway(int from, bool spins) => GoesAsAlone(from, from + 20, spins, 300);

        /// <summary>
        /// Nor of what breaks there: a blow that breaks a part comes again in its own step, and those that stood aside meanwhile start their next one from what their contacts pushed. All but the
        /// finest rate's had forgotten it: a pile stood on nothing at the start of the step after.
        /// </summary>
        [Fact]
        public void APileDoesNotKnowOfAStepLivedAgainFarAway()
        {
            PhysicsScene Scene(out SceneBody ball)
            {
                var s = StepLivedAgainTests.Machine(14);   // (it goes at a substep far shorter than the pile's)
                s.MultiRate = true;
                var floor = s.AddBody(SceneBody.Box("floor", new Vec3(1, 1, 0.1), 1, new Vec3(300, 0, -0.05), "steel"));
                floor.IsStatic = true;
                for (int i = 0; i < 5; i++) s.AddBody(SceneBody.Box($"box {i}", new Vec3(0.1, 0.1, 0.05), 1, new Vec3(300, 0, 0.025 + 0.05 * i), "steel"));
                ball = s.AddBody(SceneBody.Sphere("ball", 0.05, 1, new Vec3(500, 500, 500), "steel"));
                return s;
            }

            PhysicsScene once = Scene(out _), again = Scene(out var falls);
            int apart = 0;
            for (int i = 0; i < 100; i++)
            {
                once.Step(1e-3);
                again.Step(1e-3);
                if (again.MultiRateGroups.Count > 1) apart++;
                again.StepAgain(again.TakeBack(new[] { falls }, System.Array.Empty<ContactSample>()));
                foreach (var (a, b) in once.Bodies.Zip(again.Bodies))
                    Assert.True(a.Position.Equals(b.Position) && a.Velocity.Equals(b.Velocity) && a.AngularVelocity.Equals(b.AngularVelocity), $"{a.Id} goes otherwise from step {i}, by {(a.Velocity - b.Velocity).Length:G3} m/s");
            }

            _output.WriteLine($"{apart} of 100 steps at rates apart");
            Assert.InRange(apart, 50, 100);
        }

        /// <summary>What a step taken back reaches goes through gears as well, though nothing else joins the two.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AWheelComesAgainWithTheOneItIsGearedTo(bool onItsPost)
        {
            var s = new PhysicsScene { AirDensity = 0, KeepStepContacts = true, MultiRate = true };
            SceneJoint Wheel(string id, double x)
            {
                var wheel = SceneBody.Cylinder(id, 0.05, 0.01, 0.1, new Vec3(x, 0, 1), "steel");
                var post = SceneBody.Box(id + " post", new Vec3(0.02, 0.02, 0.02), 1, new Vec3(x, 0, 1.1), "steel");
                post.IsStatic = true;
                s.AddBody(wheel);
                s.AddBody(post);
                bool turned = onItsPost && id == "b";   // (its post is the joint's child: the wheel is what moves all the same)
                return s.AddJoint(JointKind.Hinge, turned ? post : wheel, turned ? wheel : post, new Vec3(x, 0, 1), Vec3.UnitZ, id + " pin");
            }

            SceneJoint a = Wheel("a", 0), b = Wheel("b", 0.5);
            s.AddCoupling(a, b, 2);
            s.Bodies[0].AngularVelocity = new Vec3(0, 0, 20);
            for (int i = 0; i < 20; i++) s.Step(1e-3);
            Vec3 a0 = s.Bodies[0].AngularVelocity, b0 = s.Bodies[2].AngularVelocity;
            var again = s.TakeBack(new[] { s.Bodies[0] }, System.Array.Empty<ContactSample>());
            Assert.Equal(new[] { "a", "b" }, again.Select(x => x.Id).OrderBy(x => x));
            s.StepAgain(again);
            Assert.Equal(a0, s.Bodies[0].AngularVelocity);
            Assert.Equal(b0, s.Bodies[2].AngularVelocity);
        }

        private void GoesAsAlone(int from, int to, bool spins, int steps)
        {
            int apart = 0;
            for (int seed = from; seed < to; seed++)
            {
                PhysicsScene alone = StepLivedAgainTests.Machine(seed), other = StepLivedAgainTests.Machine(seed);
                alone.MultiRate = other.MultiRate = true;
                int parts = alone.Bodies.Count;
                other.AddBody(SceneBody.Sphere("far ball", 0.05, 1, new Vec3(500, 500, 500), "steel"));
                if (spins)   // and an arm that turns fast enough for a substep of its own
                {
                    var post = other.AddBody(SceneBody.Box("far post", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(-500, 500, 500), "steel"));
                    var arm = other.AddBody(SceneBody.Box("far arm", new Vec3(0.1, 0.01, 0.01), 0.05, new Vec3(-499.95, 500, 500.05), "steel"));
                    arm.AngularVelocity = new Vec3(0, 0, 400);
                    other.AddJoint(JointKind.Hinge, arm, post, new Vec3(-500, 500, 500.05), Vec3.UnitZ, "far hinge");
                }

                bool rates = false;
                for (int i = 0; i < steps; i++)
                {
                    alone.Step(1e-3);
                    other.Step(1e-3);
                    rates |= other.MultiRateGroups.Count > 1;
                    for (int k = 0; k < parts; k++)
                    {
                        SceneBody a = alone.Bodies[k], b = other.Bodies[k];
                        Assert.True(a.Position.Equals(b.Position) && a.Orientation.Equals(b.Orientation) && a.Velocity.Equals(b.Velocity) && a.AngularVelocity.Equals(b.AngularVelocity),
                            $"machine {seed}: {a.Id} goes otherwise from step {i}, by {(a.Velocity - b.Velocity).Length:G3} m/s, at {string.Join(" ", other.MultiRateGroups.Select(g => $"{g.Key}x:{g.Value}"))}");
                    }
                }

                if (rates) apart++;
            }

            _output.WriteLine($"{to - from} machines, {apart} at rates of their own beside what is far away: all as they go alone, to the bit");
            Assert.True(apart > 0, "none went at a rate of its own: nothing was asked");
        }
    }
}
