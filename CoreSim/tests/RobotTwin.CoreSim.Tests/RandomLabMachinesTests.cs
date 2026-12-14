using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lab-mekanizma] Whole machines of random sizes, masses and speeds, each judged by the answer worked out by hand for it: a
    /// slider crank by its closed geometry and its energy, a serial arm by its mass matrix, a gear train by its reduced inertia, a
    /// ball that slides and then rolls by 5/7 of its speed, a top by its precession, a pendulum by its elliptic period, a
    /// two-wheeled car by its wheels. No rule knows which machine it is looking at but its own formula.
    /// </summary>
    public class RandomLabMachinesTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabMachinesTests(ITestOutputHelper output) => _out = output;

        private sealed class Dice
        {
            private readonly Random _rng;

            public Dice(int seed) => _rng = new Random(seed * 7919 + 17);

            public double In(double a, double b) => a + (b - a) * _rng.NextDouble();

            public int Of(int n) => _rng.Next(n);

            public string Material() => new[] { "steel", "aluminum", "brass", "pla", "abs" }[_rng.Next(5)];
        }

        private static PhysicsScene Space(bool gravity = false) => new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = gravity ? new Vec3(0, 0, -9.80665) : Vec3.Zero };

        private static SceneBody Free(SceneBody b)
        {
            b.LinearDrag = 0;
            b.AngularDrag = 0;
            b.DragArea = Vec3.Zero;
            return b;
        }

        private static double Kinetic(PhysicsScene s) => s.Bodies.Where(b => !b.IsStatic).Sum(b => b.KineticEnergy);

        /// <summary>
        /// Crank r, rod l, a block on a rail, a steady torque on the crank from rest: the block is at r·cos θ + √(l² − r²·sin² θ) whatever
        /// the crank does, and all the torque's work, T·θ, is in the parts' motion. A closed loop: three hinges and a slide.
        /// </summary>
        [Fact]
        public void ASliderCrankKeepsItsGeometryAndItsWork()
        {
            double worstPlace = 0, worstWork = 0, turns = 0, open = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var d = new Dice(seed);
                double r = d.In(0.02, 0.08), l = r * d.In(1.8, 5), start = d.In(-2.5, 2.5);
                var s = Space();
                var pin = new Vec3(r * Math.Cos(start), 0, r * Math.Sin(start));
                double x0 = pin.X + Math.Sqrt(l * l - pin.Z * pin.Z);
                var end = new Vec3(x0, 0, 0);
                SceneBody Bar(string id, Vec3 a, Vec3 b, double mass)
                {
                    var along = b - a;
                    var bar = Free(SceneBody.Box(id, new Vec3(along.Length, 0.01, 0.01), mass, (a + b) * 0.5, d.Material()));
                    bar.Orientation = Quat.FromAxisAngle(Vec3.UnitY, -Math.Atan2(along.Z, along.X));
                    bar.Collides = false;
                    return s.AddBody(bar);
                }

                var crank = Bar("crank", Vec3.Zero, pin, d.In(0.05, 0.4));
                var rod = Bar("rod", pin, end, d.In(0.05, 0.4));
                var block = Free(SceneBody.Box("block", new Vec3(0.03, 0.03, 0.03), d.In(0.1, 2), end, d.Material()));
                block.Collides = false;
                s.AddBody(block);
                var main = s.AddJoint(JointKind.Hinge, crank, null, Vec3.Zero, -Vec3.UnitY, "main");   // −y: θ from x towards z
                s.AddJoint(JointKind.Hinge, rod, crank, pin, Vec3.UnitY, "pin");
                s.AddJoint(JointKind.Hinge, rod, block, end, Vec3.UnitY, "wrist");
                s.AddJoint(JointKind.Slider, block, null, end, Vec3.UnitX, "rail");
                // its crank alone would be at 60 rad/s in a fifth of a second to half a second: hundreds of steps of the solver
                double torque = (crank.Inertia.Y + crank.Mass * r * r / 4 + (rod.Mass + block.Mass) * r * r / 2) * 60 / d.In(0.2, 0.5);
                main.MotorTorque = torque;
                for (int i = 0; i < 1500 && Math.Abs(main.Speed) < 60; i++)
                {
                    s.Step(1e-3);
                    double th = start + main.Angle, x = r * Math.Cos(th) + Math.Sqrt(l * l - r * r * Math.Sin(th) * Math.Sin(th));
                    worstPlace = Math.Max(worstPlace, Math.Abs(block.Position.X - x));
                    open = Math.Max(open, s.Joints.Max(PhysicsScene.JointDrift));
                    if (Math.Abs(main.Angle) > 1) worstWork = Math.Max(worstWork, Math.Abs(Kinetic(s) / (torque * main.Angle) - 1));
                }

                turns = Math.Max(turns, Math.Abs(main.Angle) / (2 * Math.PI));
            }

            _out.WriteLine($"slider cranks: the block off its place by {worstPlace * 1e6:F1} µm, the work off by {worstWork:P2}; up to {turns:F1} turns, the joints open {open * 1e6:F1} µm");
            Assert.True(worstPlace < 2e-6, $"{worstPlace * 1e6:F1} µm");
            Assert.True(worstWork < 0.02, $"{worstWork:P2}");   // (a steady push's work over some hundred steps)
        }

        /// <summary>
        /// What is known to pull at a joint opens it by nothing: a weight hung on it, a chain of them, a motor turning a light crank held
        /// at both ends. It opened by the parts' free acceleration over (2π·240 Hz)², 4 µm for any hanging weight and 0.2 mm at
        /// the crank, whose second hinge then read 2100 N where it carries 10.
        /// </summary>
        [Fact]
        public void AJointDoesNotOpenUnderWhatPullsAtIt()
        {
            double open = 0;
            for (int seed = 0; seed < 20; seed++)
            {
                var d = new Dice(seed);
                var s = Space(gravity: true);
                double length = d.In(0.03, 0.2), mass = d.In(0.02, 0.5);
                if (seed % 2 == 0)
                {
                    // links hung from each other, the lowest the heaviest
                    var at = Vec3.Zero;
                    SceneBody? above = null;
                    for (int i = 0; i < 4; i++)
                    {
                        var link = Free(SceneBody.Box("link" + i, new Vec3(0.01, 0.01, length), mass * (i == 3 ? 20 : 1), at - new Vec3(0, 0, length / 2), d.Material()));
                        link.Collides = false;
                        s.AddBody(link);
                        if (above == null) s.AddJoint(JointKind.Hinge, link, null, at, Vec3.UnitY, "j0");
                        else s.AddJoint(JointKind.Hinge, link, above, at, Vec3.UnitY, "j" + i);
                        above = link;
                        at -= new Vec3(0, 0, length);
                    }
                }
                else
                {
                    var crank = Free(SceneBody.Box("crank", new Vec3(length, 0.01, 0.01), mass, new Vec3(length / 2, 0, 0), d.Material()));
                    crank.Collides = false;
                    s.AddBody(crank);
                    s.AddJoint(JointKind.Hinge, crank, null, Vec3.Zero, Vec3.UnitY, "near").MotorTorque = d.In(-2, 2);
                    s.AddJoint(JointKind.Hinge, crank, null, new Vec3(length, 0, 0), Vec3.UnitY, "far");
                }

                for (int i = 0; i < 200; i++) s.Step(1e-3);
                open = Math.Max(open, s.Joints.Max(PhysicsScene.JointDrift));
                if (seed % 2 == 0) continue;
                double carried = Math.Abs(s.Joints[0].MotorTorque) / length + mass * 9.80665 / 2;
                foreach (var j in s.Joints) Assert.True(j.ReactionForce.Length < 1.02 * carried, $"{j.Id} carries {j.ReactionForce.Length:F1} N of at most {carried:F1}");
            }

            _out.WriteLine($"loaded joints: open by at most {open * 1e6:F3} µm");
            Assert.True(open < 1e-7, $"{open * 1e6:F2} µm");
        }

        /// <summary>
        /// An arm of three to seven links in space, its hinges' axes, links and motors' torques drawn at random, let go from rest: its
        /// joints' accelerations are M(q)⁻¹·(τ − g(q)), M and g from the links' Jacobians.
        /// </summary>
        [Fact]
        public void ASerialArmStartsAsItsMassMatrixSays()
        {
            double worst = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var d = new Dice(seed);
                int n = 3 + d.Of(5);
                var s = Space(gravity: true);
                var at = Vec3.Zero;
                var bodies = new List<SceneBody>();
                var joints = new List<SceneJoint>();
                for (int i = 0; i < n; i++)
                {
                    var axis = new Vec3(d.In(-1, 1), d.In(-1, 1), d.In(-1, 1)).Normalized();
                    var along = new Vec3(d.In(-1, 1), d.In(-1, 1), d.In(-0.4, 1)).Normalized();
                    double length = d.In(0.05, 0.3);
                    var b = Free(SceneBody.Box("link" + i, new Vec3(length, d.In(0.02, 0.06), d.In(0.02, 0.06)), d.In(0.1, 2) / (1 + 0.3 * i), at + along * (length / 2), d.Material()));
                    var turn = Vec3.UnitX.Cross(along);
                    b.Orientation = turn.Length < 1e-9 ? Quat.Identity : Quat.FromAxisAngle(turn.Normalized(), Math.Acos(Math.Max(-1, Math.Min(1, along.X))));
                    b.Collides = false;
                    s.AddBody(b);
                    var j = i == 0 ? s.AddJoint(JointKind.Hinge, b, null, at, axis, "j0") : s.AddJoint(JointKind.Hinge, bodies[i - 1], b, at, axis, "j" + i);
                    j.MotorTorque = d.In(-2, 2) / (1 + i);
                    bodies.Add(b);
                    joints.Add(j);
                    at += along * length;
                }

                // M = Σ m·Jv'Jv + Jw'·I·Jw; the weight's torque Σ m·g·Jv
                var m = new double[n, n + 1];
                for (int b = 0; b < n; b++)
                {
                    var body = bodies[b];
                    var inertia = Mat3.RotatedDiagonal(body.Orientation * body.PrincipalAxes, body.Inertia);
                    var jv = new Vec3[b + 1];
                    var jw = new Vec3[b + 1];
                    for (int k = 0; k <= b; k++) (jw[k], jv[k]) = (joints[k].WorldAxis, joints[k].WorldAxis.Cross(body.Position - joints[k].WorldAnchor));
                    for (int p = 0; p <= b; p++)
                    {
                        for (int q = 0; q <= b; q++) m[p, q] += body.Mass * jv[p].Dot(jv[q]) + jw[p].Dot(inertia * jw[q]);
                        m[p, n] += body.Mass * s.Gravity.Dot(jv[p]);
                    }
                }

                for (int p = 0; p < n; p++) m[p, n] += joints[p].MotorTorque;
                for (int p = 0; p < n; p++)   // Gauss
                {
                    int best = Enumerable.Range(p, n - p).OrderByDescending(q => Math.Abs(m[q, p])).First();
                    for (int c = 0; c <= n; c++) (m[p, c], m[best, c]) = (m[best, c], m[p, c]);
                    for (int q = 0; q < n; q++)
                    {
                        if (q == p) continue;
                        double f = m[q, p] / m[p, p];
                        for (int c = p; c <= n; c++) m[q, c] -= f * m[p, c];
                    }
                }

                const double dt = 1e-5;
                for (int i = 0; i < 10; i++) s.Step(dt);
                double size = Enumerable.Range(0, n).Max(p => Math.Abs(m[p, n] / m[p, p]));
                for (int p = 0; p < n; p++) worst = Math.Max(worst, Math.Abs(joints[p].Speed / (10 * dt) - m[p, n] / m[p, p]) / size);
            }

            _out.WriteLine($"serial arms of 3–7 links: the joints' accelerations off by {worst:P3} of the largest");
            Assert.True(worst < 0.01, $"{worst:P2}");
        }

        /// <summary>Two to five gears in mesh, a steady torque on the first: each turns at its teeth's ratio, the other way, and the first speeds up at T/Σ I·(z₁/z)².</summary>
        [Fact]
        public void AGearTrainTurnsItsReducedInertia()
        {
            double worstSpeed = 0, worstPush = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var d = new Dice(seed);
                int n = 2 + d.Of(4);
                double module = d.In(0.0008, 0.003), x = 0, reduced = 0, torque = d.In(0.01, 1);
                var s = Space();
                int[] teeth = Enumerable.Range(0, n).Select(_ => 12 + d.Of(50)).ToArray();
                var hinges = new SceneJoint[n];
                for (int i = 0; i < n; i++)
                {
                    double r = module * teeth[i] / 2;
                    if (i > 0) x += module * (teeth[i - 1] + teeth[i]) / 2;
                    double width = d.In(0.005, 0.02);
                    var g = Free(SceneBody.Cylinder("gear" + i, r, width, Math.PI * r * r * width * d.In(1200, 7800), new Vec3(x, 0, 0), d.Material()));
                    g.Collides = false;
                    s.AddBody(g);
                    hinges[i] = s.AddJoint(JointKind.Hinge, g, null, g.Position, Vec3.UnitZ, "shaft" + i);
                    if (i > 0) s.AddCoupling(hinges[i - 1], hinges[i], -teeth[i - 1] / (double)teeth[i]);
                    reduced += g.Inertia.Z * Math.Pow(teeth[0] / (double)teeth[i], 2);
                }

                hinges[0].MotorTorque = torque;
                double time = Math.Min(0.5, 40 * reduced / torque);
                int steps = Math.Max(20, (int)(time / 1e-3));
                for (int i = 0; i < steps; i++) s.Step(time / steps);
                worstPush = Math.Max(worstPush, Math.Abs(hinges[0].Speed / (torque / reduced * time) - 1));
                for (int i = 1; i < n; i++)
                    worstSpeed = Math.Max(worstSpeed, Math.Abs(hinges[i].Speed / hinges[0].Speed / ((i % 2 == 0 ? 1 : -1) * teeth[0] / (double)teeth[i]) - 1));
            }

            _out.WriteLine($"gear trains of 2–5: speeds off their ratio by {worstSpeed:E1}, the first gear's acceleration by {worstPush:P3}");
            Assert.True(worstSpeed < 1e-4, $"{worstSpeed:E2}");
            Assert.True(worstPush < 0.005, $"{worstPush:P3}");
        }

        /// <summary>A ball sent sliding over a floor without spin: friction brakes it and turns it until it rolls, at 5/7 of its speed whatever the friction, the mass or the size.</summary>
        [Fact]
        public void ASlidingBallEndsRollingAtFiveSevenths()
        {
            double worst = 0, slip = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var d = new Dice(seed);
                double r = d.In(0.01, 0.06), v = d.In(0.3, 4);
                var s = new PhysicsScene { AirDensity = 0, Gravity = new Vec3(0, 0, -9.80665) };
                var ball = Free(SceneBody.Sphere("ball", r, d.In(0.02, 2), new Vec3(0, 0, r), d.Material()));
                ball.Velocity = new Vec3(v, 0, 0);
                s.AddBody(ball);
                double last = double.NaN;
                for (int i = 0; i < 6000; i++)
                {
                    s.Step(1e-3);
                    if (Math.Abs(ball.Velocity.X - ball.AngularVelocity.Y * r) < 1e-3 * v)
                    {
                        last = ball.Velocity.X;   // the moment it rolls (from here on its rolling resistance brakes it)
                        break;
                    }
                }

                worst = Math.Max(worst, double.IsNaN(last) ? 1 : Math.Abs(last / (v * 5 / 7) - 1));
                slip = Math.Max(slip, Math.Abs(ball.Position.Z - r) / r);
            }

            _out.WriteLine($"sliding balls: rolling at 5/7 of their speed within {worst:P2}");
            Assert.True(worst < 0.01, $"{worst:P2}");
        }

        /// <summary>
        /// A top on its point, spinning fast, let go at its steady precession: I₃·ω₃·Ω − I₁·Ω²·cos θ = m·g·d for its slow turn Ω
        /// (I₁ about the point, ω₃ its whole spin about its axis). It goes on round at that rate, its tilt held.
        /// </summary>
        [Fact]
        public void ATopGoesRoundAtItsPrecession()
        {
            double worstRate = 0, worstTilt = 0;
            for (int seed = 0; seed < 16; seed++)
            {
                var dice = new Dice(seed);
                double r = dice.In(0.02, 0.06), h = dice.In(0.005, 0.02), mass = dice.In(0.05, 0.5), arm = dice.In(0.03, 0.08), tilt = dice.In(0.2, 1.2), spin = dice.In(200, 600);
                var s = Space(gravity: true);
                var lean = Quat.FromAxisAngle(Vec3.UnitY, tilt);
                var axis = lean.Rotate(Vec3.UnitZ);
                var disc = Free(SceneBody.Cylinder("top", r, h, mass, axis * arm, "brass"));
                disc.Orientation = lean;
                disc.Collides = false;
                s.AddBody(disc);
                s.AddJoint(JointKind.Ball, disc, null, Vec3.Zero, Vec3.UnitZ, "point");
                double i3 = disc.Inertia.Z, i1 = disc.Inertia.X + mass * arm * arm, weight = mass * 9.80665 * arm;
                // I₁·cos θ·Ω² − I₃·ω₃·Ω + m·g·d = 0, its slow root
                double a = i1 * Math.Cos(tilt), b = i3 * spin, disk = b * b - 4 * a * weight;
                if (disk < 0.2 * b * b) continue;   // not fast enough to stand steady
                double rate = 2 * weight / (b + Math.Sqrt(disk));
                var turn = new Vec3(0, 0, rate);
                disc.AngularVelocity = axis * (spin - rate * Math.Cos(tilt)) + turn;
                disc.Velocity = disc.AngularVelocity.Cross(disc.Position);
                double time = Math.Min(2, 2 * Math.PI / rate), angle = 0, was = 0;
                int steps = (int)(time / 1e-3);
                for (int i = 0; i < steps; i++)
                {
                    s.Step(1e-3);
                    double now = Math.Atan2(disc.Position.Y, disc.Position.X), step = now - was;
                    if (step > Math.PI) step -= 2 * Math.PI;
                    if (step < -Math.PI) step += 2 * Math.PI;
                    angle += step;
                    was = now;
                    worstTilt = Math.Max(worstTilt, Math.Abs(Math.Acos(Math.Max(-1, Math.Min(1, disc.Position.Z / disc.Position.Length))) - tilt));
                }

                worstRate = Math.Max(worstRate, Math.Abs(angle / (steps * 1e-3) / rate - 1));
            }

            _out.WriteLine($"tops: the precession off by {worstRate:P2}, the tilt by {worstTilt * 180 / Math.PI:F2}°");
            Assert.True(worstRate < 0.02, $"{worstRate:P2}");
            Assert.True(worstTilt < 0.02, $"{worstTilt:F4} rad");
        }

        /// <summary>A plate hung from a random point, swung up to 120°: its period is 4·K(sin θ₀/2)·√(I/(m·g·d)).</summary>
        [Fact]
        public void ACompoundPendulumSwingsItsEllipticPeriod()
        {
            double worst = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var d = new Dice(seed);
                var size = new Vec3(d.In(0.02, 0.3), d.In(0.005, 0.03), d.In(0.02, 0.3));
                double mass = d.In(0.05, 3), reach = d.In(0.02, 0.2), swing = d.In(0.1, 2.1);
                var s = Space(gravity: true);
                var plate = Free(SceneBody.Box("plate", size, mass, Quat.FromAxisAngle(Vec3.UnitY, swing).Rotate(new Vec3(0, 0, -reach)), d.Material()));
                plate.Orientation = Quat.FromAxisAngle(Vec3.UnitY, swing);
                plate.Collides = false;
                s.AddBody(plate);
                var hinge = s.AddJoint(JointKind.Hinge, plate, null, Vec3.Zero, Vec3.UnitY, "pin");
                double k = Math.Sin(swing / 2), a = 1, g = Math.Sqrt(1 - k * k);
                for (int i = 0; i < 20; i++) (a, g) = ((a + g) / 2, Math.Sqrt(a * g));
                double period = 4 * Math.PI / (2 * a) * Math.Sqrt((plate.Inertia.Y + mass * reach * reach) / (mass * 9.80665 * reach));
                double first = double.NaN, last = double.NaN, before = hinge.Speed;
                int crossings = 0;
                for (int i = 1; i * 1e-3 < 4.2 * period; i++)
                {
                    s.Step(1e-3);
                    double at = plate.Position.X, v = hinge.Speed;   // (it passes the bottom)
                    if (i > 1 && Math.Sign(at) != Math.Sign(before) && before != 0)
                    {
                        double t = 1e-3 * (i - 1 + before / (before - at));
                        if (crossings++ == 0) first = t;
                        last = t;
                    }

                    before = at;
                    _ = v;
                }

                double measured = (last - first) / (crossings - 1) * 2;
                worst = Math.Max(worst, Math.Abs(measured / period - 1));
            }

            _out.WriteLine($"compound pendulums up to 120°: the period off by {worst:P3}");
            Assert.True(worst < 0.005, $"{worst:P3}");
        }

        /// <summary>
        /// A car on two driven wheels and a smooth ball: it goes at r·(ω₁ + ω₂)/2 and turns at r·(ω₂ − ω₁)/b, b between the wheels.
        /// </summary>
        [Fact]
        public void ATwoWheeledCarGoesAsItsWheelsTurn()
        {
            double worstSpeed = 0, worstTurn = 0;
            for (int seed = 0; seed < 16; seed++)
            {
                var d = new Dice(seed);
                double r = d.In(0.02, 0.05), track = d.In(0.1, 0.25), width = d.In(0.004, 0.012), w1 = d.In(2, 12), w2 = d.In(2, 12), ball = r * 0.5;
                var s = new PhysicsScene { AirDensity = 0, Gravity = new Vec3(0, 0, -9.80665) };
                var body = Free(SceneBody.Box("body", new Vec3(0.16, track * 0.7, 0.02), d.In(0.2, 2), new Vec3(0.02, 0, r + 0.005), "pla"));
                s.AddBody(body);
                var left = Free(SceneBody.Cylinder("left", r, width, 0.03, new Vec3(0, track / 2, r), "rubber"));
                var right = Free(SceneBody.Cylinder("right", r, width, 0.03, new Vec3(0, -track / 2, r), "rubber"));
                foreach (var wheel in new[] { left, right })
                {
                    wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, -Math.PI / 2);
                    s.AddBody(wheel);
                }

                var caster = Free(SceneBody.Sphere("caster", ball, 0.01, new Vec3(0.08, 0, ball), "ptfe"));
                s.AddBody(caster);
                s.AddJoint(JointKind.Ball, caster, body, caster.Position, Vec3.UnitZ, "socket");
                foreach (var (wheel, speed) in new[] { (left, w1), (right, w2) })
                {
                    var j = s.AddJoint(JointKind.Hinge, body, wheel, wheel.Position, Vec3.UnitY, wheel.Id);
                    j.Drive = JointDrive.Velocity;
                    j.TargetSpeed = speed;
                    j.MaxTorque = 5;
                }

                for (int i = 0; i < 700; i++) s.Step(1e-3);
                double yaw = 0, path = 0;
                var was = body.Orientation.Rotate(Vec3.UnitX);
                for (int i = 0; i < 1000; i++)
                {
                    s.Step(1e-3);
                    var now = body.Orientation.Rotate(Vec3.UnitX);
                    yaw += Math.Asin(Math.Max(-1, Math.Min(1, was.Cross(now).Z)));
                    was = now;
                    var axle = (left.Velocity + right.Velocity) * 0.5;
                    path += axle.Dot(now) * 1e-3;
                }

                double v = r * (w1 + w2) / 2, rate = r * (w2 - w1) / track;
                worstSpeed = Math.Max(worstSpeed, Math.Abs(path / v - 1));
                worstTurn = Math.Max(worstTurn, Math.Abs(yaw - rate) / Math.Max(Math.Abs(rate), v / track * 0.2));
            }

            _out.WriteLine($"two-wheeled cars: speed off by {worstSpeed:P2}, the turn by {worstTurn:P2}");
            Assert.True(worstSpeed < 0.02, $"{worstSpeed:P2}");
            Assert.True(worstTurn < 0.05, $"{worstTurn:P2}");
        }
    }
}
