using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [degen-yay] What stands on several supports, each of them a last bit above the floor or into it. A contact gives as a spring from where it touches, so
    /// what each support bears is for the weight above it to say, not for the last bit of where it was put.
    /// </summary>
    public class RestingSupportsTests
    {
        private readonly ITestOutputHelper _out;

        public RestingSupportsTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A 1 kg plate on four balls of 6 g, on hinges or welded to it, each ball a last bit up or down, and one laid on four posts as uneven. All sixteen ways bear
        /// the same from the first millisecond on, the balls a quarter each. In six of the sixteen two balls across from each other bore it all and the others
        /// nothing, and the plate's posts bore up to a tenth of a quarter more or less in one way than in the next.
        /// </summary>
        [Theory]
        [InlineData("welded", 0.002)]
        [InlineData("hinged", 0.002)]
        [InlineData("laid", 0.15)]   // (point by point, a face at a time, its loads are 13 % off at first, the same way every time)
        public void WhatStandsBearsTheSameWhicheverSideOfNoughtItStarts(string kind, double even)
        {
            const double r = 0.01, plate = 1.0, leg = 0.006;
            double quarter = (plate / 4 + (kind == "laid" ? 0 : leg)) * 9.80665, uneven = 0, apart = 0, least = double.MaxValue, most = 0;
            var first = new List<double>();
            for (int way = 0; way < 16; way++)
            {
                var s = new PhysicsScene { AirDensity = 0 };
                var top = s.AddBody(SceneBody.Box("plate", new Vec3(0.2, 0.2, 0.01), plate, new Vec3(0, 0, 0.03), "steel"));
                var legs = new SceneBody[4];
                for (int k = 0; k < 4; k++)
                {
                    bool up = (way >> k & 1) == 1;
                    double x = k % 2 == 0 ? 0.08 : -0.08, y = k < 2 ? 0.06 : -0.06, z = kind == "laid" ? 0.02 : r;
                    var at = new Vec3(x, y, up ? Math.BitIncrement(z) : Math.BitDecrement(z));
                    if (kind == "laid") legs[k] = s.AddBody(SceneBody.StaticBox("post " + k, new Vec3(0.01, 0.01, 0.01), at, Quat.Identity, "steel"));
                    else
                    {
                        legs[k] = s.AddBody(SceneBody.Sphere("ball " + k, r, leg, at, "steel"));
                        s.AddJoint(kind == "hinged" ? JointKind.Hinge : JointKind.Fixed, top, legs[k], at, Vec3.UnitY, "J" + k);
                    }
                }

                double off = 0, differs = 0, last = 0;
                for (int i = 0; i < 100; i++)
                {
                    s.Step(1e-3);
                    last = 0;
                    var touches = new List<ContactSample>();
                    s.CopyContacts(touches);
                    for (int k = 0; k < 4; k++)
                    {
                        double bears = touches.Where(c => c.A == legs[k] || c.B == legs[k]).Sum(c => c.NormalForce) / quarter;
                        if (way == 0) first.Add(bears);
                        off = Math.Max(off, Math.Abs(bears - 1));
                        last = Math.Max(last, Math.Abs(bears - 1));
                        differs = Math.Max(differs, Math.Abs(bears - first[4 * i + k]));
                    }
                }

                Assert.True(last < 0.002, $"{last:P2} off a quarter after 0.1 s");   // [levha-yuk] (laid on its posts it stayed 5 % off for good)
                double sunk = 0.03 - top.Position.Z;
                (uneven, apart, least, most) = (Math.Max(uneven, off), Math.Max(apart, differs), Math.Min(least, sunk), Math.Max(most, sunk));
                _out.WriteLine($"{kind}, {Convert.ToString(way, 2).PadLeft(4, '0')} up: {off:P2} off a quarter at most, {differs:P2} from the first way; {sunk * 1e6:F3} um in after 0.1 s");
            }

            Assert.True(apart < 0.01, $"one way bears {apart:P2} of a quarter more than another");
            Assert.True(uneven < even, $"{uneven:P2} off a quarter");
            Assert.True(most - least < 0.002 * most, $"{least * 1e6:F3} to {most * 1e6:F3} um in");
        }

        /// <summary>
        /// [cift-sirasi] Five boxes on each other, alike and straight above each other, come to stand and stay so. Which of two was the first of their pair was by whose
        /// box starts first along x, the last bit's to say here; whenever that turned, what their contact had pushed was not found again, it was solved from
        /// nothing, and the stack gave a start of 0.25 mm/s, by itself, for as long as it stood.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void AStackThatStandsDoesNotStart(int way)
        {
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false };
            var parts = new List<SceneBody>();
            for (int i = 0; i < 5; i++)
            {
                // (listed from below, from above, and with the odd ones first)
                int k = way == 0 ? i : way == 1 ? 4 - i : way == 2 ? (i < 2 ? 2 * i + 1 : 2 * (i - 2)) : i;
                parts.Add(s.AddBody(SceneBody.Box("box " + k, new Vec3(0.05, 0.05, 0.05), 0.5, new Vec3(way == 3 ? 0.013 : 0, 0, 0.025 + 0.05 * k), "steel")));
            }

            double most = 0;
            for (int i = 0; i < 3000; i++)
            {
                s.Step(1e-3);
                double speed = parts.Max(p => p.Velocity.Length);
                if (i < 400) continue;
                most = Math.Max(most, speed);
            }

            _out.WriteLine($"way {way}: {most * 1e6:F3} um/s at most in 2.6 s of standing");
            Assert.True(most < 5e-6, $"{most * 1e6:F1} um/s");
        }
    }
}
