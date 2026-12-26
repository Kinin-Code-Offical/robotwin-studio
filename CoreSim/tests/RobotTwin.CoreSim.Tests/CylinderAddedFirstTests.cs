using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [silindir-sirasi] A cylinder's tread, its rim and what holds it from turning on the spot are the cylinder's, whichever of the two bodies the scene was given first.
    /// They were taken from the first: a wheel on a loose plate went 6 mm aside when the wheel had been added first and 41 mm when the plate had, and a roller turning on the
    /// plate stopped in 40 ms or never. On a floor that stands still the two orders were always one, as the moving one is put first there.
    /// </summary>
    public class CylinderAddedFirstTests
    {
        private readonly ITestOutputHelper _out;

        public CylinderAddedFirstTests(ITestOutputHelper output) => _out = output;

        private static SceneBody Coin()
        {
            const double Tilt = 0.3, R = 0.0125, Half = 0.001;
            var coin = SceneBody.Cylinder("coin", R, 2 * Half, 0.008, new Vec3(0, 0, 0.05 + R * Math.Sin(Tilt) + Half * Math.Cos(Tilt)), "steel");
            coin.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Tilt);
            coin.AngularVelocity = coin.Orientation.Rotate(Vec3.UnitY) * -(Math.Sqrt(4 * 9.81 / (R * Math.Sin(Tilt))) * Math.Sin(Tilt));
            return coin;
        }

        private static SceneBody Wheel()
        {
            var wheel = SceneBody.Cylinder("wheel", 0.03, 0.01, 0.05, new Vec3(0, 0, 0.08), "rubber");
            wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2 + 0.05);
            wheel.Velocity = new Vec3(0.5, 0, 0);
            wheel.AngularVelocity = new Vec3(0, 0.5 / 0.03, 0);
            return wheel;
        }

        private static SceneBody Can()
        {
            const double Tilt = 0.5;
            var can = SceneBody.Cylinder("can", 0.03, 0.12, 0.3, new Vec3(0, 0, 0.05 + 0.06 * Math.Cos(Tilt) + 0.03 * Math.Sin(Tilt)), "steel");
            can.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Tilt);
            return can;
        }

        private static SceneBody Roller()
        {
            var roller = SceneBody.Cylinder("roller", 0.02, 0.1, 0.2, new Vec3(0, 0, 0.07), "steel");
            roller.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            roller.Velocity = new Vec3(0.3, 0, 0);
            roller.AngularVelocity = new Vec3(0, 15, 3);
            return roller;
        }

        [Theory]
        [InlineData("coin", 300, 0.05, 1.0)]
        [InlineData("wheel", 600, 0.3, 0.1)]
        [InlineData("can", 150, 0.02, 0.02)]
        [InlineData("roller", 500, 0.1, 0.05)]
        public void ACylinderOnALoosePlateGoesTheSameWhicheverCameFirst(string what, int steps, double millimetres, double turns)
        {
            (Vec3 At, Vec3 Turn) Run(bool plateFirst)
            {
                var s = new PhysicsScene { AirDensity = 0, MultiRate = true };
                var round = what switch { "coin" => Coin(), "wheel" => Wheel(), "can" => Can(), _ => Roller() };
                var plate = SceneBody.Box("plate", new Vec3(1, 1, 0.05), 50, new Vec3(0, 0, 0.025), "steel");
                if (plateFirst) s.AddBody(plate);
                s.AddBody(round);
                if (!plateFirst) s.AddBody(plate);
                for (int i = 0; i < steps; i++) s.Step(1e-3);
                return (round.Position, round.AngularVelocity);
            }

            var (at, turn) = Run(true);
            var (at2, turn2) = Run(false);
            _out.WriteLine($"{what}, the plate first: {at.X * 1000:F3} {at.Y * 1000:F3} {at.Z * 1000:F3} mm, turning at {turn.X:F3} {turn.Y:F3} {turn.Z:F3} rad/s");
            _out.WriteLine($"{what}, itself first:   {at2.X * 1000:F3} {at2.Y * 1000:F3} {at2.Z * 1000:F3} mm, turning at {turn2.X:F3} {turn2.Y:F3} {turn2.Z:F3} rad/s");
            Assert.True((at - at2).Length * 1000 < millimetres, $"{(at - at2).Length * 1000:F3} mm apart");
            Assert.True((turn - turn2).Length < turns, $"{(turn - turn2).Length:F3} rad/s apart");
        }

        /// <summary>A ball turning on the spot is held by its own spot, on a disc's end as on a block; on the disc it had nothing to hold it when the disc had been added first.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABallTurningOnTheSpotOnADiscSlowsAsOnABlock(bool under)
        {
            double Left(bool disc)
            {
                var s = new PhysicsScene { AirDensity = 0, MultiRate = true };
                var ball = SceneBody.Sphere("ball", 0.01, 0.033, new Vec3(0, 0, 0.03), "steel");
                ball.AngularVelocity = new Vec3(0, 0, 5);
                var stand = disc ? SceneBody.Cylinder("disc", 0.1, 0.02, 5, new Vec3(0, 0, 0.01), "steel") : SceneBody.Box("block", new Vec3(0.2, 0.2, 0.02), 5, new Vec3(0, 0, 0.01), "steel");
                if (under) s.AddBody(stand);
                s.AddBody(ball);
                if (!under) s.AddBody(stand);
                for (int i = 0; i < 300; i++) s.Step(1e-3);
                return ball.AngularVelocity.Z;
            }

            double onDisc = Left(true), onBlock = Left(false);
            _out.WriteLine($"from 5 rad/s, after 0.3 s: {onDisc:F4} on a disc, {onBlock:F4} on a block");
            Assert.True(onBlock < 4.9 && onBlock > 0.5, $"{onBlock:F3} rad/s on a block");
            Assert.Equal(onBlock, onDisc, 0.02);
        }

        /// <summary>Light bars sliding over a pulley that stands still rub with μ·N, at the step a world takes.</summary>
        [Fact]
        public void ABarSlidingOverAPulleyThatStandsStillRubsWithItsWholeLoad()
        {
            var s = new PhysicsScene { AirDensity = 0, MultiRate = true };
            var pulley = SceneBody.Cylinder("pulley", 0.02, 0.05, 1, new Vec3(0, 0, 0), "steel");
            pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            pulley.IsStatic = true;
            s.AddBody(pulley);
            var bar = s.AddBody(SceneBody.Box("bar", new Vec3(1, 0.02, 0.01), 0.2, new Vec3(0, 0, 0.025), "ice"));
            double mu = Materials.Pair("ice", "steel").KineticFriction;
            bar.Velocity = new Vec3(0.5, 0, 0);
            for (int i = 0; i < 40; i++) s.Step(1e-3);
            double slowed = 0.5 - bar.Velocity.X, due = mu * 9.81 * 0.04;
            _out.WriteLine($"in 40 ms it slowed by {slowed * 1000:F3} mm/s, {due * 1000:F3} due");
            Assert.InRange(slowed / due, 0.97, 1.03);
        }
    }
}
