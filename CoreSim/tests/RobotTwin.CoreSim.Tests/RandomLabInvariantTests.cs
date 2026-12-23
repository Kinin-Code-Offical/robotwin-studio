using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-lab] Laws every world keeps, whatever is in it: bodies colliding in empty space keep their momentum and their
    /// angular momentum and gain no energy; a world seen in a mirror runs as the mirror image; the same world run twice gives
    /// the same bits. The worlds come from seeds, as RandomLabTests' do.
    /// </summary>
    public class RandomLabInvariantTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabInvariantTests(ITestOutputHelper output) => _out = output;

        private static readonly string[] Surfaces = { "steel", "aluminium", "wood", "rubber", "pla", "glass", "brass", "abs" };

        /// <summary>Three to eight bodies (sides 8 to 80 mm) round a point in empty space, each sent at it, turning: they meet there.</summary>
        internal static PhysicsScene Cluster(int seed, bool mirrored = false)
        {
            var rng = new Random(seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var s = new PhysicsScene { Gravity = Vec3.Zero, AirDensity = 0 };
            int n = 3 + rng.Next(6);
            double m = mirrored ? -1 : 1;   // y → −y: a vector's y turns over, an axial vector's x and z do
            for (int i = 0; i < n; i++)
            {
                double Side() => Math.Exp(U(Math.Log(0.008), Math.Log(0.08)));
                double a = Side(), b = Side(), c = Side(), mass = U(0.02, 2);
                double polar = Math.Acos(U(-1, 1)), round = U(0, 2 * Math.PI), far = 0.15 + 0.08 * i;
                var out1 = new Vec3(Math.Sin(polar) * Math.Cos(round), Math.Sin(polar) * Math.Sin(round), Math.Cos(polar));
                var at = out1 * far + new Vec3(0, 0, 5);
                string surface = Surfaces[rng.Next(Surfaces.Length)];
                int kind = rng.Next(3);
                var p = new Vec3(at.X, m * at.Y, at.Z);
                var body = kind == 0 ? SceneBody.Sphere("b" + i, a / 2, mass, p, surface)
                    : kind == 1 ? SceneBody.Cylinder("b" + i, a / 2, b, mass, p, surface)
                    : SceneBody.Box("b" + i, new Vec3(a, b, c), mass, p, surface);
                s.AddBody(body);
                body.DragArea = Vec3.Zero;
                var axis = new Vec3(U(-1, 1), U(-1, 1), U(-1, 1)).Normalized();
                double angle = U(0, Math.PI);
                body.Orientation = Quat.FromAxisAngle(new Vec3(m * axis.X, axis.Y, m * axis.Z), angle);
                var v = out1 * -U(0.2, 2) + new Vec3(U(-0.05, 0.05), U(-0.05, 0.05), U(-0.05, 0.05));
                body.Velocity = new Vec3(v.X, m * v.Y, v.Z);
                var w = new Vec3(U(-15, 15), U(-15, 15), U(-15, 15));
                body.AngularVelocity = new Vec3(m * w.X, w.Y, m * w.Z);
            }

            return s;
        }

        private static double Kinetic(PhysicsScene s) => s.Bodies.Sum(b => b.KineticEnergy);

        /// <summary>
        /// [acisal-momentum] Sixty clusters colliding in empty space for 1.5 s: momentum, angular momentum and energy. The angular
        /// momentum drifted by up to 0.4 %: after the positions a contact's two arms ended at two points (the bodies had slid past
        /// each other), and the bounce's equal and opposite impulses along two lines turned the pair.
        /// </summary>
        [Fact]
        public void BodiesCollidingInSpaceKeepTheirMomentaAndGainNothing()
        {
            double worstP = 0, worstL = 0, worstE = 0;
            int hits = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var s = Cluster(seed);
                var centre = new Vec3(0, 0, 5);
                var m0 = s.BodiesMomentum();
                double e0 = Kinetic(s), gain = 0, size = s.Bodies.Sum(b => b.Mass * b.Velocity.Length);
                double turn = s.Bodies.Sum(b => 0.1 * b.Mass * b.Velocity.Length + b.Inertia.Length * b.AngularVelocity.Length);
                for (int i = 0; i < 1500; i++)
                {
                    s.Step(1e-3);
                    gain = Math.Max(gain, (Kinetic(s) - e0) / e0);
                }

                var m1 = s.BodiesMomentum();
                var dl = m1.Angular - centre.Cross(m1.Linear) - (m0.Angular - centre.Cross(m0.Linear));
                if (Kinetic(s) < 0.999 * e0) hits++;
                worstP = Math.Max(worstP, (m1.Linear - m0.Linear).Length / size);
                worstL = Math.Max(worstL, dl.Length / turn);
                worstE = Math.Max(worstE, gain);
            }

            _out.WriteLine($"{hits} of 60 collided; worst: momentum {worstP:E1}, angular momentum {worstL:E1}, energy gained {worstE:E1}");
            Assert.True(hits > 40, "most of them meet");
            Assert.True(worstP < 1e-12, $"momentum {worstP:E2}");
            Assert.True(worstL < 1e-10, $"angular momentum {worstL:E2}");
            Assert.True(worstE < 1e-9, $"energy gained {worstE:E2}");
        }

        /// <summary>
        /// [simetri] Two hundred clusters and their mirror images (y → −y), half a second: the velocities stay each other's image.
        /// A few worlds part when several points of one contact are struck at once: the solver takes them in the shapes' own
        /// order, which the mirror turns round, and stops a little short of the same answer (of 2000 other worlds 116 part).
        /// </summary>
        [Fact]
        public void AWorldInAMirrorRunsAsTheMirrorImage()
        {
            int apart = 0;
            double worstFirst = 0;
            for (int seed = 0; seed < 200; seed++)
            {
                var a = Cluster(seed);
                var b = Cluster(seed, mirrored: true);
                double first = 0;
                for (int i = 0; i < 500 && first == 0; i++)
                {
                    a.Step(1e-3);
                    b.Step(1e-3);
                    for (int k = 0; k < a.Bodies.Count; k++)
                    {
                        var p = a.Bodies[k].Velocity;
                        double d = (new Vec3(p.X, -p.Y, p.Z) - b.Bodies[k].Velocity).Length;
                        if (d > 1e-7) first = Math.Max(first, d);
                    }
                }

                if (first == 0) continue;
                apart++;
                worstFirst = Math.Max(worstFirst, first);
                _out.WriteLine($"seed {seed}: parts by {first:E1} m/s");
            }

            _out.WriteLine($"{apart} of 200 part, at first by {worstFirst:E1} m/s at most");
            Assert.True(apart <= 14, "a mirrored world is the mirror image but for a few worlds in a hundred");
            Assert.True(worstFirst < 0.2, "and those part by little beside the 2 to 4 m/s they meet at");
        }

        /// <summary>The same cluster run twice: the same bits.</summary>
        [Fact]
        public void TheSameWorldTwiceGivesTheSameBits()
        {
            for (int seed = 0; seed < 20; seed++)
            {
                var a = Cluster(seed);
                var b = Cluster(seed);
                for (int i = 0; i < 1000; i++)
                {
                    a.Step(1e-3);
                    b.Step(1e-3);
                }

                for (int k = 0; k < a.Bodies.Count; k++)
                {
                    Assert.Equal(a.Bodies[k].Position, b.Bodies[k].Position);
                    Assert.Equal(a.Bodies[k].AngularVelocity, b.Bodies[k].AngularVelocity);
                }
            }
        }
    }
}
