using System;
using System.Diagnostics;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [e-render-fizik] The temperature along a flexible beam: a cell per piece (Sandbox/WorldPhysics.HeatField.cs). A thin
    /// aluminium strip clamped at one end to a steel block kept at 100 °C falls off along its length as a fin does,
    /// cosh(m(Lc − x))/cosh(m·Lc), its pieces' temperatures on the curve; the thermal camera reads each piece's.
    /// </summary>
    public class FlexHeatFieldTests
    {
        private readonly ITestOutputHelper _out;

        public FlexHeatFieldTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        [Fact]
        public void AFlexibleAluminiumStripHeldInAHotBlockFallsOffAlongItAsAFin()
        {
            const double L = 0.15, b = 0.01, t = 0.0003;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var block = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { X = -0.015, Z = 0.5 - 0.0135 }, "ÇELİK");
            block.IsStatic = true;
            var strip = w.AddBody("box", L, b, t, new WorldPose { X = L / 2, Z = 0.5 }, "ALÜMİNYUM");
            strip.MassKg = 2700 * L * b * t;   // its own 1.2 g (the body is kept a millimetre thick; its mass and section are the strip's)
            strip.IsStatic = true;   // clamped at its −x end
            strip.Parameters[WorldPhysics.FlexKey] = "true";
            strip.Parameters[WorldPhysics.FlexSegmentsKey] = "8";
            strip.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            strip.Parameters["temperature"] = "20";
            w.Joints.Add(new WorldJoint { Id = "held", Kind = WorldJointKind.Fixed, ObjectA = strip.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 0.5 + t / 2, Fastening = "lehim" });   // its end alone, 3 mm², meets the block

            var p = WorldPhysics.Build(w, Geometry, null);
            var f = p.HeatFieldOf(strip.Id);
            Assert.NotNull(f);
            var pieces = p.FlexPieces(strip.Id)!;
            Assert.Equal(pieces.Count, f!.Count);

            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 3000; i++)
            {
                p.SetTemperature(block.Id, 100);
                p.Advance(0.05, null);
            }

            var mat = p.MaterialOf(strip.Id)!;
            double tm = f.Mean() + 273.15, ta = 20 + 273.15;
            double h = ConvectionReference.StillAir(b, f.Mean(), 20) + mat.Emissivity * 5.670374419e-8 * (tm * tm + ta * ta) * (tm + ta);
            double perimeter = 2 * (b + 0.001), area = b * t, m = Math.Sqrt(h * perimeter / (mat.Conductivity * area)), lc = L + area / perimeter;
            double theta0 = f.T[0] - 20, x0 = pieces[0].Position.X;
            _out.WriteLine($"{f.Count} pieces, {watch.Elapsed.TotalSeconds:0.0} s for 150 s (four of its time constants), h {h:F2} W/m²K, m {m:F2} /m, root {f.T[0]:F2} °C, tip {f.T[^1]:F2} °C");
            for (int c = 0; c < f.Count; c++)
            {
                double x = pieces[c].Position.X;   // from the clamp at x = 0
                double fin = Math.Cosh(m * (lc - x)) / Math.Cosh(m * (lc - x0)), cell = (f.T[c] - 20) / theta0;
                _out.WriteLine($"x {x * 1000:F1} mm: {cell:F3} (fin {fin:F3})");
                Assert.InRange(cell, fin - 0.05, fin + 0.05);
            }

            Assert.True(f.T[0] > 60, "the root is not warmed by the block");
            // the thermal camera reads each piece's own temperature
            Assert.Equal(f.T[f.Count - 1], p.TemperatureAt(strip.Id, pieces[^1].Position), 9);
            Assert.Equal(f.T[0], p.TemperatureAt(strip.Id, pieces[0].Position), 9);
        }
    }
}
