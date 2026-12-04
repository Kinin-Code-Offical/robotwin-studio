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
    /// [d5-4] [d2-12] Bent past yield, a flexible beam or plate hinges at its plastic moment and hardens as its material does:
    /// past its plastic moment Mp its hinge carries Mp + (H/E)·k·θp (H the linear hardening modulus from its yield and ultimate
    /// strengths and its elongation at break, k the section's spring). Loaded by its own weight (gravity ramped slowly to
    /// λ times what brings its first section to Mp), the part beyond the hinge turns down until λ·Mp·cos θ = Mp + (H/E)·k·θ;
    /// a perfectly plastic hinge would turn on to cos θ = 1/λ. Unloaded, it keeps that set and no stress. A section bent until
    /// its outer fibre stretches past the elongation at break snaps.
    /// </summary>
    public class PlasticityTests
    {
        private readonly ITestOutputHelper _out;

        public PlasticityTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private static (WorldDocument World, WorldObject Body) Clamped(string material, double length, double width, double thick)
        {
            var w = new WorldDocument();
            var m = StructuralMaterial.For(material);
            var body = w.AddBody("box", length, width, thick, new WorldPose { Z = 0.5 }, material);
            body.MassKg = m.Density * length * width * thick;
            body.IsStatic = true;   // clamped along its −x end
            body.Parameters[WorldPhysics.FlexKey] = "true";
            body.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            return (w, body);
        }

        /// <summary>Gravity from <paramref name="from"/> to <paramref name="to"/> (m/s²) over <paramref name="seconds"/>, then held as long again.</summary>
        private static void Ramp(WorldPhysics p, double from, double to, double seconds)
        {
            int n = (int)Math.Round(seconds / 1e-3);
            for (int i = 1; i <= 2 * n; i++)
            {
                double g = from + (to - from) * Math.Min(1.0, (double)i / n);
                p.Scene.Gravity = new Vec3(0, 0, -g);
                p.Advance(1e-3, null);
            }
        }

        /// <summary>
        /// The moment its weight puts on its first section now (N·m): every free piece's weight times its reach past the line
        /// where its clamped pieces join the free ones, measured where the pieces hang.
        /// </summary>
        private static double WeightMoment(WorldPhysics p, string id, double g)
        {
            bool Mine(SceneBody b) => b.Id == id || b.Id.StartsWith(id + ":esnek", StringComparison.Ordinal);
            var hinge = p.Scene.Joints.Where(j => j.B != null && Mine(j.A) && Mine(j.B) && j.A.IsStatic != j.B.IsStatic).Select(j => j.WorldAnchor.X).Average();
            return p.Scene.Bodies.Where(b => Mine(b) && !b.IsStatic).Sum(b => b.Mass * g * (b.Position.X - hinge));
        }

        /// <summary>The hinge's turn where λ·Mp·cos θ = Mp + kp·θ (bisection).</summary>
        private static double Settled(double lambda, double mp, double kp)
        {
            double lo = 0, hi = Math.Acos(1 / lambda);
            for (int i = 0; i < 60; i++)
            {
                double mid = (lo + hi) / 2;
                if (lambda * mp * Math.Cos(mid) > mp + kp * mid) lo = mid;
                else hi = mid;
            }

            return (lo + hi) / 2;
        }

        /// <summary>
        /// A 100 × 10 × 3 mm steel bar (S235: H/E 0.0024) under 1.15 times the weight that brings its first section (half a
        /// piece from the clamp) to its plastic moment: its hinge turns 0.35 rad, not the 0.52 a perfectly plastic one would;
        /// unloaded, its tip stays where that set puts it.
        /// </summary>
        [Fact]
        public void ABeamsHingeHardensAsItsMaterialDoes()
        {
            const double L = 0.1, B = 0.01, H = 0.003, Lambda = 1.15;
            var (w, bar) = Clamped("steel", L, B, H);
            var m = StructuralMaterial.For("steel");
            var p = WorldPhysics.Build(w, Geometry, null);
            int n = p.FlexPieces(bar.Id)!.Count - 1;   // its segments: half pieces at its ends
            double piece = L / n, x0 = piece / 2;
            double mp = m.Yield * B * H * H / 4, k = m.E * B * H * H * H / 12 / piece, kp = m.Hardening / m.E * k;
            double g = mp / (m.Density * B * H * (L - x0) * (L - x0) / 2);
            Ramp(p, 9.81, Lambda * g, 0.5);
            var loaded = p.FlexStateOf(bar.Id)!.Value;
            double turned = loaded.ResidualTip / (L - x0), carried = WeightMoment(p, bar.Id, Lambda * g), law = mp + kp * turned;
            Ramp(p, Lambda * g, 0, 0.5);
            var free = p.FlexStateOf(bar.Id)!.Value;
            _out.WriteLine($"{n} segments, {g / 9.81:F0} g to first yield; at {Lambda}×: hinge {turned:F3} rad (cos estimate {Settled(Lambda, mp, kp):F3}, perfectly plastic {Math.Acos(1 / Lambda):F3}); " +
                           $"its weight's moment there {carried:F3} N·m against Mp + kp·θp {law:F3} (Mp {mp:F3}); " +
                           $"unloaded: tip {free.TipDeflection * 1000:F2} mm off straight, its set {free.ResidualTip * 1000:F2} mm, σeq {free.EquivalentStress / 1e6:F1} MPa");
            ValidationRecord.Row("flex.hinge-hardening", law, carried, "N·m", 3, 1);
            Assert.True(loaded.Plastic);
            Assert.InRange(carried, law - 0.25 * kp * turned, law + 0.25 * kp * turned);   // its hardening, to a quarter
            Assert.InRange(free.TipDeflection, 0.9 * free.ResidualTip, 1.1 * free.ResidualTip);
            Assert.True(free.EquivalentStress < 0.1 * m.Yield, "unloaded, the set carries no stress");
        }

        /// <summary>
        /// A 200 × 200 × 3 mm steel plate clamped along one edge, under 1.05 times the weight that brings its first row of
        /// sides to the plate's plastic moment σy·h²/4 a unit width: the row hinges and turns 0.22 rad (a perfectly plastic
        /// one 0.31); unloaded it keeps that set, free of stress.
        /// </summary>
        [Fact]
        public void APlateHingesAtItsPlasticMomentAndKeepsItsSet()
        {
            const double A = 0.2, H = 0.003, Lambda = 1.05;
            var (w, plate) = Clamped("steel", A, A, H);
            var m = StructuralMaterial.For("steel");
            var p = WorldPhysics.Build(w, Geometry, null);
            var lattice = p.FlexPlateOf(plate.Id)!;
            double cu = lattice.CellU, x0 = cu / 2, nu = Math.Max(0, Math.Min(0.49, m.Nu));
            double d = m.E * H * H * H / (12 * (1 - nu * nu)), mp = m.Yield * H * H / 4, kp = m.Hardening / m.E * d / cu;
            double g = mp / (m.Density * H * (A - x0) * (A - x0) / 2);
            Ramp(p, 9.81, Lambda * g, 0.5);
            var loaded = p.FlexStateOf(plate.Id)!.Value;
            double turned = loaded.ResidualTip / (A - x0), carried = WeightMoment(p, plate.Id, Lambda * g) / A, law = mp + kp * turned;
            Ramp(p, Lambda * g, 0, 0.5);
            var free = p.FlexStateOf(plate.Id)!.Value;
            _out.WriteLine($"{lattice.Nu}×{lattice.Nv} cells, {g / 9.81:F0} g to first hinge; at {Lambda}×: hinge {turned:F3} rad (cos estimate {Settled(Lambda, mp, kp):F3}, perfectly plastic {Math.Acos(1 / Lambda):F3}); " +
                           $"its weight's moment there {carried:F2} N·m/m against mp + kp·θp {law:F2} (mp {mp:F2}); " +
                           $"unloaded: edge {free.TipDeflection * 1000:F2} mm off flat, its set {free.ResidualTip * 1000:F2} mm, σeq {free.EquivalentStress / 1e6:F1} MPa");
            ValidationRecord.Row("flex.plate-hinge", law, carried, "N·m/m", 1, 1);
            ValidationRecord.Row("flex.plate-set", free.ResidualTip * 1000, free.TipDeflection * 1000, "mm", 2, 1);
            Assert.True(loaded.Plastic);
            Assert.InRange(carried, 0.97 * law, 1.03 * law);
            Assert.InRange(free.TipDeflection, 0.9 * free.ResidualTip, 1.1 * free.ResidualTip);
            Assert.True(free.EquivalentStress < 0.15 * m.Yield, "unloaded, the set carries little stress");
        }

        /// <summary>
        /// A 100 × 10 × 2 mm PLA strip (elongation at break 6 %) under three times its first yield's weight folds at its first
        /// section and snaps there once its outer fibre stretches 6 %: the event says so and the rest falls away. A steel one
        /// (26 %) of the same size only bends.
        /// </summary>
        [Theory]
        [InlineData("PLA", true)]
        [InlineData("steel", false)]
        public void AStripBentPastItsElongationAtBreakSnaps(string material, bool snaps)
        {
            const double L = 0.1, B = 0.01, H = 0.002, Lambda = 3;
            var (w, strip) = Clamped(material, L, B, H);
            var m = StructuralMaterial.For(material);
            var p = WorldPhysics.Build(w, Geometry, null);
            int n = p.FlexPieces(strip.Id)!.Count;
            double x0 = L / n / 2, mp = m.Yield * B * H * H / 4;
            double g = mp / (m.Density * B * H * (L - x0) * (L - x0) / 2);
            double z0 = p.FlexTip(strip.Id)!.Value.Z;
            Ramp(p, 9.81, Lambda * g, 0.3);
            var snapped = p.DrainEvents().Where(e => e.Code == EventCodes.FlexSnapped).ToList();
            double drop = z0 - p.FlexTip(strip.Id)!.Value.Z;
            _out.WriteLine($"{material}: {g / 9.81:F0} g to first yield, at {Lambda}× its tip {drop * 1000:F0} mm down; {(snapped.Count > 0 ? snapped[0].English : "did not snap")}");
            if (snaps)
            {
                Assert.Single(snapped);
                Assert.InRange(snapped[0].Value, m.Elongation, 1.5 * m.Elongation);
                Assert.True(drop > L, "the snapped part falls away");
            }
            else
            {
                Assert.Empty(snapped);
                Assert.True(drop < L, "it hangs on, bent");
            }
        }
    }
}
