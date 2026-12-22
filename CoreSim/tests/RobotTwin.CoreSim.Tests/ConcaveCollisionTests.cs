using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>Hollow parts collide as their real shape (union of convex pieces), not as a filled hull.</summary>
    public sealed class ConcaveCollisionTests
    {
        /// <summary>60 × 40 × 30 mm tray with 2.5 mm walls, opening up, bottom at z = 0 (metres).</summary>
        private static MeshModel Tray()
        {
            var m = PrimitiveBuilder.RoundedBox(60, 40, 30, 0, 1, false).Translate(new Vec3(0, 0, 15));
            int top = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).Z > 0.9);
            MeshEdit.DeleteFaces(m, new[] { top });
            MeshCut.Solidify(m, 2.5);
            return m.ToMeshModel();
        }

        /// <summary>Upright tube Ø40 / Ø30 mm, 50 mm tall, bottom at z = 0 (metres).</summary>
        private static MeshModel Tube() => PrimitiveBuilder.Tube(20, 15, 50, 32).Translate(new Vec3(0, 0, 25)).ToMeshModel();

        private static double PieceHulls(MeshModel mesh, out int count)
        {
            var pieces = ConvexDecomposition.Decompose(mesh);
            count = pieces.Count;
            return pieces.Sum(p => ConvexDecomposition.HullVolume(p));
        }

        [Fact]
        public void ATrayIsSplitIntoItsBottomAndWalls()
        {
            var tray = Tray();
            double solid = Math.Abs(MassProperties.FromMesh(tray, 1000).Mass) / 1000;
            double hulls = PieceHulls(tray, out int count);
            Assert.InRange(count, 5, 12);
            Assert.True(hulls < solid * 1.05, $"pieces' hulls {hulls * 1e9:0} mm³ for a {solid * 1e9:0} mm³ tray");
            // the single hull would be the full 60 × 40 × 30 block
            Assert.True(ConvexDecomposition.HullVolume(tray.Vertices) > solid * 3);
        }

        [Fact]
        public void ATubeIsSplitIntoWedgesThatLeaveTheBoreOpen()
        {
            var tube = Tube();
            double solid = Math.PI * (0.02 * 0.02 - 0.015 * 0.015) * 0.05;
            double hulls = PieceHulls(tube, out int count);
            // [dr-evolvent] a tube is an extruded ring: split exactly, a prism between each two of its 32 sides (cut with planes
            // it was 14 slices whose hulls were up to 15 % over)
            Assert.InRange(count, 4, ConvexDecomposition.MaxPrismPieces);
            Assert.True(hulls < solid * 1.001, $"{count} pieces, hulls {hulls * 1e9:0} mm³ for {solid * 1e9:0} mm³");
        }

        [Fact]
        public void ConvexAndOpenMeshesStayOnePiece()
        {
            var box = PrimitiveBuilder.RoundedBox(20, 20, 20, 0, 1, false).ToMeshModel();
            Assert.Single(ConvexDecomposition.Decompose(box));
            var open = PrimitiveBuilder.RoundedBox(20, 20, 20, 0, 1, false);
            MeshEdit.DeleteFaces(open, new[] { 0 });
            Assert.Single(ConvexDecomposition.Decompose(open.ToMeshModel()));
        }

        [Fact]
        public void ACubeDroppedIntoATrayRestsOnItsInnerFloor()
        {
            var scene = new PhysicsScene();
            var tray = SceneBody.FromMesh("tray", Tray(), null, 0.05, "pla", default, 32, concave: true);
            Assert.NotNull(tray.Pieces);
            scene.AddBody(tray);
            var cube = SceneBody.Box("cube", new Vec3(0.01, 0.01, 0.01), 0.005, new Vec3(0.004, -0.003, 0.06), "pla");
            scene.AddBody(cube);
            for (int i = 0; i < 2500; i++) scene.Step(1e-3);
            // inner floor 2.5 mm, half cube 5 mm; the filled hull would hold it on the rim at 30 + 5 mm
            Assert.InRange(cube.Position.Z, 0.0065, 0.0085);
            Assert.InRange(tray.Position.Z - tray.ModelOffset.Z, -0.0005, 0.0005);
        }

        [Fact]
        public void ABallDroppedIntoATubeFallsDownTheBore()
        {
            var scene = new PhysicsScene();
            var tube = SceneBody.FromMesh("tube", Tube(), null, 0.05, "pla", default, 32, concave: true);
            tube.IsStatic = true;
            scene.AddBody(tube);
            var ball = SceneBody.Sphere("ball", 0.006, 0.002, new Vec3(0.001, 0.0005, 0.08), "steel");
            scene.AddBody(ball);
            for (int i = 0; i < 2500; i++) scene.Step(1e-3);
            Assert.InRange(ball.Position.Z, 0.0055, 0.0075);                 // on the ground inside the bore
            Assert.True(Math.Sqrt(ball.Position.X * ball.Position.X + ball.Position.Y * ball.Position.Y) < 0.015 - 0.006 + 0.001);
        }

        [Fact]
        public void InTheWorldATrayModelHoldsABoxAndIsNotAnOverlap()
        {
            var world = new WorldDocument();
            var tray = world.AddModel(Tray(), "Tepsi", new WorldPose());
            var cube = world.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { Z = 0.06 });
            var geometry = new ApproximateGeometry(world, PartLibrary.Default);
            var p = WorldPhysics.Build(world, geometry.GeometryOf, null);
            for (int i = 0; i < 2500; i++) p.Advance(1e-3, null);
            var cubePose = p.PoseOf(cube.Id)!.Value;
            var trayPose = p.PoseOf(tray.Id)!.Value;
            Assert.InRange(cubePose.Position.Z - trayPose.Position.Z, -0.001, 0.012);   // down inside, not on the 30 mm rim
            Assert.Empty(p.FindInterpenetrations());                                      // resting inside is not "inside each other"
        }

        [Fact]
        public void ARayIntoATrayHitsItsFloor()
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            var tray = SceneBody.FromMesh("tray", Tray(), null, 0.05, "pla", default, 32, concave: true);
            tray.IsStatic = true;
            scene.AddBody(tray);
            Assert.True(scene.Raycast(new Vec3(0, 0, 0.1), new Vec3(0, 0, -1), 1, out var hit));
            Assert.InRange(hit.Point.Z, 0.0024, 0.0026);
        }

        /// <summary>
        /// [kapali-ag] The pieces kept on disk come back bit for bit as found, and a file cut short is cut again: a car's closed body
        /// panels took 40 s to open each time, 4 s from the files.
        /// </summary>
        [Fact]
        public void PiecesKeptOnDiskComeBackAsTheyWereFound()
        {
            var keep = ConvexDecomposition.DiskCacheRoot;
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-parca-" + Guid.NewGuid().ToString("N"));
            try
            {
                ConvexDecomposition.DiskCacheRoot = dir;
                var tube = PrimitiveBuilder.Tube(20.001, 15, 50, 40).Translate(new Vec3(0, 0, 25)).ToMeshModel();   // its own key
                var found = ConvexDecomposition.Decompose(tube);
                var files = System.IO.Directory.GetFiles(dir, "*.bin");
                Assert.Single(files);
                ConvexDecomposition.DiskCacheRoot = null;
                var again = ConvexDecomposition.Decompose(tube);   // from memory
                ConvexDecomposition.DiskCacheRoot = dir;
                var moved = PrimitiveBuilder.Tube(20.001, 15, 50, 40).Translate(new Vec3(0, 0, 25)).ToMeshModel();
                foreach (var list in new[] { again })
                    Assert.Equal(found.Select(x => x.Count), list.Select(x => x.Count));
                ClearMemory();
                var read = ConvexDecomposition.Decompose(moved);
                Assert.Equal(found.Count, read.Count);
                for (int i = 0; i < found.Count; i++) Assert.Equal(found[i], read[i]);
                System.IO.File.WriteAllBytes(files[0], new byte[] { 1, 0, 0, 0, 3 });   // cut short
                ClearMemory();
                var cut = ConvexDecomposition.Decompose(moved);
                Assert.Equal(found.Count, cut.Count);
                Assert.True(found.Count > 1, $"{found.Count} pieces");
            }
            finally
            {
                ConvexDecomposition.DiskCacheRoot = keep;
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// [kesim-surumu] The kept pieces are named by the cutting's version, not by the build, so they stay good across
        /// updates. That holds only while the same version cuts the same pieces: three shapes' pieces are pinned here. If
        /// a change to the cutting moves these numbers, raise ConvexDecomposition.CutVersion with it and pin the new ones.
        /// </summary>
        [Fact]
        public void TheCuttingsVersionStandsForThePiecesItCuts()
        {
            var keep = ConvexDecomposition.DiskCacheRoot;
            try
            {
                ConvexDecomposition.DiskCacheRoot = null;   // cut here, not read
                var shapes = new (string Name, MeshModel Mesh)[]
                {
                    ("tray", Tray()),
                    ("tube", PrimitiveBuilder.Tube(20.002, 15, 50, 32).Translate(new Vec3(0, 0, 25)).ToMeshModel()),
                    ("frame", PrimitiveBuilder.Tube(30.003, 26, 8, 12).ToMeshModel()),
                };
                var seen = new List<string>();
                foreach (var (name, mesh) in shapes)
                {
                    ClearMemory();
                    var first = ConvexDecomposition.Decompose(mesh);
                    ClearMemory();
                    var second = ConvexDecomposition.Decompose(mesh);
                    Assert.Equal(first.Count, second.Count);
                    for (int i = 0; i < first.Count; i++) Assert.Equal(first[i], second[i]);   // the same pieces each time, bit for bit
                    double hulls = first.Sum(p => ConvexDecomposition.HullVolume(p)) * 1e9;   // mm³
                    seen.Add($"{name}: {first.Count} pieces, {first.Sum(p => p.Count)} points, hulls {hulls.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)} mm3");
                }

                string all = string.Join("; ", seen);
                Assert.Equal(2, ConvexDecomposition.CutVersion);
                Assert.True(all == PinnedCut, "the cutting gives other pieces now (raise ConvexDecomposition.CutVersion and pin these): " + all);
            }
            finally
            {
                ConvexDecomposition.DiskCacheRoot = keep;
            }
        }

        private const string PinnedCut = "tray: 5 pieces, 70 points, hulls 19062.500 mm3; tube: 32 pieces, 256 points, hulls 27325.131 mm3; frame: 12 pieces, 96 points, hulls 5380.320 mm3";

        private static void ClearMemory()
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var cache = (System.Collections.IDictionary)typeof(ConvexDecomposition).GetField("Cache", flags)!.GetValue(null)!;
            lock (typeof(ConvexDecomposition).GetField("CacheLock", flags)!.GetValue(null)!) cache.Clear();
        }

        /// <summary>
        /// [kablo-aday] A wire asks a pieced part only about the pieces it can reach, listed in the part's frame and listed again
        /// when it has moved half its margin: it lies and slides over a tube moving under it exactly as when every piece is asked.
        /// </summary>
        [Fact]
        public void AWireOverAPiecedPartLiesAlikeAskingOnlyThePiecesInReach()
        {
            Vec3[] Run(bool listed)
            {
                CableRope.KeepCandidates = listed;
                try
                {
                    var s = new PhysicsScene();
                    var tube = SceneBody.FromMesh("tube", Tube(), null, 0.05, "pla", default, 32, concave: true);
                    s.AddBody(tube);
                    tube.Velocity = new Vec3(0.03, 0.01, 0);
                    var rope = new CableRope("w", new RopeEnd { Local = new Vec3(-0.06, 0, 0.07), Exit = -Vec3.UnitZ }, new RopeEnd { Local = new Vec3(0.06, 0.01, 0.07), Exit = -Vec3.UnitZ }, 0.2, 24);   // plugs facing down: it hangs over the tube
                    for (int i = 0; i < 1500; i++)
                    {
                        rope.Step(s, 1e-3, true);
                        s.Step(1e-3);
                    }

                    return rope.Points.ToArray();
                }
                finally
                {
                    CableRope.KeepCandidates = true;
                }
            }

            var listed = Run(true);
            var asked = Run(false);
            Assert.Equal(asked, listed);   // bit for bit
            Assert.True(listed.Min(p => p.Z) < 0.06, $"it lies on the tube ({listed.Min(p => p.Z) * 1000:F1} mm)");
        }
    }
}
