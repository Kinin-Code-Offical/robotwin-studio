using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirbac-geri] A step taken back and lived the same way again comes out the same. Where things stood is not all a step begins with: what each contact pushed with and since when, how the
    /// joints shared their loads, what a rope had, a wheel's turn. Whatever is left out, the second time starts from the wrong push: a chain over a drum lost a twentieth of its speed that way.
    /// </summary>
    public class StepLivedAgainTests
    {
        private readonly ITestOutputHelper _out;

        public StepLivedAgainTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("chain over a drum", 260, 0)]
        [InlineData("heap", 300, 0)]
        [InlineData("jointed heap", 300, 0)]
        [InlineData("car", 300, 0)]
        [InlineData("rope and hold", 300, 0)]
        [InlineData("belt", 300, 0)]
        public void AStepLivedAgainTheSameWayComesOutTheSame(string what, int steps, double most)
        {
            PhysicsScene once = Build(what), twice = Build(what);
            twice.LivesTwice = true;
            double worst = 0;
            int first = -1;
            for (int i = 0; i < steps; i++)
            {
                once.Step(1e-3);
                twice.Step(1e-3);
                for (int k = 0; k < once.Bodies.Count; k++)
                {
                    SceneBody a = once.Bodies[k], b = twice.Bodies[k];
                    double off = Math.Max((a.Velocity - b.Velocity).Length, Math.Max((a.Position - b.Position).Length, 0.01 * (a.AngularVelocity - b.AngularVelocity).Length));
                    if (off > 0 && first < 0) first = i;
                    worst = Math.Max(worst, off);
                }

                Assert.True(worst <= most, $"step {i}: {worst:G3} m/s off, first in step {first}");
            }

            _out.WriteLine($"{what}: {worst:G3} m/s off at most in {steps} steps, each lived twice");
            Assert.Equal(steps + once.StepsTakenBack, twice.StepsTakenBack);
            Assert.Equal(once.Time, twice.Time, 1e-12);
            Assert.Equal(once.PendingEvents.Select(e => (e.Time, e.Source, e.Kind)), twice.PendingEvents.Select(e => (e.Time, e.Source, e.Kind)));   // told once
            Assert.Equal(once.ContactHeatTotal, twice.ContactHeatTotal, 1e-12);
            Assert.Equal(once.TakeSurfaceWork(), twice.TakeSurfaceWork(), 1e-12);   // [bant-isi]
            foreach (var (a, b) in once.Bodies.Zip(twice.Bodies)) Assert.Equal(a.ContactHeat, b.ContactHeat, 1e-12);   // [duran-isi] what stands still too
            foreach (MomentumSource source in Enum.GetValues(typeof(MomentumSource)))
            {
                Vec3 gave = once.MomentumFrom(source), again = twice.MomentumFrom(source);
                Assert.True((gave - again).Length < 1e-10, $"{source} gave {gave.X:G6}, {gave.Y:G6}, {gave.Z:G6} N·s, lived twice {again.X:G6}, {again.Y:G6}, {again.Z:G6}");
            }
        }

        /// <summary>And in the ready worlds, with all that is in them: welded groups that keep a place of their own, joints held still, gears and their friction, magnets, wheels, what sleeps.</summary>
        [Theory]
        [InlineData("line-follower")]
        [InlineData("sensor-rover")]
        [InlineData("z-axis")]
        [InlineData("containers")]
        [InlineData("esnek-govdeler")]
        [InlineData("buhar-kapak")]
        [InlineData("sarkac")]
        [InlineData("su-alti-robotu")]   // [pervane-geri] a propeller under water goes by its speed a substep ago
        public void AWorldWhoseStepsAreLivedTwiceIsTheSameWorld(string name)
        {
            WorldRunner Runner(bool twice)
            {
                var r = new WorldRunner(WorldCatalog.Build(name, PartLibrary.Default)!, new RunnerOptions { Firmware = true });
                r.Step(1e-3);
                var s = r.Physics!.Scene;
                (s.MultiRate, s.KeepStepContacts, s.LivesTwice) = (false, true, twice);   // (lived again it goes at one rate)
                return r;
            }

            using WorldRunner once = Runner(false), again = Runner(true);
            for (int i = 0; i < 120; i++)   // (joints come to be held after a twentieth of a second, and sleep after two fifths)
            {
                once.Step(5e-3);
                again.Step(5e-3);
                foreach (var (a, b) in once.Physics!.Scene.Bodies.Zip(again.Physics!.Scene.Bodies))
                    Assert.True(a.Position.Equals(b.Position) && a.Orientation.Equals(b.Orientation) && a.Velocity.Equals(b.Velocity) && a.AngularVelocity.Equals(b.AngularVelocity),
                        $"{name} after {i} × 5 ms: {a.Id} {(a.Position - b.Position).Length:G3} m, {(a.Velocity - b.Velocity).Length:G3} m/s off");
            }

            Assert.InRange(again.Physics!.Scene.StepsTakenBack, 600, int.MaxValue);
        }

        /// <summary>
        /// And machines put together at random: joints of every kind with friction, stops, springs, motors, drives and rotors, gears with a loss, ropes over a wheel, loose parts among them, on a
        /// floor or hung from the world. What pushed them is all in the books, too: what they hold is what each source gave.
        /// [kayma-kalintisi] 61, 95 and 133 took a contact for sliding because another had slid in a pass before; [disli-pay] 51 and 82 gave what touched them to an axis that no longer yielded;
        /// [tur-payi] 8 kept its joints' share of a round that was taken back; [disli-zemin] 108 and 118 have a gear on a slide of the world's own, whose push was in no book.
        /// </summary>
        [Theory]
        [InlineData(8)]
        [InlineData(51)]
        [InlineData(61)]
        [InlineData(82)]
        [InlineData(95)]
        [InlineData(108)]
        [InlineData(118)]
        [InlineData(133)]
        public void ARandomMachineLivesItsStepsTwiceTheSameAndAllThatPushesItIsBooked(int seed) => LivesTwiceAndIsBooked(seed, seed + 1, false);

        /// <summary>
        /// And as worlds go, each island in substeps of its own. [zincir-bellek] What a chain of joints goes by from one substep to the next lay in the list of all chains, and that was made anew at
        /// each island's turn: 8 forgot it every time. [itip-biten] The others have parts built into each other that were moved apart and in the end pushed with nothing, or parts that only
        /// stood near: of two such one alone was taken back.
        /// </summary>
        [Theory]
        [InlineData(6)]
        [InlineData(8)]
        [InlineData(13)]
        [InlineData(48)]
        [InlineData(51)]
        [InlineData(61)]
        [InlineData(78)]
        [InlineData(166)]
        [InlineData(174)]
        [InlineData(177)]
        public void AMachineAtRatesOfItsOwnLivesItsStepsTwiceTheSame(int seed) => LivesTwiceAndIsBooked(seed, seed + 1, true);

        /// <summary>
        /// [tasan-defter] A chain that whips so fast that the step's first life runs away, to no number at all, is lived again at a finer substep and goes on well: 1093 used to fly apart. The books
        /// of the life that ran away go with it: what the ground gave 1104 was "not a number" ever after. [bayat-eksen] And 1104 has a chain without an axis of its own, which was struck
        /// by what another chain's axes had given: out of a table too small for it.
        /// </summary>
        [Theory]
        [InlineData(1093, 200)]
        [InlineData(1104, 40)]
        public void AStepThatRanAwayIsLivedAgainAndLeavesTheBooksWhole(int seed, int steps)
        {
            var s = Machine(seed);
            s.MultiRate = true;
            var began = s.BodiesMomentum().Linear;
            double heat = 0;
            for (int i = 0; i < steps; i++)
            {
                s.Step(1e-3);
                Assert.True(s.Bodies.All(b => b.Velocity.Length < 200), $"{seed}: {s.Bodies.Max(b => b.Velocity.Length):G4} m/s after step {i}");
                heat = s.ContactHeatTotal;
            }

            var held = s.BodiesMomentum().Linear - began;
            foreach (MomentumSource source in Enum.GetValues(typeof(MomentumSource))) held -= s.MomentumFrom(source);
            _out.WriteLine($"{seed}: {s.StepsTakenBack} steps taken back, {held.Length:G3} N·s in no book, {heat:G3} J of heat");
            Assert.InRange(held.Length, 0, 1e-9);
            Assert.True(double.IsFinite(heat) && s.Bodies.All(b => double.IsFinite(b.ContactHeat)), "heat of no number");
        }

        /// <summary>
        /// [takim-arasi] And whatever its last bit is, 1104 holds together. It jams a 14 g part between two others that a hinge joins, and that was squeezed with millions of newtons: put down a
        /// millionth of a nanometre off, 106 of 400 flew apart between the twentieth step and the thirty-fifth. And it asked for finer and finer steps, 7 to 35 of them.
        /// </summary>
        [Fact]
        public void APartWedgedFastIsNotThrownOutWhateverTheLastBit()
        {
            double fastest = 0;
            int back = 0;
            System.Threading.Tasks.Parallel.For(0, 24, n =>
            {
                var s = Machine(1104);
                s.MultiRate = true;
                var random = new Random(n);
                double Off() => 2e-15 * (random.NextDouble() - 0.5);
                foreach (var b in s.Bodies) b.Position += new Vec3(Off(), Off(), Off());
                for (int i = 0; i < 40; i++)
                {
                    s.Step(1e-3);
                    double v = s.Bodies.Max(b => double.IsNaN(b.Velocity.Length) ? double.PositiveInfinity : b.Velocity.Length);
                    lock (_out) fastest = Math.Max(fastest, v);
                    if (v > 200) break;
                }

                lock (_out) back = Math.Max(back, s.StepsTakenBack);
            });

            _out.WriteLine($"{fastest:F2} m/s at most in 40 steps, {back} of them taken back, of 24 put down a hair off");
            Assert.InRange(fastest, 0.5, 10);
            Assert.InRange(back, 0, 6);
        }

        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(0)]
        [InlineData(35)]
        [InlineData(70)]
        [InlineData(105)]
        public void ManyRandomMachinesLiveTheirStepsTwiceTheSame(int from) => LivesTwiceAndIsBooked(from, from + 35, false);

        /// <summary>
        /// [itip-biten] And with each island in substeps of its own. [itme-defteri] Open: the corners of a face have normals a hair apart, and of what they rub a
        /// couple is booked that turned nothing: 350 has 9e-8 N·s in no book (4e-7 is the most of 600 machines).
        /// </summary>
        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(300)]
        [InlineData(335)]
        public void ManyMachinesAtRatesOfTheirOwnLiveTheirStepsTwiceTheSame(int from) => LivesTwiceAndIsBooked(from, from + 35, true, 1e-6);

        /// <summary>
        /// [bekleyen-pay] Whatever the last bit is: 8, each part of it put down a millionth of a nanometre off, forty times over. In one of twelve a pass that did not settle went back to its
        /// nearest round after an axis had come to hold that gave way there, and what that axis had still to take was in no book: 5 µN·s, on one kind of machine and not on another.
        /// </summary>
        [Fact]
        public void AllThatPushesAMachineIsBookedWhateverItsLastBit()
        {
            double worst = 0;
            System.Threading.Tasks.Parallel.For(0, 40, n =>
            {
                var s = Machine(8);
                s.MultiRate = false;
                var random = new Random(n);
                double Off() => 1e-15 * (random.NextDouble() - 0.5);
                foreach (var b in s.Bodies) b.Position += new Vec3(Off(), Off(), Off());
                var began = s.BodiesMomentum().Linear;
                for (int i = 0; i < 100; i++) s.Step(1e-3);
                var left = s.BodiesMomentum().Linear - began;
                foreach (MomentumSource source in Enum.GetValues(typeof(MomentumSource))) left -= s.MomentumFrom(source);
                lock (_out) worst = Math.Max(worst, left.Length);
            });

            _out.WriteLine($"{worst:G3} N·s in no book at most");
            Assert.True(worst < 1e-10, $"{worst:G3} N·s in no book");
        }

        private static void LivesTwiceAndIsBooked(int from, int to, bool rates, double unbooked = 1e-8)
        {
            for (int seed = from; seed < to; seed++)
            {
                PhysicsScene once = Machine(seed), twice = Machine(seed);
                (once.MultiRate, twice.MultiRate, twice.LivesTwice) = (rates, rates, true);
                var began = once.BodiesMomentum().Linear;
                for (int i = 0; i < 250; i++)
                {
                    once.Step(1e-3);
                    twice.Step(1e-3);
                    foreach (var (a, b) in once.Bodies.Zip(twice.Bodies))
                        Assert.True(a.Position.Equals(b.Position) && a.Velocity.Equals(b.Velocity) && a.AngularVelocity.Equals(b.AngularVelocity),
                            $"machine {seed} in step {i}: {a.Id} {(a.Velocity - b.Velocity).Length:G3} m/s off");
                }

                var left = once.BodiesMomentum().Linear - began;
                foreach (MomentumSource source in Enum.GetValues(typeof(MomentumSource)))
                {
                    left -= once.MomentumFrom(source);
                    Assert.True((once.MomentumFrom(source) - twice.MomentumFrom(source)).Length < unbooked, $"machine {seed}: {source}'s book is another when each step is lived twice");
                }

                Assert.True(left.Length < unbooked, $"machine {seed}: {left.Length:G3} N·s in no book");
                foreach (var (a, b) in once.Joints.Zip(twice.Joints))
                {
                    double heat = a.TakeFrictionHeat();
                    Assert.Equal(heat, b.TakeFrictionHeat(), 1e-9 * (1 + Math.Abs(heat)));
                }
            }
        }

        internal static PhysicsScene Machine(int seed)
        {
            var random = new Random(seed);
            double Between(double a, double b) => a + (b - a) * random.NextDouble();
            Vec3 Way() => new Vec3(Between(-1, 1), Between(-1, 1), Between(-1, 1) + 1e-6).Normalized();
            var s = new PhysicsScene { AirDensity = random.Next(2) == 0 ? 0 : 1.2, KeepStepContacts = true, ContactHeatShare = (_, _) => 0.5 };
            var turning = new List<SceneJoint>();
            int parts = 3 + random.Next(12);
            bool hung = random.Next(2) == 0;
            for (int i = 0; i < parts; i++)
            {
                var on = i == 0 ? null : s.Bodies[Math.Max(0, i - 1 - random.Next(3))];
                var from = on?.Position ?? new Vec3(0, 0, 0.25);
                var at = from + Way() * Between(0.03, 0.06);
                double mass = 0.01 * Math.Pow(30, random.NextDouble());
                string material = new[] { "steel", "PLA", "rubber", "wood" }[random.Next(4)];
                var b = s.AddBody(random.Next(4) switch
                {
                    0 => SceneBody.Cylinder($"p{i}", Between(0.01, 0.03), Between(0.006, 0.02), mass, at, material),
                    1 => SceneBody.Sphere($"p{i}", Between(0.008, 0.02), mass, at, material),
                    _ => SceneBody.Box($"p{i}", new Vec3(Between(0.01, 0.04), Between(0.01, 0.04), Between(0.01, 0.04)), mass, at, material),
                });
                if (i == 0 && !hung || random.Next(8) == 0) continue;   // (it lies loose among them)
                var kind = random.Next(10) switch { < 5 => JointKind.Hinge, < 7 => JointKind.Slider, < 8 => JointKind.Fixed, _ => JointKind.Ball };
                var j = s.AddJoint(kind, b, on, (b.Position + from) * 0.5, Way(), $"j{i}");
                if (kind == JointKind.Fixed) j.Weld = random.Next(2) == 0;
                if (random.Next(3) > 0 && on != null) s.NoCollide.Add((b, on));
                if (kind is not (JointKind.Hinge or JointKind.Slider)) continue;
                turning.Add(j);
                double by = kind == JointKind.Slider ? 30 : 1;   // N for N·m
                if (random.Next(3) == 0) j.Friction = by * Between(0.001, 0.02);
                if (random.Next(3) == 0) (j.Lower, j.Upper) = kind == JointKind.Slider ? (-Between(0, 0.02), Between(0, 0.02)) : (-Between(0, 1), Between(0, 1));
                if (random.Next(4) == 0) (j.SpringStiffness, j.SpringDamping, j.SpringRest) = (by * by * Between(0.01, 0.5), by * by * Between(0, 1e-3), Between(-0.01, 0.01));
                switch (random.Next(6))
                {
                    case 0:
                        j.MotorTorque = by * Between(-0.02, 0.02);
                        break;
                    case 1:
                        (j.Drive, j.TargetSpeed, j.MaxTorque) = (JointDrive.Velocity, Between(-5, 5) / by, by * Between(0.01, 0.1));
                        break;
                    case 2 when kind == JointKind.Hinge:
                        (j.DriveInertia, j.DriveSpin, j.DriveRun) = (1e-6, 2e-6, Between(-50, 50));
                        break;
                }
            }

            for (int i = random.Next(3); i > 0 && turning.Count > 1; i--)
            {
                SceneJoint a = turning[random.Next(turning.Count)], b = turning[random.Next(turning.Count)];
                if (a == b || s.Couplings.Any(c => c.A == b && c.B == a || c.B == b)) continue;
                double ratio = (random.Next(2) == 0 ? 1 : -1) * 0.3 * Math.Pow(10, random.NextDouble());
                if (a.Kind != b.Kind) ratio *= a.Kind == JointKind.Hinge ? 0.02 : 50;
                s.AddCoupling(a, b, ratio).Efficiency = Between(0.7, 1);
            }

            if (random.Next(2) == 0)   // a rope over a wheel
            {
                var wheel = SceneBody.Cylinder("wheel", 0.03, 0.01, 0.05, new Vec3(0.3, 0, 0.4), "steel");
                wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                s.AddBody(wheel);
                s.AddJoint(JointKind.Hinge, wheel, null, wheel.Position, Vec3.UnitY, "pin");
                var left = s.AddBody(SceneBody.Box("left", new Vec3(0.02, 0.02, 0.02), Between(0.05, 0.2), new Vec3(0.27, 0, 0.2), "steel"));
                var right = random.Next(2) == 0 ? s.Bodies[0] : s.AddBody(SceneBody.Box("right", new Vec3(0.02, 0.02, 0.02), Between(0.05, 0.2), new Vec3(0.33, 0, 0.2), "steel"));
                var rope = new SceneTether(left, Vec3.Zero, right, Vec3.Zero) { Length = Between(0.45, 0.55), Stiffness = Between(500, 20000), Damping = Between(0.1, 2) };
                rope.Wraps.Add(new TetherWrap(wheel, Vec3.Zero, wheel.Orientation.InverseRotate(Vec3.UnitY), 0.03, 1, Between(0.05, 0.5)));
                s.Tethers.Add(rope);
            }

            foreach (var b in s.Bodies) (b.Velocity, b.AngularVelocity) = (Way() * Between(0, 0.5), Way() * Between(0, 20));
            return s;
        }

        private static PhysicsScene Build(string what)
        {
            var random = new Random(4);
            double Between(double a, double b) => a + (b - a) * random.NextDouble();
            var s = new PhysicsScene { AirDensity = 0, KeepStepContacts = true };
            switch (what)
            {
                case "chain over a drum":
                {
                    const double r = 0.02, link = 0.012;
                    var drum = SceneBody.Cylinder("drum", r, 0.02, 0.05, new Vec3(0, 0, 0.4), "steel");
                    drum.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                    drum.IsStatic = true;
                    s.AddBody(drum);
                    double rp = r + 0.0025, turn = 2 * Math.Asin(link / (2 * rp));
                    Vec3 At(double u)   // link by link: up the left side, over the drum, down the right
                    {
                        double a = Math.PI - u * turn;
                        if (a > Math.PI) return new Vec3(-rp, 0, 0.4 + u * link);
                        return a < 0 ? new Vec3(rp, 0, 0.4 + a / turn * link) : new Vec3(rp * Math.Cos(a), 0, 0.4 + rp * Math.Sin(a));
                    }

                    SceneBody? last = null;
                    for (int k = -8; k < 16; k++)
                    {
                        Vec3 a = At(k), b = At(k + 1), along = (b - a).Normalized();
                        var x = SceneBody.Box($"link{k}", new Vec3(link, 0.006, 0.004), 0.003, (a + b) * 0.5, "ice");
                        x.Orientation = Quat.FromAxisAngle(Vec3.UnitY, -Math.Atan2(along.Z, along.X));
                        s.AddBody(x);
                        if (last != null) s.AddJoint(JointKind.Hinge, x, last, a, Vec3.UnitY, $"pin{k}");
                        if (k == -8 || k == 15)
                        {
                            var end = k < 0 ? a : b;
                            var w = s.AddBody(SceneBody.Box($"load{k}", new Vec3(0.02, 0.02, 0.02), k < 0 ? 1 : 3, end - new Vec3(0, 0, 0.015), "steel"));
                            s.AddJoint(JointKind.Ball, w, x, end, Vec3.UnitY, $"hook{k}");
                            s.NoCollide.Add((w, x));
                        }

                        last = x;
                    }

                    return s;
                }

                case "heap":
                case "jointed heap":
                {
                    s.ContactHeatShare = (_, _) => 0.5;
                    var plate = s.AddBody(SceneBody.Box("plate", new Vec3(0.3, 0.3, 0.01), 1, new Vec3(0, 0, 0.005), "steel"));
                    plate.IsStatic = true;
                    for (int i = 0; i < 18; i++)
                    {
                        var at = new Vec3(Between(-0.04, 0.04), Between(-0.04, 0.04), 0.04 + 0.035 * i);
                        var q = Quat.FromAxisAngle(new Vec3(Between(-1, 1), Between(-1, 1), 1).Normalized(), Between(0, 3));
                        SceneBody Part(string name, Vec3 place)
                        {
                            var b = SceneBody.Box(name, new Vec3(Between(0.015, 0.04), Between(0.015, 0.03), Between(0.01, 0.02)), Between(0.01, 0.2), place, random.Next(2) == 0 ? "steel" : "PLA");
                            b.Orientation = q;
                            return s.AddBody(b);
                        }

                        var one = Part($"a{i}", at);
                        if (what == "heap") continue;
                        var other = Part($"b{i}", at + q.Rotate(new Vec3(0.045, 0, 0)));
                        s.AddJoint(random.Next(2) == 0 ? JointKind.Hinge : JointKind.Ball, other, one, at + q.Rotate(new Vec3(0.0225, 0, 0)), q.Rotate(Vec3.UnitZ), $"j{i}");
                    }

                    return s;
                }

                case "belt":
                {
                    s.ContactHeatShare = (_, _) => 0.5;
                    var belt = s.AddBody(SceneBody.Box("belt", new Vec3(1, 0.2, 0.02), 1, new Vec3(0, 0, -0.01), "rubber"));
                    (belt.IsStatic, belt.SurfaceVelocity) = (true, new Vec3(0.5, 0, 0));
                    for (int i = 0; i < 3; i++) s.AddBody(SceneBody.Box($"box {i}", new Vec3(0.05, 0.05, 0.03), 0.2, new Vec3(-0.3 + 0.1 * i, 0, 0.016), "wood"));
                    return s;
                }

                case "car":
                {
                    s.AirDensity = 1.2;
                    var body = s.AddBody(SceneBody.Box("body", new Vec3(0.2, 0.1, 0.03), 0.6, new Vec3(0, 0, 0.05), "PLA"));
                    for (int i = 0; i < 4; i++)
                    {
                        var at = new Vec3(i < 2 ? 0.07 : -0.07, i % 2 == 0 ? 0.065 : -0.065, 0.03);
                        var tyre = SceneBody.Cylinder($"tyre{i}", 0.03, 0.02, 0.03, at, "rubber");
                        tyre.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                        s.AddBody(tyre);
                        var axle = s.AddJoint(JointKind.Hinge, tyre, body, at, Vec3.UnitY, $"axle{i}");
                        axle.MotorTorque = 0.01 + 0.002 * i;
                        (axle.DriveInertia, axle.DriveSpin) = (1e-6, 2e-6);
                    }

                    var cart = s.AddBody(SceneBody.Box("cart", new Vec3(0.1, 0.1, 0.02), 0.3, new Vec3(0, 0.5, 0.04), "PLA"));
                    foreach (double x in new[] { -0.04, 0.04 })
                        foreach (double y in new[] { -0.05, 0.05 })
                            s.Wheels.Add(new Wheel { Body = cart, Mount = new Vec3(x, y, -0.01), Radius = 0.025, Drive = WheelDrive.Torque, DriveTorque = 2e-3 });
                    s.Propellers.Add(new Propeller { Body = cart, AngularVelocity = 300, Mount = new Vec3(0, 0, 0.03) });
                    s.AddBody(SceneBody.Sphere("ball", 0.02, 0.05, new Vec3(0.3, 0, 0.02), "steel"));
                    return s;
                }

                default:
                {
                    var a = s.AddBody(SceneBody.Box("a", new Vec3(0.03, 0.03, 0.03), 0.2, new Vec3(0, 0, 0.5), "steel"));
                    var b = s.AddBody(SceneBody.Box("b", new Vec3(0.03, 0.03, 0.03), 0.1, new Vec3(0.1, 0, 0.3), "steel"));
                    s.AddJoint(JointKind.Ball, a, null, new Vec3(0, 0, 0.6), Vec3.UnitZ, "ceiling");
                    s.Tethers.Add(new SceneTether(a, Vec3.Zero, b, Vec3.Zero) { Length = 0.2, Stiffness = 2000, Damping = 0.5 });
                    var held = s.AddBody(SceneBody.Box("held", new Vec3(0.03, 0.03, 0.03), 0.1, new Vec3(0.5, 0, 0.3), "steel"));
                    s.Holds.Add(new SceneHold(held, Vec3.UnitZ, false) { Local = new Vec3(0.01, 0, 0), Limit = 3, SpeedFrom = 0.1, SpeedTo = 0.1 });
                    return s;
                }
            }
        }
    }
}
