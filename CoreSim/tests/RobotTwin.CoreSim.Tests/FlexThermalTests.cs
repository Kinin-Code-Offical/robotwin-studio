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
    /// [shared] A flexible beam grows with its temperature (α·ΔT); held at both ends it carries −E·α·ΔT until Euler's load, past
    /// which it bows out.
    /// </summary>
    public class FlexThermalTests
    {
        private readonly ITestOutputHelper _out;

        public FlexThermalTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        /// <summary>A static-rooted flexible bar (clamped at its −x end), and optionally a static block fixed to its +x end.</summary>
        private static (WorldDocument World, WorldObject Bar) Bar(string material, double l, double b, double h, bool heldAtTip)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var mat = StructuralMaterial.For(material);
            var bar = w.AddBody("box", l, b, h, new WorldPose { Z = 0.5 }, material);
            bar.MassKg = mat.Density * l * b * h;
            bar.IsStatic = true;
            bar.Parameters[WorldPhysics.FlexKey] = "true";
            bar.Parameters["temperature"] = "20";
            if (heldAtTip)
            {
                var block = w.AddBody("box", 0.02, 0.03, 0.03, new WorldPose { X = l / 2 + 0.01, Z = 0.5 - 0.015 + h / 2 }, "steel");
                block.IsStatic = true;
                w.Joints.Add(new WorldJoint { Id = "clamp", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = l / 2, AnchorZ = 0.5 + h / 2 });
            }

            return (w, bar);
        }

        /// <summary>A 300 mm aluminium bar clamped at one end, warmed by 100 K: it grows α·ΔT·L = 0.69 mm, free of stress.</summary>
        [Fact]
        public void AWarmedBarFreeAtOneEndGrowsByAlphaDeltaT()
        {
            var (w, bar) = Bar("ALÜMİNYUM", 0.3, 0.02, 0.005, heldAtTip: false);
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            double x0 = p.FlexTip(bar.Id)!.Value.X;
            p.SetTemperature(bar.Id, 120);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            double grew = p.FlexTip(bar.Id)!.Value.X - x0, expected = StructuralMaterial.For("ALÜMİNYUM").Alpha * 100 * 0.3;
            var s = p.FlexStateOf(bar.Id)!.Value;
            _out.WriteLine($"+100 K: the tip moved {grew * 1e3:F4} mm along the bar (α·ΔT·L {expected * 1e3:F4} mm); thermal stress {s.ThermalStress / 1e6:F2} MPa");
            ValidationRecord.Row("flex.bar-grows", expected * 1e3, grew * 1e3, "mm", 4);   // [d21-1b]
            Assert.InRange(grew, 0.95 * expected, 1.03 * expected);
            Assert.Equal(0, s.ThermalStress);
        }

        /// <summary>
        /// A stocky 100 × 10 × 10 mm steel bar clamped at both ends, warmed by 50 K: it cannot grow and carries −E(T)·α·ΔT
        /// (−118 MPa), far under its Euler stress (6.6 GPa), so it stays straight.
        /// </summary>
        [Fact]
        public void AStockyBarHeldAtBothEndsCarriesMinusEAlphaDeltaT()
        {
            var (w, bar) = Bar("steel", 0.1, 0.01, 0.01, heldAtTip: true);
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            var before = p.FlexPieces(bar.Id)!.Select(x => x.Position).ToList();
            p.SetTemperature(bar.Id, 70);
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            var steel = StructuralMaterial.For("steel");
            double expected = -steel.E * steel.ModulusFactor(p.TemperatureOf(bar.Id)) * steel.Alpha * (p.TemperatureOf(bar.Id) - 20);
            var s = p.FlexStateOf(bar.Id)!.Value;
            double moved = p.FlexPieces(bar.Id)!.Select((x, i) => (x.Position - before[i]).Length).Max();
            _out.WriteLine($"+50 K held: thermal stress {s.ThermalStress / 1e6:F2} MPa (−E·α·ΔT {expected / 1e6:F2}), von Mises {s.EquivalentStress / 1e6:F1} MPa, buckled {s.ThermalBuckled}, pieces moved ≤ {moved * 1e6:F1} µm");
            ValidationRecord.Row("flex.bar-held", expected / 1e6, s.ThermalStress / 1e6, "MPa", 2);   // [d21-1b]
            Assert.InRange(s.ThermalStress, expected * 1.01, expected * 0.99);
            Assert.False(s.ThermalBuckled);
            Assert.True(s.EquivalentStress >= Math.Abs(s.ThermalStress), "its stress counts in its yield check");
            Assert.True(moved < 2e-5, "it stays where it was");
        }

        /// <summary>
        /// A slender 300 × 25 × 1 mm steel strip clamped at both ends, warmed by 30 K: its Euler stress (π²·E·I/(L/2)²/A, 7.3 MPa)
        /// is reached at 3 K, so it buckles (an event) and its stress stays at the buckling stress. Its bow is not simulated: it
        /// stays where it was.
        /// </summary>
        [Fact]
        public void ASlenderStripHeldAtBothEndsBucklesAndBowsWhenWarmed()
        {
            const double l = 0.3, b = 0.025, h = 0.001;
            var (w, bar) = Bar("steel", l, b, h, heldAtTip: true);
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            var before = p.FlexPieces(bar.Id)!.Select(x => x.Position).ToList();
            p.SetTemperature(bar.Id, 50);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            var steel = StructuralMaterial.For("steel");
            double t = p.TemperatureOf(bar.Id), e = steel.E * steel.ModulusFactor(t);
            double critical = Math.PI * Math.PI * (b * h * h * h / 12) / Math.Pow(0.5 * l, 2) / (b * h);
            var s = p.FlexStateOf(bar.Id)!.Value;
            var pieces = p.FlexPieces(bar.Id)!;
            int mid = pieces.Count / 2;
            double bow = pieces[mid].Position.Z - before[mid].Z;
            // its extra length past Euler's goes into the first clamped mode: a = (2/π)·√(L·ΔL)
            double extra = (steel.Alpha * (t - 20) - critical) * l, expected = 2 / Math.PI * Math.Sqrt(l * extra);
            var events = p.DrainEvents().Where(x => x.Message.Contains("ısıl burkulma")).ToList();
            _out.WriteLine($"+{t - 20:F1} K held: thermal stress {s.ThermalStress / 1e6:F2} MPa (Euler {-e * critical / 1e6:F2}), buckled {s.ThermalBuckled}; " +
                           $"its middle bowed {bow * 1000:F3} mm (a = (2/π)·√(L·ΔL) {expected * 1000:F3} mm), largest stress {s.EquivalentStress / 1e6:F1} MPa; {events.FirstOrDefault()?.Message}");
            ValidationRecord.Row("flex.strip-buckling", -e * critical / 1e6, s.ThermalStress / 1e6, "MPa", 2, 0);   // [d21-1b]
            ValidationRecord.Row("flex.strip-bow", expected * 1000, Math.Abs(bow) * 1000, "mm", 3, 1);
            Assert.True(s.ThermalBuckled);
            Assert.Single(events);
            Assert.InRange(s.ThermalStress, -e * critical * 1.001, -e * critical * 0.999);
            Assert.InRange(Math.Abs(bow), 0.9 * expected, 1.1 * expected);
            // the bow's bending: E·c·κ at its ends and middle, κ = a·2π²/L²
            double bending = e * h / 2 * expected * 2 * Math.PI * Math.PI / (l * l);
            Assert.InRange(s.EquivalentStress, 0.8 * bending, 1.3 * (bending + e * critical));

            // cooled back under Euler's load, it is straight again
            p.SetTemperature(bar.Id, 20);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            double back = p.FlexPieces(bar.Id)![mid].Position.Z - before[mid].Z;
            _out.WriteLine($"cooled to {p.TemperatureOf(bar.Id):F1} °C: its middle at {back * 1000:F3} mm");
            Assert.InRange(back, -2e-4, 2e-4);
        }

        /// <summary>
        /// A bimetal strip placed at 120 °C is curled from the start: its stress stays its weight's (it used to start straight
        /// and lash out to its curl at the first step, 300 MPa at its root, past its Invar's yield), and cooled to the room it
        /// is straight again, as one placed at the room's temperature.
        /// </summary>
        [Fact]
        public void ABimetalStripPlacedHotIsCurledFromTheStartWithoutLashingOut()
        {
            (double Worst, double Tip) Run(double placed, double cooledTo)
            {
                var (w, bar) = Bar("İNVAR", 0.1, 0.01, 0.001, heldAtTip: false);
                bar.Parameters[WorldPhysics.FlexLayerKey] = "PİRİNÇ";
                bar.Parameters[WorldPhysics.FlexSegmentsKey] = "5";
                bar.Parameters["temperature"] = placed.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var p = WorldPhysics.Build(w, Geometry, null);
                double worst = 0;
                for (int i = 0; i < 300; i++)
                {
                    p.Advance(1e-3, null);
                    if (p.FlexStateOf(bar.Id) is { } r) worst = Math.Max(worst, r.EquivalentStress);
                }

                // cooled over 0.4 s: at once it would spring back through its straight shape, and its root's stress then goes to twice
                // the curl's own 140 MPa (the modes of a cantilever let go from a constant curvature: 1.99 at 10 mm), past its yield
                for (int i = 1; i <= 400; i++)
                {
                    p.SetTemperature(bar.Id, placed + (cooledTo - placed) * i / 400);
                    p.Advance(1e-3, null);
                }

                double tip = 0;   // its middle over the last 0.3 s: it still swings a little
                for (int i = 0; i < 600; i++)
                {
                    p.Advance(1e-3, null);
                    if (i >= 300) tip += p.FlexTip(bar.Id)!.Value.Z / 300;
                }

                Assert.DoesNotContain(p.DrainEvents(), e => e.Message.Contains("akma"));
                return (worst, tip);
            }

            var hot = Run(120, 20);
            var cold = Run(20, 20);
            _out.WriteLine($"placed at 120 °C: largest stress in its first 0.3 s {hot.Worst / 1e6:F1} MPa; cooled to 20 °C its tip at {hot.Tip * 1000:F3} mm, one placed at 20 °C {cold.Tip * 1000:F3} mm");
            Assert.True(hot.Worst < 10e6, "its weight's stress, not a lash");
            Assert.InRange(hot.Tip - cold.Tip, -2e-4, 2e-4);
        }

        /// <summary>
        /// A 100 × 10 × 1 mm bimetal strip, Invar below and brass above (half each), clamped at one end: warmed by 50 K it curls
        /// down toward its Invar as Timoshenko's curvature says, κ = 6·(α₂ − α₁)·ΔT·(1 + m)² / (h·(3·(1 + m)² + (1 + m·n)·
        /// (m² + 1/(m·n)))) (1.40 1/m here), and back at the room's temperature it is straight again.
        /// </summary>
        [Fact]
        public void ABimetalStripCurlsTowardItsLowExpansionSideAsTimoshenkoSays()
        {
            const double l = 0.1, b = 0.01, h = 0.001;
            const int segments = 20;
            var (w, bar) = Bar("İNVAR", l, b, h, heldAtTip: false);
            bar.Parameters[WorldPhysics.FlexLayerKey] = "PİRİNÇ";
            bar.Parameters[WorldPhysics.FlexSegmentsKey] = segments.ToString(System.Globalization.CultureInfo.InvariantCulture);
            bar.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            double z0 = p.FlexTip(bar.Id)!.Value.Z;
            p.SetTemperature(bar.Id, 70);
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            double t = p.TemperatureOf(bar.Id), curled = p.FlexTip(bar.Id)!.Value.Z - z0;
            var invar = StructuralMaterial.For("İNVAR");
            var brass = StructuralMaterial.For("PİRİNÇ");
            double m = 1, n = invar.E / brass.E;
            double kappa = 6 * (brass.Alpha - invar.Alpha) * (t - 20) * (1 + m) * (1 + m) / (h * (3 * (1 + m) * (1 + m) + (1 + m * n) * (m * m + 1 / (m * n))));
            double expected = -(1 - Math.Cos(kappa * l)) / kappa;   // curled along its whole length: each joint turns κ·ℓ for its piece
            p.SetTemperature(bar.Id, 20);
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            double back = p.FlexTip(bar.Id)!.Value.Z - z0;
            _out.WriteLine($"+{t - 20:F1} K: the tip curled {curled * 1e3:F3} mm (Timoshenko κ {kappa:F3} 1/m: {expected * 1e3:F3} mm); back at 20 °C {back * 1e3:F4} mm");
            ValidationRecord.Row("flex.bimetal", Math.Abs(expected) * 1e3, Math.Abs(curled) * 1e3, "mm", 3);   // [d21-1b]
            Assert.InRange(curled, expected * 1.03, expected * 0.97);
            Assert.True(Math.Abs(back) < 0.02 * Math.Abs(expected), "straight again at the room's temperature");

            // placed warm in the room it is curled from the start: its size and shape are as made, at the room's temperature
            var (w2, warm) = Bar("İNVAR", l, b, h, heldAtTip: false);
            warm.Parameters[WorldPhysics.FlexLayerKey] = "PİRİNÇ";
            warm.Parameters[WorldPhysics.FlexSegmentsKey] = segments.ToString(System.Globalization.CultureInfo.InvariantCulture);
            warm.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            warm.Parameters["temperature"] = "70";
            var p2 = WorldPhysics.Build(w2, Geometry, null);
            double straight = p2.FlexTip(warm.Id)!.Value.Z;
            for (int i = 0; i < 1000; i++) p2.Advance(1e-3, null);
            double t2 = p2.TemperatureOf(warm.Id), atStart = p2.FlexTip(warm.Id)!.Value.Z - straight;
            double k2 = kappa * (t2 - 20) / (t - 20), expected2 = -(1 - Math.Cos(k2 * l)) / k2;
            _out.WriteLine($"placed at 70 °C ({t2:F1} °C after 1 s): curled {atStart * 1e3:F3} mm (Timoshenko {expected2 * 1e3:F3} mm, its own sag included)");
            Assert.InRange(atStart, expected2 * 1.05, expected2 * 0.95);
        }
    }
}
