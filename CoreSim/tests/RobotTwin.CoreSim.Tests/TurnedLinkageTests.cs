using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fazla-yon] A linkage does the same whichever way the whole of it is turned: its parts go where the upright one's do and its pins carry what its pins carry.
    /// What a closed loop holds twice was asked along the world's axes, and in a plane a few mrad off one of them the pins took 10⁵ N or threw the linkage away.
    /// </summary>
    public class TurnedLinkageTests
    {
        private readonly ITestOutputHelper _out;

        public TurnedLinkageTests(ITestOutputHelper output) => _out = output;

        /// <summary>A linkage in the plane of x and y, all of it turned by <see cref="Turn"/>.</summary>
        private sealed class Linkage
        {
            public readonly PhysicsScene Scene;
            public readonly List<SceneBody> Bars = new List<SceneBody>();
            public readonly List<SceneJoint> Pins = new List<SceneJoint>();
            public readonly Quat Turn;

            public Linkage(Quat turn, double gravity)
            {
                Turn = turn;
                Scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false, MultiRate = true, Gravity = turn.Rotate(new Vec3(0, -gravity, 0)) };
            }

            public SceneBody Bar(string id, Vec3 a, Vec3 b, double mass)
            {
                var d = b - a;
                var bar = SceneBody.Box(id, new Vec3(d.Length, 0.008, 0.004), mass, Turn.Rotate((a + b) * 0.5), "steel");
                bar.Orientation = Turn * Quat.FromAxisAngle(Vec3.UnitZ, Math.Atan2(d.Y, d.X));
                bar.Collides = false;
                bar.LinearDamping = bar.AngularDamping = 0;
                Bars.Add(Scene.AddBody(bar));
                return bar;
            }

            public SceneJoint Pin(SceneBody a, SceneBody? b, Vec3 at)
            {
                Pins.Add(Scene.AddJoint(JointKind.Hinge, a, b, Turn.Rotate(at), Turn.Rotate(Vec3.UnitZ)));
                return Pins[^1];
            }

            public void Spin(SceneBody b, Vec3 about, double by)
            {
                b.AngularVelocity = Turn.Rotate(Vec3.UnitZ * by);
                b.Velocity = b.AngularVelocity.Cross(b.Position - Turn.Rotate(about));
            }

            public Vec3 Back(Vec3 v) => Turn.Conjugate.Rotate(v);

            public Vec3[] Places() => Bars.Select(b => Back(b.Position)).ToArray();

            public double Motion() => Bars.Sum(b => b.KineticEnergy);
        }

        /// <summary>Planes a little off the world's own, and any.</summary>
        private static IEnumerable<Quat> Turns()
        {
            foreach (double t in new[] { 0, 0.001, 0.003, 0.01, 0.03, 0.1, 0.3 })
            {
                yield return Quat.FromAxisAngle(new Vec3(0.6, 0, 0.8), t) * Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);
                yield return Quat.FromAxisAngle(new Vec3(0, 0.6, 0.8), t) * Quat.FromAxisAngle(Vec3.UnitX, -Math.PI / 2);
            }

            var rnd = new Random(3);
            for (int i = 0; i < 16; i++)
            {
                var a = new Vec3(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5);
                yield return Quat.FromAxisAngle(a.Normalized(), rnd.NextDouble() * (i % 2 == 0 ? 0.1 : 6));
            }
        }

        [Fact]
        public void AFourBarCarriesTheSameWhicheverWayItsPlaneLies()
        {
            var (places, loads, _) = Run(Quat.Identity);
            double off = 0, more = 0, across = 0;
            foreach (var turn in Turns())
            {
                var (at, load, side) = Run(turn);
                for (int i = 0; i < at.Length; i++) off = Math.Max(off, (at[i] - places[i]).Length);
                for (int i = 0; i < load.Length; i++) more = Math.Max(more, Math.Abs(load[i] / loads[i] - 1));
                across = Math.Max(across, side);
            }

            _out.WriteLine($"{1e6 * off:G3} µm off, pins {100 * more:G3} % off {loads.Max():F1} N, {across:G3} N across the plane");
            Assert.True(off < 1e-8, $"{1e6 * off:G3} µm off");
            Assert.True(more < 1e-6, $"{100 * more:G3} % off");
            Assert.True(across < 1e-6, $"{across:G3} N across the plane");   // (2.2 kN before, or none at all: it was thrown to nowhere)

            static (Vec3[] Places, double[] Loads, double Across) Run(Quat turn)
            {
                var l = new Linkage(turn, 9.81);
                Vec3 o = Vec3.Zero, a = new Vec3(0, 0.04, 0), g = new Vec3(0.1, 0, 0), b = Meet(a, 0.12, g, 0.08);
                var ground = l.Bar("ground", o, g, 1);
                ground.IsStatic = true;
                SceneBody crank = l.Bar("crank", o, a, 0.02), coupler = l.Bar("coupler", a, b, 0.05), rocker = l.Bar("rocker", g, b, 0.04);
                var main = l.Pin(ground, crank, o);
                l.Pin(crank, coupler, a);
                l.Pin(ground, rocker, g);
                l.Pin(coupler, rocker, b);
                (main.Drive, main.TargetSpeed, main.MaxTorque) = (JointDrive.Velocity, 20, 5);
                var loads = new double[l.Pins.Count];
                double across = 0;
                for (int i = 0; i < 300; i++)
                {
                    l.Scene.Step(1e-3);
                    for (int j = 0; j < loads.Length; j++)
                    {
                        var f = l.Back(l.Pins[j].ReactionForce);
                        loads[j] = Math.Max(loads[j], f.Length);
                        if (!(Math.Abs(f.Z) <= across)) across = Math.Abs(f.Z);
                    }
                }

                return (l.Places(), loads, across);
            }
        }

        /// <summary>
        /// Through its change points a parallelogram goes on its momentum, the pin's weak way let go there. Along the world's axes that way was let go with half of
        /// the strong one, or neither was: turned, it lost up to 98 % of its energy in a second, and with a third bar between it could double it.
        /// </summary>
        [Theory]
        [InlineData(false, 10)]
        [InlineData(false, 100)]
        [InlineData(true, 100)]
        public void AParallelogramKeepsItsEnergyWhicheverWayItsPlaneLies(bool third, double speed)
        {
            var (places, _) = Run(Quat.Identity);
            double off = 0, most = 0;
            foreach (var turn in Turns())
            {
                var (at, energy) = Run(turn);
                for (int i = 0; i < at.Length; i++) off = Math.Max(off, (at[i] - places[i]).Length);
                if (!(energy <= most)) most = energy;
            }

            _out.WriteLine($"{(third ? "three bars" : "two")} at {speed} rad/s: energy {100 * most:G3} % off, {1e3 * off:G3} mm");
            Assert.True(most < 2e-4, $"energy {100 * most:G3} % off");
            Assert.True(off < 1e-8, $"{1e3 * off:G3} mm off");

            (Vec3[] Places, double Energy) Run(Quat turn)
            {
                var l = new Linkage(turn, 0);
                Vec3 o = Vec3.Zero, a = new Vec3(0.03 * Math.Cos(1), 0.03 * Math.Sin(1), 0), g = new Vec3(0.08, 0, 0), b = g + a;
                SceneBody crank = l.Bar("crank", o, a, 0.02), coupler = l.Bar("coupler", a, b, 0.05), rocker = l.Bar("rocker", g, b, 0.02);
                l.Pin(crank, null, o);
                l.Pin(crank, coupler, a);
                l.Pin(rocker, null, g);
                l.Pin(coupler, rocker, b);
                l.Spin(crank, o, speed);
                l.Spin(rocker, g, speed);
                var goes = (Vec3.UnitZ * speed).Cross(a);
                coupler.Velocity = turn.Rotate(goes);
                if (third)
                {
                    var bar = l.Bar("third", a * 0.5, g + a * 0.5, 0.03);
                    l.Pin(crank, bar, a * 0.5);
                    l.Pin(rocker, bar, g + a * 0.5);
                    bar.Velocity = turn.Rotate(goes * 0.5);
                }

                double given = l.Motion(), most = 0;
                for (int i = 0; i < 600; i++)
                {
                    l.Scene.Step(1e-3);
                    double by = Math.Abs(l.Motion() / given - 1);
                    if (!(by <= most)) most = by;
                }

                return (l.Places(), most);
            }
        }

        /// <summary>
        /// Two hinges across each other hold two parts altogether, and what one is turned by the other's rows carry: about as much, not a thousand times that against
        /// each other. (Turned by 1.2 mrad the second's first row was a repeat of the first's but for a millionth, and held instead of the one that does.)
        /// </summary>
        [Fact]
        public void TwoHingesAcrossEachOtherCarryWhatTheyAreTurnedBy()
        {
            double most = 0;
            foreach (double t in new[] { 0, 0.0005, 0.0012, 0.002, 0.005, 0.02, 0.1, 0.5 })
            {
                var turn = Quat.FromAxisAngle(new Vec3(0.48, 0.6, 0.64), t);
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
                var a = SceneBody.Box("motor", new Vec3(0.04, 0.02, 0.02), 0.03, Vec3.Zero, "steel");
                var b = SceneBody.Box("wheel", new Vec3(0.02, 0.05, 0.05), 0.02, turn.Rotate(new Vec3(0.04, 0, 0)), "steel");
                a.Orientation = b.Orientation = turn;
                a.Collides = b.Collides = false;
                s.AddBody(a);
                s.AddBody(b);
                var shaft = s.AddJoint(JointKind.Hinge, a, b, turn.Rotate(new Vec3(0.03, 0, 0)), turn.Rotate(Vec3.UnitX), "shaft");
                var jam = s.AddJoint(JointKind.Hinge, a, b, turn.Rotate(new Vec3(0.03, 0.02, 0)), turn.Rotate(Vec3.UnitY), "jam");
                shaft.MotorTorque = 0.35;
                for (int i = 0; i < 100; i++)
                {
                    s.Step(1e-3);
                    most = Math.Max(most, Math.Max(shaft.ReactionTorque.Length, jam.ReactionTorque.Length));
                }

                Assert.InRange(a.AngularVelocity.Length + b.AngularVelocity.Length, 0, 1e-6);
            }

            _out.WriteLine($"{most:F4} N·m at most for 0.35");
            Assert.InRange(most, 0, 0.36);
        }

        /// <summary>Where two bars from two places meet, on the upper side.</summary>
        private static Vec3 Meet(Vec3 a, double ra, Vec3 b, double rb)
        {
            var d = b - a;
            double l = d.Length, x = (ra * ra - rb * rb + l * l) / (2 * l), y = Math.Sqrt(ra * ra - x * x);
            d /= l;
            return a + d * x + new Vec3(-d.Y, d.X, 0) * y;
        }
    }
}
