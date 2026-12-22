using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [uzun-kol] Small weights on long arms, drawn at random (10 g to 5 kg, 1 to 40 mm across, on 50 mm to 2 m), their pins leaning:
    /// each hangs still or swings as the pendulum's own equation says, on a pin that stays shut. Solved a joint at a time, 36 of 60 such
    /// drew their pin open, by up to 88 mm, or flew off (six).
    /// </summary>
    public class LongArmTests
    {
        private readonly ITestOutputHelper _out;
        public LongArmTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ASmallWeightSwingsOnItsPin()
        {
            int bad = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var r = new Random(seed * 31 + 7);
                double L(double a, double b) => Math.Exp(Math.Log(a) + (Math.Log(b) - Math.Log(a)) * r.NextDouble());
                double radius = L(5e-4, 0.02), mass = L(0.01, 5), arm = L(0.05, 2), start = seed % 3 == 0 ? 0 : 0.2 + 1.0 * r.NextDouble();
                double tilt = 1.2 * r.NextDouble(), turn = 2 * Math.PI * r.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var axis = new Vec3(Math.Cos(tilt) * Math.Cos(turn), Math.Cos(tilt) * Math.Sin(turn), Math.Sin(tilt));
                var fall = s.Gravity - axis * axis.Dot(s.Gravity);
                double g = fall.Length;
                var down = fall / g;
                var side = axis.Cross(down);
                var pin = new Vec3(0, 0, 1);
                var body = s.AddBody(SceneBody.Sphere("w", radius, mass, pin + (down * Math.Cos(start) + side * Math.Sin(start)) * arm));
                body.DragArea = Vec3.Zero;
                body.LinearDamping = 0;
                body.AngularDamping = 0;
                var local = pin - body.Position;
                s.AddJoint(JointKind.Hinge, body, null, pin, axis, "j");
                double inertia = 0.4 * mass * radius * radius + mass * arm * arm, k = mass * g * arm / inertia;
                double q = start, w = 0, gap = 0, off = 0, lean = 0, energy = 0, e0 = -mass * g * arm * Math.Cos(start);
                for (int i = 1; i <= 3000; i++)
                {
                    s.Step(1e-3);
                    for (int n = 0; n < 10; n++)
                    {
                        const double h = 1e-4;   // the pendulum's own equation
                        double half = w - 0.5 * h * k * Math.Sin(q);
                        q += h * half;
                        w = half - 0.5 * h * k * Math.Sin(q);
                    }

                    var d = body.Position - pin;
                    double at = Math.Atan2(d.Dot(side), d.Dot(down));
                    gap = Math.Max(gap, (body.Position + body.Orientation.Rotate(local) - pin).Length);
                    lean = Math.Max(lean, Math.Abs(d.Dot(axis)));
                    off = Math.Max(off, Math.Abs(at - q));
                    double e = -mass * g * d.Dot(down) + 0.5 * mass * body.Velocity.LengthSquared + 0.2 * mass * radius * radius * body.AngularVelocity.LengthSquared;
                    energy = Math.Max(energy, Math.Abs(e - e0) / (mass * g * arm));
                }
                bool wrong = !(gap < 5e-6 && lean < 5e-6 && off < 0.02 && energy < 0.005);
                if (wrong) bad++;
                _out.WriteLine($"{(wrong ? "BAD" : "ok ")} seed {seed}: {mass * 1e3:F0} g Ø{2e3 * radius:F1} mm on {arm * 1e3:F0} mm ({arm / (radius * Math.Sqrt(0.4)):F0} of its own arm), pin leaning {tilt * 57.3:F0}°, let go at {start * 57.3:F0}°: pin open {gap * 1e6:F3} µm, along it {lean * 1e6:F3} µm, off its swing {off * 1e3:F2} mrad, energy {energy:E1}");
            }

            Assert.Equal(0, bad);
        }
    }
}
