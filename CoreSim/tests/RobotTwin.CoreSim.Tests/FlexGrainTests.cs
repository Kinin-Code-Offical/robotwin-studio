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
    /// [katman-esnek] A flexible body with its infill and the way of its layers or its grain: a print filled a fifth hangs as deep under its own weight
    /// as the solid one, being as much softer as it is lighter; one that stood as it was printed snaps between its layers at their share of the strength
    /// where one that lay only bends; a veneer with its grain across it splits; its layers wear by what pulls them.
    /// </summary>
    public class FlexGrainTests
    {
        private const double L = 0.1, B = 0.01, H = 0.002;

        private readonly ITestOutputHelper _out;

        public FlexGrainTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private static (WorldPhysics Physics, string Id, StructuralMaterial Stuff) Clamped(string material, string? grain, double infill, double length = L, double width = B, double thick = H)
        {
            var w = new WorldDocument();
            var body = w.AddBody("box", length, width, thick, new WorldPose { Z = 0.5 }, material);
            var stuff = WorldPhysics.SolidOf(new WorldObject { Material = material, Infill = infill }, material);
            body.Infill = infill;
            body.MassKg = stuff.Density * length * width * thick;
            body.IsStatic = true;   // clamped along its −x end
            body.Parameters[WorldPhysics.FlexKey] = "true";
            body.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            if (grain != null) body.Parameters[WorldPhysics.GrainKey] = grain;
            return (WorldPhysics.Build(w, Geometry, null), body.Id, stuff);
        }

        /// <summary>Gravity up to <paramref name="to"/> over <paramref name="seconds"/>; what it was when <paramref name="stop"/> was so, else that much.</summary>
        private static double Ramp(WorldPhysics p, double to, double seconds, Func<bool>? stop = null)
        {
            int n = (int)Math.Round(seconds / 1e-3);
            for (int i = 1; i <= n; i++)
            {
                double g = to * i / n;
                p.Scene.Gravity = new Vec3(0, 0, -g);
                p.Advance(1e-3, null);
                if (stop?.Invoke() == true) return g;
            }

            return to;
        }

        [Fact]
        public void APrintHangsAsItsInfillLeavesIt()
        {
            double Sag(double infill, out FlexReading state)
            {
                var (p, id, _) = Clamped("PLA", null, infill);
                double z0 = p.FlexTip(id)!.Value.Z;
                Ramp(p, 20 * 9.81, 0.4);
                for (int i = 0; i < 400; i++) p.Advance(1e-3, null);
                state = p.FlexStateOf(id)!.Value;
                return z0 - p.FlexTip(id)!.Value.Z;
            }

            double solid = Sag(1, out var whole), filled = Sag(0.2, out var part);
            _out.WriteLine($"20 g: solid {solid * 1000:F3} mm, safety {whole.SafetyFactor:F2}; a fifth filled {filled * 1000:F3} mm, safety {part.SafetyFactor:F2}");
            Assert.InRange(filled / solid, 0.98, 1.02);
            Assert.InRange(part.SafetyFactor / whole.SafetyFactor, 0.98, 1.02);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(0.2)]
        public void AStripPrintedStandingSnapsBetweenItsLayers(double infill)
        {
            var (p, id, m) = Clamped("PLA", "x", infill);
            double parts = m.OpensShare * m.Ultimate, g = parts * B * H * H / 6 / (m.Density * B * H * L * L / 2);   // where its clamp section's outer fibre is pulled that much
            bool Snapped() => p.DrainEvents().Any(e => e.Code == EventCodes.FlexSplit && e.Kind == PhysicsEventKind.JointBroken);
            Ramp(p, 0.5 * g, 0.3);
            var half = p.FlexStateOf(id)!.Value;
            double at = Ramp(p, 1.3 * g, 1.3, Snapped);
            var (lies, lying, _) = Clamped("PLA", null, infill);
            Ramp(lies, 1.3 * g, 1.3);
            var held = lies.FlexStateOf(lying)!.Value;
            _out.WriteLine($"{infill:P0} filled: snapped at {at / g:F3} of the {g / 9.81:F0} g worked out by hand; at half of it its safety was {half.SafetyFactor:F3}; one that lay stands 1.3 of it with {held.SafetyFactor:F2}");
            double weight = m.Density * B * H * L;
            if (infill == 1) ValidationRecord.Row("flex.layers-snap", weight * g, weight * at, "N", 3, 1);
            Assert.InRange(half.SafetyFactor, 1.95, 2.1);
            Assert.True(half.SplitsFirst && half.Layered);
            Assert.InRange(at / g, 0.97, 1.05);
            Assert.False(held.SplitsFirst);
            Assert.InRange(held.SafetyFactor * held.EquivalentStress / m.Yield, 0.999, 1.001);
            Assert.DoesNotContain(lies.DrainEvents(), e => e.Code is EventCodes.FlexSplit or EventCodes.FlexSnapped);

            // it falls: what is left at the clamp carries nothing
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            Assert.True(p.FlexTip(id)!.Value.Z < 0.5 - L / 2, "the piece falls away");
            Assert.True(p.FlexStateOf(id)!.Value.SafetyFactor > 10, "nothing pulls on what is left");
        }

        /// <summary>A pine board 200 × 120 × 3 mm held at an end, its grain along it and across it: only the second is near to splitting.</summary>
        [Fact]
        public void ABoardWithItsGrainAcrossItSplitsUnderLess()
        {
            FlexReading Held(string? grain, out StructuralMaterial m)
            {
                var (p, id, stuff) = Clamped("AHŞAP", grain, 1, 0.2, 0.12, 0.003);
                m = stuff;
                Ramp(p, 15 * 9.81, 0.4);
                for (int i = 0; i < 400; i++) p.Advance(1e-3, null);
                return p.FlexStateOf(id)!.Value;
            }

            var along = Held(null, out var m);
            var across = Held("y", out _);
            double split = m.OpensShare * m.Ultimate / across.BendingStress;
            _out.WriteLine($"15 g: along it safety {along.SafetyFactor:F2} (yield over stress {m.Yield / along.EquivalentStress:F2}), across it {across.SafetyFactor:F2} (by hand {split:F2})");
            Assert.InRange(across.SafetyFactor / split, 0.97, 1.03);
            Assert.True(across.SplitsFirst && !across.Layered);
            Assert.True(along.SafetyFactor > 5 * across.SafetyFactor);
        }

        /// <summary>
        /// [lif-esnekligi] A pine lath and a pine board held at an end hang by their stiffness that way: μ·g·L⁴/(8·E·I) with the grain along them, and as much
        /// deeper as wood is softer across its grain (a board's side holds it by a little, ν²·E⊥/E∥ at most).
        /// </summary>
        [Theory]
        [InlineData(0.01, null)]
        [InlineData(0.01, "y")]
        [InlineData(0.01, "0.707,0.707,0")]
        [InlineData(0.12, null)]
        [InlineData(0.12, "y")]
        public void WoodHangsByItsStiffnessThatWay(double width, string? grain)
        {
            const double length = 0.2, thick = 0.003;
            var (p, id, m) = Clamped("AHŞAP", grain, 1, length, width, thick);
            double e = grain == null ? m.E : grain == "y" ? m.E * m.AcrossShare : m.Lengthwise(Math.Sqrt(0.5)).E, z0 = p.FlexTip(id)!.Value.Z;
            Ramp(p, 9.81, 0.4);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            double sag = z0 - p.FlexTip(id)!.Value.Z, hand = m.Density * width * thick * 9.81 * Math.Pow(length, 4) / (8 * e * width * thick * thick * thick / 12);
            _out.WriteLine($"{width * 1000:F0} mm wide, grain {grain ?? "along"}: {sag * 1000:F3} mm (by hand {hand * 1000:F3})");
            if (width < 0.05 && grain == "y") ValidationRecord.Row("flex.wood-across", hand * 1000, sag * 1000, "mm", 3, 1);
            Assert.InRange(sag / hand, 0.94, 1.03);
        }

        /// <summary>The count of a flexible body's wear against the study's: a strip of standing layers bent to and fro lives as long by both.</summary>
        [Theory]
        [InlineData("x", 0.4)]
        [InlineData("x", 0.6)]
        [InlineData(null, 0.9)]
        public void ItsLayersWearByWhatPullsThem(string? grain, double share)
        {
            var m = StructuralMaterial.For("PLA");
            var weak = WeakPlanes.Of(m, WorldPhysics.GrainNamed(grain) ?? Vec3.UnitZ)!;
            double stress = share * m.Ultimate * (grain != null ? m.OpensShare : 1), w = B * H * H / 6;
            var life = new FlexFatigueLife("strip", "strip", m, 1, weak);
            const int cycles = 200;
            for (int i = 0; i <= 40 * cycles; i++)
                life.Add(new FlexReading(0, 0, 0, 0, 0, m.Yield, 0, false, 0, sectionMoments: new[] { new Vec3(0, stress * w * Math.Sin(i * Math.PI / 20), 0) }, modulusA: w, modulusB: w), 1e-3);
            double counted = life.Damage / cycles, study = 1 / Fatigue.LifeMap(m, new[] { stress, 0, 0, 0, 0, 0 }, false, weak)[0];
            _out.WriteLine($"{grain ?? "lying"}, ±{stress / 1e6:F1} MPa: {1 / counted:F0} cycles counted, {1 / study:F0} by the study");
            Assert.InRange(counted / study, 0.98, 1.02);
        }
    }
}
