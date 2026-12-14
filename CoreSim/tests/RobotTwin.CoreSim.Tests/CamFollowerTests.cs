using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lab-mekanizma] An eccentric cam under a sprung follower: a disc on a shaft e off its middle pushes a roller on a rail.
    /// The roller is at e·cos θ + √(R² − e²·sin² θ) from the shaft, R the two radii together, and what the cam's motor and the
    /// follower's push did is in the parts' motion and in the friction's heat, with nothing left over.
    /// </summary>
    public class CamFollowerTests
    {
        private readonly ITestOutputHelper _out;

        public CamFollowerTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(1.0, 360)]
        [InlineData(3.0, 360)]
        [InlineData(3.0, 90)]
        public void ItsWorkIsAllAccountedFor(double push, double speed)
        {
            const double e = 0.015, rc = 0.05, rf = 0.012;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var cam = w.AddBody("cylinder", 2 * rc, 2 * rc, 0.01, new WorldPose { X = e, Z = 0.1 }, "PLA");
            var roller = w.AddBody("cylinder", 2 * rf, 2 * rf, 0.01, new WorldPose { X = e + rc + rf, Z = 0.1 }, "PLA");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = cam.Id, AnchorX = 1e-9, AnchorY = 0, AnchorZ = 0.105, AxisZ = 1, Drive = WorldJoint.DriveSpeedMode, DriveTarget = speed, DriveForce = 5 });
            w.Joints.Add(new WorldJoint { Id = "J2", Kind = WorldJointKind.Slider, ObjectA = roller.Id, AnchorX = e + rc + rf, AnchorZ = 0.105, AxisX = 1, AxisZ = 0, Drive = WorldJoint.DriveSpeedMode, DriveTarget = -20, DriveForce = push });
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            double worst = 0;
            for (int i = 0; i < 4000; i++)
            {
                p.Advance(p.Step, null);
                if (i < 200 || i % 10 != 0) continue;
                var c = p.PoseOf(cam.Id)!.Value.Position;
                double th = Math.Atan2(c.Y, c.X), x = p.PoseOf(roller.Id)!.Value.Position.X;
                worst = Math.Max(worst, Math.Abs(x - (e * Math.Cos(th) + Math.Sqrt((rc + rf) * (rc + rf) - e * e * Math.Sin(th) * Math.Sin(th)))));
            }

            foreach (var s in p.Energy.Sites) _out.WriteLine($"  {s.Site}: {s.From} → {s.To} {s.Joules * 1000:F4} mJ");
            var mech = p.EnergyBalance().Single(a => a.Account == EnergyAccount.Mechanical);
            _out.WriteLine($"place {worst * 1e6:F2} µm; mechanical in {mech.In * 1000:F3} mJ, short {mech.Unaccounted * 1000:F4} mJ ({100 * mech.Unaccounted / mech.In:F3} %)");
            Assert.InRange(worst, 0, 5e-5);
            // (the two rims' line contact itself: held exactly square, or with no weight to tilt the cam, up to 0.18 % over 45 … 720 °/s)
            Assert.InRange(Math.Abs(mech.Unaccounted), 0, 2e-3 * mech.In);
        }
    }
}
