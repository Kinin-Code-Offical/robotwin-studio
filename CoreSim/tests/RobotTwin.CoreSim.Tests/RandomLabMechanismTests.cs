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
    /// [hf-lab] Random mechanisms: magnets free in space, which may only turn each other (their momentum and angular momentum stay
    /// nothing), and flaps and slides thrown at their end stops, which stop there, stay on their pins and rails and gain no energy.
    /// </summary>
    public class RandomLabMechanismTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabMechanismTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// [miknatis-momentum] [cift-moment] Two to four magnets a few centimetres apart, turned at random, let go in space. They had
        /// turned themselves, by up to half of what their parts turned: each one's twist was held to what the step can follow on
        /// its own, and the force's arm grew old over the step's substeps as they flew together.
        /// </summary>
        [Fact]
        public void FreeMagnetsTurnOnlyEachOther()
        {
            double worstP = 0, worstL = 0;
            int moved = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var w = new WorldDocument { Title = "Magnets " + seed };
                w.Environment.Gravity = 0;
                w.Environment.AirDensity = 0;
                int n = 2 + rng.Next(3);
                for (int i = 0; i < n; i++)
                {
                    double d = U(0.006, 0.02), t = U(0.004, 0.015);
                    var o = w.AddBody("cylinder", d, d, t, new WorldPose { X = 0.045 * i + U(-0.005, 0.005), Y = U(-0.015, 0.015), Z = 1 + U(-0.015, 0.015), Roll = U(0, 360), Pitch = U(0, 360), Yaw = U(0, 360) }, "steel");
                    o.Parameters[WorldPhysics.MagnetKey] = "N42";
                }

                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                var bodies = p.Scene.Bodies.Where(b => !b.IsStatic).ToList();
                double linear = 0, angular = 0, size = 0, turn = 0;
                var about = new Vec3(0.045, 0, 1);
                for (int i = 0; i < 300; i++)
                {
                    p.Advance(1e-3, null);
                    var m = p.Scene.BodiesMomentum();
                    size = Math.Max(size, bodies.Sum(b => b.Mass * b.Velocity.Length));
                    turn = Math.Max(turn, bodies.Sum(b => 0.03 * b.Mass * b.Velocity.Length + b.Inertia.Length * b.AngularVelocity.Length));
                    linear = Math.Max(linear, m.Linear.Length);
                    angular = Math.Max(angular, (m.Angular - about.Cross(m.Linear)).Length);
                }

                if (size > 1e-3) moved++;
                worstP = Math.Max(worstP, linear / size);
                worstL = Math.Max(worstL, angular / turn);
            }

            _out.WriteLine($"{moved} of 40 flew at each other; momentum {worstP:E1}, angular momentum {worstL:E1} of what their parts had");
            Assert.True(moved > 30, "they pull and push each other");
            Assert.True(worstP < 1e-10, $"momentum {worstP:E2}");
            Assert.True(worstL < 1e-6, $"angular momentum {worstL:E2}");
        }

        /// <summary>
        /// Sixty flaps on a hinge and slides on a rail, about any axis, off their middle, thrown at up to 25 rad/s and 4 m/s at their
        /// end stops. [eklem-defteri] The slides found the ledger booking a blow's rows two ways: the stop by the speed it took, the
        /// rail that kept the slide straight by its travel, up to 18 % of all the energy there was too much.
        /// </summary>
        [Fact]
        public void FlapsAndSlidesStopAtTheirStops()
        {
            double worstFlap = 0, worstSlide = 0, worstDrift = 0, worstGain = 0, worstOpen = 0;
            int hit = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var w = new WorldDocument { Title = "Stops " + seed };
                bool slide = rng.Next(2) == 0;
                var frame = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 1 }, "steel");
                frame.IsStatic = true;
                double l = U(0.05, 0.3), b = U(0.01, 0.1), h = U(0.005, 0.05);
                var leaf = w.AddBody("box", l, b, h, new WorldPose { X = 0.05 + l / 2, Z = 1 }, new[] { "steel", "aluminium", "wood", "pla" }[rng.Next(4)]);
                var axis = new Vec3(U(-1, 1), U(-1, 1), U(-1, 1)).Normalized();
                var j = new WorldJoint { Id = w.NextId("J"), Kind = slide ? WorldJointKind.Slider : WorldJointKind.Hinge, ObjectA = leaf.Id, ObjectB = frame.Id,
                    AnchorX = 0.04, AnchorZ = 1 + h / 2, AxisX = axis.X, AxisY = axis.Y, AxisZ = axis.Z };
                if (slide) (j.Lower, j.Upper) = (-U(0.01, 0.1), U(0.01, 0.1));
                else (j.Lower, j.Upper) = (-U(5, 90), U(5, 90));
                w.Joints.Add(j);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                p.EnergyBalance();
                var sj = p.Scene.Joints.Single(x => x.Id == j.Id);
                var body = p.BodiesOf(leaf.Id).First();
                if (slide) body.Velocity = axis * U(-4, 4);
                else
                {
                    double spin = U(-25, 25);
                    body.AngularVelocity = axis * spin;
                    body.Velocity = (axis * spin).Cross(body.Position - new Vec3(0.04, 0, 1 + h / 2));
                }

                double Energy() => body.KineticEnergy + body.Mass * 9.81 * body.Position.Z;
                double e0 = Energy(), gain = 0, over = 0, drift = 0, lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                var a0 = body.Orientation.InverseRotate(new Vec3(0.04, 0, 1 + h / 2) - body.Position);
                double budget = body.KineticEnergy + body.Mass * 9.81 * 0.1;
                for (int i = 0; i < 2000; i++)
                {
                    p.Advance(1e-3, null);
                    double at = sj.Angle;
                    lo = Math.Min(lo, at);
                    hi = Math.Max(hi, at);
                    gain = Math.Max(gain, (Energy() - e0) / budget);
                    var off = body.Position + body.Orientation.Rotate(a0) - new Vec3(0.04, 0, 1 + h / 2);
                    if (slide) off -= axis * off.Dot(axis);
                    drift = Math.Max(drift, off.Length);
                }

                double scale = slide ? 1 : Math.PI / 180;
                over = Math.Max(Math.Max(0, j.Lower!.Value * scale - lo), Math.Max(0, hi - j.Upper!.Value * scale));
                double open = p.EnergyBalance().Max(x => Math.Abs(x.Unaccounted)) / (p.Energy.TotalFlow + budget);
                if (Math.Min(hi - j.Upper!.Value * scale, j.Lower!.Value * scale - lo) > -1 && (hi >= j.Upper.Value * scale - 1e-3 || lo <= j.Lower.Value * scale + 1e-3)) hit++;
                if (slide) worstSlide = Math.Max(worstSlide, over);
                else worstFlap = Math.Max(worstFlap, over);
                worstDrift = Math.Max(worstDrift, drift);
                worstGain = Math.Max(worstGain, gain);
                worstOpen = Math.Max(worstOpen, open);
            }

            _out.WriteLine($"{hit} of 60 reached a stop; past it {worstSlide * 1000:F2} mm and {worstFlap * 180 / Math.PI:F2} deg at most, off the pin or rail {worstDrift * 1000:F3} mm, energy gained {worstGain:E1}, books open {worstOpen:P2}");
            Assert.True(hit > 40, "most of them reach a stop");
            Assert.True(worstSlide < 1e-3, $"a slide went {worstSlide * 1000:F2} mm past its stop");
            Assert.True(worstFlap < 0.03, $"a flap went {worstFlap * 180 / Math.PI:F2} degrees past its stop");
            Assert.True(worstDrift < 3e-4, $"{worstDrift * 1000:F3} mm off the pin or the rail");
            Assert.True(worstGain < 1e-3, $"energy gained {worstGain:E2}");   // (a leaf swinging about an axis askew to its own, 25 rad/s: it had lost up to a fifth of it in two seconds)
            Assert.True(worstOpen < 0.005, $"books open by {worstOpen:P2}");
        }
    }
}
