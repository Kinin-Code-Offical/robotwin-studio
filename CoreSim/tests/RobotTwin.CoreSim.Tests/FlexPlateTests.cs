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

        /// <summary>
        /// [flex-plate] [shared] A plate grows with its temperature both ways: a 200 × 200 × 2 mm aluminium plate clamped along
        /// one edge, warmed by 100 K, moves its free edge out by α·ΔT·L (0.46 mm) and grows across by as much; it stays flat
        /// and free of stress. Held at both ends it cannot grow along them: it carries −E·α·ΔT (−159 MPa at 100 K).
        /// </summary>
        [Fact]
        public void APlateGrowsWithItsTemperatureBothWays()
        {
            (double Along, double Across, double Lift, double Stress, double T) Warm(bool heldAtBothEnds)
            {
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                var al = StructuralMaterial.For("ALÜMİNYUM");
                var plate = w.AddBody("box", A, A, H, new WorldPose { Z = 0.5 }, "ALÜMİNYUM");
                plate.MassKg = al.Density * A * A * H;
                plate.IsStatic = true;
                plate.Parameters[WorldPhysics.FlexKey] = "true";
                plate.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
                plate.Parameters["temperature"] = "20";
                if (heldAtBothEnds)
                {
                    var block = w.AddBody("box", 0.02, A, 0.02, new WorldPose { X = A / 2 + 0.01, Z = 0.5 - 0.009 }, "steel");
                    block.IsStatic = true;
                    w.Joints.Add(new WorldJoint { Id = "clamp", Kind = WorldJointKind.Fixed, ObjectA = plate.Id, ObjectB = block.Id, AnchorX = A / 2, AnchorZ = 0.5 + H / 2 });
                }

                var p = WorldPhysics.Build(w, Geometry, null);
                for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
                var lattice = p.FlexPlateOf(plate.Id)!;
                Vec3 At(int i, int j) => p.FlexPieces(plate.Id)![lattice.Index(i, j)].Position;   // where it is now
                var edge0 = p.FlexPlateEdge(plate.Id)!.Value;
                double across0 = (At(lattice.Nu, lattice.Nv) - At(lattice.Nu, 0)).Length;
                p.SetTemperature(plate.Id, 120);
                for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
                var edge = p.FlexPlateEdge(plate.Id)!.Value;
                double across = (At(lattice.Nu, lattice.Nv) - At(lattice.Nu, 0)).Length;
                double t = p.TemperatureOf(plate.Id);
                _out.WriteLine($"{(heldAtBothEnds ? "held at both ends" : "clamped at one edge")}: {t:F1} °C; free edge along {(edge.X - edge0.X) * 1000:F4} mm, up {(edge.Z - edge0.Z) * 1000:F4} mm; " +
                               $"across its far edge's pieces {(across - across0) * 1000:F4} mm; thermal stress {p.FlexStateOf(plate.Id)!.Value.ThermalStress / 1e6:F1} MPa");
                return (edge.X - edge0.X, across - across0, edge.Z - edge0.Z, p.FlexStateOf(plate.Id)!.Value.ThermalStress, t);
            }

            var alpha = StructuralMaterial.For("ALÜMİNYUM").Alpha;
            var free = Warm(false);
            double expected = alpha * 100 * A;   // its far edge's pieces are a cell in from the sides: their span grows as the plate's less a cell
            Assert.InRange(free.Along, 0.95 * expected, 1.05 * expected);
            Assert.True(free.Across > 0.7 * expected, "it grows across too");
            Assert.InRange(free.Lift, -2e-5, 2e-5);
            Assert.Equal(0, free.Stress, 6);
            double dT = free.T - 20, e = alpha * dT * A;   // [d21-1b] the rise it really had
            ValidationRecord.Cells("flex.plate-warm", ValidationRecord.Text("{0} / {0} mm", "{0} / {0} mm", ValidationRecord.Num(e * 1000, "0.0000")),
                ValidationRecord.Text("{0} / {1} mm", "{0} / {1} mm", ValidationRecord.Num(free.Along * 1000, "0.0000"), ValidationRecord.Num(free.Across * 1000, "0.0000")),
                new ValidationRecord.Cell((free.Along - e) * 1000, "+0.0000", "mm"), new ValidationRecord.Cell((free.Along / e - 1) * 100, "+0.0", "", true));
            var held = Warm(true);
            var alu = StructuralMaterial.For("ALÜMİNYUM");
            double sigmaTheory = -alu.E * alu.ModulusFactor(held.T) * alpha * (held.T - 20);   // E at its temperature
            ValidationRecord.Cells("flex.plate-held", ValidationRecord.Text("{0} MPa / 0", "{0} MPa / 0", ValidationRecord.Num(sigmaTheory / 1e6, "0")),
                ValidationRecord.Text("{0} MPa / {1} mm", "{0} MPa / {1} mm", ValidationRecord.Num(held.Stress / 1e6, "0.0"), ValidationRecord.Num(held.Along * 1000, "0.0000")),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell((held.Stress / sigmaTheory - 1) * 100, "+0", "", true));
            Assert.InRange(held.Along, -0.05 * expected, 0.05 * expected);
            Assert.InRange(held.Stress, -1.03 * 69e9 * alpha * 100, -0.95 * 69e9 * alpha * 100 * 0.9);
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
        /// With its default lattice (6 cells along): f1 within 0.1 %, f2 −3.8 %. With 10 cells (measured once, about nine times
        /// the cost) f1 −0.3 % and f2 −1.9 %: the twist converges as the cells shrink.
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
            ValidationRecord.Row("flex.plate-f1", f1, fBend, "Hz", 2, 2);   // [d21-1b]
            ValidationRecord.Row("flex.plate-f2", f2, fTwist, "Hz", 2, 1);
            ValidationRecord.Cells("flex.plate-sag", ValidationRecord.Text("{0}–{1} mm", "{0}–{1} mm", ValidationRecord.Num(wide * 1e3, "0.0000"), ValidationRecord.Num(strip * 1e3, "0.0000")),
                new ValidationRecord.Cell(sag * 1e3, "0.0000", "mm"), ValidationRecord.Cell.Of("—"),
                sag >= wide && sag <= strip ? ValidationRecord.Cell.Of("aralıkta", "in the range") : ValidationRecord.Cell.Of("aralık dışında", "outside the range"));
            Assert.InRange(fBend, f1 * f1Lo, f1 * f1Hi);
            Assert.InRange(fTwist, f2 * f2Lo, f2 * f2Hi);
            Assert.InRange(sag, wide * 0.98, strip * 1.02);
        }

        /// <summary>
        /// [kontrplak-kayma] A plywood sheet clamped along one edge twists at under six tenths of the pace of a sheet as stiff every way: its plies hold it only by sliding.
        /// The running world's sheet and the same sheet solved as a solid agree on both of its first ways to swing.
        /// </summary>
        [Fact]
        public void APlywoodSheetTwistsAsSoftlyAsItsPliesSlide()
        {
            const double side = 0.3, thick = 0.004;
            var m = StructuralMaterial.For("KONTRPLAK");
            var w = new WorldDocument();
            var sheet = w.AddBody("box", side, side, thick, new WorldPose { Z = 0.5 }, "KONTRPLAK");
            sheet.MassKg = m.Density * side * side * thick;
            sheet.IsStatic = true;
            sheet.Parameters[WorldPhysics.FlexKey] = "true";
            sheet.Parameters[WorldPhysics.FlexDampingKey] = "0.002";
            var p = WorldPhysics.Build(w, Geometry, null);
            var lattice = p.FlexPlateOf(sheet.Id)!;
            int c1 = lattice.Index(lattice.Nu, lattice.Nv), c0 = lattice.Index(lattice.Nu, 0);
            p.Scene.FindBody(sheet.Id + ":esnek" + c1)!.Velocity = new Vec3(0, 0, 0.05);
            p.Scene.FindBody(sheet.Id + ":esnek" + c0)!.Velocity = new Vec3(0, 0, -0.05);
            List<(double T, double Z)> edge = new List<(double T, double Z)>(), twist = new List<(double T, double Z)>();
            for (int i = 1; i <= 1500; i++)
            {
                p.Advance(1e-3, null);
                var pieces = p.FlexPieces(sheet.Id)!;
                edge.Add((i * 1e-3, pieces[c1].Position.Z + pieces[c0].Position.Z));
                twist.Add((i * 1e-3, pieces[c1].Position.Z - pieces[c0].Position.Z));
            }

            double[] Solid(StructuralMaterial of)
            {
                var model = new ElasticModel(TetMesh.Box(new Vec3(-side / 2, -side / 2, 0), new Vec3(side / 2, side / 2, thick), 12, 12, 1, 2), of) { Weak = WeakPlanes.Of(of, Vec3.UnitZ) };
                model.FixNodes(q => q.X < -side / 2 + 1e-9);
                return model.NaturalFrequencies(3, model.Fixed).Frequencies.ToArray();
            }

            var alike = m.Clone();
            (alike.PlaneSlide, alike.AcrossShare, alike.Nu) = (null, 1, 0.3);
            double[] solid = Solid(m), before = Solid(alike);
            double bends = Frequency(edge.Where(s => s.T > 0.05).ToList()), twists = Frequency(twist.Where(s => s.T > 0.05).ToList());
            _out.WriteLine($"in the world {bends:F2} and {twists:F2} Hz; as a solid {solid[0]:F2} and {solid[1]:F2} Hz (alike every way {before[0]:F2} and {before[1]:F2})");
            Assert.InRange(bends / solid[0], 0.96, 1.04);
            Assert.InRange(twists / solid[1], 0.93, 1.07);
        }

        /// <summary>
        /// [render] A plate's stress cell by cell, what colours it in a replay: clamped along one edge and sagging under its own
        /// weight it carries its largest at the clamp (the body's own reading, within 7 % of a wide cantilever's 6·m/h² at its
        /// root cell's side), falling towards its free edge as the moment q·(a − x)²/2 does (3.6 MPa to 0.15 MPa), alike across
        /// its width; the render keeps every cell as its channel.
        /// </summary>
        [Fact]
        public void EachCellOfAPlateCarriesItsOwnStress()
        {
            var (w, plate, mass) = Plate(0.3);
            var p = WorldPhysics.Build(w, Geometry, null);
            var store = new RobotTwin.CoreSim.Analysis.Recording.ChannelStore();
            var poses = RobotTwin.CoreSim.Analysis.AnalysisRun.PoseRecorder(w, store);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            store.BeginSample(p.Scene.Time);
            RobotTwin.CoreSim.Analysis.AnalysisRun.RecordPoses(p, store, poses, w);

            var lattice = p.FlexPlateOf(plate.Id)!;
            var cells = p.FlexPieceStresses(plate.Id)!;
            var s = p.FlexStateOf(plate.Id)!.Value;
            double q = mass / (A * A) * 9.81;
            string Row(int j) => string.Join(" ", Enumerable.Range(0, lattice.Nu + 1).Select(i => (cells[lattice.Index(i, j)] / 1e6).ToString("F3", System.Globalization.CultureInfo.InvariantCulture)));
            for (int j = 0; j <= lattice.Nv; j++) _out.WriteLine($"row {j} (MPa): {Row(j)}");
            _out.WriteLine("a wide cantilever's 6·q·(a − x)²/2/h² at the pieces (MPa): " + string.Join(" ", Enumerable.Range(0, lattice.Nu + 1)
                .Select(i => (3 * q * Math.Pow(A / 2 - lattice.CentresU[i], 2) / (H * H) / 1e6).ToString("F3", System.Globalization.CultureInfo.InvariantCulture))) +
                $"; the body's {s.EquivalentStress / 1e6:F3} MPa at {s.Where * 1e3:F0} mm");

            Assert.Equal(lattice.Count, cells.Length);
            Assert.Equal(s.EquivalentStress, cells.Max(), 6);
            int mid = lattice.Nv / 2;
            var row = Enumerable.Range(0, lattice.Nu + 1).Select(i => cells[lattice.Index(i, mid)]).ToArray();
            // its root cell's side, one root piece out from the clamp: 3.88 MPa as a wide cantilever's (measured 3.63; the
            // restraint across, ν·σ, takes von Mises a little under the bending stress)
            double side = 3 * q * Math.Pow(A - lattice.LengthsU[0], 2) / (H * H);
            Assert.InRange(row[0], 0.85 * side, 1.05 * side);
            for (int i = 1; i < row.Length; i++) Assert.True(row[i] <= row[i - 1] * 1.02 + 1e3, $"cell {i} carries no more than the one nearer the clamp");
            Assert.True(row[^1] < 0.06 * row[0], "its free edge carries next to nothing");
            for (int j = 1; j < lattice.Nv; j++)
                Assert.InRange(cells[lattice.Index(1, j)], 0.8 * row[1], 1.25 * row[1]);   // alike across, away from its free sides
            for (int k = 0; k < cells.Length; k++) Assert.Equal(cells[k] / 1e6, store.Find("flexs/" + plate.Id + "/" + k)![0], 9);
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
