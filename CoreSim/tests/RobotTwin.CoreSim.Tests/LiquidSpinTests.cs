using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuzey-gerilim-dogrulama] The liquid's own pushes turn it no more than they move it: a block of water let go in
    /// weightlessness, held together by its surface tension alone, keeps the angular momentum it started with (none) and
    /// stays one drop. Its incompressibility pushed along the particles' predicted line gained h·Σ v × Δ of spin each
    /// substep, and such a drop spun up from nothing to 12 rad/s in 0.7 s and flew apart.
    /// </summary>
    public class LiquidSpinTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidSpinTests(ITestOutputHelper output) => _out = output;

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void AWeightlessDropKeepsItsAngularMomentumAndStaysWhole()
        {
            const double s = 0.5e-3;
            var scene = new PhysicsScene { GroundEnabled = false, Gravity = Vec3.Zero };
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-0.008, -0.0052, 0.0148), new Vec3(0.008, 0.0052, 0.0252), s, _ => true));
            double worstSpin = 0;
            int lost = 0;
            for (int i = 1; i <= 1200; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i % 100 != 0) continue;
                var ps = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                var vs = Enumerable.Range(0, water.Count).Select(water.Velocity).ToList();
                var c = new Vec3(ps.Average(p => p.X), ps.Average(p => p.Y), ps.Average(p => p.Z));
                var vc = new Vec3(vs.Average(v => v.X), vs.Average(v => v.Y), vs.Average(v => v.Z));
                var l = Vec3.Zero;
                double inertia = 0;
                for (int k = 0; k < ps.Count; k++)
                {
                    var d = ps[k] - c;
                    l += d.Cross(vs[k] - vc);
                    inertia += d.LengthSquared;
                }

                worstSpin = Math.Max(worstSpin, l.Length / inertia);
                lost = ps.Count(p => (p - c).Length > 0.02);
                _out.WriteLine($"{i} ms: spin {l.Length / inertia:0.0000} rad/s, {lost} of {ps.Count} more than 20 mm off");
            }

            // [sivi-ilik-basinc] 0.028 rad/s, levelling off as the block draws round (a turn in four minutes): the pressure's pushes go along
            // the line a pair had at the substep's start, their evening is of the arrangement now. The plain rule gives 0.005 and lost 24.
            Assert.True(worstSpin < 0.04, $"spun up to {worstSpin:0.000} rad/s");
            Assert.True(lost < 0.01 * water.Count, $"{lost} particles flew off");
        }
    }
}
