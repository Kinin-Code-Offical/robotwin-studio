using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [koni-kesin] The two friction rows of a contact are solved together: either the push holds the contact still and is no more than the cone lets it be,
    /// or it is at the cone's edge and straight against the slip it leaves (the most dissipation there is). A thousand random contacts, among them ones that
    /// give a million times as easily one way as the other, as a wheel's rolling resistance does: turning it takes little, tilting it a car.
    /// </summary>
    public class SlidingConeTests
    {
        private readonly ITestOutputHelper _out;

        public SlidingConeTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void APushIsAtTheConesEdgeAgainstTheSlipOrHolds()
        {
            var rnd = new Random(139);
            double far = 0, askew = 0, still = 0;
            int held = 0, slid = 0;
            for (int trial = 0; trial < 1000; trial++)
            {
                double Any(double from, double to) => Math.Exp(Math.Log(from) + rnd.NextDouble() * Math.Log(to / from));
                double k1 = Any(1e-2, 1e4), k2 = Any(1e-2, 1e4), cross = (2 * rnd.NextDouble() - 1) * 0.999 * Math.Sqrt(k1 * k2), most = Any(1e-6, 1);
                double had1 = (2 * rnd.NextDouble() - 1) * most, had2 = (2 * rnd.NextDouble() - 1) * most, size = Any(1e-5, 10);
                double v1 = (2 * rnd.NextDouble() - 1) * size, v2 = (2 * rnd.NextDouble() - 1) * size;
                var (l1, l2) = PhysicsScene.InCone(k1, cross, k2, had1, had2, v1, v2, most);
                double p = Math.Sqrt(l1 * l1 + l2 * l2);
                double u1 = v1 + k1 * (l1 - had1) + cross * (l2 - had2), u2 = v2 + cross * (l1 - had1) + k2 * (l2 - had2);   // the slip it leaves
                double u = Math.Sqrt(u1 * u1 + u2 * u2), scale = Math.Abs(v1) + Math.Abs(v2) + (k1 + k2) * most;
                far = Math.Max(far, p / most - 1);
                if (p < most * (1 - 1e-9))
                {
                    held++;
                    still = Math.Max(still, u / scale);
                }
                else if (u > 1e-9 * scale)
                {
                    slid++;
                    askew = Math.Max(askew, 1 + (l1 * u1 + l2 * u2) / (p * u));
                }
            }

            _out.WriteLine($"{held} held, {slid} slid; past the edge by {far:E1} at most, askew to the slip by {askew:E1} (1 − cos), slip of what holds {still:E1} of its scale");
            Assert.True(held > 50 && slid > 50);
            Assert.True(far < 1e-12 && still < 1e-9 && askew < 1e-9);
        }

        [Fact]
        public void WhatCannotHoldOrMoveTakesNoPush()
        {
            Assert.Equal((0.0, 0.0), PhysicsScene.InCone(1, 0, 1, 0.1, 0, 1, 1, 0));
            Assert.Equal((0.0, 0.0), PhysicsScene.InCone(double.PositiveInfinity, 0, 1, 0, 0, 1, 1, 1));
        }
    }
}
