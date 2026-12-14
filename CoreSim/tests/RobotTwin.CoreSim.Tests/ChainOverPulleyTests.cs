using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-zincir] A chain of 34 hinged links over a pulley, on a bearing or fixed, light links and heavy: on a bearing the
    /// longer side runs down as Atwood's machine says, on a fixed one friction holds it (19 links against 15 is less than
    /// e^(μπ)), and nothing goes invalid. An outside tester found such a chain went to an invalid state within 30–40 ms.
    /// </summary>
    public class ChainOverPulleyTests
    {
        private readonly ITestOutputHelper _out;

        public ChainOverPulleyTests(ITestOutputHelper output) => _out = output;

        private const double R = 0.02, L = 0.012, T = 0.004, W = 0.006, PulleyMass = 0.05, Z0 = 0.4;

        private static (PhysicsScene Scene, SceneBody Pulley, List<SceneBody> Links, List<SceneJoint> Joints) Build(int left, int right, bool fixedPulley, double linkMass)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            var pulley = SceneBody.Cylinder("pulley", R, 0.02, PulleyMass, new Vec3(0, 0, Z0), "steel");
            pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // its axis along y
            pulley.IsStatic = fixedPulley;   // fixed, the chain slides over it
            s.AddBody(pulley);
            if (!fixedPulley) s.AddJoint(JointKind.Hinge, pulley, null, new Vec3(0, 0, Z0), Vec3.UnitY, "bearing");

            // the links' pivots along the path: down the left side, over the pulley at its pitch radius, down the right
            // the pivots' circle: each straight link's middle (a chord's) just clear of the pulley, not pressed into it
            double rp = R + T / 2;
            for (int it = 0; it < 8; it++) rp = (R + T / 2) / Math.Cos(L / (2 * rp));
            double arc = Math.PI * rp;
            int n = left + right;
            double total = n * L, hangLeft = (total - arc) * left / n, start = -hangLeft;
            Vec3 At(double u)
            {
                if (u < 0) return new Vec3(-rp, 0, Z0 + u);   // u from −hangLeft up to 0 on the left
                if (u <= arc)
                {
                    double a = Math.PI - u / rp;
                    return new Vec3(rp * Math.Cos(a), 0, Z0 + rp * Math.Sin(a));
                }

                return new Vec3(rp, 0, Z0 - (u - arc));
            }

            // pivots a link length apart along the chord (pivot k+1 found by bisection on the path)
            var pivots = new List<Vec3> { At(start) };
            double uk = start;
            for (int k = 0; k < n; k++)
            {
                double lo = uk, hi = uk + 1.5 * L;
                for (int it = 0; it < 60; it++)
                {
                    double mid = (lo + hi) / 2;
                    if ((At(mid) - pivots[k]).Length < L) lo = mid;
                    else hi = mid;
                }

                uk = (lo + hi) / 2;
                pivots.Add(At(uk));
            }

            var links = new List<SceneBody>();
            var joints = new List<SceneJoint>();
            for (int k = 0; k < n; k++)
            {
                var a = pivots[k];
                var b = pivots[k + 1];
                var d = (b - a) * (1 / (b - a).Length);
                var link = SceneBody.Box($"link{k}", new Vec3(L, W, T), linkMass, (a + b) * 0.5, "steel");
                link.Orientation = Quat.FromAxisAngle(Vec3.UnitY, -Math.Atan2(d.Z, d.X));   // its x along the chord
                s.AddBody(link);
                links.Add(link);
                if (k > 0) joints.Add(s.AddJoint(JointKind.Hinge, link, links[k - 1], a, Vec3.UnitY, $"pin{k}"));
            }

            return (s, pulley, links, joints);
        }

        private static double Opening(List<SceneJoint> joints)
        {
            double most = 0;
            foreach (var j in joints)
            {
                var pa = j.A.ToWorld(j.LocalAnchorA);
                var pb = j.B != null ? j.B.ToWorld(j.LocalAnchorB) : j.LocalAnchorB;
                most = Math.Max(most, (pa - pb).Length);
            }

            return most;
        }

        [Theory]
        [InlineData(false, 0.003)]
        [InlineData(true, 0.003)]
        [InlineData(false, 0.02)]
        [InlineData(true, 0.02)]
        public void AChainRunsOverAPulleyAndStaysWhole(bool fixedPulley, double linkMass)
        {
            var (s, pulley, links, joints) = Build(15, 19, fixedPulley, linkMass);

            // On a bearing it starts as Atwood's machine: the longer side's extra weight over the chain and the pulley's
            // inertia at its pitch radius, a = g·Δm / (m + I/r²). Δm from the links' own places: each link's weight along
            // the way the chain runs (down the long side), over the chain's mass.
            double rp = R + T / 2, pull = 0, chain = 0;
            foreach (var b in links)
            {
                var d = b.Position - new Vec3(0, 0, Z0);
                double along = b.Position.Z < Z0 ? Math.Sign(b.Position.X) : d.X / Math.Max(1e-9, d.Length);   // down the right side, round the top
                pull += b.Mass * 9.81 * along;
                chain += b.Mass;
            }

            double inertia = 0.5 * PulleyMass * R * R, alpha = pull / (chain + inertia / (rp * rp)) / rp;
            // as it runs the long side grows by what the short one loses: v = a·sinh(kt)/k, k² = 2·g·λ / (m + I/r²), 1.7 % more by 50 ms
            double kt = Math.Sqrt(2 * 9.81 * linkMass / L / (chain + inertia / (rp * rp))) * 0.05, due = alpha * 0.05 * Math.Sinh(kt) / kt;
            double worst = 0, running = 0, spinAt50 = double.NaN;
            int steps = 0;
            for (; steps < 600; steps++)
            {
                s.Step(1e-3);
                bool finite = true;
                foreach (var b in links) finite &= double.IsFinite(b.Position.X) && double.IsFinite(b.Position.Z) && double.IsFinite(b.Velocity.X);
                if (!finite) break;
                worst = Math.Max(worst, Opening(joints));
                if (steps < 400) running = Math.Max(running, Opening(joints));   // over the pulley, before its end whips off
                if (steps == 49) spinAt50 = pulley.AngularVelocity.Y;
                if (steps % 100 == 0) _out.WriteLine($"{steps} ms: pulley at {pulley.AngularVelocity.Y:F3} rad/s, chain end at z {links[0].Position.Z * 1000:F1} mm, joints open {Opening(joints) * 1000:F4} mm, {s.ContactCount} contacts");
            }

            _out.WriteLine($"{(fixedPulley ? "fixed" : "bearing")}, spin at 50 ms {spinAt50 / due:F4} of what is due, {linkMass * 1000} g links: {steps} ms; the joints opened at most {running * 1000:F4} mm running, {worst * 1000:F4} mm as its end whipped off, {Opening(joints) * 1000:F4} mm at the end; at 50 ms the pulley {spinAt50:F3} rad/s, Atwood {alpha * 0.05:F3} rad/s");
            Assert.Equal(600, steps);   // no invalid state
            // over the pulley its joints give the soft step's g/ω² per link of load they carry (17 links: 73 µm), whatever a
            // link weighs: the contacts that hold the chain up are solved apart from its joints (a running chain clatters: 82 µm
            // on Windows, 106 on Linux)
            Assert.True(running < 0.13e-3, $"running over the pulley the links stay joined ({running * 1000:F3} mm)");
            // whipping off at hundreds of g the joints give as the soft step lets them (F / (m·ω²), a millimetre or so)
            Assert.True(worst < 3e-3, $"whipping off they stay joined ({worst * 1000:F3} mm)");
            if (fixedPulley) Assert.True(Math.Abs(links[0].Position.Z - (Z0 - 0.1495)) < 0.02, "on a fixed pulley friction holds it: 19 links against 15 is less than e^(μπ)");
            else Assert.InRange(spinAt50 / due, 0.985, 1.015);
        }
    }
}
