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
        public void ASlenderStripHeldAtBothEndsBucklesWhenWarmed()
        {
            const double l = 0.3, b = 0.025, h = 0.001;
            var (w, bar) = Bar("steel", l, b, h, heldAtTip: true);
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            var before = p.FlexPieces(bar.Id)!.Select(x => x.Position).ToList();
            p.SetTemperature(bar.Id, 50);
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            var steel = StructuralMaterial.For("steel");
            double t = p.TemperatureOf(bar.Id), e = steel.E * steel.ModulusFactor(t);
            double critical = Math.PI * Math.PI * (b * h * h * h / 12) / Math.Pow(0.5 * l, 2) / (b * h);
            var s = p.FlexStateOf(bar.Id)!.Value;
            double moved = p.FlexPieces(bar.Id)!.Select((x, i) => (x.Position - before[i]).Length).Max();
            var events = p.DrainEvents().Where(x => x.Message.Contains("ısıl burkulma")).ToList();
            _out.WriteLine($"+30 K held: thermal stress {s.ThermalStress / 1e6:F2} MPa (Euler {-e * critical / 1e6:F2}), buckled {s.ThermalBuckled}, pieces moved ≤ {moved * 1e6:F1} µm; {events.FirstOrDefault()?.Message}");
            Assert.True(s.ThermalBuckled);
            Assert.Single(events);
            Assert.InRange(s.ThermalStress, -e * critical * 1.001, -e * critical * 0.999);
            Assert.True(moved < 2e-5, "it stays where it was (its bow is not simulated)");
        }
    }
}
