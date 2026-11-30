using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [phys] Joined bodies of very different masses (YOL_HARITASI d20-13): a weight hanging from two 10 g steel links on
    /// hinges, 1 to 1000 times their mass. The joints hold it; how far they open is the soft step's give, which grows with
    /// the weight over the light link's mass (the joint's stiffness is the link's effective mass × ω²): at rest 0.02 mm at
    /// 1:1, 0.9 mm at 100:1, 8.8 mm at 1000:1 (1.25 and 15 mm as it takes the weight). The limits are the documented validity
    /// range; the exact solve of a joint tree's rows that removes the give is d2-1. More iterations do not change it (it is
    /// not convergence).
    /// </summary>
    public class MassRatioChainTests
    {
        private readonly ITestOutputHelper _out;

        public MassRatioChainTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(1, 0.05e-3, 0.05e-3)]
        [InlineData(100, 1e-3, 1.5e-3)]
        [InlineData(1000, 10e-3, 18e-3)]
        public void AWeightHangsFromLightLinksAndTheJointsHold(double ratio, double atRest, double atStart)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            double light = 0.01, l = 0.05;
            Vec3 Below(double d) => new Vec3(0, 0, 1 - d);
            var size = new Vec3(0.01, 0.01, l);
            var l1 = s.AddBody(SceneBody.Box("l1", size, light, Below(l / 2), "steel"));
            var l2 = s.AddBody(SceneBody.Box("l2", size, light, Below(1.5 * l), "steel"));
            var w = s.AddBody(SceneBody.Box("w", new Vec3(0.05, 0.05, 0.05), light * ratio, Below(2 * l + 0.025), "steel"));
            var joints = new[]
            {
                s.AddJoint(JointKind.Hinge, l1, null, Below(0), Vec3.UnitY, "j1"),
                s.AddJoint(JointKind.Hinge, l2, l1, Below(l), Vec3.UnitY, "j2"),
                s.AddJoint(JointKind.Hinge, w, l2, Below(2 * l), Vec3.UnitY, "j3")
            };
            double worst = 0, now = 0;
            for (int i = 0; i < 2000; i++)
            {
                s.Step(1e-3);
                now = 0;
                foreach (var j in joints)
                {
                    var pa = j.A.ToWorld(j.LocalAnchorA);
                    var pb = j.B != null ? j.B.ToWorld(j.LocalAnchorB) : j.LocalAnchorB;
                    now = Math.Max(now, (pa - pb).Length);
                }

                worst = Math.Max(worst, now);
            }

            _out.WriteLine($"{ratio}:1 — the joints open {now * 1000:F3} mm at rest, at most {worst * 1000:F3} mm; the weight at {(1 - w.Position.Z) * 1000:F1} mm below the pivot (rigid: 125.0)");
            Assert.True(double.IsFinite(worst) && double.IsFinite(w.Position.Z));
            Assert.True(now < atRest, $"at rest the joints open under {atRest * 1000} mm");
            Assert.True(worst < atStart, $"taking the weight they open under {atStart * 1000} mm");
            _out.WriteLine($"  the weight moves at {w.Velocity.Length * 1000:F2} mm/s");
            Assert.InRange(w.Velocity.Length, 0, 0.01);   // it hangs still
        }
    }
}
