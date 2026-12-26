using System;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-lab] Randomly built machines worked out at steps of 1, 0.5, 0.25 and 0.125 ms: what they do belongs to them, not to the step. Each
    /// halving brings the ends closer together, about by half, and at the step the bodies are moved by in a world (0.5 ms) they end within a
    /// few tenths of a millimetre to a millimetre and a half of where half that step takes them.
    /// </summary>
    public class RandomLabStepTests
    {
        private const double G = 9.80665;
        private const int Seeds = 16;

        private static readonly double[] Steps = { 1e-3, 0.5e-3, 0.25e-3, 0.125e-3 };

        private readonly ITestOutputHelper _out;

        public RandomLabStepTests(ITestOutputHelper output) => _out = output;

        private sealed class Dice
        {
            private static readonly string[] Materials = { "steel", "aluminum", "brass", "pla", "abs" };
            private readonly Random _random;

            public Dice(int seed) => _random = new Random(seed * 7919 + 17);

            public double In(double a, double b) => a + (b - a) * _random.NextDouble();

            public string Material() => Materials[_random.Next(Materials.Length)];
        }

        private sealed class Machine
        {
            public PhysicsScene Scene = null!;
            public SceneBody[] Watched = Array.Empty<SceneBody>();
            public double Seconds;
        }

        private static PhysicsScene Space(bool gravity = true) =>
            new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = gravity ? new Vec3(0, 0, -G) : Vec3.Zero };

        private static SceneBody Free(PhysicsScene s, SceneBody b, Quat? turned = null, bool collides = true)
        {
            b.LinearDrag = b.AngularDrag = 0;
            b.DragArea = Vec3.Zero;
            b.Orientation = turned ?? b.Orientation;
            b.Collides = collides;
            return s.AddBody(b);
        }

        private static Machine Of(PhysicsScene s, double seconds, params SceneBody[] watched) => new Machine { Scene = s, Watched = watched, Seconds = seconds };

        private static void Floor(PhysicsScene s, string material) => s.AddBody(SceneBody.StaticBox("floor", new Vec3(20, 4, 0.1), new Vec3(0, 0, -0.05), Quat.Identity, material));

        private static Machine Ramp(Dice d)
        {
            var s = Space();
            var lean = Quat.FromAxisAngle(Vec3.UnitY, d.In(0.1, 0.5));
            s.AddBody(SceneBody.StaticBox("ramp", new Vec3(4, 1, 0.1), Vec3.Zero, lean, d.Material()));
            var size = new Vec3(d.In(0.03, 0.2), d.In(0.03, 0.2), d.In(0.02, 0.08));
            var b = Free(s, SceneBody.Box("b", size, d.In(0.05, 3), lean.Rotate(new Vec3(-1, 0, 0.05 + size.Z / 2 + 1e-5)), d.Material()), lean);
            b.Velocity = lean.Rotate(new Vec3(d.In(0.3, 1.5), 0, 0));
            return Of(s, 0.8, b);
        }

        private static Machine Rolling(Dice d)
        {
            var s = Space();
            Floor(s, d.Material());
            double r = d.In(0.02, 0.1);
            var b = Free(s, SceneBody.Sphere("b", r, d.In(0.05, 2), new Vec3(0, 0, r), d.Material()));
            b.Velocity = new Vec3(d.In(0.5, 3), d.In(-0.3, 0.3), 0);
            b.AngularVelocity = new Vec3(0, d.In(-30, 30), 0);
            return Of(s, 1.0, b);
        }

        /// <summary>It leaves each bounce rolling on: one that comes to a stop in a bounce is [seken-yuvarlanma]'s.</summary>
        private static Machine Bouncing(Dice d)
        {
            var s = Space();
            Floor(s, "steel");
            double r = d.In(0.02, 0.1);
            var b = Free(s, SceneBody.Sphere("b", r, d.In(0.05, 2), new Vec3(0, 0, r + d.In(0.1, 0.8)), d.Material()));
            b.Velocity = new Vec3(d.In(0.8, 1.5), 0, 0);
            b.AngularVelocity = new Vec3(0, d.In(0, 20), 0);
            return Of(s, 1.2, b);
        }

        private static Machine Pendulum(Dice d)
        {
            var s = Space();
            double l = d.In(0.1, 0.6), at = d.In(0.3, 1.2);
            var middle = new Vec3(Math.Sin(at), 0, -Math.Cos(at)) * (l / 2);
            var b = Free(s, SceneBody.Box("b", new Vec3(l, 0.02, 0.03), d.In(0.1, 1), middle, "steel"), Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2 - at), false);
            var j = s.AddJoint(JointKind.Hinge, b, null, Vec3.Zero, Vec3.UnitY, "h");
            j.Friction = d.In(0, 0.15) * b.Mass * G * l / 2;
            j.Damping = d.In(0, 0.02) * b.Mass * l * l;
            return Of(s, 1.5, b);
        }

        private static Machine Crank(Dice d)
        {
            var s = Space();
            double r = d.In(0.02, 0.08), l = r * d.In(2, 5), at = d.In(-2.5, 2.5);
            var pin = new Vec3(r * Math.Cos(at), 0, r * Math.Sin(at));
            var end = new Vec3(pin.X + Math.Sqrt(l * l - pin.Z * pin.Z), 0, 0);
            SceneBody Bar(string id, Vec3 a, Vec3 b, double kg)
            {
                var along = b - a;
                return Free(s, SceneBody.Box(id, new Vec3(along.Length, 0.01, 0.01), kg, (a + b) * 0.5, "steel"), Quat.FromAxisAngle(Vec3.UnitY, -Math.Atan2(along.Z, along.X)), false);
            }

            var crank = Bar("crank", Vec3.Zero, pin, d.In(0.05, 0.4));
            var rod = Bar("rod", pin, end, d.In(0.05, 0.4));
            var block = Free(s, SceneBody.Box("block", new Vec3(0.03, 0.03, 0.03), d.In(0.1, 2), end, "steel"), null, false);
            var main = s.AddJoint(JointKind.Hinge, crank, null, Vec3.Zero, -Vec3.UnitY, "main");
            s.AddJoint(JointKind.Hinge, rod, crank, pin, Vec3.UnitY, "pin");
            s.AddJoint(JointKind.Hinge, rod, block, end, Vec3.UnitY, "wrist");
            s.AddJoint(JointKind.Slider, block, null, end, Vec3.UnitX, "rail").Friction = d.In(0, 3);
            main.Drive = JointDrive.Velocity;
            main.TargetSpeed = d.In(3, 20);
            main.Damping = d.In(0.05, 0.5);
            main.MaxTorque = d.In(0.5, 3);
            return Of(s, 1.0, crank, rod, block);
        }

        private static Machine Spring(Dice d)
        {
            var s = Space(false);
            var b = Free(s, SceneBody.Box("b", new Vec3(0.05, 0.05, 0.05), d.In(0.1, 2), Vec3.Zero, "steel"), null, false);
            var j = s.AddJoint(JointKind.Slider, b, null, Vec3.Zero, Vec3.UnitX, "s");
            j.SpringStiffness = b.Mass * Math.Pow(2 * Math.PI * d.In(1, 8), 2);
            j.SpringRest = d.In(0.02, 0.1);
            j.SpringDamping = d.In(0, 0.1) * 2 * Math.Sqrt(j.SpringStiffness * b.Mass);
            j.Friction = d.In(0, 0.2) * j.SpringStiffness * j.SpringRest;
            return Of(s, 1.0, b);
        }

        private static Machine OffATable(Dice d)
        {
            var s = Space();
            s.AddBody(SceneBody.StaticBox("table", new Vec3(1, 1, 0.1), new Vec3(-0.5, 0, -0.05), Quat.Identity, d.Material()));
            var size = new Vec3(d.In(0.05, 0.2), d.In(0.05, 0.2), d.In(0.02, 0.06));
            var b = Free(s, SceneBody.Box("b", size, d.In(0.05, 2), new Vec3(-0.15, 0, size.Z / 2), d.Material()));
            b.Velocity = new Vec3(d.In(1.8, 3), 0, 0);
            return Of(s, 0.35, b);
        }

        private static Machine Colliding(Dice d)
        {
            var s = Space(false);
            var size = new Vec3(0.05, 0.05, 0.05);
            var a = Free(s, SceneBody.Box("a", size * d.In(0.6, 1.5), d.In(0.05, 2), new Vec3(-0.2, 0, 0), d.Material()));
            a.Velocity = new Vec3(d.In(0.5, 3), 0, 0);
            return Of(s, 0.6, a, Free(s, SceneBody.Box("b", size, d.In(0.05, 2), new Vec3(0.05, 0, 0), d.Material())));
        }

        private static Machine OntoALever(Dice d)
        {
            var s = Space();
            double l = d.In(0.3, 0.6);
            var lever = Free(s, SceneBody.Box("lever", new Vec3(l, 0.05, 0.02), d.In(0.2, 1), Vec3.Zero, d.Material()));
            s.AddJoint(JointKind.Hinge, lever, null, new Vec3(-0.05 * l, 0, 0), Vec3.UnitY, "h").Friction = d.In(0.02, 0.2);
            return Of(s, 0.35, lever, Free(s, SceneBody.Sphere("ball", 0.02, d.In(0.05, 0.5), new Vec3(l * d.In(0.15, 0.4), 0, 0.03 + d.In(0.02, 0.2)), d.Material())));
        }

        /// <summary>How far apart two ends lie (mm): the farthest a watched part's middle or its rim is from where the other step took it.</summary>
        private static double Apart((Vec3 At, Quat Turn, double Reach)[] a, (Vec3 At, Quat Turn, double Reach)[] b) =>
            1e3 * a.Zip(b, (x, y) =>
            {
                double same = Math.Abs(x.Turn.W * y.Turn.W + x.Turn.X * y.Turn.X + x.Turn.Y * y.Turn.Y + x.Turn.Z * y.Turn.Z);
                return (x.At - y.At).Length + 2 * Math.Acos(Math.Min(1, same)) * x.Reach;
            }).Max();

        /// <param name="machine">Which kind of machine.</param>
        /// <param name="bound">The farthest its ends at 0.5 and 0.25 ms may lie apart (mm).</param>
        [Theory]
        [InlineData("a block down a ramp", 0.3)]
        [InlineData("a sliding ball that comes to roll", 1.0)]
        [InlineData("a bouncing ball", 1.5)]
        [InlineData("a pendulum on a rubbing hinge", 0.5)]
        [InlineData("a driven crank and its slide", 1.0)]
        [InlineData("a slide on a spring", 0.1)]
        [InlineData("a block off a table", 1.5)]
        [InlineData("two boxes head on", 0.6)]
        [InlineData("a weight onto a lever", 2.5)]
        public void WhatAMachineDoesDoesNotHangOnTheStep(string machine, double bound)
        {
            Func<Dice, Machine> make = machine switch
            {
                "a block down a ramp" => Ramp,
                "a sliding ball that comes to roll" => Rolling,
                "a bouncing ball" => Bouncing,
                "a pendulum on a rubbing hinge" => Pendulum,
                "a driven crank and its slide" => Crank,
                "a slide on a spring" => Spring,
                "a block off a table" => OffATable,
                "two boxes head on" => Colliding,
                _ => OntoALever
            };
            var apart = new double[Seeds][];
            Parallel.For(0, Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
            {
                var ends = Steps.Select(dt =>
                {
                    var m = make(new Dice(seed));
                    m.Scene.MaxSubstep = dt;
                    int n = (int)Math.Round(m.Seconds / dt);
                    for (int i = 0; i < n; i++) m.Scene.Step(dt);
                    return m.Watched.Select(b => (b.Position, b.Orientation, b.Shape!.Radius > 0 ? b.Shape.Radius : 0.05)).ToArray();
                }).ToArray();
                apart[seed] = Enumerable.Range(0, Steps.Length - 1).Select(i => Apart(ends[i], ends[i + 1])).ToArray();
            });

            double[] Of(int k) => apart.Select(a => a[k]).OrderBy(x => x).ToArray();
            double Middle(int k) => Of(k)[Seeds / 2];
            _out.WriteLine($"{machine}: 1/0.5, 0.5/0.25, 0.25/0.125 ms: middle {Middle(0):0.0000}, {Middle(1):0.0000}, {Middle(2):0.0000} mm; farthest {Of(0)[^1]:0.000}, {Of(1)[^1]:0.000}, {Of(2)[^1]:0.000} mm " +
                           $"(seed {Array.FindIndex(apart, a => a[2] == Of(2)[^1])})");
            Assert.InRange(Of(1)[^1], 0, bound);
            Assert.True(Middle(2) < 0.7 * Middle(1) || Middle(2) < 0.01, "a half step brings the ends closer together");
            Assert.True(Of(2)[^1] < 0.6 * Of(0)[^1], "in each of the machines (where a blow falls within a step is chance: two halvings, not one)");
        }
    }
}
