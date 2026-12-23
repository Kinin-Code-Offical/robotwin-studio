using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [phys] What no force inside a system can change: linear and angular momentum through collisions, a free body's
    /// angular momentum and energy, the mechanical energy of a body in vacuum, and that contacts never give energy.
    /// Drag is off, so only the solver is measured.
    /// </summary>
    public class ConservationTests
    {
        private readonly ITestOutputHelper _out;

        public ConservationTests(ITestOutputHelper output) => _out = output;

        private static PhysicsScene Vacuum(bool gravity = false) =>
            new PhysicsScene { Gravity = gravity ? new Vec3(0, 0, -9.81) : Vec3.Zero, GroundEnabled = false, AirDensity = 0 };

        private static SceneBody Free(SceneBody b)
        {
            b.LinearDrag = 0;
            b.AngularDrag = 0;
            b.DragArea = Vec3.Zero;
            return b;
        }

        private static Vec3 Momentum(params SceneBody[] bodies)
        {
            var p = Vec3.Zero;
            foreach (var b in bodies) p += b.Velocity * b.Mass;
            return p;
        }

        /// <summary>Angular momentum about the origin: spin plus the orbit of each body's mass.</summary>
        private static Vec3 AngularMomentum(params SceneBody[] bodies)
        {
            var l = Vec3.Zero;
            foreach (var b in bodies)
                l += Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) * b.AngularVelocity + b.Position.Cross(b.Velocity * b.Mass);
            return l;
        }

        private static double Kinetic(params SceneBody[] bodies)
        {
            double e = 0;
            foreach (var b in bodies)
            {
                var w = b.AngularVelocity;
                e += 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * w.Dot(Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) * w);
            }

            return e;
        }

        [Fact]
        public void AHeadOnCollisionKeepsMomentumAndFollowsNewtonsRestitution()
        {
            // Steel on steel (e = 0.6), 1 kg at +2 m/s meets 3 kg at −1 m/s: the total momentum stays −1 kg·m/s, the
            // speed of separation is e times the speed of approach, and energy is lost, never made.
            var s = Vacuum();
            var a = s.AddBody(Free(SceneBody.Sphere("a", 0.05, 1, new Vec3(-0.3, 0, 0), "steel")));
            var b = s.AddBody(Free(SceneBody.Sphere("b", 0.05, 3, new Vec3(0.3, 0, 0), "steel")));
            a.Velocity = new Vec3(2, 0, 0);
            b.Velocity = new Vec3(-1, 0, 0);
            var p0 = Momentum(a, b);
            double approach = (a.Velocity - b.Velocity).X, e0 = Kinetic(a, b);
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            var p1 = Momentum(a, b);
            double separation = (b.Velocity - a.Velocity).X, e1 = Kinetic(a, b);
            double e = Materials.Pair(a.MaterialIndex, b.MaterialIndex).Restitution;
            _out.WriteLine($"momentum {p0.X:F6} → {p1.X:F6} kg·m/s (off by {(p1 - p0).Length:E2}); separation/approach {separation / approach:F4} (e = {e}); energy {e0:F4} → {e1:F4} J; after: a {a.Velocity.X:F4}, b {b.Velocity.X:F4} m/s, spin {a.AngularVelocity.Length:E1} rad/s");
            ValidationRecord.Cells("mech.headon-momentum", ValidationRecord.Cell.Of("korunur", "conserved"),   // [d21-1b]
                ValidationRecord.Text("{0} kg·m/s fark", "off by {0} kg·m/s", ValidationRecord.Sci((p1 - p0).Length)), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("≈0"));
            ValidationRecord.Cells("mech.headon-restitution", new ValidationRecord.Cell(e, "0.0000"), new ValidationRecord.Cell(separation / approach, "0.0000"),
                new ValidationRecord.Cell(separation / approach - e, "+0.0000"), new ValidationRecord.Cell((separation / approach / e - 1) * 100, "+0.00", "", true));
            Assert.True((p1 - p0).Length < 1e-9 * 4, "no outside force: the momentum stays");
            Assert.InRange(separation / approach, e - 0.02, e + 0.02);
            Assert.True(e1 < e0, "the collision loses energy");
            // What it loses: (1 − e²) of the energy of the relative motion, ½ μ v² with μ = m₁m₂/(m₁ + m₂).
            double lost = (1 - e * e) * 0.5 * (a.Mass * b.Mass / (a.Mass + b.Mass)) * approach * approach;
            _out.WriteLine($"energy lost {e0 - e1:F4} J, theory {lost:F4} J");
            ValidationRecord.Row("mech.headon-energy", lost, e0 - e1, "J", 4);   // [d21-1b]
            Assert.InRange(e0 - e1, lost * 0.98, lost * 1.02);
        }

        [Fact]
        public void AnOffCentreHitKeepsLinearAndAngularMomentum()
        {
            // A sphere strikes a free box near its end in empty space: the box flies off spinning. Momentum and angular
            // momentum (about any fixed point) of the two together are what they were.
            var s = Vacuum();
            var box = s.AddBody(Free(SceneBody.Box("box", new Vec3(0.4, 0.08, 0.08), 2, new Vec3(0, 0, 0), "aluminium")));
            var ball = s.AddBody(Free(SceneBody.Sphere("ball", 0.03, 0.5, new Vec3(0.15, -0.4, 0), "steel")));
            ball.Velocity = new Vec3(0, 3, 0);
            var p0 = Momentum(box, ball);
            var l0 = AngularMomentum(box, ball);
            double e0 = Kinetic(box, ball);
            for (int i = 0; i < 600; i++) s.Step(1e-3);
            var p1 = Momentum(box, ball);
            var l1 = AngularMomentum(box, ball);
            double e1 = Kinetic(box, ball);
            _out.WriteLine($"p {p0} → {p1} (off {(p1 - p0).Length:E2}); L {l0} → {l1} (off {(l1 - l0).Length:E2} of |L| {l0.Length:F4}); E {e0:F4} → {e1:F4} J; box spin {box.AngularVelocity.Length:F3} rad/s");
            ValidationRecord.Cells("mech.off-centre", ValidationRecord.Cell.Of("korunur", "conserved"),   // [d21-1b]
                ValidationRecord.Text("{0} (‖L‖ {1})", "{0} (‖L‖ {1})", ValidationRecord.Sci(Math.Max((p1 - p0).Length, (l1 - l0).Length)), ValidationRecord.Num(l0.Length, "0.000")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("≈0"));
            Assert.True(box.AngularVelocity.Length > 1, "the box was struck off its centre and spins");
            Assert.True((p1 - p0).Length < 1e-6 * p0.Length, "momentum");
            Assert.True((l1 - l0).Length < 0.01 * l0.Length, "angular momentum");
            Assert.True(e1 <= e0 * (1 + 1e-9), "no energy made");
        }

        [Fact]
        public void AFreeBodyKeepsItsAngularMomentumAndEnergyAndFlipsAboutItsMiddleAxis()
        {
            // A box spun about its intermediate axis is unstable (tennis racket theorem, Dzhanibekov): it flips over and
            // back, while its angular momentum and its rotational energy stay as they were.
            var s = Vacuum();
            var b = s.AddBody(Free(SceneBody.Box("b", new Vec3(0.3, 0.2, 0.1), 1.5)));
            b.AngularVelocity = new Vec3(0.02, 6, 0.02);   // about the middle (y) axis, a little off
            var l0 = AngularMomentum(b);
            double e0 = Kinetic(b);
            double minAlong = double.MaxValue;
            for (int i = 0; i < 6000; i++)
            {
                s.Step(1e-3);
                var axis = b.Orientation.Rotate(new Vec3(0, 1, 0));   // the box's own middle axis, in the world
                minAlong = Math.Min(minAlong, axis.Dot(l0.Normalized()));
            }

            var l1 = AngularMomentum(b);
            double e1 = Kinetic(b);
            double angle = Math.Acos(Math.Clamp(l0.Normalized().Dot(l1.Normalized()), -1, 1)) * 180 / Math.PI;
            _out.WriteLine($"|L| {l0.Length:F5} → {l1.Length:F5} ({(l1.Length / l0.Length - 1) * 100:+0.00;-0.00} %), turned {angle:F3}°; E {e0:F5} → {e1:F5} J ({(e1 / e0 - 1) * 100:+0.00;-0.00} %); middle axis came to {Math.Acos(Math.Clamp(minAlong, -1, 1)) * 180 / Math.PI:F0}° from L");
            var dl = ValidationRecord.Num((l1.Length / l0.Length - 1) * 100, "+0.00");   // [d21-1b]
            ValidationRecord.Cells("mech.dzhanibekov-l", ValidationRecord.Cell.Of("korunur", "conserved"),
                ValidationRecord.Text("{0} %, yönü {1}°", "{0} %, direction {1}°", dl, ValidationRecord.Num(angle, "0.00")), ValidationRecord.Cell.Of("—"),
                new ValidationRecord.Cell((l1.Length / l0.Length - 1) * 100, "+0.00", "", true));
            ValidationRecord.Cells("mech.dzhanibekov-e", ValidationRecord.Cell.Of("korunur", "conserved"), new ValidationRecord.Cell((e1 / e0 - 1) * 100, "+0.00", "", true),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell((e1 / e0 - 1) * 100, "+0.00", "", true));
            Assert.True(minAlong < -0.9, "it flipped: its middle axis turned round against the angular momentum");
            Assert.InRange(l1.Length / l0.Length, 1 - 1e-8, 1 + 1e-8);
            Assert.True(angle < 1e-4, "and the angular momentum keeps its direction");
            Assert.InRange(e1 / e0, 1 - 1e-8, 1 + 1e-8);
        }

        [Fact]
        public void ABodyThrownInVacuumKeepsItsMechanicalEnergy()
        {
            // Under gravity alone: kinetic plus potential energy stays, while the body rises and falls for two seconds.
            var s = Vacuum(gravity: true);
            var b = s.AddBody(Free(SceneBody.Box("b", new Vec3(0.05, 0.05, 0.05), 0.4, new Vec3(0, 0, 1))));
            b.Velocity = new Vec3(3, 1, 9);
            b.AngularVelocity = new Vec3(2, -3, 5);
            double E() => Kinetic(b) + b.Mass * 9.81 * b.Position.Z;
            double e0 = E(), worst = 0;
            for (int i = 0; i < 2000; i++)
            {
                s.Step(1e-3);
                worst = Math.Max(worst, Math.Abs(E() - e0));
            }

            _out.WriteLine($"E {e0:F5} J, largest change in 2 s {worst:E2} J ({worst / e0 * 100:F4} %), ends at z {b.Position.Z:F3} m");
            var w = ValidationRecord.Num(worst / e0 * 100, "0.000");   // [d21-1b]
            ValidationRecord.Cells("mech.vacuum-energy", ValidationRecord.Cell.Of("korunur", "conserved"), ValidationRecord.Text("en çok %{0}", "at most {0} %", w),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell(worst / e0 * 100, "0.000", "", true));
            Assert.True(worst < 0.002 * e0, "kinetic + potential energy within 0.2 %");
        }

        [Fact]
        public void BouncesOnlyEverLoseEnergy()
        {
            // A box tossed onto the ground, spinning: through every bounce and slide its energy (kinetic + potential)
            // never rises above what it had. A contact that pushed harder than it was pressed would make energy.
            var s = new PhysicsScene { AirDensity = 0 };
            var b = s.AddBody(Free(SceneBody.Box("b", new Vec3(0.1, 0.06, 0.04), 0.3, new Vec3(0, 0, 0.6), "steel")));
            b.Velocity = new Vec3(1.5, 0.3, 0);
            b.AngularVelocity = new Vec3(4, 7, -2);
            double E() => Kinetic(b) + b.Mass * 9.81 * b.Position.Z;
            double e0 = E(), last = e0, worstRise = 0;
            for (int i = 0; i < 3000; i++)
            {
                s.Step(1e-3);
                double e = E();
                worstRise = Math.Max(worstRise, e - last);
                last = Math.Min(last, e);   // the lowest energy so far: any rise above it is energy made
            }

            _out.WriteLine($"E {e0:F4} → {E():F4} J; largest rise above the lowest so far {worstRise:E2} J ({worstRise / e0 * 100:F3} % of the start)");
            var rise = ValidationRecord.Sci(worstRise);   // [d21-1b]
            ValidationRecord.Cells("mech.passivity", ValidationRecord.Cell.Of("0"), ValidationRecord.Text("{0} J", "{0} J", rise),
                ValidationRecord.Text(worstRise > 0 ? "+{0} J" : "{0} J", worstRise > 0 ? "+{0} J" : "{0} J", rise), ValidationRecord.Cell.Of("≈0"));
            Assert.True(worstRise < 0.01 * e0, "no bounce gives more than 1 % of the energy back");
            Assert.True(E() < 0.5 * e0, "and it comes to rest");
        }

        /// <summary>
        /// [firil-kiymik] A splinter that turns several times in a substep knocks about between two blocks in empty space: its contacts take from
        /// the motion or leave it as it is, and the three keep their momentum. The blow's second half was given by the inertia the splinter had
        /// before it turned: struck glass made 180 kJ out of 30 J, one time in four.
        /// </summary>
        [Theory]
        [InlineData(3000)]
        [InlineData(15000)]
        [InlineData(60000)]
        public void ASplintersContactsGiveItNothing(double spin)
        {
            var random = new Random(7);
            double Any(double most) => (2 * random.NextDouble() - 1) * most;
            int met = 0;
            for (int trial = 0; trial < 40; trial++)
            {
                var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero };
                var chip = SceneBody.Box("chip", new Vec3(0.0004, 0.003, 0.008), 25e-6, new Vec3(Any(1e-4), Any(1e-4), Any(1e-4)), "glass");
                chip.Orientation = Quat.FromAxisAngle(new Vec3(Any(1), Any(1), Any(1)).Normalized(), Any(3));
                chip.AngularVelocity = new Vec3(Any(1), Any(1), Any(1)).Normalized() * spin;
                chip.Velocity = new Vec3(Any(10), Any(1), Any(1));
                s.Bodies.Add(chip);
                foreach (int side in new[] { -1, 1 })
                    s.Bodies.Add(SceneBody.Box("block" + side, new Vec3(0.02, 0.02, 0.02), 2e-3, new Vec3(side * 0.0145, Any(2e-3), Any(2e-3)), "glass"));
                foreach (var b in s.Bodies) b.LinearDrag = b.AngularDrag = 0;
                Vec3 Momentum() => s.Bodies.Aggregate(Vec3.Zero, (sum, b) => sum + b.LinearMomentum);
                double began = s.KineticEnergy(), now = began;
                var p0 = Momentum();
                for (int i = 0; i < 40; i++)
                {
                    s.Step(5e-4);
                    if (s.ContactCount > 0) met++;
                    double next = s.KineticEnergy();
                    Assert.True(next <= now + 1e-3 * began, $"trial {trial}, step {i}: {now * 1e3:G6} mJ became {next * 1e3:G6}");
                    now = next;
                }

                Assert.True((Momentum() - p0).Length < 1e-12 + 1e-9 * p0.Length, $"trial {trial}: momentum off by {(Momentum() - p0).Length:E1}");
            }

            _out.WriteLine($"{spin} rad/s: {met} steps in touch");
            Assert.True(met > 100);
        }

        /// <summary>
        /// [acisal-momentum] A lone body and two welded into one, tumbling about the middle axis in vacuum for ten seconds at
        /// the default step: the angular momentum keeps its size and its direction and the energy its size, to the arithmetic.
        /// </summary>
        [Theory]
        [InlineData(false, 20)]
        [InlineData(false, 120)]
        [InlineData(true, 20)]
        [InlineData(false, 6000)]   // [hizli-donus] several radians a substep: a splinter knocked off
        [InlineData(false, 20000)]
        public void ABodyNothingTouchesKeepsItsAngularMomentumExactly(bool welded, double spin)
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, AirDensity = 0 };
            var a = s.AddBody(SceneBody.Box("plate", new Vec3(0.05, 0.1, 0.2), 0.5, new Vec3(0, 0, 10), "steel"));
            a.DragArea = Vec3.Zero;
            var all = new[] { a };
            if (welded)
            {
                var c = s.AddBody(SceneBody.Box("lug", new Vec3(0.04, 0.04, 0.04), 0.2, new Vec3(0.045, 0.02, 10.05), "steel"));
                c.DragArea = Vec3.Zero;
                s.AddJoint(JointKind.Fixed, a, c, new Vec3(0.025, 0.02, 10.05), Vec3.UnitZ, "w").Weld = true;
                all = new[] { a, c };
            }

            var w = new Vec3(0.05 * spin, spin, 0.05 * spin);
            foreach (var b in all)
            {
                b.AngularVelocity = w;
                b.Velocity = w.Cross(b.Position - a.Position);
            }

            double Energy() => all.Sum(b => 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * b.AngularVelocity.Dot(Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) * b.AngularVelocity));
            s.Step(1e-3);   // the weld's group takes the parts as one
            var l0 = AngularMomentum(all);
            double e0 = Energy();
            for (int i = 0; i < 10000; i++) s.Step(1e-3);
            var l1 = AngularMomentum(all);
            Assert.True((l1 - l0).Length < 1e-8 * l0.Length, $"angular momentum {(l1 - l0).Length / l0.Length:E2}");
            Assert.True(Math.Abs(Energy() - e0) < 1e-8 * e0, $"energy {(Energy() - e0) / e0:E2}");
        }
    }
}
