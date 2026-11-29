using System;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [compare] The rigid-body scenarios measured against MuJoCo 4.0.1 (same sizes, masses, friction, restitution and
    /// step; tools/compare/mujoco_cases.py). Each engine is set against the analytic answer for its own contact model:
    /// RobotWin's rolling resistance is in its references, MuJoCo's soft contacts and its spring-damper restitution are
    /// MuJoCo's. The MuJoCo values are the script's output on 2026-11-29 (1 ms step, implicitfast, elliptic cones).
    /// </summary>
    public class EngineComparisonTests
    {
        private const double G = 9.81;
        private readonly ITestOutputHelper _out;

        public EngineComparisonTests(ITestOutputHelper output) => _out = output;

        private static void Run(PhysicsScene s, double seconds, double dt = 1e-3, Action? each = null)
        {
            int n = (int)Math.Round(seconds / dt);
            for (int i = 0; i < n; i++)
            {
                s.Step(dt);
                each?.Invoke();
            }
        }

        private void Row(string name, double analytic, double robotwin, double mujoco, string unit, double tolerance)
        {
            double er = (robotwin - analytic) / analytic, em = (mujoco - analytic) / analytic;
            _out.WriteLine($"{name}: analytic {analytic:G5} {unit} · RobotWin {robotwin:G5} ({er * 100:+0.00;-0.00} %) · MuJoCo {mujoco:G5} ({em * 100:+0.00;-0.00} %)");
            Assert.True(Math.Abs(er) <= tolerance, $"{name}: RobotWin {er:P2} off the analytic answer");
        }

        [Fact]
        public void RigidBodyScenariosAgainstTheoryAndMuJoCo()
        {
            // incline: wood on wood, 30°, slides with μk
            {
                double angle = 30 * Math.PI / 180;
                var s = new PhysicsScene { Terrain = PlaneTerrain.Incline(angle), GroundMaterial = "wood" };
                var q = Quat.FromAxisAngle(Vec3.UnitY, -angle);
                var b = s.AddBody(SceneBody.Box("b", new Vec3(0.1, 0.1, 0.05), 0.3, q.Rotate(new Vec3(0, 0, 0.0249)), "wood"));
                b.Orientation = q;
                Run(s, 0.2);
                double v0 = b.Velocity.Length;
                Run(s, 0.5);
                double mu = Materials.Pair("wood", "wood").KineticFriction;
                Row("incline 30°, μk 0.30", G * (Math.Sin(angle) - mu * Math.Cos(angle)), (b.Velocity.Length - v0) / 0.5, 2.37348, "m/s²", 0.02);
            }

            // Coulomb stop: steel on concrete from 1.5 m/s
            {
                var s = new PhysicsScene { GroundMaterial = "concrete" };
                var b = s.AddBody(SceneBody.Box("b", new Vec3(0.1, 0.1, 0.04), 0.5, new Vec3(0, 0, 0.0198), "steel"));
                Run(s, 0.1);
                b.Velocity = new Vec3(1.5, 0, 0);
                double x0 = b.Position.X;
                Run(s, 1.5);
                double mu = Materials.Pair("steel", "concrete").KineticFriction;
                Row("stopping distance, μk 0.45", 1.5 * 1.5 / (2 * mu * G), b.Position.X - x0, 0.254253, "m", 0.02);
            }

            // bounce: steel ball from 0.5 m, e 0.65
            {
                var s = new PhysicsScene { GroundMaterial = "steel", AirDensity = 0 };
                double r = 0.02, h0 = 0.5;
                var b = s.AddBody(SceneBody.Sphere("ball", r, 0.033, new Vec3(0, 0, h0 + r), "steel"));
                double e = Materials.Pair("steel", "steel").Restitution;
                bool up = false;
                double apex = 0;
                Run(s, 1.2, 2.5e-4, () =>
                {
                    if (b.Velocity.Z > 0.1) up = true;
                    if (up) apex = Math.Max(apex, b.Position.Z - r);
                });
                Row("rebound height, e 0.65", e * e * h0, apex, 0.222937, "m", 0.05);
            }

            // sliding ball ends rolling at 5/7 v0 (RobotWin's rubber also has rolling resistance: a little lower)
            {
                var s = new PhysicsScene { GroundMaterial = "rubber", AirDensity = 0 };
                double r = 0.03;
                var b = s.AddBody(SceneBody.Sphere("ball", r, 0.1, new Vec3(0, 0, r - 0.0002), "rubber"));
                Run(s, 0.05);
                b.Velocity = new Vec3(2, 0, 0);
                b.AngularVelocity = Vec3.Zero;
                Run(s, 0.4, 2.5e-4);
                // it slips for 2v0/(7μk g), then rolls on against Crr·g/1.4 (MuJoCo's ball has no rolling resistance: 5/7·v0)
                var pair = Materials.Pair("rubber", "rubber");
                double slip = 2 * 2.0 / (7 * pair.KineticFriction * G);
                double analytic = 2 * 5.0 / 7 - pair.RollingResistance * G / 1.4 * (0.4 - slip);
                Row("slide to roll, 5/7·v0", analytic, b.Velocity.X, 1.423567 * analytic / (2 * 5.0 / 7), "m/s", 0.01);   // MuJoCo's error carried onto this reference
            }

            // solid cylinder rolling down 10°: (g sinθ − Crr g cosθ)/1.5 (MuJoCo: no rolling resistance, g sinθ/1.5)
            {
                double angle = 10 * Math.PI / 180;
                var s = new PhysicsScene { Terrain = PlaneTerrain.Incline(angle), GroundMaterial = "rubber", AirDensity = 0 };
                double r = 0.04;
                var tilt = Quat.FromAxisAngle(Vec3.UnitY, -angle);
                var b = s.AddBody(SceneBody.Cylinder("roller", r, 0.05, 0.4, tilt.Rotate(new Vec3(0, 0, r - 0.0002)), "steel"));
                b.Orientation = tilt * Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                Run(s, 0.2);
                double v0 = b.Velocity.Length;
                Run(s, 0.5);
                double crr = Materials.Pair("steel", "rubber").RollingResistance;
                double a = (b.Velocity.Length - v0) / 0.5, analytic = (G * Math.Sin(angle) - crr * G * Math.Cos(angle)) / 1.5;
                double mujoco = 1.133721, mujocoAnalytic = G * Math.Sin(angle) / 1.5;
                Row("rolling cylinder 10°", analytic, a, mujoco * analytic / mujocoAnalytic, "m/s²", 0.03);   // MuJoCo's error carried onto this reference
            }

            // physical pendulum, 5°
            {
                var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
                double len = 0.3, t = 0.01, m = 0.2, amp = 5 * Math.PI / 180;
                var rod = s.AddBody(SceneBody.Box("rod", new Vec3(len, t, t), m, new Vec3(len / 2, 0, 1.0)));
                var hang = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2 - amp);
                rod.Orientation = hang;
                rod.Position = new Vec3(0, 0, 1.0) + hang.Rotate(new Vec3(len / 2, 0, 0));
                var hinge = s.AddJoint(JointKind.Hinge, rod, null, new Vec3(0, 0, 1.0), Vec3.UnitY, "pivot");
                double inertia = m * (len * len + t * t) / 12 + m * len * len / 4;
                double period = 2 * Math.PI * Math.Sqrt(inertia / (m * G * len / 2)) * (1 + amp * amp / 16);
                double prev = hinge.Angle, first = -1, last = -1;
                int crossings = 0;
                Run(s, 10 * period, 1e-3, () =>
                {
                    double a = hinge.Angle - amp;
                    if (prev - amp < 0 && a >= 0)
                    {
                        if (first < 0) first = s.Time;
                        last = s.Time;
                        crossings++;
                    }

                    prev = hinge.Angle;
                });
                Row("pendulum period, 5°", period, (last - first) / (crossings - 1), 0.897778, "s", 0.005);
            }

            // torque-free asymmetric body, 5 s: what it keeps
            {
                var s = new PhysicsScene { GroundEnabled = false, Gravity = Vec3.Zero, AirDensity = 0 };
                var b = s.AddBody(SceneBody.Box("brick", new Vec3(0.3, 0.15, 0.05), 2.0));
                b.AngularVelocity = new Vec3(0.3, 0.2, 12);
                var l0 = b.SpinMomentum;
                double e0 = b.KineticEnergy;
                Run(s, 5.0);
                double dl = (b.SpinMomentum - l0).Length / l0.Length, de = Math.Abs(b.KineticEnergy - e0) / e0;
                _out.WriteLine($"free body, 5 s: |ΔL|/L RobotWin {dl:E2} · MuJoCo 5.25E-004; |ΔE|/E RobotWin {de:E2} · MuJoCo 2.13E-004");
                Assert.True(dl < 2e-3 && de < 5e-3);
            }

            // six 0.1 m boxes stacked with alternating 2 mm offsets, 3 s
            {
                var s = new PhysicsScene { GroundMaterial = "wood" };
                var boxes = Enumerable.Range(0, 6)
                    .Select(i => s.AddBody(SceneBody.Box("b" + i, new Vec3(0.1, 0.1, 0.1), 0.2, new Vec3(0.002 * (i % 2), 0, 0.05 + 0.1 * i + 0.0005 * i), "wood")))
                    .ToList();
                Run(s, 3.0);
                var top = boxes.Last();
                double vmax = boxes.Max(x => x.Velocity.Length);
                _out.WriteLine($"stack of 6, 3 s: top z RobotWin {top.Position.Z:F5} m · MuJoCo 0.54726 m (0.55 rigid); top x {top.Position.X:F5} · MuJoCo 0.00212 (placed 0.002); v max {vmax:E2} · MuJoCo 1.40E-005 m/s");
                Assert.InRange(top.Position.Z, 0.545, 0.551);
            }

            // cost: 64 boxes falling into a pile, 1 s at a 10 ms call, best of three (MuJoCo: 1 ms steps)
            {
                double best = double.PositiveInfinity;
                for (int rep = 0; rep < 3; rep++)
                {
                    var s = new PhysicsScene { GroundMaterial = "wood" };
                    for (int i = 0; i < 64; i++)
                        s.AddBody(SceneBody.Box("b" + i, new Vec3(0.05, 0.05, 0.05), 0.1, new Vec3(0.012 * (i % 8), 0.012 * (i / 8 % 8), 0.05 + 0.06 * (i / 8)), "wood"));
                    var watch = Stopwatch.StartNew();
                    for (int k = 0; k < 100; k++) s.Step(0.01);
                    best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                }

                _out.WriteLine($"64-box pile, 1 simulated s: RobotWin {best:F0} ms · MuJoCo 154 ms (this computer, same run day)");
            }
        }

        // ================================================================== circuits against ngspice

        private static string CompareLib
        {
            get
            {
                for (var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                {
                    string p = System.IO.Path.Combine(d.FullName, "CoreSim", "tests", "RobotTwin.CoreSim.Tests", "Fixtures", "Libs", "compare.lib");
                    if (System.IO.File.Exists(p)) return p;
                }

                throw new System.IO.FileNotFoundException("compare.lib not found above " + AppContext.BaseDirectory);
            }
        }

        /// <summary>One subcircuit of compare.lib built into a circuit (its pin is the node "out") and started from its operating point.</summary>
        private static (Analog.AnalogSimulator Sim, int Out) Circuit(string name, double maxStep)
        {
            var lib = Libraries.SpiceParser.ParseFile(CompareLib);
            var c = new Analog.AnalogCircuit();
            int outN = c.Node("out");
            var log = new Libraries.ImportLog();
            Libraries.SpiceCircuitBuilder.Build(lib, name, c, "X1", new[] { outN }, null, d => c.Add(d), log);
            Assert.False(log.HasErrors, log.ToString());
            var sim = new Analog.AnalogSimulator(c, new Analog.AnalogOptions { MaxStep = maxStep, AmbientTempC = 27 });   // SPICE's default TEMP
            sim.Initialize(Analog.InitialState.OperatingPoint);
            return (sim, outN);
        }

        private void Circuit(string name, double analytic, double robotwin, double ngspice, string unit, double tolerance)
        {
            double er = (robotwin - analytic) / analytic, en = (ngspice - analytic) / analytic;
            _out.WriteLine($"{name}: reference {analytic:G6} {unit} · RobotWin {robotwin:G6} ({er * 100:+0.000;-0.000} %) · ngspice-47 {ngspice:G6} ({en * 100:+0.000;-0.000} %)");
            Assert.True(Math.Abs(er) <= tolerance, $"{name}: RobotWin {er:P3} off");
        }

        [Fact]
        public void CircuitsAgainstTheoryAndNgspice()
        {
            // RC charging: 5(1 − e^(−t/RC))
            {
                var (sim, o) = Circuit("RC", 1e-6);
                double v1 = 0;
                for (int i = 0; i < 2000; i++)
                {
                    sim.Step(1e-6);
                    if (i == 999) v1 = sim.NodeVoltage(o);
                }

                Circuit("RC at 1 ms", 5 * (1 - Math.Exp(-1)), v1, 3.1606, "V", 2e-4);
                Circuit("RC at 2 ms", 5 * (1 - Math.Exp(-2)), sim.NodeVoltage(o), 4.32332, "V", 2e-4);
            }

            // series RLC: the first peak 5(1 + e^(−ζπ/√(1−ζ²))) at π/ωd
            {
                var (sim, o) = Circuit("RLC", 1e-7);
                double peak = 0, at = 0;
                for (int i = 0; i < 3000; i++)
                {
                    sim.Step(1e-7);
                    double v = sim.NodeVoltage(o);
                    if (v > peak)
                    {
                        peak = v;
                        at = sim.Time;
                    }
                }

                double zeta = 10 / 2.0 * Math.Sqrt(1e-6 / 1e-3), w0 = 1 / Math.Sqrt(1e-3 * 1e-6), wd = w0 * Math.Sqrt(1 - zeta * zeta);
                Circuit("RLC first peak", 5 * (1 + Math.Exp(-zeta * Math.PI / Math.Sqrt(1 - zeta * zeta))), peak, 8.0234, "V", 1e-3);
                Circuit("RLC time of the peak", Math.PI / wd, at, 100.616e-6, "s", 2e-3);
            }

            // half-wave rectifier: no closed form with the diode's exponential: ngspice is the reference
            {
                var (sim, o) = Circuit("RECT", 1e-5);
                double sum = 0, max = double.MinValue, min = double.MaxValue;
                int n = 0;
                for (int i = 0; i < 10000; i++)
                {
                    sim.Step(1e-5);
                    if (sim.Time < 0.08 - 1e-9) continue;
                    double v = sim.NodeVoltage(o);
                    sum += v;
                    n++;
                    max = Math.Max(max, v);
                    min = Math.Min(min, v);
                }

                Circuit("rectifier mean 80–100 ms", 8.52471, sum / n, 8.52471, "V", 5e-3);
                Circuit("rectifier peak", 9.27379, max, 9.27379, "V", 5e-3);
                Circuit("rectifier valley", 7.7645, min, 7.7645, "V", 5e-3);
            }

            // common-emitter bias point (Gummel–Poon with IS, BF, BR, VAF): ngspice is the reference
            {
                var (sim, o) = Circuit("CEAMP", 1e-5);
                for (int i = 0; i < 100; i++) sim.Step(1e-5);
                Circuit("CE collector voltage", 6.3286, sim.NodeVoltage(o), 6.3286, "V", 5e-3);
            }

            // level-1 NMOS in saturation: VD = 12 − R·KP/2·(VGS − VT)²·(1 + λ·VD) → 10/1.02
            {
                var (sim, o) = Circuit("NMOSSW", 1e-5);
                for (int i = 0; i < 100; i++) sim.Step(1e-5);
                Circuit("NMOS drain voltage", 10 / 1.02, sim.NodeVoltage(o), 9.80392, "V", 1e-3);
            }
        }
    }
}
