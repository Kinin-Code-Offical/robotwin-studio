using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirik-yuzey] What a break leaves: both pieces closed and fitting, none of the solid lost, the crack where the largest tension opens it, and as many
    /// of them in a pane as the blow has energy for; and none of it costs the run anything.
    /// </summary>
    public class BrokenSurfaceTests
    {
        private readonly ITestOutputHelper _out;

        public BrokenSurfaceTests(ITestOutputHelper output) => _out = output;

        private static MeshModel Tube(double length, double outer, double inner, int n)
        {
            var m = new MeshModel();
            foreach (double x in new[] { -length / 2, length / 2 })
                foreach (double r in new[] { outer, inner })
                    for (int i = 0; i < n; i++) m.Vertices.Add(new Vec3(x, r * Math.Cos(2 * Math.PI * i / n), r * Math.Sin(2 * Math.PI * i / n)));
            void Quad(int a, int b, int c, int d) => m.Indices.AddRange(new[] { a, b, c, a, c, d });
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Quad(i, j, 2 * n + j, 2 * n + i);
                Quad(n + j, n + i, 3 * n + i, 3 * n + j);
                Quad(j, i, n + i, n + j);
                Quad(2 * n + i, 2 * n + j, 3 * n + j, 3 * n + i);
            }

            return m;
        }

        private static MeshModel Solid(string shape) => shape switch
        {
            "tube" => Tube(0.2, 0.02, 0.014, 48),
            "sheet" => WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(0.2, 0.03, 0.002)))!,
            _ => WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(0.2, 0.03, 0.012)))!
        };

        private static CrackSurface Crack(MeshModel solid, string material, double bends, double twists)
        {
            var s = SolidSections.At(solid, Vec3.UnitX, 0.01, 2500)!;
            var moment = Vec3.UnitY * (bends * 45e6 * Math.Min(s.Iuu, s.Ivv) / 0.006) + Vec3.UnitX * (twists * 45e6 * s.TwistModulus);
            return CrackSurface.Of(material, s, s.Of(Vec3.Zero, moment, new PartingStrength(45e6, 0.0007, 70e9, 0.75e6)), Vec3.UnitX, 0.03, 5);
        }

        [Theory]
        [InlineData("bar", "CAM", 1, 0)]
        [InlineData("bar", "AHŞAP", 1, 0)]
        [InlineData("bar", "ÇELİK", 1, 0)]
        [InlineData("bar", "PLA", 1, 0)]
        [InlineData("bar", "PETG", 1, 0)]
        [InlineData("bar", "CAM", 0, 1)]
        [InlineData("tube", "CAM", 1, 0)]
        [InlineData("tube", "ÇELİK", 1, 0)]
        [InlineData("sheet", "ÇELİK", 1, 0)]
        public void BothSidesOfABreakAreClosedAndFit(string shape, string material, double bends, double twists)
        {
            var solid = Solid(shape);
            var crack = Crack(solid, material, bends, twists);
            double fine = crack.Fine(SolidSections.At(solid, Vec3.UnitX, 0.01, 2500)!.Area, 260);
            var cut = RoughCut.Along(solid, crack.Point, crack.Normal, crack.U, crack.Height, crack.Most, fine, crack.Edged);
            Assert.NotNull(cut);
            var all = cut!.Value.Ahead.Concat(cut.Value.Behind).ToList();
            Assert.All(all, m => Assert.True(m.AnalyzeTopology().IsClosed));
            Assert.All(all, m => Assert.True(MassProperties.FromMesh(m, 1).Mass > 0));
            double whole = MassProperties.FromMesh(solid, 1).Mass, pieces = all.Sum(m => MassProperties.FromMesh(m, 1).Mass);
            Assert.InRange(pieces / whole, 1 - 1e-6, 1 + 1e-6);

            // the points one side's surface has off the walls are the other's too: not a near copy of it, the same
            HashSet<(long, long, long)> Of(List<MeshModel> side) => side.SelectMany(m => m.Vertices).Select(v => ((long)Math.Round(v.X * 1e9), (long)Math.Round(v.Y * 1e9), (long)Math.Round(v.Z * 1e9))).ToHashSet();
            HashSet<(long, long, long)> one = Of(cut.Value.Ahead), two = Of(cut.Value.Behind);
            int shared = one.Count(two.Contains);
            _out.WriteLine($"{shape} {material}: {crack.Kind}, up to {crack.Most * 1000:0.00} mm off its plane, {all.Sum(m => m.TriangleCount)} triangles, {shared} points of both sides");
            Assert.True(shared > 100, $"{shared} points in common");
            Assert.True(crack.Most > 0);
        }

        [Fact]
        public void ABrittleBarIsPartedAcrossItsLargestTension()
        {
            // bent or pulled it breaks square across; twisted, at 45 degrees (chalk); steel under the same twist square, where it shears
            var bar = Solid("bar");
            Assert.True(Math.Abs(Crack(bar, "CAM", 1, 0).Normal.X) > 0.9999);
            Assert.Equal(45, Math.Acos(Math.Abs(Crack(bar, "CAM", 0, 1).Normal.X)) * 180 / Math.PI, 1);
            Assert.True(Math.Abs(Crack(bar, "ÇELİK", 0, 1).Normal.X) > 0.9999);
        }

        [Fact]
        public void AThinWallIsDividedOnlyWhereTheCrackRuns()
        {
            // a pane's edge: 320 mm long and a few wide where the surface may go. Halved on all sides at once its slivers stayed slivers: 29 thousand triangles
            var pane = WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(0.32, 0.3, 0.004)))!;
            var crack = CrackSurface.Radial("CAM", Vec3.Zero, Vec3.UnitX, Vec3.UnitZ, 0.004, 0.16, 45e6, 3);
            var cut = RoughCut.Along(pane, crack.Point, crack.Normal, crack.U, crack.Height, crack.Most, 0.003, crack.Edged);
            Assert.NotNull(cut);
            int triangles = cut!.Value.Ahead.Concat(cut.Value.Behind).Sum(m => m.TriangleCount);
            _out.WriteLine($"{triangles} triangles");
            Assert.InRange(triangles, 400, 16000);
        }

        /// <summary>A pane over two rails and a steel ball let fall on it from a height.</summary>
        private static WorldPhysics Pane(double height)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 9.81;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            foreach (double y in new[] { -0.14, 0.14 }) w.AddBody("box", 0.34, 0.02, 0.1, new WorldPose { Y = y }, "AHŞAP").IsStatic = true;
            w.AddBody("box", 0.32, 0.3, 0.004, new WorldPose { Z = 0.1 }, "CAM");
            w.AddBody("sphere", 0.05, 0.05, 0.05, new WorldPose { X = 0.03, Y = 0.02, Z = 0.104 + height }, "ÇELİK");
            return WorldPhysics.Build(w, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
        }

        private static string Break(WorldPhysics p, double height)
        {
            double until = Math.Sqrt(2 * height / 9.81) + 0.05;
            while (p.PartedIds.Count == 0 && p.Scene.Time < until) p.Advance(p.Step, null);
            return Assert.Single(p.PartedIds);
        }

        [Fact]
        public void APaneStarsWithMoreCracksTheHarderItIsStruck()
        {
            // cracks as the fourth root of the energy, so the root of the speed (Vandenberghe and others 2013): four from 0.2 m, more from 5 (at 0.15 it just gives way, now and then only as it swings back: in two)
            var cracks = new List<int>();
            foreach (double height in new[] { 0.2, 5.0 })
            {
                var p = Pane(height);
                string id = Break(p, height);
                var pieces = p.PiecesOf(id)!;
                cracks.Add(p.Breaks[0].Pieces);
                double solid = pieces.Sum(x => MassProperties.FromMesh(x.Mesh, 1).Mass), drawn = pieces.Sum(x => MassProperties.FromMesh(x.Shown, 1).Mass);
                _out.WriteLine($"{height} m: {pieces.Count} pieces, drawn in {pieces.Sum(x => x.Shown.TriangleCount)} triangles, {drawn / solid - 1:0.0e0} of the volume off");
                Assert.Equal(0.32 * 0.3 * 0.004, solid, 9);
                Assert.InRange(drawn / solid, 1 - 1e-4, 1 + 1e-4);
                Assert.All(pieces, x => Assert.NotSame(x.Mesh, x.Shown));
                Assert.All(pieces, x => Assert.True(x.Shown.AnalyzeTopology().IsClosed));
                Assert.All(pieces, x => Assert.True(x.Mesh.AnalyzeTopology().IsClosed));   // (the solids too: a wedge's point came out twice and stood open)

                // each is drawn where its solid is
                Assert.All(pieces, x => Assert.True((MassProperties.FromMesh(x.Shown, 1).CenterOfMass - MassProperties.FromMesh(x.Mesh, 1).CenterOfMass).Length < 0.005));
            }

            Assert.Equal(4, cracks[0]);
            Assert.InRange(cracks[1], 6, 14);
        }

        /// <summary>
        /// [kirilmayan-cam] A half kilo of steel goes through a 4 mm pane from any height, wherever in a substep it arrives: 44 of 187 heights between 0.15 and 6 m left it
        /// whole, the rail's last bit of a push having said how long its swing was to be followed.
        /// </summary>
        [Fact]
        public void APaneBreaksFromWhateverHeightItIsStruck()
        {
            var held = new List<string>();
            int struck = 0;
            for (double height = 0.206; height < 6; height *= 1.02 * 1.02 * 1.02)
            {
                var p = Pane(height);
                double met = Math.Sqrt(2 * height / 9.81);
                while (p.PartedIds.Count == 0 && p.Scene.Time < met + 0.02) p.Advance(p.Step, null);
                struck++;
                if (p.PartedIds.Count == 0 || p.Scene.Time > met + 0.002) held.Add($"{height:F3} m");
            }

            _out.WriteLine($"{struck} heights, held from {held.Count}: {string.Join(", ", held)}");
            Assert.Empty(held);
        }

        [Fact]
        public void TheRunIsTheSameWhetherItsBreaksAreDrawnOrNot()
        {
            (List<Vec3> At, int Drawn) Run(bool looks, bool ahead)
            {
                var p = Pane(0.6);
                p.DrawsBreaksAhead = ahead;
                while (p.Scene.Time < 0.45)
                {
                    p.Advance(p.Step, null);
                    if (looks)
                        foreach (string id in p.PartedIds) Assert.NotEmpty(p.PiecesShown(id)!);
                }

                var pieces = p.PartedIds.SelectMany(id => p.PiecesOf(id)!).ToList();
                Assert.NotEmpty(pieces);
                return (pieces.Select(x => x.Body.Position).ToList(), pieces.Count(x => !ReferenceEquals(x.Shown, x.Mesh)));
            }

            var plain = Run(false, false);
            foreach (bool ahead in new[] { false, true })
            {
                var looked = Run(true, ahead);
                Assert.Equal(plain.At, looked.At);
                Assert.Equal(plain.Drawn, looked.Drawn);
            }
        }
    }
}
