using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yer-etkisi] The ground under a rotor's wake makes it lift more: a quarter more right on it, a twentieth a diameter
    /// up. It is the wake that does it: a propeller turned level near the ground (an aeroplane's, a boat's, a fan's on a
    /// bench) and one that blows upwards push as they do in the open; one tilted meets the ground as far off as it lies down
    /// its wake. What the propeller is said to push is what it pushes.
    /// </summary>
    public class GroundEffectTests
    {
        private const double D = 0.2, M = 0.2, Free = 1.0;

        /// <summary>The push along its axis (N) of a propeller of 1 N in the open, and what it says it pushes.</summary>
        private static (double Pushed, double Told) Push(double tiltDeg, double height, double spin = 1000)
        {
            double a = tiltDeg * Math.PI / 180;
            var axis = new Vec3(Math.Sin(a), 0, Math.Cos(a));
            var s = new PhysicsScene();
            var b = s.AddBody(SceneBody.Sphere("hub", 0.01, M, new Vec3(0, 0, height), "steel"));
            var p = new Propeller { Body = b, Axis = axis, Diameter = D, ThrustCoefficient = 1e-6, TorqueCoefficient = 0, AngularVelocity = spin };
            s.Propellers.Add(p);
            const double h = 1e-4;
            var before = b.Velocity;
            s.Step(h);
            return (((b.Velocity - before) * (M / h) - s.Gravity * M).Dot(axis), p.Thrust * p.GroundGain);
        }

        [Theory]
        [InlineData(0, 0.02, 1.2116)]    // 1 + ¼·e^(−h/0.6D)
        [InlineData(0, 0.2, 1.0472)]
        [InlineData(0, 2.0, 1.0)]
        [InlineData(60, 0.05, 1.1086)]   // twice as far down its wake
        [InlineData(90, 0.02, 1.0)]      // it blows along the ground
        [InlineData(90, 0.05, 1.0)]
        [InlineData(180, 0.02, 1.0)]     // it blows away from it
        [InlineData(120, 0.05, 1.0)]
        public void TheGroundHelpsAsFarAsTheWakeMeetsIt(double tiltDeg, double height, double gain)
        {
            var (pushed, told) = Push(tiltDeg, height);
            Assert.InRange(pushed, (gain - 0.001) * Free, (gain + 0.001) * Free);
            Assert.InRange(told, pushed - 1e-4, pushed + 1e-4);
        }

        [Fact]
        public void TurnedBackwardsItBlowsTheOtherWay()
        {
            var (up, _) = Push(0, 0.02, -1000);      // it pushes down and blows up
            var (down, told) = Push(180, 0.02, -1000);   // turned over, it lifts
            Assert.InRange(up, -1.001, -0.999);
            Assert.InRange(down, -1.2126, -1.2106);
            Assert.InRange(told, down - 1e-4, down + 1e-4);
        }
    }
}
