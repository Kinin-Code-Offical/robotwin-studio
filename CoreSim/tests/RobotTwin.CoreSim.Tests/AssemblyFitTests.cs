using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [montaj-ortami] A concentric mate's shaft and hole read from the parts' meshes: a Ø3.0 shaft in a Ø3.2 hole has
    /// 0.2 mm of clearance, a Ø3.3 one goes in only pressed (unless the mate says it is pressed on purpose), and a shaft
    /// running past a blind hole's closed end cannot be where the mates put it.
    /// </summary>
    public class AssemblyFitTests
    {
        private readonly ITestOutputHelper _out;

        public AssemblyFitTests(ITestOutputHelper output) => _out = output;

        private static readonly AssemblyGeometry Meshes = new AssemblyGeometry
        {
            Body = o => new WorldBodyGeometry { Mesh = o.Mesh == null ? null : MeshModel.FromEmbedded(o.Mesh), Shape = "mesh" }
        };

        /// <summary>A 30 × 30 × 5 mm plate with a Ø3.2 hole at x = 5 mm, through, or blind: 1 mm deep from below.</summary>
        private static (WorldDocument W, WorldMate Mate) Assembly(double shaftDiameterMm, bool blind = false)
        {
            var plate = PrimitiveBuilder.Box(30, 30, 5);
            var hole = blind ? PrimitiveBuilder.Cylinder(1.6, 6, 32).Translate(new Vec3(5, 0, -4.5)) : PrimitiveBuilder.Cylinder(1.6, 8, 32).Translate(new Vec3(5, 0, 0));
            plate = Csg.Difference(plate, hole);
            var w = new WorldDocument { IsAssembly = true };
            var p = w.AddModel(plate.ToMeshModel(), "levha.stl", new WorldPose());
            p.IsStatic = true;
            var s = w.AddModel(PrimitiveBuilder.Cylinder(shaftDiameterMm / 2, 20, 48).ToMeshModel(), "mil.stl", new WorldPose { X = 0.005 });
            var mate = new WorldMate
            {
                Id = "C1", Kind = MateKind.Concentric,
                A = new MateFeature { Object = p.Id, Kind = MateFeatureKind.Axis, X = 0.005, DZ = 1 },
                B = new MateFeature { Object = s.Id, Kind = MateFeatureKind.Axis, DZ = 1 }
            };
            w.Mates = new() { mate };
            return (w, mate);
        }

        [Fact]
        public void AShaftSmallerThanItsHoleHasClearance()
        {
            var (w, mate) = Assembly(3.0);
            var f = AssemblyFit.Of(w, mate, Meshes);
            _out.WriteLine($"{f.Kind}: {f.AmountM * 1000:F3} mm, shaft Ø{f.ShaftDiameterM * 1000:F3}, hole Ø{f.HoleDiameterM * 1000:F3}, through {f.ThroughOk} {f.Reason}");
            Assert.False(f.Unknown);
            Assert.Equal(FitKind.Clearance, f.Kind);
            Assert.InRange(f.AmountM * 1000, 0.17, 0.23);   // the meshes' polygons read their circles within a few hundredths
            Assert.True(f.ThroughOk);
        }

        [Fact]
        public void AShaftWiderThanItsHoleGoesInOnlyPressed()
        {
            var (w, mate) = Assembly(3.3);
            var f = AssemblyFit.Of(w, mate, Meshes);
            _out.WriteLine($"{f.Kind}: {f.AmountM * 1000:F3} mm; {f.Reason} / {f.ReasonEnglish}");
            Assert.Equal(FitKind.Interference, f.Kind);
            Assert.False(f.ThroughOk);
            Assert.InRange(f.AmountM * 1000, 0.07, 0.13);
            mate.PressFit = true;
            Assert.True(AssemblyFit.Of(w, mate, Meshes).ThroughOk);   // pressed in on purpose
        }

        /// <summary>[gecme-uzakta] A Ø14 boss under a Ø3.2 screw hole, one axis: nothing to press in; a shaft a little wide says so even before it is in.</summary>
        [Theory]
        [InlineData(14.0, 0.02, true)]
        [InlineData(3.3, 0.02, false)]
        [InlineData(14.0, 0.0, false)]
        public void ABossBesideAHoleIsNotItsShaft(double diameterMm, double under, bool unknown)
        {
            var (w, mate) = Assembly(diameterMm);
            w.Find(mate.B.Object)!.Pose.Z = -under;
            var f = AssemblyFit.Of(w, mate, Meshes);
            _out.WriteLine($"{f.Kind} {f.Unknown}: {f.Reason} / {f.ReasonEnglish}");
            Assert.Equal(unknown, f.Unknown);
            if (!unknown) Assert.Equal(FitKind.Interference, f.Kind);
        }

        [Fact]
        public void AShaftCannotRunPastABlindHolesClosedEnd()
        {
            var (w, mate) = Assembly(3.0, blind: true);
            var f = AssemblyFit.Of(w, mate, Meshes);
            _out.WriteLine($"{f.Kind}, through {f.ThroughOk}: {f.Reason} / {f.ReasonEnglish}");
            Assert.Equal(FitKind.Clearance, f.Kind);
            Assert.False(f.ThroughOk);
            Assert.Contains("blind", f.ReasonEnglish);
        }

        private static WorldDocument Cubes(double gapMm)
        {
            var w = new WorldDocument { IsAssembly = true };
            w.AddModel(PrimitiveBuilder.Box(20, 20, 20).ToMeshModel(), "a.stl", new WorldPose());
            w.AddModel(PrimitiveBuilder.Box(20, 20, 20).ToMeshModel(), "b.stl", new WorldPose { X = (20 + gapMm) / 1000, Y = 0.003, Z = 0.002 });
            return w;
        }

        [Fact]
        public void InterferenceIsTheVolumeTheMeshesShareAndATouchIsNone()
        {
            // two 20 mm cubes 5 mm into each other, shifted 3 and 2 mm across: 5 × 17 × 18 mm
            var over = AssemblyInterference.Find(Cubes(-5), Meshes);
            _out.WriteLine($"cubes 5 mm in: {string.Join(", ", over.Select(p => $"{p.VolumeMm3:F1} mm³ in ({p.Min.X * 1000:F2}…{p.Max.X * 1000:F2}, {p.Min.Y * 1000:F2}…{p.Max.Y * 1000:F2}, {p.Min.Z * 1000:F2}…{p.Max.Z * 1000:F2}) mm"))}");
            var pair = Assert.Single(over);
            ValidationRecord.Row("asm.interference", 5 * 17 * 18, pair.VolumeMm3, "mm³", 1, 3);
            Assert.InRange(pair.VolumeMm3, 5 * 17 * 18 * 0.995, 5 * 17 * 18 * 1.005);
            Assert.InRange(pair.VolumeM3, 5 * 17 * 18 * 0.995e-9, 5 * 17 * 18 * 1.005e-9);
            Assert.InRange(pair.Min.X * 1000, 4.9, 5.1);
            Assert.InRange(pair.Max.X * 1000, 9.9, 10.1);
            Assert.Empty(AssemblyInterference.Find(Cubes(0), Meshes));   // face to face: a touch
            Assert.Empty(AssemblyInterference.Find(Cubes(0.5), Meshes));
        }

        [Fact]
        public void AShaftInItsHoleSharesNothingWithClearanceAndItsRingPressed()
        {
            Assert.Empty(AssemblyInterference.Find(Assembly(3.0).W, Meshes));   // a convex hull would fill the hole
            var (w, mate) = Assembly(3.3);
            var ring = Assert.Single(AssemblyInterference.Find(w, Meshes));
            // the shaft's 48-gon over the hole's 32-gon, through the 5 mm plate
            double polygon(double r, int n) => 0.5 * n * r * r * Math.Sin(2 * Math.PI / n);
            double expected = (polygon(1.65, 48) - polygon(1.6, 32)) * 5;
            _out.WriteLine($"pressed: {ring.VolumeMm3:F3} mm³ (the polygons' ring {expected:F3} mm³)");
            Assert.InRange(ring.VolumeMm3, expected * 0.9, expected * 1.1);
            mate.PressFit = true;
            Assert.Empty(AssemblyInterference.Find(w, Meshes));   // pressed in on purpose
        }
    }
}
