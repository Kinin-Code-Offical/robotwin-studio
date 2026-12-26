using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sikisan-yigin] Parts a little too thick for the gap they are in. Nothing presses them but their overlap, so each side pushes as its contact's spring does,
    /// m·(2π·f)² times how far it is in, the part stands in the middle of the gap, and it stands still.
    /// </summary>
    public class SqueezedPartTests
    {
        private readonly ITestOutputHelper _out;

        public SqueezedPartTests(ITestOutputHelper output) => _out = output;

        private static double Spring(PhysicsScene s, double mass) => mass * Math.Pow(2 * Math.PI * s.ContactHertz, 2);

        /// <summary>
        /// Put against the one of two parallel walls, 0.05 and 0.35 mm into the other: half of that on either side, and seven times the push. At 0.35 mm it was a load to its
        /// contacts (a box's weight 317 times over): the box stood 0.39 mm in the one wall, pushed by 670 N in place of 318 N.
        /// </summary>
        [Theory]
        [InlineData("box")]
        [InlineData("ball")]
        [InlineData("roller")]
        public void APartTooThickForItsGapStandsInTheMiddleOfIt(string kind)
        {
            const double r = 0.02;
            double Push(double tooThick)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var left = s.AddBody(SceneBody.StaticBox("left", new Vec3(0.05, 0.2, 0.4), new Vec3(-0.025 - r, 0, 0), Quat.Identity, "steel"));
                s.AddBody(SceneBody.StaticBox("right", new Vec3(0.05, 0.2, 0.4), new Vec3(0.025 + r - tooThick, 0, 0), Quat.Identity, "steel"));
                var part = kind == "box" ? SceneBody.Box("part", new Vec3(2 * r, 2 * r, 2 * r), 0.2, Vec3.Zero, "steel")
                    : kind == "ball" ? SceneBody.Sphere("part", r, 0.2, Vec3.Zero, "steel") : SceneBody.Cylinder("part", r, 0.05, 0.2, Vec3.Zero, "steel");
                if (kind == "roller") part.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                s.AddBody(part);
                for (int i = 0; i < 1000; i++) s.Step(1e-3);
                var touches = new List<ContactSample>();
                s.CopyContacts(touches);
                double off = part.Position.X + tooThick / 2;
                double push = touches.Where(c => c.A == left || c.B == left).Sum(c => c.NormalForce), deepest = touches.Max(c => c.Penetration);
                _out.WriteLine($"{kind} {tooThick * 1e3:F2} mm too thick: {push:F1} N, {off * 1e6:F2} um off the middle, {deepest * 1e3:F4} mm in, {part.Velocity.Length:E1} m/s");
                Assert.InRange(off, -0.01 * tooThick, 0.01 * tooThick);
                Assert.InRange(deepest, 0.49 * tooThick, 0.51 * tooThick);
                Assert.True(part.Velocity.Length < 1e-6, "it moves");
                return push;
            }

            double thin = Push(5e-5), thick = Push(3.5e-4);
            Assert.InRange(thick / thin, 6.9, 7.1);
        }

        /// <summary>
        /// Boxes, balls and rollers of 20 to 500 g on a floor, between a wall and a block that leans by up to 0.35 rad and is up to 0.4 mm too near (more where it leans).
        /// The spring's push is the most any point has: 1.01 times it in 600 of these at most, and all 600 stand still. Before, 61 of the 600 did not, and what held them
        /// grew without an end: 610 MN on a roller of 417 g (435).
        /// </summary>
        [Fact]
        public void WhatIsJammedIsPushedAsFarAsItIsInAndStandsStill()
        {
            var worst = new List<(double Times, int Seed)>();
            var moving = new List<(double Speed, int Seed)>();
            foreach (int seed in Enumerable.Range(0, 40).Concat(new[] { 180, 435, 498, 529, 595 }))
            {
                var (s, part) = Jam(seed);
                var touches = new List<ContactSample>();
                double times = 0, speed = 0;
                for (int i = 0; i < 2000; i++)
                {
                    s.Step(1e-3);
                    if (i < 1500) continue;
                    touches.Clear();
                    s.CopyContacts(touches);
                    foreach (var c in touches)
                        if (c.Penetration > 2e-6) times = Math.Max(times, c.NormalForce / (Spring(s, part.Mass) * c.Penetration));
                    speed = Math.Max(speed, part.Velocity.Length);
                }

                worst.Add((times, seed));
                moving.Add((speed, seed));
            }

            foreach (var w in worst.OrderByDescending(w => w.Times).Take(4)) _out.WriteLine($"{w.Times:G4} times its spring's push: {w.Seed}");
            foreach (var m in moving.OrderByDescending(m => m.Speed).Take(4)) _out.WriteLine($"{m.Speed:E1} m/s: {m.Seed}");
            Assert.True(worst.Max(w => w.Times) < 1.05, "pushed by more than its overlap gives");
            Assert.True(moving.Max(m => m.Speed) < 1e-3, "one does not stand still");
        }

        /// <summary>
        /// [eklemli-sikisma] And so with a small ball on it, on a hinge or a rope that asks nothing of it: on a joint, a part's squeeze was a load all the same, and grew by some
        /// kN a second. (One of 3000 random pairs stood between a ramp and a wall under 280 times its weight, and more each second.)
        /// </summary>
        [Theory]
        [InlineData("hinge")]
        [InlineData("rope")]
        public void WhatHangsOnAJammedPartMakesNoLoadOfItsSqueeze(string by)
        {
            var worst = new List<(double Times, int Seed)>();
            double fastest = 0;
            foreach (int seed in Enumerable.Range(0, 20).Concat(new[] { 180, 435, 498, 529, 595 }))
            {
                var (s, part) = Jam(seed);
                var ball = s.AddBody(SceneBody.Sphere("ball", 0.003, 0.001, new Vec3(-0.045, 0, 0.003), "steel"));
                if (by == "hinge") s.AddJoint(JointKind.Hinge, ball, part, ball.Position, Vec3.UnitY).CollideConnected = false;
                else s.Tethers.Add(new SceneTether(part, Vec3.Zero, ball, Vec3.Zero) { Length = 0.1, Stiffness = 1000 });
                var touches = new List<ContactSample>();
                double times = 0;
                for (int i = 0; i < 2000; i++)
                {
                    s.Step(1e-3);
                    if (i < 1500) continue;
                    touches.Clear();
                    s.CopyContacts(touches);
                    foreach (var c in touches)
                        if (c.Penetration > 2e-6 && (c.A == part || c.B == part)) times = Math.Max(times, c.NormalForce / (Spring(s, part.Mass) * c.Penetration));
                    fastest = Math.Max(fastest, part.Velocity.Length);
                }

                worst.Add((times, seed));
            }

            foreach (var w in worst.OrderByDescending(w => w.Times).Take(4)) _out.WriteLine($"{by}: {w.Times:G4} times its spring's push: {w.Seed}");
            _out.WriteLine($"{by}: {fastest:E1} m/s at most");
            Assert.True(worst.Max(w => w.Times) < 1.05, "pushed by more than its overlap gives");
            Assert.True(fastest < 1e-3, "one does not stand still");
        }

        /// <summary>
        /// [sikisik-mentese] And it stands whatever the last bit of where it was put: these ten pairs, each put down in four places a millionth of a micrometre apart. What a
        /// jammed part is held by is the friction of its squeeze alone, and how the walls share that no speed tells: the relaxation went by what it had gone a substep before,
        /// was thrown off by it, let go of all that rubs as a place on the floor lifted, and left off after a round. 25 of 2400 were dropped or thrown out so, at up to 9 m/s;
        /// of 9200 now none.
        /// </summary>
        [Fact]
        public void WhatHangsOnAJammedPartNeverThrowsIt()
        {
            var moved = new System.Collections.Concurrent.ConcurrentBag<(double Speed, int Seed, int Nudge)>();
            var runs = from seed in new[] { 143, 145, 166, 180, 193, 252, 326, 483, 559, 564 } from nudge in Enumerable.Range(0, 4) select (seed, nudge);
            System.Threading.Tasks.Parallel.ForEach(runs, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, run =>
            {
                var (s, part) = Jam(run.seed);
                part.Position += new Vec3(1e-12 * run.nudge, 1e-12 * (run.nudge % 3), 0);
                var ball = s.AddBody(SceneBody.Sphere("ball", 0.003, 0.001, new Vec3(-0.045, 0, 0.003), "steel"));
                s.AddJoint(JointKind.Hinge, ball, part, ball.Position, Vec3.UnitY).CollideConnected = false;
                double fastest = 0;
                for (int i = 0; i < 2000; i++)
                {
                    s.Step(1e-3);
                    if (i >= 1500) fastest = Math.Max(fastest, double.IsNaN(part.Velocity.Length) ? double.PositiveInfinity : part.Velocity.Length);
                }

                moved.Add((fastest, run.seed, run.nudge));
            });

            foreach (var m in moved.OrderByDescending(m => m.Speed).Take(6)) _out.WriteLine($"{m.Speed:E1} m/s: {m.Seed}, {m.Nudge}");
            _out.WriteLine($"{moved.Count(m => m.Speed > 1e-3)} of {moved.Count} moved");
            Assert.True(moved.Max(m => m.Speed) < 1e-3, "one does not stand still");
        }

        /// <summary>
        /// [yalanci-durus] And what holds it is the same from one step to the next, wherever in a millionth of a micrometre it was put. The friction of all four sides together could
        /// just not hold this roller where its springs wanted it: the solve took a part that did not move for one it had solved, the floor's share grew by 3 N a round, and
        /// every tenth of a second the roller slipped by half a micrometre and lost it all. On 77 of 120 such places it went between 160 and 2000 N for good.
        /// </summary>
        [Fact]
        public void WhatHoldsAJammedPartDoesNotChangeFromStepToStep()
        {
            var changed = new System.Collections.Concurrent.ConcurrentBag<(double Least, double Most, int Nudge)>();
            System.Threading.Tasks.Parallel.For(0, 12, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, nudge =>
            {
                var (s, part) = Jam(143);
                part.Position += new Vec3(1e-12 * (nudge % 5), 1e-12 * (nudge % 3), 1e-12 * (nudge / 5));
                var ball = s.AddBody(SceneBody.Sphere("ball", 0.003, 0.001, new Vec3(-0.045, 0, 0.003), "steel"));
                s.AddJoint(JointKind.Hinge, ball, part, ball.Position, Vec3.UnitY).CollideConnected = false;
                var touches = new List<ContactSample>();
                double least = double.PositiveInfinity, most = 0;
                for (int i = 0; i < 2000; i++)
                {
                    s.Step(1e-3);
                    if (i < 1500) continue;
                    touches.Clear();
                    s.CopyContacts(touches);
                    double floor = touches.Where(c => c.A == part && Math.Abs(c.Normal.Z) > 0.9).Sum(c => c.NormalForce);
                    (least, most) = (Math.Min(least, floor), Math.Max(most, floor));
                }

                changed.Add((least, most, nudge));
            });

            foreach (var c in changed.OrderByDescending(c => c.Most - c.Least).Take(4)) _out.WriteLine($"{c.Least:F1} to {c.Most:F1} N on the floor: {c.Nudge}");
            _out.WriteLine($"{changed.Count(c => c.Most - c.Least > 0.01 * c.Most)} of {changed.Count} change");
            Assert.All(changed, c => Assert.InRange(c.Most - c.Least, 0, 0.01 * c.Most));
        }

        /// <summary>
        /// And with 300 N on it from above, which its contacts are to bear without giving: what comes on top is some times that load, as a wedge makes it, and does not grow.
        /// 435 was held by 257 MN; 837 by 86 kN where the way out alone was asked for, whatever its friction held.
        /// </summary>
        [Theory]
        [InlineData(435, 5e4)]
        [InlineData(595, 5e4)]
        [InlineData(837, 3e4)]
        public void ALoadOnAJammedPartIsBorneAndNoMore(int seed, double most)
        {
            var (s, part) = Jam(seed);
            var touches = new List<ContactSample>();
            double push = 0;
            for (int i = 0; i < 2000; i++)
            {
                part.AddForce(new Vec3(0, 0, -300));
                s.Step(1e-3);
                if (i < 300) continue;
                touches.Clear();
                s.CopyContacts(touches);
                push = Math.Max(push, touches.Sum(c => c.NormalForce));
            }

            _out.WriteLine($"{seed}: {push:F0} N at most, {part.Velocity.Length:E1} m/s at the end");
            Assert.InRange(push, 300, most);
            Assert.True(part.Velocity.Length < 1e-3, "it does not stand");
        }

        /// <summary>A part on a floor between a wall and a block that is a little too near.</summary>
        private static (PhysicsScene Scene, SceneBody Part) Jam(int seed)
        {
            string[] stuff = { "steel", "wood", "PLA", "rubber", "aluminium", "glass" };
            var rng = new Random(seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var s = new PhysicsScene { AirDensity = 0 };
            double r = U(0.01, 0.025), length = U(0.02, 0.05), mass = U(0.02, 0.5), tooThick = U(0.02e-3, 0.4e-3);
            double lean = rng.Next(3) == 0 ? 0 : U(-0.35, 0.35), tip = rng.Next(3) == 0 ? 0 : U(-0.1, 0.1);
            int kind = rng.Next(3);
            s.AddBody(SceneBody.StaticBox("floor", new Vec3(1, 1, 0.1), new Vec3(0, 0, -0.05), Quat.Identity, stuff[rng.Next(6)]));
            s.AddBody(SceneBody.StaticBox("wall", new Vec3(0.4, 0.05, 0.4), new Vec3(0, -0.025 - r, 0.1), Quat.Identity, stuff[rng.Next(6)]));
            var turned = (Quat.FromAxisAngle(Vec3.UnitY, lean) * Quat.FromAxisAngle(Vec3.UnitX, tip)).Normalized();
            double high = U(0.02, 0.08);
            var at = new Vec3(U(-0.02, 0.02), r + 0.025 - tooThick, r + U(-0.3, 0.3) * high);
            s.AddBody(SceneBody.StaticBox("block", new Vec3(0.2, 0.05, high), at, turned, stuff[rng.Next(6)]));
            var middle = new Vec3(0, 0, r);
            string of = stuff[rng.Next(6)];
            var part = kind == 0 ? SceneBody.Box("part", new Vec3(length, 2 * r, 2 * r), mass, middle, of)
                : kind == 1 ? SceneBody.Sphere("part", r, mass, middle, of) : SceneBody.Cylinder("part", r, length, mass, middle, of);
            if (kind == 2) part.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2 + (rng.Next(2) == 0 ? 0 : U(-0.2, 0.2)));
            s.AddBody(part);
            return (s, part);
        }

        /// <summary>
        /// [kilit-sikisma] A pair on a slide, at its stop, wedged between a ramp and a wall on four points that all but balance each other: together they moved it as a weight of
        /// 25 000 t would. To stop the last micrometre a second there they were asked for eighty to eight thousand times what the pair weighs, in every one of these runs (each a
        /// micrometre from the next), and in one of three it stayed. They carry 2.6 times it, and up to 6 for a step where it settles.
        /// </summary>
        [Fact]
        public void APairWedgedOnPointsThatBalanceIsPressedByNoMoreThanItIsWedgedWith()
        {
            var tall = new[] { new Vec3(-0.015527851, 0.023151524, 0.032886497), new Vec3(0.031055703, 0.023151524, -0.016443248), new Vec3(-0.015527851, 0.023151524, -0.016443248) };
            var flat = new[] { new Vec3(-0.011859822, 0.010498998, -0.013683028), new Vec3(0.023719645, 0.010498998, -0.013683028), new Vec3(-0.011859822, 0.010498998, 0.027366056) };
            var rng = new Random(7);
            double most = 0, last = 0;
            for (int run = 0; run < 12; run++)
            {
                double N() => (rng.NextDouble() - 0.5) * 2e-6;
                var off = new Vec3(N(), N(), N());
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                s.AddBody(SceneBody.StaticBox("ramp", new Vec3(0.2, 0.15, 0.02), new Vec3(0.12, -0.15, 0.03), new Quat(0.9958875588089944, 0, -0.09059784881255041, 0).Normalized(), "wood"));
                s.AddBody(SceneBody.StaticBox("wall", new Vec3(0.1, 0.7, 3), new Vec3(0.3, 0, 1.5), Quat.Identity, "PLA"));
                var top = Prism("top", tall, 0.06970428439309088, new Vec3(2.1877008010859145E-05, 1.782668208251754E-05, 2.0857016524502548E-05), "glass");
                (top.Position, top.Orientation) = (new Vec3(0.21919709304470653, -0.12596495298800708, 0.08876303478233134) + off, new Quat(-0.5306106269979917, 0.6177573674670267, 0.13830625164108273, 0.5636484526848279).Normalized());
                var wedge = Prism("wedge", flat, 0.43431326177637714, new Vec3(5.661517448360696E-05, 7.120145669153687E-05, 4.650221726941089E-05), "wood");
                (wedge.Position, wedge.Orientation) = (new Vec3(0.23423662455325164, -0.1545793790412859, 0.028929706998855075) + off, new Quat(0.4267712577602162, 0.47702804951270766, -0.5037325425334097, 0.5801414130371073).Normalized());
                s.AddBody(top);
                s.AddBody(wedge);
                var slide = s.AddJoint(JointKind.Slider, wedge, top, (top.Position + wedge.Position) * 0.5, new Vec3(-0.4826802509550091, -0.6879746903289794, 0.5419507365109438));
                (slide.Lower, slide.Upper) = (-0.03, 0);
                double weight = (top.Mass + wedge.Mass) * 9.81;
                var touches = new List<ContactSample>();
                for (int i = 0; i < 1000; i++)
                {
                    s.Step(1e-3);
                    if (i < 20) continue;
                    touches.Clear();
                    s.CopyContacts(touches);
                    last = touches.Sum(c => c.NormalForce) / weight;
                    most = Math.Max(most, last);
                }

                _out.WriteLine($"run {run}: at most {most:F2} weights so far, {last:F2} at the end, {wedge.Velocity.Length:E1} m/s");
                Assert.True(wedge.Velocity.Length < 1e-6, "it moves");
                Assert.InRange(last, 0.5, 5);
            }

            Assert.InRange(most, 1, 8);

            static SceneBody Prism(string id, Vec3[] side, double mass, Vec3 inertia, string material)
            {
                var body = SceneBody.Box(id, new Vec3(0.02, 0.02, 0.02), mass, Vec3.Zero, material);
                body.Shape = CollisionShape.ConvexHull(side.Concat(side.Select(p => new Vec3(p.X, -p.Y, p.Z))).ToArray());
                body.Inertia = inertia;
                return body;
            }
        }
    }
}
