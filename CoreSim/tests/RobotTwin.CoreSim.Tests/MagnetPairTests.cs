using System;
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
    }
}
