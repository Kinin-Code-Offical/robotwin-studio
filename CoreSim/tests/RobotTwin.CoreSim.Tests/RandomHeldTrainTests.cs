using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tutulan-takim] Random trains of gears, belts and screws, with play, stretch and lossy meshes, a motor or none, run twice:
    /// held at rest and solved every substep. Judged by what always holds: the two runs end alike, the books of energy and
    /// momentum close at every step (the steps a train is taken and let go among them), what a held train reads is what the
    /// solved one does where that is one value, and a geared cart on a slope stands or rolls as its closed form says.
    /// </summary>
    public class RandomHeldTrainTests
    {
        private readonly ITestOutputHelper _out;

        public RandomHeldTrainTests(ITestOutputHelper output) => _out = output;

        private sealed class Machine
        {
            public PhysicsScene Scene = null!;
            public SceneBody Frame = null!;
            public readonly List<(SceneBody Body, SceneJoint Joint)> Parts = new List<(SceneBody, SceneJoint)>();
            public readonly List<SceneCoupling> Ties = new List<SceneCoupling>();
            public SceneJoint? Motor;
            public string Text = "";
            public double Speed, Load1, Load2;
            public int On1, On2;
        }

        /// <summary>
        /// A frame floating free with no weight, two to five wheels on it tied in a tree of gears, belts (some with play) and
        /// stretching belts, a nut on a screw now and then, and a motor or none. <paramref name="determinate"/>: no friction, no
        /// loss, no stretch and a stiff motor of 1 N·m, so that what holds a load at rest is the motor alone.
        /// </summary>
        private static Machine Floating(int seed, bool hold, bool determinate = false)
        {
            var rng = new Random(seed * 7919 + 3);
            double In(double a, double b) => a + (b - a) * rng.NextDouble();
            var m = new Machine();
            var s = m.Scene = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0, HoldJoints = hold };
            m.Frame = SceneBody.Box("frame", new Vec3(0.3, 0.2, 0.05), 2, new Vec3(0, 0, 0.5));
            s.AddBody(m.Frame);
            int n = rng.Next(2, 6);
            var text = new List<string>();
            for (int i = 0; i < n; i++)
            {
                double x = -0.12 + 0.24 * i / Math.Max(1, n - 1);
                var b = SceneBody.Cylinder("w" + i, In(0.012, 0.022), 0.01, In(0.02, 0.1), new Vec3(x, 0, 0.54));
                s.AddBody(b);
                s.NoCollide.Add((m.Frame, b));
                var j = s.AddJoint(JointKind.Hinge, m.Frame, b, b.Position, Vec3.UnitZ, "j" + i);
                j.Friction = rng.NextDouble() < 0.25 ? 0 : In(1e-4, 3e-3);
                if (determinate) j.Friction = 0;
                m.Parts.Add((b, j));
                if (i == 0) continue;
                int to = rng.Next(0, i);
                double r = In(0.5, 3);
                int kind = rng.Next(determinate ? 2 : 3);
                var c = s.AddCoupling(m.Parts[to].Joint, j, kind == 0 ? -r : r);
                if (kind == 1 && rng.NextDouble() < 0.5) c.Backlash = In(0.005, 0.03);
                if (kind == 2) c.Stiffness = In(0.05, 2);
                if (rng.NextDouble() < 0.4) c.Efficiency = In(0.6, 0.95);
                if (determinate) c.Efficiency = 1;
                m.Ties.Add(c);
                text.Add($"{(kind == 0 ? "gear" : kind == 1 ? "belt" : "stretching belt")} {to}→{i}");
            }

            if (rng.NextDouble() < 0.5)
            {
                int on = rng.Next(0, n);
                var nut = SceneBody.Cylinder("nut", 0.01, 0.01, In(0.02, 0.2), new Vec3(m.Parts[on].Body.Position.X, 0.06, 0.54));
                s.AddBody(nut);
                s.NoCollide.Add((m.Frame, nut));
                var slide = s.AddJoint(JointKind.Slider, m.Frame, nut, nut.Position, Vec3.UnitZ, "nut");
                slide.Friction = rng.NextDouble() < 0.5 ? 0 : In(0.01, 0.5);
                var c = s.AddCoupling(m.Parts[on].Joint, slide, In(0.001, 0.004) / (2 * Math.PI));
                c.Efficiency = In(0.3, 0.9);
                if (determinate)
                {
                    c.Efficiency = 1;
                    slide.Friction = 0;
                }

                m.Parts.Add((nut, slide));
                m.Ties.Add(c);
                text.Add($"screw {on}→nut");
            }

            if (rng.NextDouble() < 0.7 || determinate)
            {
                var motor = m.Parts[rng.Next(0, n)].Joint;
                motor.Drive = JointDrive.Velocity;
                motor.TargetSpeed = 0;
                motor.MaxTorque = In(2e-3, 1e-2);
                if (rng.NextDouble() < 0.4) motor.Damping = In(1e-4, 1e-3);
                if (determinate)
                {
                    motor.Damping = 0;
                    motor.MaxTorque = 1;
                }

                m.Motor = motor;
                m.Speed = In(2, 10) * (rng.NextDouble() < 0.5 ? -1 : 1);
                text.Add($"motor on {motor.Id}");
            }

            foreach (var b in s.Bodies) b.LinearDrag = b.AngularDrag = 0;
            m.On1 = rng.Next(0, m.Parts.Count);
            m.On2 = rng.Next(0, m.Parts.Count);
            double Scale(int on) => m.Parts[on].Joint.Kind == JointKind.Slider ? 2000 : 1;   // a nut's N against a wheel's N·m
            m.Load1 = In(0.5, 6) * 1e-3 * Scale(m.On1) * (rng.NextDouble() < 0.5 ? -1 : 1);
            m.Load2 = In(0.5, 12) * 1e-3 * Scale(m.On2) * (rng.NextDouble() < 0.5 ? -1 : 1);
            m.Text = string.Join(", ", text);
            return m;
        }

        /// <summary>A load between a part and its frame along its joint: a torque pair, or a force pair with the couple that leaves the pair's moment nothing.</summary>
        private static void Load(Machine m, int on, double load)
        {
            var (body, joint) = m.Parts[on];
            if (joint.Kind == JointKind.Slider)
            {
                body.AddForce(Vec3.UnitZ * load);
                m.Frame.AddForce(Vec3.UnitZ * -load);
                m.Frame.AddTorque(-(body.Position - m.Frame.Position).Cross(Vec3.UnitZ * load));
            }
            else
            {
                body.AddTorque(Vec3.UnitZ * load);
                m.Frame.AddTorque(Vec3.UnitZ * -load);
            }
        }

        /// <summary>A stretched belt's store: ½ k s² past its play.</summary>
        private static double Stretch(Machine m)
        {
            double e = 0;
            foreach (var c in m.Ties)
            {
                if (c.Stiffness <= 0) continue;
                double s = c.Ratio * c.A.Angle - c.B.Angle - c.Offset, past = Math.Max(0, Math.Abs(s) - c.Backlash / 2);
                e += 0.5 * c.Stiffness * past * past;
            }

            return e;
        }

        private sealed class Books
        {
            public double Energy, EnergyAtChange, Momentum, Spin;
            public int Takes, Releases;
        }

        /// <summary>
        /// 3 s: standing, a load on one part, the motor asked for a speed, stopped, a larger load on another, standing. Each step,
        /// what the bodies hold less what was put in (the load's work, the joints' drives, rows and friction, the contacts' heat)
        /// and the momentum not booked to a source.
        /// </summary>
        private static Books Run(Machine m)
        {
            var s = m.Scene;
            var books = new Books();
            var sources = Enum.GetValues<MomentumSource>();
            (Vec3, Vec3) Unbooked((Vec3 Linear, Vec3 Angular) start)
            {
                var now = s.BodiesMomentum();
                Vec3 l = now.Linear - start.Linear, a = now.Angular - start.Angular;
                foreach (var src in sources)
                {
                    l -= s.MomentumFrom(src);
                    a -= s.AngularMomentumFrom(src);
                }

                return (l, a);
            }

            s.Step(1e-6);
            s.ResetMomentum();
            var start = s.BodiesMomentum();
            foreach (var j in s.Joints)
            {
                j.TakeConstraintWork();
                j.TakeDriveWork();
                j.TakeFrictionHeat();
            }

            double e0 = s.KineticEnergy() + s.PotentialEnergy() + Stretch(m), heat0 = s.ContactHeatTotal;
            var was = s.Joints.Select(j => j.Held).ToArray();
            var (l0, a0) = Unbooked(start);
            for (int k = 0; k < 3000; k++)
            {
                if (m.Motor != null) m.Motor.TargetSpeed = k >= 800 && k < 1200 ? m.Speed : 0;
                int on = k >= 300 && k < 800 ? m.On1 : k >= 1800 && k < 2500 ? m.On2 : -1;
                double load = k < 800 ? m.Load1 : m.Load2, before = on < 0 ? 0 : m.Parts[on].Joint.Angle;
                if (on >= 0) Load(m, on, load);
                s.Step(1e-3);
                double into = on < 0 ? 0 : load * (m.Parts[on].Joint.Angle - before);
                foreach (var j in s.Joints)
                {
                    var (spring, limits, rows) = j.TakeConstraintWork();
                    into += j.TakeDriveWork() + spring + limits + rows - j.TakeFrictionHeat();
                }

                into -= s.ContactHeatTotal - heat0 + s.TakeDampingWork();
                heat0 = s.ContactHeatTotal;
                double e1 = s.KineticEnergy() + s.PotentialEnergy() + Stretch(m), open = Math.Abs(e1 - e0 - into);
                e0 = e1;
                bool taken = false, letGo = false;
                for (int i = 0; i < was.Length; i++)
                {
                    bool now = s.Joints[i].Held;
                    taken |= now && !was[i];
                    letGo |= !now && was[i];
                    was[i] = now;
                }

                var (l, a) = Unbooked(start);
                books.Momentum = Math.Max(books.Momentum, (l - l0).Length);
                books.Spin = Math.Max(books.Spin, (a - a0).Length);
                (l0, a0) = (l, a);
                books.Energy = Math.Max(books.Energy, open);
                if (taken || letGo) books.EnergyAtChange = Math.Max(books.EnergyAtChange, open);
                books.Takes += taken ? 1 : 0;
                books.Releases += letGo ? 1 : 0;
            }

            return books;
        }

        /// <summary>
        /// Held and solved, the same random machine ends where the other does (a train let go a step late lags by a step's
        /// share: 0.14–0.29 % after 0.7 s of a steady load); its momentum is booked to the 1e-18 N·s, and holding opens the
        /// energy book no wider than solving does (what stays open, the same in both, is a stretching belt's own damping).
        /// [zincir-unutma] Let go, a train is solved as the never-held one is (its chains are found again), and the two runs'
        /// open energy is the same within 5 % in 23 of the 24 machines; in one (two gears and a screw, seed 13) the held run,
        /// a step behind, leaves 0.124 µJ open against 0.103 µJ. The bound is a tenth over the solved run's and 0.1 µJ, the
        /// books' round-off where millijoules move.
        /// </summary>
        [Fact]
        public void HeldAndSolvedTrainsEndAlikeAndKeepTheirBooks()
        {
            double worstEnd = 0, worstMomentum = 0, worstSpin = 0, worstShare = 0;
            int takes = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var held = Floating(seed, true);
                var solved = Floating(seed, false);
                var bh = Run(held);
                var bs = Run(solved);
                takes += bh.Takes;
                for (int i = 0; i < held.Parts.Count; i++)
                {
                    double scale = held.Parts[i].Joint.Kind == JointKind.Slider ? 1000 : 1;   // a nut's mm against a wheel's rad
                    double a = held.Parts[i].Joint.Angle * scale, b = solved.Parts[i].Joint.Angle * scale;
                    worstEnd = Math.Max(worstEnd, Math.Abs(a - b) / (0.005 * Math.Abs(b) + 1e-3));
                }

                worstMomentum = Math.Max(worstMomentum, bh.Momentum);
                worstSpin = Math.Max(worstSpin, bh.Spin);
                worstShare = Math.Max(worstShare, bh.Energy / (bs.Energy * 1.1 + 1e-7));
                _out.WriteLine($"seed {seed}: {held.Text}; taken {bh.Takes}, let go {bh.Releases}; energy open {bh.Energy:E2} J (solved {bs.Energy:E2}), at a take or a release {bh.EnergyAtChange:E2}; momentum {bh.Momentum:E1} N·s, {bh.Spin:E1} N·m·s");
            }

            _out.WriteLine($"ends apart at most {worstEnd:P0} of 0.5 % of the travel and 1 mrad; momentum {worstMomentum:E1}, spin {worstSpin:E1}; energy open at most {worstShare:P0} of 1.1 × the solved run's + 0.1 µJ");
            Assert.True(takes > 24, $"{takes} trains taken");
            Assert.True(worstEnd <= 1, $"{worstEnd:P0}");
            Assert.True(worstMomentum < 1e-15, $"{worstMomentum:E1} N·s");
            Assert.True(worstSpin < 1e-9, $"{worstSpin:E1} N·m·s");
            Assert.True(worstShare <= 1, $"{worstShare:P0}");
        }

        /// <summary>
        /// Where only a stiff motor holds (no friction, no loss, no stretch), what it and every tie carry at rest is one value:
        /// held, the train reads what the solved one does.
        /// </summary>
        [Fact]
        public void AHeldTrainReadsWhatTheSolvedOneCarries()
        {
            int held = 0;
            double worst = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                double[] Read(bool hold, out bool isHeld)
                {
                    var m = Floating(seed, hold, true);
                    for (int k = 0; k < 1000; k++)
                    {
                        if (k >= 300) Load(m, m.On1, m.Load1);
                        m.Scene.Step(1e-3);
                    }

                    isHeld = m.Parts.All(p => p.Joint.Held);
                    return new[] { m.Motor!.DriveTorque }.Concat(m.Ties.Select(t => t.Load)).ToArray();
                }

                var h = Read(true, out bool isHeld);
                var s = Read(false, out _);
                if (!isHeld) continue;   // two of them: a free wheel inside its belt's play, and a train rattling in its play
                held++;
                for (int i = 0; i < h.Length; i++) worst = Math.Max(worst, Math.Abs(h[i] - s[i]) / (1e-3 * Math.Abs(s[i]) + 1e-9));
            }

            _out.WriteLine($"{held} of 24 held; readings apart at most {worst:P0} of 0.1 % and 1 nN·m");
            Assert.True(held >= 22, $"{held}");
            Assert.True(worst <= 1, $"{worst:P0}");
        }

        /// <summary>
        /// A geared cart on a slope: four wheels on one shaft piece fixed on a still motor's rotor. It stands while the slope's pull
        /// at the wheels, m·g·sin α·R, is within what holds them, T/|r| + 4·f and the rolling resistance Crr·R·m·g·cos α; past
        /// it, it rolls at (m·g·sin α − holds/R) / (m + Σ I/R²). Held and solved, to the bit.
        /// </summary>
        [Fact]
        public void AGearedCartOnASlopeStandsOrRollsAsWhatHoldsItSays()
        {
            double worstRoll = 0;
            for (int seed = 0; seed < 16; seed++)
            {
                var rng = new Random(seed * 131 + 7);
                double In(double a, double b) => a + (b - a) * rng.NextDouble();
                double torque = In(2e-3, 1e-2), ratio = In(0.5, 3) * (rng.NextDouble() < 0.5 ? -1 : 1), friction = rng.NextDouble() < 0.3 ? 0 : In(1e-5, 2e-4);
                double factor = new[] { 0.6, 0.85, 1.15, 1.5 }[seed % 4];
                const double g = 9.80665, radius = 0.02;
                (double First, double Second, bool Held, double Accel) Run(bool hold)
                {
                    var (scene, cart, motor, shaft, axles) = GearedCart(hold, 1, ratio, torque);
                    foreach (var a in axles) a.Friction = friction;
                    double mass = scene.Bodies.Sum(b => b.Mass);
                    var wheels = axles.Select(a => a.ChildBody!).ToArray();
                    double crr = scene.GroundProperties(wheels[0].Material, 0, 0).RollingResistance, drives = torque / Math.Abs(ratio) + 4 * friction;
                    // sin α − Crr·cos α = √(1 + Crr²)·sin(α − atan Crr): the slope's pull past the rolling resistance is factor × the drives'
                    double alpha = Math.Atan(crr) + Math.Asin(factor * drives / (mass * g * radius) / Math.Sqrt(1 + crr * crr));
                    scene.Gravity = new Vec3(g * Math.Sin(alpha), 0, -g * Math.Cos(alpha));
                    double holds = drives + crr * radius * mass * g * Math.Cos(alpha);
                    double inertia = wheels.Sum(w => w.Inertia.Y) / (radius * radius) + (motor.ChildBody!.Inertia.Y + shaft.ChildBody!.Inertia.Y) / (ratio * ratio * radius * radius);
                    double accel = Math.Max(0, (mass * g * Math.Sin(alpha) - holds / radius) / (mass + inertia));
                    double x0 = 0, first = 0;
                    bool held = false;
                    for (int k = 0; k < 1500; k++)
                    {
                        scene.Step(1e-3);
                        if (k == 499) x0 = cart.Position.X;
                        if (k != 999) continue;
                        first = cart.Position.X - x0;
                        held = motor.Held && axles.All(a => a.Held);
                        x0 = cart.Position.X;
                    }

                    return (first, cart.Position.X - x0, held, accel);
                }

                var h = Run(true);
                var s = Run(false);
                // rolling at a steady acceleration over two half seconds: the second covers a·0.25 more than the first
                double a = 4 * (h.Second - h.First);
                _out.WriteLine($"seed {seed}: {factor:F2} of what holds it; 0.5–1.0 s {h.First * 1000:F4} mm (solved {s.First * 1000:F4}), held {h.Held}; rolls at {a:F4} m/s², closed form {h.Accel:F4}");
                Assert.Equal(s.First, h.First, 9);
                Assert.Equal(s.Second, h.Second, 9);
                if (factor < 1)
                {
                    Assert.True(h.Held, $"seed {seed}: standing, held");
                    Assert.True(Math.Abs(h.First) < 1e-6, $"seed {seed}: {h.First} m");
                }
                else
                {
                    worstRoll = Math.Max(worstRoll, Math.Abs(a / h.Accel - 1));
                }
            }

            _out.WriteLine($"rolling at most {worstRoll:P2} off the closed form");
            Assert.True(worstRoll < 0.01, $"{worstRoll:P2}");
        }

        /// <summary>A cart on four wheels geared or belted to a shaft piece fixed on a still motor's rotor.</summary>
        private static (PhysicsScene Scene, SceneBody Cart, SceneJoint Motor, SceneJoint Shaft, SceneJoint[] Axles) GearedCart(bool hold, double eta, double ratio, double torque)
        {
            var scene = new PhysicsScene { AirDensity = 0, HoldJoints = hold };
            var cart = SceneBody.Box("cart", new Vec3(0.2, 0.1, 0.02), 0.25, new Vec3(0, 0, 0.045));
            scene.AddBody(cart);
            SceneBody Part(SceneBody b)
            {
                scene.AddBody(b);
                scene.NoCollide.Add((cart, b));
                return b;
            }

            var rotor = Part(SceneBody.Sphere("rotor", 0.005, 0.01, new Vec3(0, -0.01, 0.045)));
            var piece = Part(SceneBody.Sphere("piece", 0.005, 0.01, new Vec3(0, 0.01, 0.045)));
            scene.NoCollide.Add((rotor, piece));
            var motor = scene.AddJoint(JointKind.Hinge, cart, rotor, rotor.Position, Vec3.UnitY, "motor");
            motor.Drive = JointDrive.Velocity;
            motor.TargetSpeed = 0;
            motor.MaxTorque = torque;
            scene.AddJoint(JointKind.Fixed, rotor, piece, new Vec3(0, 0, 0.045), Vec3.UnitY, "on").Weld = true;
            var shaft = scene.AddJoint(JointKind.Hinge, cart, piece, piece.Position, Vec3.UnitY, "shaft");
            var axles = new SceneJoint[4];
            for (int i = 0; i < 4; i++)
            {
                var at = new Vec3(i < 2 ? 0.08 : -0.08, i % 2 == 0 ? 0.07 : -0.07, 0.02);
                var wheel = Part(SceneBody.Sphere("wheel" + i, 0.02, 0.02, at));
                axles[i] = scene.AddJoint(JointKind.Hinge, cart, wheel, at, Vec3.UnitY, "axle" + i);
                scene.AddCoupling(shaft, axles[i], ratio).Efficiency = eta;
            }

            return (scene, cart, motor, shaft, axles);
        }

        /// <summary>
        /// A geared cart (meshes passing 67 %) stands 0.8 s, drives 0.4 s at 8.4 rad/s and stops. Let go from standing, its
        /// wheels' ground contacts pushed the front ones and the back ones apart (±4 mN with nothing on the cart); geared, they
        /// cannot roll it off, the squeeze grew, and the stop blew up (step 1240). Solved, it stops in 60 mm.
        /// </summary>
        [Fact]
        public void AGearedCartLetGoFromStandingStopsAsTheSolvedOneDoes()
        {
            double Drive(bool hold)
            {
                var (scene, cart, motor, _, _) = GearedCart(hold, 0.67, -1.06, 0.0124);
                for (int k = 0; k < 2000; k++)
                {
                    motor.TargetSpeed = k >= 800 && k < 1200 ? 8.4 : 0;
                    scene.Step(1e-3);
                    Assert.True(scene.KineticEnergy() < 1, $"hold {hold}: blew up at step {k}");
                }

                return cart.Position.X;
            }

            double held = Drive(true), solved = Drive(false);
            _out.WriteLine($"stopped at {held * 1000:F2} mm, solved {solved * 1000:F2} mm");
            Assert.InRange(held / solved, 0.99, 1.01);
        }

        /// <summary>
        /// [en-az-tutus] Four wheels geared to one shaft hold a cart in more ways than one: the front pair may push the back pair with any pull and nothing moves. What they
        /// push each other with was what the solver's way there had left, at the first step of the drive, and stayed for good: at a steady speed, where nothing pulls the cart
        /// at all, its wheels pushed one another with 130 mN, and the gears lost fifteen times what they had to. Of all the ways to hold it they hold it with the least.
        /// </summary>
        [Fact]
        public void TheWheelsOfAGearedCartDoNotPushEachOther()
        {
            double worst = 0, off = 0;
            for (int seed = 0; seed < 12; seed++)
            {
                double Drive(bool hold, out double squeeze)
                {
                    var rnd = new Random(seed);
                    double eta = 0.5 + 0.45 * rnd.NextDouble(), ratio = (rnd.Next(2) == 0 ? -1 : 1) * (0.5 + rnd.NextDouble()), torque = 0.01 + 0.01 * rnd.NextDouble();
                    var (scene, cart, motor, _, _) = GearedCart(hold, eta, ratio, torque);
                    var contacts = new List<ContactSample>();
                    for (int k = 0, until = 300 + rnd.Next(300); k < 2600; k++)
                    {
                        if (k == until)
                        {
                            motor.TargetSpeed = (rnd.NextDouble() * 2 - 1) * 10;
                            until = k < 1600 ? k + 50 + rnd.Next(300) : int.MaxValue;
                        }

                        scene.Step(1e-3);
                    }

                    scene.CopyContacts(contacts);
                    squeeze = contacts.Max(c => Math.Abs(c.ForceOnA.X));
                    return cart.Position.X;
                }

                double held = Drive(true, out _), solved = Drive(false, out double squeeze);
                _out.WriteLine($"seed {seed}: went {solved * 1000:F2} mm, held {held * 1000:F2} mm; its wheels push each other with {squeeze * 1000:F3} mN at a steady speed");
                worst = Math.Max(worst, squeeze);
                off = Math.Max(off, Math.Abs(solved - held));
            }

            Assert.True(worst < 1e-3, $"{worst * 1000:F1} mN");
            Assert.True(off < 1e-3, $"{off * 1000:F2} mm");
        }

        /// <summary>
        /// [zincir-unutma] While a train is held none of its joints is solved, and there are no chains. Let go, its joints and
        /// its couplings are found in their chains again, as in the cart that was never held (they were solved one by one
        /// from then on: the step without joints left the old chains "known" and none in them).
        /// </summary>
        [Fact]
        public void ATrainLetGoIsSolvedInItsChainsAgain()
        {
            var (never, _, _, _, _) = GearedCart(false, 0.67, -1.06, 0.0124);
            var (held, _, _, shaft, _) = GearedCart(true, 0.67, -1.06, 0.0124);
            for (int k = 0; k < 200; k++)
            {
                never.Step(1e-3);
                held.Step(1e-3);
            }

            Assert.True(shaft.Held, "the standing train is held");
            Assert.Equal(0, held.JointChains);
            held.HoldJoints = false;
            never.Step(1e-3);
            held.Step(1e-3);
            _out.WriteLine($"never held: {never.JointChains} joint chain(s), {never.CouplingChains} coupling chain(s); let go: {held.JointChains}, {held.CouplingChains}");
            Assert.True(never.JointChains > 0 && never.CouplingChains > 0, "the cart's joints and couplings are solved in chains");
            Assert.Equal(never.JointChains, held.JointChains);
            Assert.Equal(never.CouplingChains, held.CouplingChains);
        }

        /// <summary>The same cart, its hold ended at rest: the next step its gears still turn the wheels at their ratio and the ground pushes none of them.</summary>
        [Fact]
        public void AGearedCartLetGoAtRestStaysAtRest()
        {
            var (scene, _, _, shaft, axles) = GearedCart(true, 0.67, -1.06, 0.0124);
            var contacts = new List<ContactSample>();
            for (int k = 0; k < 800; k++)
            {
                if (k == 790) scene.HoldJoints = false;
                scene.Step(1e-3);
            }

            scene.CopyContacts(contacts);
            double off = axles.Max(a => Math.Abs(-1.06 * shaft.Speed - a.Speed)), grip = contacts.Max(c => Math.Abs(c.ForceOnA.X));
            _out.WriteLine($"off the ratio by {off:E2} rad/s, the ground's grip {grip * 1000:F2} mN");
            Assert.True(off < 1e-6, $"{off:E2} rad/s");
            Assert.True(grip < 1e-4, $"{grip * 1000:F2} mN");
        }

        /// <summary>
        /// A frictionless wheel in the middle of its belt's play, with a load on a wheel geared to the motor: nothing pulls it,
        /// so the train is held. Its weighed load is rounding (1e-26 N·m) and its share of what holds it a millionth of nothing:
        /// it was taken and let go every wait.
        /// </summary>
        [Fact]
        public void AFreeWheelInsideItsPlayIsHeldWithTheTrain()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var frame = SceneBody.Box("frame", new Vec3(0.3, 0.2, 0.05), 2, new Vec3(0, 0, 0.5));
            s.AddBody(frame);
            (SceneBody, SceneJoint) Wheel(string id, double x)
            {
                var b = SceneBody.Cylinder(id, 0.02, 0.01, 0.05, new Vec3(x, 0, 0.54));
                s.AddBody(b);
                s.NoCollide.Add((frame, b));
                return (b, s.AddJoint(JointKind.Hinge, frame, b, b.Position, Vec3.UnitZ, id));
            }

            var (_, motor) = Wheel("motor", -0.08);
            motor.Drive = JointDrive.Velocity;
            motor.TargetSpeed = 0;
            motor.MaxTorque = 1;
            var (_, free) = Wheel("free", 0);
            var (loaded, axle) = Wheel("loaded", 0.08);
            s.AddCoupling(motor, free, 1).Backlash = 0.02;
            s.AddCoupling(motor, axle, -1);
            for (int k = 0; k < 1000; k++)
            {
                loaded.AddTorque(Vec3.UnitZ * 2e-3);
                frame.AddTorque(Vec3.UnitZ * -2e-3);
                s.Step(1e-3);
            }

            _out.WriteLine($"held {motor.Held}/{free.Held}, gathered {s.WeldGroupings} times");
            Assert.True(motor.Held && free.Held);
            Assert.True(s.WeldGroupings <= 4, $"{s.WeldGroupings}");
        }

        /// <summary>A train held at rest moves the step a load past what holds it comes, as the solved one does.</summary>
        [Fact]
        public void AHeldTrainMovesTheStepItsLoadComes()
        {
            double Turned(bool hold)
            {
                var m = Floating(21, hold);
                for (int k = 0; k <= 300; k++)
                {
                    if (k == 300) Load(m, m.On1, m.Load1);
                    m.Scene.Step(1e-3);
                }

                return m.Parts[m.On1].Joint.Angle;
            }

            double held = Turned(true), solved = Turned(false);
            _out.WriteLine($"turned {held:E3} rad the step the load came, solved {solved:E3}");
            Assert.Equal(solved, held, 9);
        }
    }
}
