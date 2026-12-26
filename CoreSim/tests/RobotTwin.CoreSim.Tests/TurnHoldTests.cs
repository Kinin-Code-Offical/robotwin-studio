using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yigin-ince-adim] What turns fast on joints asks for a fine substep, and keeps it for as long as the need may come back: a turn, and longer once it has come back. It had
    /// been kept for half a second at each halving, whatever had asked: a heap of jointed parts that lay still went at a sixteenth of the scene's substep for two seconds.
    /// </summary>
    public class TurnHoldTests
    {
        private readonly ITestOutputHelper _out;

        public TurnHoldTests(ITestOutputHelper output) => _out = output;

        private const double Substep = 5e-4;

        private static double Finer(PhysicsScene s) =>
            s.Bodies.Where(b => !b.IsStatic && !s.IsSleeping(b)).Select(b => Math.Max(1, Substep / b.TurnLimit)).DefaultIfEmpty(1).Max();

        /// <summary>A slider crank with a rod little longer than its crank, turning free: at 100 rad/s it goes six times as fast where the block passes the crank's axle.</summary>
        private static (PhysicsScene Scene, SceneBody Crank) SliderCrank(double speed)
        {
            const double r = 0.04, l = 0.05;
            var up = Vec3.UnitY;
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, MultiRate = true, Gravity = Vec3.Zero };
            var a = new Vec3(r * Math.Cos(1), 0, r * Math.Sin(1));
            var e = new Vec3(a.X + Math.Sqrt(l * l - a.Z * a.Z), 0, 0);
            SceneBody Bar(string id, Vec3 from, Vec3 to)
            {
                var d = to - from;
                var b = SceneBody.Box(id, new Vec3(0.01, 0.01, d.Length), 7850 * 1e-4 * d.Length, (from + to) / 2, "steel");
                b.Orientation = Quat.FromAxisAngle(up, Math.Atan2(d.X, d.Z));
                return s.AddBody(b);
            }

            var crank = Bar("crank", Vec3.Zero, a);
            var rod = Bar("rod", a, e);
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.03, 0.03, 0.03), 0.1, e, "steel"));
            foreach (var b in s.Bodies)
            {
                b.Collides = false;
                b.LinearDamping = b.AngularDamping = 0;
            }

            s.AddJoint(JointKind.Hinge, crank, null, Vec3.Zero, up, "main");
            s.AddJoint(JointKind.Hinge, rod, crank, a, up, "pin");
            s.AddJoint(JointKind.Hinge, rod, block, e, up, "wrist");
            s.AddJoint(JointKind.Slider, block, null, e, Vec3.UnitX, "slide");
            var va = (up * speed).Cross(a);
            var turn = up.Cross(e - a);
            double w = -va.Z / turn.Z;
            crank.AngularVelocity = up * speed;
            crank.Velocity = (up * speed).Cross(crank.Position);
            rod.AngularVelocity = up * w;
            rod.Velocity = va + (up * w).Cross(rod.Position - a);
            block.Velocity = va + turn * w;
            return (s, crank);
        }

        [Theory]
        [InlineData(20)]
        [InlineData(60)]
        [InlineData(100)]
        public void AMechanismKeepsTheSubstepItComesBackToAndItsEnergy(double speed)
        {
            var (s, crank) = SliderCrank(speed);
            s.Step(1e-3);
            double Motion() => s.Bodies.Sum(b => b.KineticEnergy);
            double given = Motion(), turn = 2 * Math.PI / speed;
            int learning = (int)(6 * turn / 1e-3), steps = (int)(60 * turn / 1e-3), changes = 0, late = 0;
            double before = crank.TurnLimit;
            for (int n = 0; n < steps; n++)
            {
                s.Step(1e-3);
                if (crank.TurnLimit != before) changes++;
                if (crank.TurnLimit != before && n > learning) late++;
                before = crank.TurnLimit;
            }

            double off = Motion() / given - 1;
            _out.WriteLine($"{speed} rad/s, sixty turns: {100 * off:F4} % of its energy, {changes} changes of its substep, {late} after the first six turns; {Substep / crank.TurnLimit:F0} in one");
            Assert.InRange(off, -1e-3, 1e-3);
            Assert.True(late <= 1, $"{late} changes after the first six turns");
        }

        [Fact]
        public void AMechanismThatIsStoppedLetsItsFineSubstepGo()
        {
            var (s, crank) = SliderCrank(60);
            for (int n = 0; n < 500; n++) s.Step(1e-3);
            double fine = Finer(s);
            foreach (var b in s.Bodies) b.Velocity = b.AngularVelocity = Vec3.Zero;
            int held = 0;
            while (held < 3000 && crank.TurnLimit < double.PositiveInfinity)
            {
                s.Step(1e-3);
                held++;
            }

            _out.WriteLine($"{fine:F0} substeps in one as it turned; {held} ms after it was stopped it had let them go");
            Assert.True(fine >= 8);
            Assert.True(held <= 500, $"{held} ms");
        }

        [Fact]
        public void AHeapOfJointedPartsThatHasComeToRestGoesAtTheScenesOwnSubstep()
        {
            var r = new Random(1);
            double U(double a, double b) => a + (b - a) * r.NextDouble();
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = true, MultiRate = true };
            foreach (var (x, y, w, h) in new[] { (-.17, 0.0, .02, .4), (.17, 0.0, .02, .4), (0.0, -.17, .4, .02), (0.0, .17, .4, .02) })
                s.AddBody(SceneBody.StaticBox("wall", new Vec3(w, h, .6), new Vec3(x, y, .3), Quat.Identity, "wood"));
            for (int k = 0; k < 12; k++)
            {
                var at = new Vec3(U(-.08, .02), U(-.12, .12), .05 + .05 * k);
                SceneBody? before = null;
                for (int i = 0; i < 4; i++)
                {
                    var b = s.AddBody(SceneBody.Box("part", new Vec3(.03, U(.015, .03), U(.01, .03)), U(.01, .1), at + new Vec3(.035 * i, 0, 0), i % 2 == 0 ? "steel" : "pla"));
                    if (before != null)
                        s.AddJoint(i % 3 == 0 ? JointKind.Ball : JointKind.Hinge, before, b, at + new Vec3(.035 * i - .0175, 0, 0), i % 2 == 0 ? Vec3.UnitY : Vec3.UnitZ).Friction = 1e-4;
                    before = b;
                }
            }

            var finer = new List<double>();
            for (int n = 0; n < 1500; n++)
            {
                s.Step(1e-3);
                finer.Add(Finer(s));
            }

            double falling = finer.Take(800).Average(), after = finer.Skip(1000).Average();
            _out.WriteLine($"substeps in one of the scene's: {falling:F1} as it fell together, {after:F1} from 1.0 s to 1.5 s; {s.Bodies.Sum(b => b.IsStatic ? 0 : b.KineticEnergy) * 1e6:F1} µJ left");
            Assert.True(after < 2, $"{after:F1} substeps in one, lying still");
            Assert.All(s.Bodies.Where(b => !b.IsStatic), b => Assert.True(b.Position.Length < 0.7 && b.Position.Z > 0));
        }
    }
}
