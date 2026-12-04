using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [restitution] How high a dropped ball bounces, against measurements (from the test session: a steel ball came back at
    /// 0.65 and a rubber one at 0.53, where hardened steel on steel gives 0.9–0.95 and a rubber ball 0.7–0.85). A material's
    /// e is its coefficient of restitution on a rigid flat; a pair's, the energy each side gives back in proportion to the
    /// share of the impact it takes up, which is its compliance in series: e² = (e_a²/k_a + e_b²/k_b)/(1/k_a + 1/k_b). A
    /// rubber ball bounces as rubber on anything hard, a steel ball on concrete or wood as the softer floor lets it.
    /// </summary>
    public class RestitutionTests
    {
        private readonly ITestOutputHelper _out;

        public RestitutionTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 20 mm ball dropped from 0.5 m (3.13 m/s) on the floor or on a 10 cm block of the floor's material: its
        /// rebound speed over its impact speed, from its first bounce.</summary>
        private static double Bounce(string ball, string floor, bool onBlock)
        {
            var s = new PhysicsScene { GroundMaterial = floor };
            double top = 0;
            if (onBlock)
            {
                var block = s.AddBody(SceneBody.Box("block", new Vec3(0.1, 0.1, 0.1), 1000, new Vec3(0, 0, 0.05), floor));
                block.IsStatic = true;
                top = 0.1;
            }

            var b = s.AddBody(SceneBody.Sphere("ball", 0.01, 4.0 / 3 * Math.PI * 1e-6 * Materials.Get(ball).Density, new Vec3(0, 0, top + 0.01 + 0.5), ball));
            b.DragArea = Vec3.Zero;   // the bounce alone, not the air
            for (int i = 0; i < 6000; i++)
            {
                double vz = b.Velocity.Z;
                s.Step(1e-4);
                if (vz < -1 && b.Velocity.Z > 0.1) return b.Velocity.Z / -vz;
            }

            return double.NaN;
        }

        [Theory]
        [InlineData("steel", "steel", true, 0.88, 0.95)]      // hardened steel ball on a steel block (a table-tennis ball on the ITTF's steel block: 0.89–0.92)
        [InlineData("rubber", "wood", false, 0.70, 0.85)]     // a solid rubber ball on a wooden floor
        [InlineData("rubber", "concrete", false, 0.70, 0.85)]
        [InlineData("steel", "concrete", false, 0.55, 0.67)]  // a steel ball bearing on a concrete floor: 0.60 measured
        [InlineData("steel", "wood", false, 0.45, 0.62)]
        public void ADroppedBallBouncesAsMeasured(string ball, string floor, bool onBlock, double lo, double hi)
        {
            double e = Bounce(ball, floor, onBlock), table = Materials.Pair(ball, floor).Restitution;
            _out.WriteLine($"{ball} on {floor}{(onBlock ? " block" : " floor")}: e {e:F3} (the pair's {table:F3}), bounces to {e * e * 100:F0} % of its drop");
            var order = new[] { "steel/steel", "rubber/wood", "rubber/concrete", "steel/concrete", "steel/wood" };
            ValidationRecord.Gather("mech.restitution", Array.IndexOf(order, ball + "/" + floor), 5, e, r =>   // [d21-1b] the five pairs in the row's order
                ValidationRecord.Cells("mech.restitution", ValidationRecord.Cell.Of("0,9–0,95; 0,70–0,85; 0,70–0,85; 0,60; 0,45–0,62", "0.9–0.95; 0.70–0.85; 0.70–0.85; 0.60; 0.45–0.62"),
                    ValidationRecord.Nums("0.000", "", "; ", r), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—")));
            Assert.InRange(e, lo, hi);
            Assert.InRange(e, table - 0.02, table + 0.01);   // the solver gives back what the pair says
        }

        [Fact]
        public void APairBouncesAsTheEnergyEachSideGivesBack()
        {
            // the stiffer side takes little of the impact: rubber on steel is rubber's, steel on steel steel's
            Assert.Equal(Materials.Get("rubber").Restitution, Materials.Pair("rubber", "steel").Restitution, 2);
            Assert.Equal(Materials.Get("steel").Restitution, Materials.Pair("steel", "steel").Restitution, 9);
            // the softer side's e weighs more: steel on concrete between the two, nearer concrete's
            double sc = Materials.Pair("steel", "concrete").Restitution;
            Assert.InRange(sc, Materials.Get("concrete").Restitution, Materials.Get("steel").Restitution);
            Assert.True(sc < (Materials.Get("concrete").Restitution + Materials.Get("steel").Restitution) / 2);
        }
    }
}
