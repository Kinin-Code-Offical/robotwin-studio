using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [flex-wing] A wing that is a flexible body flies strip by strip on its pieces. Held at one end in a steady 15 m/s
    /// wind at 5° incidence, without gravity (the lift alone): a stiff one lifts as the rigid wing does, and a PLA one bends
    /// up under its lift as the cantilever with those strip loads says, Σ Fᵢ·aᵢ²·(3L − aᵢ)/(6·E·I).
    /// </summary>
    public class FlexWingTests
    {
        private readonly ITestOutputHelper _out;

        public FlexWingTests(ITestOutputHelper output) => _out = output;

        private const double Chord = 0.15, Span = 0.8, Wind = 15;

        private static (WorldPhysics Physics, WorldObject Wing) Wing(bool flex, string material, double thickness)
        {
            var w = new WorldDocument();
            var wing = w.AddBody("wing", Chord, Span, thickness, new WorldPose { Z = 0.5 }, material);
            wing.IsStatic = true;   // a flexible one is held at its −y end
            wing.Parameters["incidence"] = "5";
            wing.Parameters["airfoil"] = "naca0012";
            if (flex)
            {
                wing.Parameters[WorldPhysics.FlexKey] = "true";
                wing.Parameters[WorldPhysics.FlexDampingKey] = "0.5";
            }

            w.Environment.Gravity = 0;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            p.Scene.Wind = new Vec3(-Wind, 0, 0);   // the air comes at the leading edge (+x)
            return (p, wing);
        }

        [Fact]
        public void AStiffFlexibleWingLiftsAsTheRigidOne()
        {
            double Lift(bool flex)
            {
                var (p, wing) = Wing(flex, "steel", 0.012);
                Assert.Equal(flex, p.FlexPieces(wing.Id) != null);
                double sum = 0;
                for (int i = 0; i < 1000; i++)
                {
                    p.Advance(1e-3, null);
                    if (i >= 500) sum += p.WingLoads(wing.Id)!.Value.Force.Z;   // its mean over the last half second
                }

                Assert.InRange(p.WingLoads(wing.Id)!.Value.Alpha * 180 / Math.PI, 4.5, 5.5);
                return sum / 500;
            }

            double rigid = Lift(false), flexible = Lift(true);
            _out.WriteLine($"lift: rigid {rigid:F3} N, stiff flexible {flexible:F3} N");
            Assert.True(rigid > 3, "the wing lifts");
            ValidationRecord.Row("aero.flex-lift", rigid, flexible, "N", 3, 2);   // [d21-1b]
            Assert.InRange(flexible, rigid * 0.99, rigid * 1.01);
        }

        [Fact]
        public void AFlexibleWingBendsUpUnderItsOwnLiftAsTheCantileverSays()
        {
            const double t = 0.010;
            var (p, wing) = Wing(true, "PLA", t);
            double z0 = p.FlexTip(wing.Id)!.Value.Z;
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            double rise = p.FlexTip(wing.Id)!.Value.Z - z0;
            var strips = p.WingStrips(wing.Id);
            double lift = p.WingLoads(wing.Id)!.Value.Force.Z, sumCl = strips.Sum(s => s.Cl * s.Area);
            double ei = StructuralMaterial.For("PLA").E * Chord * t * t * t / 12, expected = 0;
            foreach (var s in strips)
            {
                double f = lift * s.Cl * s.Area / sumCl, a = s.Point.Y + Span / 2;   // each strip's load by its Cl and area
                expected += f * a * a * (3 * Span - a) / (6 * ei);
            }

            _out.WriteLine($"lift {lift:F2} N on {strips.Count} strips: tip rises {rise * 1000:F2} mm (cantilever with those loads {expected * 1000:F2} mm)");
            Assert.True(rise > 0.005, "the lift bends it up");
            ValidationRecord.Row("aero.flex-sag", expected * 1000, rise * 1000, "mm", 2, 1);   // [d21-1b]
            Assert.InRange(rise, expected * 0.95, expected * 1.05);
        }
    }
}
