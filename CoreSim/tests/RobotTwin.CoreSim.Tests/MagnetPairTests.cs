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
    /// [dr-miknatis-kutup] Two magnets: by their poles they attract or repel, turn each other, push each other as much.
    /// An outside tester found two magnets met as a magnet and steel do (always attracting).
    /// </summary>
    public class MagnetPairTests
    {
        private readonly ITestOutputHelper _out;

        public MagnetPairTests(ITestOutputHelper output) => _out = output;

        private const double Br = 1.3, Rad = 0.005, Half = 0.0025;   // an N42 disc, 10 × 5 mm

        private static double Moment => Br / MagneticField.Mu0 * Math.PI * Rad * Rad * 2 * Half;

        [Fact]
        public void FarApartTheyPullAsTwoDipoles()
        {
            // coaxial, poles lined up (head to tail), 150 mm apart: 3·μ0·m²/(2π·d⁴) towards each other
            double d = 0.15;
            var (f, _) = MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, Br, new Vec3(0, 0, d), Vec3.UnitZ, Rad, Half, Br, near: 1e9);
            double dipole = 3 * MagneticField.Mu0 * Moment * Moment / (2 * Math.PI * Math.Pow(d, 4));
            _out.WriteLine($"{d * 1000} mm: {f.Z:E4} N on the far one, dipoles {-dipole:E4} N");
            Assert.True(Math.Abs(f.Z + dipole) < 0.01 * dipole, "within a percent of the dipoles' pull");
            Assert.True(Math.Abs(f.X) + Math.Abs(f.Y) < 1e-6 * dipole);
        }

        /// <summary>b's energy in a's field, −∫ M·B dV over its volume (Gauss points in r, θ and z): an independent reckoning.</summary>
        private static double Energy(double z, Vec3 axisB)
        {
            double sheet = Br / MagneticField.Mu0, u = 0;
            const int nr = 8, nt = 24, nz = 8;
            for (int i = 0; i < nr; i++)
            for (int k = 0; k < nz; k++)
            {
                // Gauss–Legendre on [0, R] and [−h, h] (eight points from two four-point halves), θ evenly
                double r = Gauss(i, nr) * Rad, wr = Weight(i, nr) * Rad;
                double zz = (2 * Gauss(k, nz) - 1) * Half, wz = Weight(k, nz) * 2 * Half;
                for (int j = 0; j < nt; j++)
                {
                    double t = 2 * Math.PI * (j + 0.5) / nt;
                    var p = new Vec3(0, 0, z) + new Vec3(r * Math.Cos(t), r * Math.Sin(t), 0) + axisB * zz;
                    var b = MagneticField.Solenoid(Vec3.Zero, Vec3.UnitZ, Rad, Half, sheet, p);
                    u -= sheet * axisB.Dot(b) * r * wr * wz * (2 * Math.PI / nt);
                }
            }

            return u;
        }

        private static double Gauss(int i, int n)
        {
            // n/4 four-point panels on [0, 1]
            int panel = i / 4, panels = n / 4;
            double x = MagneticFieldGauss.X[i % 4];
            return (panel + 0.5 + 0.5 * x) / panels;
        }

        private static double Weight(int i, int n) => MagneticFieldGauss.W[i % 4] * 0.5 / (n / 4);

        private static class MagneticFieldGauss
        {
            public static readonly double[] X = { -0.8611363115940526, -0.3399810435848563, 0.3399810435848563, 0.8611363115940526 };
            public static readonly double[] W = { 0.3478548451374538, 0.6521451548625461, 0.6521451548625461, 0.3478548451374538 };
        }

        [Theory]
        [InlineData(0.0055)]   // 0.5 mm apart
        [InlineData(0.008)]
        [InlineData(0.015)]
        public void CloseByThePullIsTheEnergysSlope(double z)
        {
            // b straight above a: its force from its sheet current in a's field against −dU/dz of its energy in that field
            double dz = 1e-5;
            var (f, _) = MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, Br, new Vec3(0, 0, z), Vec3.UnitZ, Rad, Half, Br);
            double slope = -(Energy(z + dz, Vec3.UnitZ) - Energy(z - dz, Vec3.UnitZ)) / (2 * dz);
            _out.WriteLine($"{(z - 2 * Half) * 1000:F1} mm gap: {f.Z:F4} N, −dU/dz {slope:F4} N");
            Assert.True(f.Z < 0, "lined up, they attract");
            Assert.True(Math.Abs(f.Z - slope) < 0.02 * Math.Abs(slope), "the force is the energy's slope");
        }

        [Fact]
        public void PolesAlikeRepelAndUnlikeAttract()
        {
            var at = new Vec3(0, 0, 0.008);
            var (lined, _) = MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, Br, at, Vec3.UnitZ, Rad, Half, Br);
            var (facing, _) = MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, Br, at, -Vec3.UnitZ, Rad, Half, Br);
            var side = new Vec3(0.012, 0, 0);
            var (parallel, _) = MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, Br, side, Vec3.UnitZ, Rad, Half, Br);
            var (opposed, _) = MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, Br, side, -Vec3.UnitZ, Rad, Half, Br);
            _out.WriteLine($"stacked: lined up {lined.Z:F3} N, north to north {facing.Z:F3} N; side by side: parallel {parallel.X:F3} N, opposed {opposed.X:F3} N");
            Assert.True(lined.Z < 0 && facing.Z > 0, "stacked: unlike poles attract, alike repel");
            Assert.True(Math.Abs(lined.Z + facing.Z) < 1e-9 * Math.Abs(lined.Z), "flipping one flips the force");
            Assert.True(parallel.X > 0 && opposed.X < 0, "side by side: parallel repel, opposed attract");
        }

        [Fact]
        public void AMagnetAcrossTheFieldTurnsToLineUp()
        {
            // b on a's axis 60 mm up, magnetised along x: a's field there is along +z, the torque m × B turns b's x towards z
            double d = 0.06;
            var (_, t) = MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, Br, new Vec3(0, 0, d), Vec3.UnitX, Rad, Half, Br, near: 1e9);
            double field = MagneticField.Mu0 * 2 * Moment / (4 * Math.PI * d * d * d), torque = Moment * field;
            _out.WriteLine($"torque {t.Y:E4} N·m about y, dipole m·B {-torque:E4} N·m");
            Assert.True(Math.Abs(t.Y + torque) < 0.01 * torque, "m × B, within a percent");
        }

        [Fact]
        public void TheyPushEachOtherAsMuch()
        {
            var ca = new Vec3(0.001, -0.002, 0.0);
            var cb = new Vec3(0.004, 0.003, 0.009);
            var axisA = new Vec3(0.2, 0.1, 1).Normalized();
            var axisB = new Vec3(-0.3, 0.4, 1).Normalized();
            var (fb, tb) = MagneticField.MagnetOnMagnet(ca, axisA, Rad, Half, Br, cb, axisB, Rad, Half, Br);
            var (fa, ta) = MagneticField.MagnetOnMagnet(cb, axisB, Rad, Half, Br, ca, axisA, Rad, Half, Br);
            var spin = tb + ta + (cb - ca).Cross(fb);   // about a's centre: b's torque, a's, and b's force's moment
            _out.WriteLine($"on b {fb} N, on a {fa} N; the torques' sum {spin.Length:E3} N·m");
            Assert.True((fa + fb).Length < 0.01 * fb.Length, "action and reaction within a percent");
            Assert.True(spin.Length < 0.02 * (tb.Length + (cb - ca).Cross(fb).Length), "no torque from nothing");
        }

        private static PartLibrary Lib => PartLibrary.Default;



        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoMagnetsOnTheFloorPartOrMeetByTheirPoles(bool flipped)
        {
            var w = new WorldDocument();
            // a body's pose is at its base: the flipped one's at its top
            var a = w.AddBody("cylinder", 0.01, 0.01, 0.005, new WorldPose { X = -0.008 }, "PLA");
            var b = w.AddBody("cylinder", 0.01, 0.01, 0.005, new WorldPose { X = 0.008, Z = flipped ? 0.005 : 0, Roll = flipped ? 180 : 0 }, "PLA");
            a.Parameters[WorldPhysics.MagnetKey] = "N42";
            b.Parameters[WorldPhysics.MagnetKey] = "N42";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
            double a0 = p.PoseOf(a.Id)!.Value.Position.X, b0 = p.PoseOf(b.Id)!.Value.Position.X;
            // side by side they meet in three milliseconds; left there they roll over into a stack sooner or later, as disc
            // magnets on a table do, so they are looked at while they lie side by side
            for (int i = 0; i < (flipped ? 20 : 300); i++) p.Advance(1e-3, null);
            double a1 = p.PoseOf(a.Id)!.Value.Position.X, b1 = p.PoseOf(b.Id)!.Value.Position.X;
            _out.WriteLine($"{(flipped ? "opposed" : "parallel")}: a {a0 * 1000:F2} → {a1 * 1000:F2} mm, b {b0 * 1000:F2} → {b1 * 1000:F2} mm");
            if (flipped) Assert.True(b1 - a1 < b0 - a0 - 0.002, "opposed side by side, they come together");
            else Assert.True(b1 - a1 > b0 - a0 + 0.002, "parallel side by side, they push apart");
            Assert.True(Math.Abs((a1 - a0) + (b1 - b0)) < 0.2 * Math.Abs(b1 - b0), "each moves as much as the other");
        }

        private static WorldObject Magnet(WorldDocument w, WorldPose at, bool still = false, string material = "PLA")
        {
            var o = w.AddBody("cylinder", 2 * Rad, 2 * Rad, 2 * Half, at, material);
            o.Parameters[WorldPhysics.MagnetKey] = "N42";
            o.IsStatic = still;
            return o;
        }

        private static SceneBody BodyOf(WorldPhysics p, WorldObject o) => p.Scene.Bodies.First(x => x.Id == o.Id);

        private static double EnergyOf(WorldPhysics p, WorldObject a, WorldObject b)
        {
            // theirs in each other's field, by the far one's own frame, and what they move and turn with
            SceneBody ab = BodyOf(p, a), bb = BodyOf(p, b);
            var axisA = p.PoseOf(a.Id)!.Value.Orientation.Rotate(Vec3.UnitZ);
            var axisB = p.PoseOf(b.Id)!.Value.Orientation.Rotate(Vec3.UnitZ);
            double br = Magnetics.Remanence("N42"), sheet = br / MagneticField.Mu0, u = 0;
            var e1 = axisB.Cross(Math.Abs(axisB.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY).Normalized();
            var e2 = axisB.Cross(e1);
            for (int i = 0; i < 8; i++)
            for (int k = 0; k < 8; k++)
            for (int j = 0; j < 32; j++)
            {
                double r = Gauss(i, 8) * Rad, t = 2 * Math.PI * (j + 0.5) / 32;
                var q = bb.Position + axisB * ((2 * Gauss(k, 8) - 1) * Half) + (e1 * Math.Cos(t) + e2 * Math.Sin(t)) * r;
                u -= sheet * axisB.Dot(MagneticField.Solenoid(ab.Position, axisA, Rad, Half, sheet, q)) * r * Weight(i, 8) * Rad * Weight(k, 8) * 2 * Half * (2 * Math.PI / 32);
            }

            return u + ab.KineticEnergy + bb.KineticEnergy + 9.81 * (ab.Mass * ab.Position.Z + bb.Mass * bb.Position.Z);
        }

        /// <summary>[miknatis-carpisma] Eleven of twelve such pairs met and flew off again, with several times the energy they had met with.</summary>
        [Fact]
        public void TwoMagnetsThatMeetStayTogether()
        {
            for (int k = 0; k < 12; k++)
            {
                var w = new WorldDocument();
                var a = Magnet(w, new WorldPose { X = -0.008 - k * 1e-6 });
                var b = Magnet(w, new WorldPose { X = 0.008, Z = 2 * Half, Roll = 180 });
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
                double start = EnergyOf(p, a, b), most = 0, fast = 0, widest = 0;
                for (int i = 1; i <= 60; i++)
                {
                    p.Advance(1e-3, null);
                    most = Math.Max(most, EnergyOf(p, a, b) - start);
                    fast = Math.Max(fast, BodyOf(p, b).Velocity.Length);
                    if (i > 20) widest = Math.Max(widest, Math.Abs((BodyOf(p, b).Position - BodyOf(p, a).Position).Length - 2 * Rad));
                }

                double apart = (BodyOf(p, b).Position - BodyOf(p, a).Position).Length, late = BodyOf(p, b).Velocity.Length;
                _out.WriteLine($"{k} µm farther: {apart * 1000:F3} mm apart after 60 ms, {late:F4} m/s (they met at {fast:F2} m/s); energy at most {most * 1000:F4} mJ over the start");
                Assert.True(widest < 1e-4, $"{widest * 1e6:F0} µm from side by side once they had met");
                Assert.True(late < 0.6, "what is left rattles them together, not apart");
                Assert.True(most < 1e-5, "nothing gives them energy");
            }
        }

        /// <summary>[miknatis-carpisma] Coaxial in empty space: the speed it meets the other with is what their field gave.</summary>
        [Theory]
        [InlineData(0.006)]
        [InlineData(0.01)]
        public void ItMeetsTheOtherWithTheEnergyOfTheField(double gap)
        {
            var w = new WorldDocument();
            var a = Magnet(w, new WorldPose { Z = 0.2 }, still: true);
            var b = Magnet(w, new WorldPose { Z = 0.2 + 2 * Half + gap }, material: "steel");
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
            p.Scene.Gravity = Vec3.Zero;
            p.Scene.AirDensity = 0;
            double br = Magnetics.Remanence("N42") / Br, start = Energy(2 * Half + gap, Vec3.UnitZ) * br * br;
            var body = BodyOf(p, b);
            double worst = 0, last = 0, speed = 0;
            for (int i = 0; i < 4000; i++)
            {
                p.Advance(1e-4, null);
                double z = body.Position.Z - BodyOf(p, a).Position.Z, apart = z - 2 * Half;
                if (body.Velocity.Length < speed) break;   // they have met
                double gave = start - Energy(z, Vec3.UnitZ) * br * br;
                if (apart < 0.8 * gap) worst = Math.Max(worst, Math.Abs(body.KineticEnergy / gave - 1));
                last = apart;
                speed = body.Velocity.Length;
            }

            _out.WriteLine($"from {gap * 1000} mm: {speed:F2} m/s at {last * 1000:F2} mm, at most {100 * worst:F2} % off the field's energy");
            Assert.True(last < 0.75 * gap, "it came");
            Assert.True(worst < 0.04, $"{100 * worst:F2} % off");
        }

        /// <summary>[miknatis-carpisma] Held to what closes a gap in a millisecond, a touching magnet let go at a twentieth of its pull.</summary>
        [Theory]
        [InlineData(true, 0.9, true)]
        [InlineData(true, 1.1, false)]
        [InlineData(false, 0.9, true)]
        [InlineData(false, 1.1, false)]
        public void WhatTheyHoldIsTheirPull(bool magnet, double share, bool holds)
        {
            var w = new WorldDocument();
            var a = Magnet(w, new WorldPose { Z = 0.2 }, still: true, material: "steel");
            var b = magnet ? Magnet(w, new WorldPose { Z = 0.194 }, material: "steel") : w.AddBody("box", 0.02, 0.02, 0.005, new WorldPose { Z = 0.194 }, "steel");
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
            double br = Magnetics.Remanence("N42");
            double pull = magnet
                ? -MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, br, new Vec3(0, 0, 2 * Half + Magnetics.ContactGap), Vec3.UnitZ, Rad, Half, br).Force.Z
                : Magnetics.MagnetPull(br, Rad, 2 * Half, 0);
            var body = BodyOf(p, b);
            var touches = new List<ContactSample>();
            double presses = 0;
            for (int i = 0; i < 500; i++)
            {
                if (i > 100) body.AddForce(new Vec3(0, 0, body.Mass * 9.81 - Math.Min(1, (i - 100) / 200.0) * share * pull));
                p.Advance(1e-3, null);
                touches.Clear();
                p.Scene.CopyContacts(touches);
                if (touches.Any(c => c.A == body || c.B == body)) presses = touches.Where(c => c.A == body || c.B == body).Sum(c => c.NormalForce);   // (none while it sleeps)
            }

            double apart = BodyOf(p, a).Position.Z - body.Position.Z - 2 * Half;
            // [degen-yay] what is left of the pull presses it on the contact's spring of 480 Hz ([levha-yuk] one for the pair, of the part's own mass)
            double gives = presses / (body.Mass * Math.Pow(2 * Math.PI * 480, 2));
            _out.WriteLine($"{(magnet ? "two magnets" : "magnet and steel")}: {share * pull:F1} N of {pull:F1} N, {apart * 1000:F4} mm apart, pressed by {presses:F2} N, which gives {gives * 1000:F4} mm");
            if (holds)
            {
                Assert.InRange(presses, 0.9 * (1 - share) * pull, 1.15 * (1 - share) * pull);
                // (seven points, one more on one side than on the other: it leans, and its middle is in by up to a twenty-fifth more; the lighter magnet bears
                // 120 times its weight, which is held without give)
                Assert.InRange(-apart, magnet ? -1e-5 : 0.99 * gives, 1.05 * gives);
            }
            else Assert.True(apart > 0.01, "it let go");
        }

        /// <summary>[miknatis-carpisma] Side by side, nearly touching: rings a few micrometres too wide ran into the other magnet, whose field turns over there (24 % off).</summary>
        [Fact]
        public void TouchingSideBySideThePullGoesOnAsItWas()
        {
            double At(double gap) => -MagneticField.MagnetOnMagnet(Vec3.Zero, Vec3.UnitZ, Rad, Half, Br, new Vec3(2 * Rad + gap, 0, 0), -Vec3.UnitZ, Rad, Half, Br, gap: gap).Force.X;
            double near = At(1e-6), far = At(5e-5), farther = At(1e-4);
            _out.WriteLine($"1 µm {near:F3} N, 50 µm {far:F3} N, 100 µm {farther:F3} N");
            Assert.InRange(near, far, farther * 1.1);
            Assert.InRange(far, farther, farther * 1.06);
        }
    }
}
