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
            // (what is due is a chain that bends anywhere: links as long as half the pulley's radius start with a little more pull. From 500 µs
            // to 31 µs a step the light chain comes to 1.0185 to 1.0180 of it at 50 ms, the heavy one to 1.0098 to 1.0110)
            else Assert.Equal(linkMass < 0.01 ? 1.0185 : 1.0105, spinAt50 / due, 0.004);
        }

        private static SceneBody Hang(PhysicsScene s, List<SceneBody> links, List<SceneJoint> joints, int end, double load)
        {
            var l = links[end];
            var at = l.Position - new Vec3(0, 0, L / 2);
            var w = s.AddBody(SceneBody.Box("load" + end, new Vec3(0.02, 0.02, 0.02), load, at - new Vec3(0, 0, 0.01), "steel"));
            w.Collides = false;
            joints.Add(s.AddJoint(JointKind.Hinge, w, l, at, Vec3.UnitY, "hook" + end));
            return w;
        }

        private static double Carried(PhysicsScene s, SceneBody pulley, List<ContactSample> list)
        {
            list.Clear();
            s.CopyStepContacts(list);
            double up = 0;
            foreach (var c in list) up += ReferenceEquals(c.A, pulley) ? -c.ForceOnA.Z : ReferenceEquals(c.B, pulley) ? c.ForceOnA.Z : 0;
            return up;
        }

        /// <summary>
        /// [dr-zincir-temas] A load on each end, hundreds and thousands of times a link's weight: solved in turn with its contacts the chain
        /// opened by half a millimetre under half a kilogram, and went to an invalid state under five.
        /// </summary>
        [Theory]
        [InlineData(0.5, true, 0)]
        [InlineData(0.5, false, 0)]
        [InlineData(5, true, 0)]
        [InlineData(5, false, 0)]
        [InlineData(50, true, 0)]
        [InlineData(50, false, 0)]
        [InlineData(0.5, true, 5)]
        [InlineData(0.5, false, 5)]
        [InlineData(5, true, 5)]
        [InlineData(5, false, 5)]
        public void AChainOverAPulleyCarriesAHeavyLoad(double load, bool fixedPulley, double drop)
        {
            var (s, pulley, links, joints) = Build(17, 17, fixedPulley, 0.003);
            s.MultiRate = true;
            s.KeepStepContacts = true;
            foreach (int end in new[] { 0, links.Count - 1 }) Hang(s, links, joints, end, load);
            foreach (var b in s.Bodies)
                if (b != pulley) b.Position += new Vec3(0, 0, drop * 1e-3);
            double settled = 0, carried = 0, weight = (2 * load + 34 * 0.003) * 9.81;
            var list = new List<ContactSample>();
            for (int i = 0; i < 400; i++)
            {
                s.Step(1e-3);
                if (i < 200) continue;
                settled = Math.Max(settled, Opening(joints));
                carried += Carried(s, pulley, list) / 200;
            }

            _out.WriteLine($"{load} kg on each end, {(fixedPulley ? "fixed" : "bearing")}{(drop > 0 ? $", dropped {drop} mm" : "")}: opens {settled * 1e6:0.0} µm, the pulley carries {carried:0.00} N of {weight:0.00}");
            Assert.True(settled < 1e-4, $"the links opened by {settled * 1e6:0} µm");
            Assert.Equal(weight, carried, weight * (drop > 0 ? 0.05 : 0.01));
        }

        /// <summary>The belt equation: a chain over a fixed drum holds up to e^(μπ) to one, and slides past it by what is left.</summary>
        [Theory]
        [InlineData("steel", 4, false)]
        [InlineData("ptfe", 1.5, true)]
        [InlineData("ptfe", 3, true)]
        [InlineData("ice", 3, true)]
        public void AChainSlidesOverADrumByTheBeltEquation(string material, double ratio, bool slides)
        {
            var (s, _, links, joints) = Build(17, 17, true, 0.003);
            foreach (var b in links) b.Material = material;
            s.MultiRate = true;
            const double light = 5;
            Hang(s, links, joints, 0, light);
            var heavy = Hang(s, links, joints, links.Count - 1, light * ratio);
            double from = heavy.Position.Z, v1 = 0, v2 = 0;
            for (int i = 0; i < 200; i++)   // (over several links: each takes the load on its own)
            {
                s.Step(1e-3);
                if (i == 19) v1 = heavy.Velocity.Z;
                if (i == 199) v2 = heavy.Velocity.Z;
            }

            double grip = Math.Exp(Materials.Pair(material, "steel").KineticFriction * Math.PI), due = -9.81 * (ratio - grip) / (ratio + grip), a = (v2 - v1) / 0.18;
            _out.WriteLine($"{material}, {ratio} to one, e^(μπ) {grip:0.000}: accelerates at {a:0.000} m/s², {(slides ? $"{due:0.000} due" : $"went {(from - heavy.Position.Z) * 1000:0.000} mm")}");
            if (slides) Assert.Equal(due, a, Math.Abs(due) * 0.04);
            else Assert.True(Math.Abs(heavy.Position.Z - from) < 2e-4, $"it held {Materials.Pair(material, "steel").StaticFriction:0.00} friction and went {(from - heavy.Position.Z) * 1000:0.00} mm");
        }

        [Theory]
        [InlineData(5)]
        [InlineData(50)]
        public void AHoistsChainHoldsItsLoad(double load)
        {
            // one end to the world, over the pulley on its bearing, the load on the other: the pulley takes it twice
            var (s, pulley, links, joints) = Build(17, 17, false, 0.003);
            s.MultiRate = true;
            s.KeepStepContacts = true;
            joints.Add(s.AddJoint(JointKind.Hinge, links[0], null, links[0].Position - new Vec3(0, 0, L / 2), Vec3.UnitY, "anchor"));
            var w = Hang(s, links, joints, links.Count - 1, load);
            double from = w.Position.Z, carried = 0, most = 0, weight = 2 * load * 9.81 + 34 * 0.003 * 9.81;
            var list = new List<ContactSample>();
            for (int i = 0; i < 300; i++)
            {
                s.Step(1e-3);
                most = Math.Max(most, Opening(joints));
                if (i >= 100) carried += Carried(s, pulley, list) / 200;
            }

            _out.WriteLine($"a hoist with {load} kg: opens {most * 1e6:0.0} µm, the load moved {(w.Position.Z - from) * 1e6:0} µm, the pulley carries {carried:0.00} N of {weight:0.00}");
            Assert.True(most < 1e-4, $"the links opened by {most * 1e6:0} µm");
            Assert.True(Math.Abs(w.Position.Z - from) < 2e-4, $"the load moved {(w.Position.Z - from) * 1e6:0} µm");
            Assert.Equal(weight, carried, weight * 0.01);
        }
    }
}
