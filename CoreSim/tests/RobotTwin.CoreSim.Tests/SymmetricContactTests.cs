using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [symmetric] A body landing symmetrically leaves symmetrically (from an outside review and the test session's
    /// measurements): a 10 cm box dropped flat from a metre, bouncing and settling for 1.5 s, gets no sideways speed and no
    /// spin. Its four corners' normals are solved together (Mechanics/PhysicsScene.Patches.cs); one after the other, the
    /// first corner stopped the box alone and tipped it for an instant, each corner's friction pushed against the tip, and
    /// the box left the floor at 0.14 m/s sideways turning at 0.17 rad/s, 8.5 cm from where it fell.
    /// </summary>
    public class SymmetricContactTests
    {
        private readonly ITestOutputHelper _out;

        public SymmetricContactTests(ITestOutputHelper output) => _out = output;

        private static (double Sideways, double Spin, Vec3 End, double Bounce) Drop(double yaw, double roll, bool together, string material = "abs")
        {
            var s = new PhysicsScene { PatchesTogether = together };
            var b = s.AddBody(SceneBody.Box("box", new Vec3(0.1, 0.1, 0.1), 0.5, new Vec3(0, 0, 1.0), material));
            b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, yaw * Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitX, roll * Math.PI / 180);
            double sideways = 0, spin = 0, bounce = 0;
            for (int i = 0; i < 1500; i++)
            {
                double vz = b.Velocity.Z;
                s.Step(1e-3);
                if (bounce == 0 && b.Velocity.Z > vz + 0.5) bounce = b.Velocity.Z / -vz;
                sideways = Math.Max(sideways, Math.Sqrt(b.Velocity.X * b.Velocity.X + b.Velocity.Y * b.Velocity.Y));
                spin = Math.Max(spin, b.AngularVelocity.Length);
            }

            return (sideways, spin, b.Position, bounce);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(45, 0)]
        [InlineData(30, 90)]   // on another face, turned
        public void ABoxDroppedFlatNeitherSlidesNorSpins(double yaw, double roll)
        {
            var now = Drop(yaw, roll, together: true);
            var before = Drop(yaw, roll, together: false);
            _out.WriteLine($"yaw {yaw}°, roll {roll}°: sideways at most {now.Sideways:E2} m/s, spin {now.Spin:E2} rad/s, ends {Math.Sqrt(now.End.X * now.End.X + now.End.Y * now.End.Y) * 1000:F6} mm off (bounce ratio {now.Bounce:F3}); " +
                           $"point by point: {before.Sideways:E2} m/s, {before.Spin:E2} rad/s, {Math.Sqrt(before.End.X * before.End.X + before.End.Y * before.End.Y) * 1000:F2} mm off");
            double off = Math.Sqrt(now.End.X * now.End.X + now.End.Y * now.End.Y), offBefore = Math.Sqrt(before.End.X * before.End.X + before.End.Y * before.End.Y);
            ValidationRecord.Gather("mech.flat-drop", yaw * 1000 + roll, 3, (S: now.Sideways, W: now.Spin, E: off, Sb: before.Sideways, Wb: before.Spin, Eb: offBefore), r =>   // [d21-1b] the three drops, the worst of each
            {
                double E = r.Max(x => x.E);
                ValidationRecord.Cells("mech.flat-drop", ValidationRecord.Cell.Of("0 / 0 / 0"),
                    ValidationRecord.Text("{0} m/s / {1} rad/s / {2}{3} (nokta nokta: {4} m/s / {5} rad/s / {6} mm)", "{0} m/s / {1} rad/s / {2}{3} (point by point: {4} m/s / {5} rad/s / {6} mm)",
                        ValidationRecord.Sci(r.Max(x => x.S), 1), ValidationRecord.Sci(r.Max(x => x.W), 1), ValidationRecord.Sci(E, 1), E == 0 ? ("", "") : (" m", " m"),
                        ValidationRecord.Num(r.Max(x => x.Sb), "0.00"), ValidationRecord.Num(r.Max(x => x.Wb), "0.00"), ValidationRecord.Num(r.Max(x => x.Eb) * 1000, "0")),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            });
            Assert.True(now.Sideways < 1e-9, "no sideways speed");
            Assert.True(now.Spin < 1e-9, "no spin");
            Assert.True(Math.Abs(now.End.X) < 1e-9 && Math.Abs(now.End.Y) < 1e-9, "it rests where it fell");
            Assert.InRange(now.Bounce, before.Bounce * 0.98, before.Bounce * 1.02);   // the same bounce (point by point some of it went into the slide and spin)
        }
    }
}
