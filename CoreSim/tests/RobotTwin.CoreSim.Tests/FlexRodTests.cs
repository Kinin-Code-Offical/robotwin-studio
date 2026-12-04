using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [flex-rod] A flexible cylinder against beam theory with its round section: a solid steel rod and a thin-walled
    /// aluminium tube held level at one end sag under their own weight as q·L⁴/(8·E·I) says, with I = π(ro⁴ − ri⁴)/4, swing at
    /// (1.875²/2π)·√(E·I/(μ·L⁴)) and carry σ = M·ro/I at the clamp. A tube's mass is its ring's, not a solid cylinder's.
    /// </summary>
    public class FlexRodTests
    {
        private readonly ITestOutputHelper _out;

        public FlexRodTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o)
        {
            double density = StructuralMaterial.For(WorldPhysics.PhysicsMaterialOf(o)).Density;
            return new WorldBodyGeometry
            {
                Min = new Vec3(-o.SizeX / 2, -o.SizeX / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeX / 2, o.SizeZ), Shape = "cylinder-z",
                MassKg = o.MassKg ?? WorldPhysics.BodyVolume(o) * density
            };
        }

        private static WorldObject Rod(WorldDocument w, string material, double d, double length, double wall, double damping)
        {
            // level: the cylinder's axis (its z) turned onto x, held at its −z end
            var rod = w.AddBody("cylinder", d, d, length, new WorldPose { Z = 0.5, Pitch = 90 }, material);
            rod.IsStatic = true;
            rod.Parameters[WorldPhysics.FlexKey] = "true";
            rod.Parameters[WorldPhysics.FlexDampingKey] = damping.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (wall > 0) rod.Parameters["tube.wall"] = wall.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return rod;
        }

        [Theory]
        [InlineData("steel", 0.008, 0.40, 0.0)]       // a Ø8 mm steel rod, 400 mm
        [InlineData("aluminium", 0.020, 0.60, 0.001)]  // a Ø20 × 1 mm aluminium tube, 600 mm
        public void ARodOrTubeHeldLevelSagsAndSwingsAsItsRoundSectionSays(string material, double d, double length, double wall)
        {
            var w = new WorldDocument();
            var rod = Rod(w, material, d, length, wall, 0.005);
            Assert.True(WorldPhysics.IsFlexible(rod));
            var mat = StructuralMaterial.For(material);
            double ro = d / 2, ri = wall > 0 ? ro - wall : 0;
            double area = Math.PI * (ro * ro - ri * ri), i = Math.PI * (Math.Pow(ro, 4) - Math.Pow(ri, 4)) / 4;
            double mu = mat.Density * area, ei = mat.E * i;
            double sag = mu * 9.81 * Math.Pow(length, 4) / (8 * ei);
            double f1 = 1.875 * 1.875 / (2 * Math.PI) * Math.Sqrt(ei / (mu * Math.Pow(length, 4)));

            var p = WorldPhysics.Build(w, Geometry, null);
            var pieces = p.FlexPieces(rod.Id);
            Assert.NotNull(pieces);
            double total = Enumerable.Range(0, pieces!.Count).Sum(k => p.Scene.FindBody(k == 0 ? rod.Id : rod.Id + ":esnek" + k)!.Mass);
            Assert.Equal(mu * length, total, 6);   // a tube weighs its ring
            Assert.Equal(11, pieces.Count);   // ten segments: half pieces at the ends
            double z0 = p.FlexTip(rod.Id)!.Value.Z;
            var tip = new List<(double T, double Z)>();
            for (int k = 1; k <= 2500; k++)
            {
                p.Advance(1e-3, null);
                tip.Add((k * 1e-3, p.FlexTip(rod.Id)!.Value.Z - z0));
            }

            var late = tip.Where(s => s.T > 0.8).ToList();
            double mean = late.Average(s => s.Z);
            var ups = new List<double>();
            for (int k = 1; k < late.Count; k++)
                if (late[k - 1].Z < mean && late[k].Z >= mean) ups.Add(late[k].T);
            double f = (ups.Count - 1) / (ups[^1] - ups[0]);
            _out.WriteLine($"{material} Ø{d * 1000:0} mm wall {wall * 1000:0.0} mm: sag {-mean * 1e3:F4} mm (theory {sag * 1e3:F4}), f1 {f:F2} Hz (theory {f1:F2}), mass {mu * length * 1000:F1} g");
            string which = wall > 0 ? "tube" : "rod";   // [d21-1b]
            ValidationRecord.Row("flex." + which + "-sag", sag * 1e3, -mean * 1e3, "mm", 4, wall > 0 ? 2 : 1);
            ValidationRecord.Row("flex." + which + "-f1", f1, f, "Hz", 2, 1);
            Assert.InRange(-mean, sag * 0.97, sag * 1.03);
            Assert.InRange(f, f1 * 0.97, f1 * 1.03);
        }

        /// <summary>
        /// The clamp's section on a heavily damped rod at rest: its own weight bends the root with q·L²/2, a stress of M·ro/I at
        /// the outer fibre (the round section bends about the moments' resultant).
        /// </summary>
        [Fact]
        public void TheClampOfARodCarriesMTimesROverI()
        {
            var w = new WorldDocument();
            var rod = Rod(w, "steel", 0.008, 0.40, 0, 0.3);
            var mat = StructuralMaterial.For("steel");
            double ro = 0.004, i = Math.PI * Math.Pow(ro, 4) / 4, q = mat.Density * Math.PI * ro * ro * 9.81;
            double m = q * 0.40 * 0.40 / 2, sigma = m * ro / i;
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int k = 0; k < 2500; k++) p.Advance(1e-3, null);
            var reading = p.FlexStateOf(rod.Id)!.Value;
            _out.WriteLine($"root M {reading.Moment:F4} N·m (theory {m:F4}), σeq {reading.EquivalentStress / 1e6:F3} MPa (theory {sigma / 1e6:F3}) at {reading.Where * 1000:F0} mm");
            Assert.InRange(reading.Moment, m * 0.97, m * 1.03);
            ValidationRecord.Row("flex.rod-stress", sigma / 1e6, reading.EquivalentStress / 1e6, "MPa", 3, 1);   // [d21-1b]
            Assert.InRange(reading.EquivalentStress, sigma * 0.97, sigma * 1.03);
            Assert.True(reading.EquivalentStress < reading.Yield);
        }

        /// <summary>
        /// Loaded past a round section's plastic moment (4·σy·ro³/3) at the clamp, a steel rod yields: one event, a hinge at the
        /// plastic moment about the bending's resultant, and a set the rod keeps (drooping, its weight's arm and so the moment shrink).
        /// </summary>
        [Fact]
        public void ARodYieldsAtItsRoundSectionsPlasticMoment()
        {
            var w = new WorldDocument();
            const double d = 0.004, length = 0.30;
            var rod = Rod(w, "steel", d, length, 0, 0.3);
            var steel = StructuralMaterial.For("steel");
            double plastic = 4 * steel.Yield * Math.Pow(d / 2, 3) / 3, arm = length - 0.005;
            var weight = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = length - 0.005, Z = 0.5 - d / 2 - 0.0055 }, "steel");
            weight.MassKg = 1.3 * plastic / arm / 9.81;
            w.Joints.Add(new WorldJoint { Id = "j1", Kind = WorldJointKind.Fixed, ObjectA = weight.Id, ObjectB = rod.Id, AnchorX = length - 0.005, AnchorZ = 0.5 });
            var p = WorldPhysics.Build(w, o => o.Shape == "cylinder" ? Geometry(o) : new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" }, null);
            for (int k = 0; k < 3000; k++) p.Advance(1e-3, null);
            var s = p.FlexStateOf(rod.Id)!.Value;
            var events = p.DrainEvents().Where(e => e.Kind == PhysicsEventKind.Yielded).ToList();
            _out.WriteLine($"{weight.MassKg * 1000:F0} g: M {s.Moment:F3} N·m (plastic {plastic:F3}), σeq {s.EquivalentStress / 1e6:F0} MPa, tip {s.TipDeflection * 1000:F1} mm, set {s.ResidualTip * 1000:F1} mm");
            Assert.Single(events);
            Assert.True(s.Plastic);
            Assert.True(s.ResidualTip > 0.005, "the rod keeps a set");
        }

        /// <summary>A tube's default mass is its ring's (and its bottom disc's), not the solid cylinder's it used to be.</summary>
        [Fact]
        public void ATubeWeighsItsRingAndBottom()
        {
            var w = new WorldDocument();
            var cup = w.AddBody("cylinder", 0.07, 0.07, 0.10, new WorldPose(), "PLA");
            cup.Parameters["tube.wall"] = "0.002";
            cup.Parameters["tube.bottom"] = "0.003";
            double ring = Math.PI / 4 * (0.07 * 0.07 - 0.066 * 0.066) * 0.10, disc = Math.PI / 4 * 0.066 * 0.066 * 0.003;
            Assert.Equal(ring + disc, WorldPhysics.BodyVolume(cup), 12);
            var solid = w.AddBody("cylinder", 0.07, 0.07, 0.10, new WorldPose(), "PLA");
            Assert.Equal(Math.PI / 4 * 0.07 * 0.07 * 0.10, WorldPhysics.BodyVolume(solid), 12);
        }
    }
}
