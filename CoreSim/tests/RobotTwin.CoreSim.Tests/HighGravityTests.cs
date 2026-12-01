using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [phys] Strong gravity (YOL_HARITASI d20-12): contacts, joints and structures at 1, 10 and 100 g against the same
    /// analytic answers as at 1 g, the times scaled by 1/√k so each scene goes through the same motion faster. The solver
    /// runs such a scene on that faster clock (PhysicsScene.GravityClock): before it, at 100 g and 1 ms substeps the five
    /// cubes fell through each other, the block slid 36 % and stopped 48 % off, and the hinge opened 0.44 mm.
    /// </summary>
    public class HighGravityTests
    {
        private const double G = 9.81;
        private readonly ITestOutputHelper _out;

        public HighGravityTests(ITestOutputHelper output) => _out = output;

        private static void Run(PhysicsScene s, double seconds, double dt = 1e-3, Action? each = null)
        {
            int n = (int)Math.Round(seconds / dt);
            for (int i = 0; i < n; i++)
            {
                s.Step(dt);
                each?.Invoke();
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(10)]
        [InlineData(100)]
        public void ContactsSlideStopAndStackAsAt1G(double k)
        {
            double g = k * G, time = 1 / Math.Sqrt(k);
            var gravity = new Vec3(0, 0, -g);

            // a wooden block sliding down a 30° wooden slope: a = g (sin θ − μk cos θ)
            double angle = 30 * Math.PI / 180;
            var s = new PhysicsScene { Terrain = PlaneTerrain.Incline(angle), GroundMaterial = "wood", AirDensity = 0, Gravity = gravity };
            var q = Quat.FromAxisAngle(Vec3.UnitY, -angle);
            var b = s.AddBody(SceneBody.Box("b", new Vec3(0.1, 0.1, 0.05), 0.3, q.Rotate(new Vec3(0, 0, 0.0249)), "wood"));
            b.Orientation = q;
            Run(s, 0.2 * time);
            double v0 = b.Velocity.Length;
            Run(s, 0.5 * time);
            double mu = Materials.Pair("wood", "wood").KineticFriction;
            double slide = (b.Velocity.Length - v0) / (0.5 * time) / (g * (Math.Sin(angle) - mu * Math.Cos(angle)));

            // a steel block stopping on concrete from 1.5·√k m/s: the same v0²/(2 μk g)
            s = new PhysicsScene { GroundMaterial = "concrete", AirDensity = 0, Gravity = gravity };
            b = s.AddBody(SceneBody.Box("b", new Vec3(0.1, 0.1, 0.04), 0.5, new Vec3(0, 0, 0.0198), "steel"));
            Run(s, 0.1 * time);
            double v = 1.5 * Math.Sqrt(k);
            b.Velocity = new Vec3(v, 0, 0);
            double x0 = b.Position.X;
            Run(s, 1.5 * time);
            mu = Materials.Pair("steel", "concrete").KineticFriction;
            double stop = (b.Position.X - x0) / (v * v / (2 * mu * g));

            // five 5 cm wooden cubes stacked: they stand, each pressed into the one below no deeper than at 1 g allows
            s = new PhysicsScene { GroundMaterial = "wood", AirDensity = 0, Gravity = gravity };
            var cubes = Enumerable.Range(0, 5).Select(i => s.AddBody(SceneBody.Box($"c{i}", new Vec3(0.05, 0.05, 0.05), 0.0625, new Vec3(0, 0, 0.025 + 0.05 * i), "wood"))).ToList();
            Run(s, 1.0);
            double drift = cubes.Max(c => Math.Sqrt(c.Position.X * c.Position.X + c.Position.Y * c.Position.Y));
            double sink = cubes.Select((c, i) => 0.025 + 0.05 * i - c.Position.Z).Max();
            double still = cubes.Max(c => c.Velocity.Length);
            double tilt = cubes.Max(c => Math.Acos(Math.Min(1, c.Orientation.Rotate(Vec3.UnitZ).Z))) * 180 / Math.PI;

            _out.WriteLine($"{k} g: slide a {slide:F4} × theory, stop {stop:F4} × theory; stack drift {drift * 1000:F3} mm, sink {sink * 1000:F3} mm, tilt {tilt:F3}°, speed {still * 1000:F3} mm/s");
            Assert.InRange(slide, 0.98, 1.02);
            Assert.InRange(stop, 0.98, 1.02);
            Assert.True(drift < 1e-3 && tilt < 0.5 && still < 1e-2, "the stack stands still");
            Assert.True(sink < 5e-5, "the cubes press into each other no deeper than at 1 g");
        }

        [Theory]
        [InlineData(1)]
        [InlineData(10)]
        [InlineData(100)]
        public void APendulumSwingsAtItsPeriodAndItsHingeHolds(double k)
        {
            double g = k * G;
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = new Vec3(0, 0, -g) };
            double len = 0.3, t = 0.01, m = 0.2, amp = 5 * Math.PI / 180;
            var rod = s.AddBody(SceneBody.Box("rod", new Vec3(len, t, t), m, new Vec3(len / 2, 0, 1.0)));
            var hang = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2 - amp);
            rod.Orientation = hang;
            rod.Position = new Vec3(0, 0, 1.0) + hang.Rotate(new Vec3(len / 2, 0, 0));
            var hinge = s.AddJoint(JointKind.Hinge, rod, null, new Vec3(0, 0, 1.0), Vec3.UnitY, "pivot");
            double inertia = m * (len * len + t * t) / 12 + m * len * len / 4;
            double period = 2 * Math.PI * Math.Sqrt(inertia / (m * g * len / 2)) * (1 + amp * amp / 16);
            double prev = hinge.Angle, first = -1, last = -1, gap = 0;
            int crossings = 0;
            double dt = Math.Min(1e-3, period / 200);
            Run(s, 10 * period, dt, () =>
            {
                double a = hinge.Angle - amp;
                if (prev - amp < 0 && a >= 0)
                {
                    if (first < 0) first = s.Time;
                    last = s.Time;
                    crossings++;
                }

                prev = hinge.Angle;
                gap = Math.Max(gap, (rod.ToWorld(hinge.LocalAnchorA) - hinge.LocalAnchorB).Length);
            });
            double measured = (last - first) / (crossings - 1);
            _out.WriteLine($"{k} g: period {measured * 1000:F3} ms (theory {period * 1000:F3}, {(measured / period - 1) * 100:+0.00;-0.00} %), step {dt * 1000:F3} ms; the hinge opens at most {gap * 1e6:F1} µm");
            Assert.InRange(measured / period, 0.99, 1.01);
            Assert.True(gap < 6e-6, $"the hinge opens {gap * 1e6:F1} µm");   // g/ω² as at 1 g
        }

        /// <summary>A clamped 300 × 25 × 2 mm steel ruler under its own weight: its sag and its root's stress grow with g as beam theory says.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(10)]
        public void AClampedRulerSagsAndCarriesItsWeightAsBeamTheorySays(double k)
        {
            const double L = 0.30, B = 0.025, H = 0.002;
            var w = new WorldDocument();
            var steel = StructuralMaterial.For("steel");
            var ruler = w.AddBody("box", L, B, H, new WorldPose { Z = 0.5 }, "steel");
            double mass = steel.Density * L * B * H;
            ruler.MassKg = mass;
            ruler.IsStatic = true;
            ruler.Parameters[WorldPhysics.FlexKey] = "true";
            ruler.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            w.Environment.Gravity = k * G;
            var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" }, null);
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            var st = p.FlexStateOf(ruler.Id)!.Value;
            double q = mass / L * k * G, moment = q * L * L / 2, stress = 6 * moment / (B * H * H);
            double sag = q * Math.Pow(L, 4) / (8 * steel.E * B * H * H * H / 12);
            _out.WriteLine($"{k} g: root σ {st.BendingStress / 1e6:F2} MPa (theory {stress / 1e6:F2}), tip {st.TipDeflection * 1000:F3} mm (theory {sag * 1000:F3}, {sag / L * 100:F1} % of its length), SF {st.SafetyFactor:F2}");
            Assert.InRange(st.BendingStress / stress, 0.97, 1.03);
            Assert.InRange(st.TipDeflection / sag, 0.97, 1.03);
            Assert.False(st.Plastic);
        }
    }
}
