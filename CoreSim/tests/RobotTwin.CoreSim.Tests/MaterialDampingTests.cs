using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d2-9] A flexible body rings down by its own material's damping (StructuralMaterial.LossFactorOf: ζ = η/2), not one
    /// default for all: a 300 × 25 × 2 mm cantilever released straight swings about its sag, its swing shrinking each
    /// cycle by e^(−2π·ζ). Steel (η 0.0006) rings on; PLA (η 0.03) dies away in a few dozen cycles.
    /// </summary>
    public class MaterialDampingTests
    {
        private readonly ITestOutputHelper _out;

        public MaterialDampingTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new RobotTwin.CoreSim.Mechanics.Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new RobotTwin.CoreSim.Mechanics.Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        /// <summary>The damping ratio its swing rings down with, from the log decrement of its tip's peaks.</summary>
        private double Ringdown(string material, double? damping = null)
        {
            const double L = 0.30, B = 0.025, H = 0.002;
            var w = new WorldDocument();
            var m = StructuralMaterial.For(material);
            var beam = w.AddBody("box", L, B, H, new WorldPose { Z = 0.5 }, material);
            beam.MassKg = m.Density * L * B * H;
            beam.IsStatic = true;   // clamped at its −x end
            beam.Parameters[WorldPhysics.FlexKey] = "true";
            if (damping is { } d) beam.Parameters[WorldPhysics.FlexDampingKey] = d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            w.Environment.AmbientC = 20;
            var p = WorldPhysics.Build(w, Geometry, null);
            var z = new List<double>();
            for (int i = 1; i <= 2000; i++)
            {
                p.Advance(1e-3, null);
                z.Add(p.FlexTip(beam.Id)!.Value.Z);
            }

            double mean = z.Skip(1000).Average();
            var peaks = new List<double>();
            for (int i = 1; i < z.Count - 1; i++)
                if (z[i] - mean > 0 && z[i] >= z[i - 1] && z[i] > z[i + 1]) peaks.Add(z[i] - mean);
            int n = peaks.Count - 1;
            double zeta = Math.Log(peaks[0] / peaks[^1]) / (2 * Math.PI * n);
            _out.WriteLine($"{material}: {n} cycles, peaks {peaks[0] * 1000:F3} → {peaks[^1] * 1000:F3} mm; ζ {zeta:F5} (η/2 = {StructuralMaterial.LossFactorOf(material) / 2:F5})");
            return zeta;
        }

        /// <summary>
        /// Its material's damping on top of the flexible model's own (ζ about 0.01 at this 18 Hz mode and a 1 ms step, the
        /// beam's pieces and their springs stepped implicitly): a steel ruler rings down some thirty times faster than a real
        /// one would (its η/2 0.0003), a plastic one about as a real one does.
        /// </summary>
        [Theory]
        [InlineData("steel")]
        [InlineData("PLA")]
        public void AFlexibleBeamRingsDownByItsMaterialsDampingOnTopOfTheModelsOwn(string material)
        {
            double floor = Ringdown(material, 0), zeta = Ringdown(material), own = StructuralMaterial.LossFactorOf(material) / 2;
            _out.WriteLine($"{material}: the model's own ζ {floor:F5}, with its material's {zeta:F5} (η/2 {own:F5})");
            ValidationRecord.Gather("mech.material-damping", material == "PLA" ? 0 : 1, 2, (Own: own, Got: zeta - floor), r =>   // [d21-1b] PLA, then steel
            {
                ValidationRecord.Cells("mech.material-damping", ValidationRecord.Nums("0.0000", "", " / ", r[0].Own, r[1].Own), ValidationRecord.Nums("0.0000", "", " / ", r[0].Got, r[1].Got),
                    ValidationRecord.Nums("+0.000", "", " / ", r[0].Got - r[0].Own, r[1].Got - r[1].Own),
                    ValidationRecord.Text("{0} / —", "{0} / —", ValidationRecord.Pct((r[0].Got / r[0].Own - 1) * 100, "+0")));
            });
            Assert.True(floor < 0.012, "the model's own damping stays near a hundredth");
            Assert.InRange(zeta - floor, 0.6 * own - 0.001, 1.4 * own + 0.001);
        }
    }
}
