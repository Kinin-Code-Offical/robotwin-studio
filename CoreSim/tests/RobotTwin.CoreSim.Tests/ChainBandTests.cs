using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [zincir-serit] A chain of joints is factored and solved in four lanes, and is asked only where it can matter whether one of its units
    /// repeats others: the lanes' sums are the plain ones, and what is not asked is what the question would have answered.
    /// </summary>
    public class ChainBandTests
    {
        private readonly ITestOutputHelper _out;

        public ChainBandTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheLanesSumWhatOneByOneSums()
        {
            var random = new Random(5);
            for (int n = 0; n <= 41; n++)
            {
                double[] row = Numbers(random, n + 3), a = Numbers(random, n + 3), b = Numbers(random, n + 3);
                double plain = 0, size = 1;
                for (int k = 0; k < n; k++)
                {
                    plain += row[k + 2] * a[k + 1];
                    size += Math.Abs(row[k + 2] * a[k + 1]);
                }

                double lanes = BandRows.Dot(ref row[2], ref a[1], n);
                Assert.InRange(lanes - plain, -1e-14 * size, 1e-14 * size);
                var both = BandRows.Dot(ref row[2], ref a[1], ref b[0], n);
                Assert.Equal(lanes, both.A);
                Assert.Equal(BandRows.Dot(ref row[2], ref b[0], n), both.B);

                var to = (double[])b.Clone();
                BandRows.Take(ref to[1], ref row[2], 0.37, n);
                for (int k = 0; k < to.Length; k++) Assert.Equal(k >= 1 && k < n + 1 ? b[k] - 0.37 * row[k + 1] : b[k], to[k]);
            }
        }

        private static double[] Numbers(Random random, int n)
        {
            var v = new double[n];
            for (int i = 0; i < n; i++) v[i] = (random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-3, 4));
            return v;
        }

        /// <summary>Random trees of links on hinges, ball joints and slides, some of the shafts in two bearings, thrown about: at every step the units left out are those a full look leaves out.</summary>
        [Fact]
        public void WhatIsNotAskedRepeatsNothing()
        {
            int asked = 0, chains = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var random = new Random(seed);
                var scene = new PhysicsScene { AirDensity = 0 };
                int links = 3 + random.Next(8);
                var bodies = new SceneBody[links];
                for (int i = 0; i < links; i++)
                {
                    int to = i == 0 ? -1 : random.Next(i);   // what it hangs on
                    var at = i == 0 ? new Vec3(0, 0, 3) : bodies[to].Position + new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5) * 0.3;
                    var body = bodies[i] = SceneBody.Box("link " + i, new Vec3(0.02 + 0.08 * random.NextDouble(), 0.02, 0.03), Math.Pow(10, -2 + 2 * random.NextDouble()), at);
                    body.Velocity = new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, 0);
                    scene.AddBody(body);
                    for (int k = 0; k < i; k++) scene.NoCollide.Add((body, bodies[k]));
                    if (i == 0 && seed % 3 != 0) continue;   // (the others hang from the world)
                    var carrier = i == 0 ? null : bodies[to];
                    var axis = new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() + 0.1).Normalized();
                    var kind = random.Next(4) switch { 0 => JointKind.Ball, 1 => JointKind.Slider, _ => JointKind.Hinge };
                    scene.AddJoint(kind, carrier ?? body, carrier == null ? null : body, at, axis, "joint " + i);
                    if (kind == JointKind.Hinge && random.Next(2) == 0) scene.AddJoint(kind, carrier ?? body, carrier == null ? null : body, at + axis * 0.04, axis, "second bearing " + i);
                }

                for (int step = 0; step < 400; step++)
                {
                    scene.Step(1e-3);
                    if (step % 20 != 0) continue;
                    int missed = scene.RepeatsMissed(out int units);
                    Assert.True(missed == 0, $"seed {seed}, step {step}: {missed} of {units} units");
                    asked += units;
                    chains += scene.JointChains;
                }
            }

            _out.WriteLine($"{chains} chains, {asked} units");
            Assert.True(chains > 200 && asked > 3000, $"{chains} chains, {asked} units");
        }
    }
}
