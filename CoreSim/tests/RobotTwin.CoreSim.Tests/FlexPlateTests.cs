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
    /// [flex-plate] A thin, wide flexible body against Kirchhoff plate theory: a square steel plate clamped along one edge (a
    /// cantilever plate, CFFF) swings at Leissa's frequencies, ω = λ²/a²·√(D/ρh) with λ² = 3.492 for its first (bending) mode
    /// and 8.525 for its second (twisting) one (ν = 0.3); its own weight sags its free edge between the wide plate's q·a⁴/(8D)
    /// and the strip's, which a plate whose Poisson coupling were missing could not tell apart. A narrow strip stays a beam.
    /// </summary>
    public class FlexPlateTests
    {
        private readonly ITestOutputHelper _out;

        public FlexPlateTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private const double A = 0.2, H = 0.002;   // a 200 × 200 × 2 mm steel plate

        private static (WorldDocument World, WorldObject Plate, double Mass) Plate(double damping, int? segments = null)
        {
            var w = new WorldDocument();
            var steel = StructuralMaterial.For("steel");
            double mass = steel.Density * A * A * H;
            var plate = w.AddBody("box", A, A, H, new WorldPose { Z = 0.5 }, "steel");
            plate.MassKg = mass;
            plate.IsStatic = true;   // clamped along its −x edge
            plate.Parameters[WorldPhysics.FlexKey] = "true";
            if (segments is { } n) plate.Parameters[WorldPhysics.FlexSegmentsKey] = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            plate.Parameters[WorldPhysics.FlexDampingKey] = damping.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (w, plate, mass);
        }

        private static double Frequency(List<(double T, double Z)> s)
        {
            double mean = s.Average(x => x.Z);
            var ups = new List<double>();
            for (int i = 1; i < s.Count; i++)
                if (s[i - 1].Z < mean && s[i].Z >= mean)
                    ups.Add(s[i - 1].T + (mean - s[i - 1].Z) / (s[i].Z - s[i - 1].Z) * (s[i].T - s[i - 1].T));
            return (ups.Count - 1) / (ups[^1] - ups[0]);
        }

        /// <summary>
        /// With its default lattice (6 cells along): f1 within 0.1 %, f2 −3.8 %. With 10 cells (measured once, seven times the
        /// cost, six minutes here) f1 −0.3 % and f2 −1.9 %: the twist converges as the cells shrink.
        /// </summary>
        [Theory]
        [InlineData(null, 0.97, 1.03, 0.95, 1.05)]
        public void ACantileverPlateSwingsAtLeissasFrequenciesAndSagsAsAPlate(int? segments, double f1Lo, double f1Hi, double f2Lo, double f2Hi)
        {
            var (w, plate, mass) = Plate(0.001, segments);
            var steel = StructuralMaterial.For("steel");
            double d = steel.E * H * H * H / (12 * (1 - steel.Nu * steel.Nu)), rhoH = mass / (A * A);
            double scale = Math.Sqrt(d / rhoH) / (A * A) / (2 * Math.PI);
            double f1 = 3.492 * scale, f2 = 8.525 * scale;
            double q = rhoH * 9.81, wide = q * Math.Pow(A, 4) / (8 * d), strip = wide / (1 - steel.Nu * steel.Nu);

            var p = WorldPhysics.Build(w, Geometry, null);
            var lattice = p.FlexPlateOf(plate.Id);
            Assert.NotNull(lattice);
            int cells = segments ?? WorldPhysics.PlateSegments;
            Assert.Equal((cells + 1) * (cells + 1), p.FlexPieces(plate.Id)!.Count);
            Assert.Equal(mass, p.FlexPieces(plate.Id)!.Select((_, k) => p.Scene.FindBody(k == 0 ? plate.Id : plate.Id + ":esnek" + k)!.Mass).Sum(), 9);

            // the twisting mode: the two free corners pushed apart (up and down), the rest released flat under gravity
            int c1 = lattice!.Index(lattice.Nu, lattice.Nv), c0 = lattice.Index(lattice.Nu, 0);
            p.Scene.FindBody(plate.Id + ":esnek" + c1)!.Velocity = new Vec3(0, 0, 0.05);
            p.Scene.FindBody(plate.Id + ":esnek" + c0)!.Velocity = new Vec3(0, 0, -0.05);
            double z0 = p.FlexPlateEdge(plate.Id)!.Value.Z;
            var edge = new List<(double T, double Z)>();
            var twist = new List<(double T, double Z)>();
            for (int i = 1; i <= 1500; i++)
            {
                p.Advance(1e-3, null);
                double t = i * 1e-3;
                edge.Add((t, p.FlexPlateEdge(plate.Id)!.Value.Z - z0));
                var pieces = p.FlexPieces(plate.Id)!;
                twist.Add((t, pieces[c1].Position.Z - pieces[c0].Position.Z));   // antisymmetric: the twisting modes only
            }

            var late = edge.Where(s => s.T > 0.3).ToList();
            double sag = -late.Average(s => s.Z);
            double fBend = Frequency(late), fTwist = Frequency(twist.Where(s => s.T > 0.05).ToList());
            var reading = p.FlexStateOf(plate.Id)!.Value;
            _out.WriteLine($"sag {sag * 1e3:F4} mm (wide plate {wide * 1e3:F4}, strip {strip * 1e3:F4}); f1 {fBend:F2} Hz (Leissa {f1:F2}), f2 {fTwist:F2} Hz (Leissa {f2:F2})");
            _out.WriteLine($"reading: edge {reading.TipDeflection * 1e3:F4} mm, σeq {reading.EquivalentStress / 1e6:F3} MPa at {reading.Where * 1e3:F0} mm, substep {p.Scene.MaxSubstep * 1e6:F1} µs");
            Assert.InRange(fBend, f1 * f1Lo, f1 * f1Hi);
            Assert.InRange(fTwist, f2 * f2Lo, f2 * f2Hi);
            Assert.InRange(sag, wide * 0.98, strip * 1.02);
        }

        [Fact]
        public void ANarrowStripStaysABeamAndAThickBlockToo()
        {
            Assert.Null(WorldPhysics.FlexPlateLayout(new Vec3(0.3, 0.025, 0.001), 10));   // the ruler: two cells across
            Assert.Null(WorldPhysics.FlexPlateLayout(new Vec3(0.3, 0.2, 0.05), 10));     // thick against its 30 mm cells
            var p = WorldPhysics.FlexPlateLayout(new Vec3(0.3, 0.2, 0.002), 10)!;
            Assert.NotNull(p);
            Assert.Equal(0, p.AxisU);
            Assert.Equal(1, p.AxisV);
            Assert.Equal(2, p.AxisN);
            Assert.Equal(7, p.Nv);   // 200 mm in about 30 mm cells
            Assert.Equal(0.3, p.LengthsU.Sum(), 12);
            Assert.Equal(0.2, p.LengthsV.Sum(), 12);
            Assert.Equal(p.CellU / 2, p.LengthsU[0], 12);   // the midpoint rule's half pieces
        }
    }
}
