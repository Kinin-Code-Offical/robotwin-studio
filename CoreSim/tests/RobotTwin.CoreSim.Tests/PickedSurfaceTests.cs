using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [analiz-yuzey] A study's fixtures and loads, and a flexible region, stay on the surface they were picked on when the part
    /// changes: judged against the faces a person would pick again on the changed part.
    /// </summary>
    public sealed class PickedSurfaceTests
    {
        private readonly ITestOutputHelper _out;

        public PickedSurfaceTests(ITestOutputHelper output) => _out = output;

        private static readonly Vec3[] Ways = { new Vec3(-1, 0, 0), new Vec3(1, 0, 0), new Vec3(0, -1, 0), new Vec3(0, 1, 0), new Vec3(0, 0, -1), new Vec3(0, 0, 1) };

        private static (ModelDocument Doc, ModelObject Bar) Bar(double x = 100, double y = 20, double z = 10)
        {
            var doc = new ModelDocument();
            var bar = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            bar.Primitive!.Set("x", x);
            bar.Primitive.Set("y", y);
            bar.Primitive.Set("z", z);
            bar.Transform = new ModelTransform();
            return (doc, bar);
        }

        /// <summary>The faces a person picks: those facing this way in the part's outermost plane that way (or in the plane given).</summary>
        private static List<int> Pick(PolyMesh part, Vec3 way, double? at = null)
        {
            double plane = at ?? part.Vertices.Max(v => v.Dot(way));
            return Enumerable.Range(0, part.Faces.Count).Where(f => part.FaceNormal(f).Dot(way) > 0.9999 && Math.Abs(part.FaceCenter(f).Dot(way) - plane) < 1e-3).ToList();
        }

        private static PartStudy Study(ModelDocument doc, ModelObject o, List<int> held, List<int> pushed)
        {
            var s = new PartStudy { ObjectId = o.Id, Material = "ÇELİK", ElementSize = 4 };
            s.Fixtures.Add(new StudyFixture { Faces = held });
            s.Loads.Add(new StudyLoad { Faces = pushed, Kind = StudyLoad.Force, Magnitude = 100, Z = -1 });
            (doc.Studies ??= new List<PartStudy>()).Add(s);
            Assert.Empty(doc.FollowFaces());
            return s;
        }

        private static (int A, int B) Edge(PolyMesh part, Vec3 a, Vec3 b) => part.Edges().First(e =>
            (part.Vertices[e.A] - a).Length < 1e-6 && (part.Vertices[e.B] - b).Length < 1e-6 || (part.Vertices[e.A] - b).Length < 1e-6 && (part.Vertices[e.B] - a).Length < 1e-6);

        private static void Chamfer(ModelObject o, Vec3 a, Vec3 b, double width = 2, int segments = 1)
        {
            var mesh = o.LocalMesh();
            ModelFeatures.AddBevel(o, mesh, new[] { Edge(mesh, a, b) }, width, segments);
        }

        private static void Tool(ModelDocument doc, ModelObject o, BooleanOp op, Vec3 at, double x, double y, double z)
        {
            var tool = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            tool.Primitive!.Set("x", x);
            tool.Primitive.Set("y", y);
            tool.Primitive.Set("z", z);
            tool.Transform = new ModelTransform();
            tool.Transform.Position = at;
            ModelFeatures.AddBoolean(doc, o, new[] { tool }, op);
        }

        private static void Hole(ModelDocument doc, ModelObject o, Vec3 at, Vec3 normal, string size = "M6") =>
            ModelFeatures.AddHole(doc, o, at, normal, new DrillSpec { Size = size });

        private static readonly Dictionary<string, Action<ModelDocument, ModelObject>> Changes = new Dictionary<string, Action<ModelDocument, ModelObject>>
        {
            ["longer"] = (d, o) => o.Primitive!.Set("x", 130),
            ["thicker"] = (d, o) => o.Primitive!.Set("z", 16),
            ["shorter and wider"] = (d, o) => { o.Primitive!.Set("x", 60); o.Primitive.Set("y", 34); },
            ["hole through the top"] = (d, o) => Hole(d, o, new Vec3(10, 0, 5), Vec3.UnitZ),
            ["hole through the side"] = (d, o) => Hole(d, o, new Vec3(-20, 10, 0), Vec3.UnitY, "M4"),
            ["chamfer on a long edge"] = (d, o) => Chamfer(o, new Vec3(-50, 10, 5), new Vec3(50, 10, 5)),
            ["fillet on an end's edge"] = (d, o) => Chamfer(o, new Vec3(50, -10, 5), new Vec3(50, 10, 5), 3, 5),
            ["slot across the top"] = (d, o) => Tool(d, o, BooleanOp.Difference, new Vec3(0, 0, 5), 12, 40, 6),
            ["corner cut away"] = (d, o) => Tool(d, o, BooleanOp.Difference, new Vec3(50, 10, 0), 20, 8, 30),
            ["boss on the top"] = (d, o) => Tool(d, o, BooleanOp.Union, new Vec3(-15, 0, 8), 14, 12, 8),
            ["rib on the top"] = (d, o) => ModelFeatures.AddRib(o, new Vec3(-10, 0, 9), new Vec3(30, 0, 9), Vec3.UnitY, 3),
        };

        /// <summary>Eleven changes of a bar, each of its six faces picked before: the numbers afterwards are the ones picked again by hand.</summary>
        [Fact]
        public void AFaceIsTheSameSurfaceAfterAnyChange()
        {
            int kept = 0, renumbered = 0;
            foreach (var change in Changes)
            {
                foreach (var way in Ways)
                {
                    var (doc, bar) = Bar();
                    var picked = Pick(bar.LocalMesh(), way);
                    Assert.Single(picked);
                    var study = Study(doc, bar, picked, Pick(bar.LocalMesh(), -way));
                    change.Value(doc, bar);
                    int before = picked[0];
                    Assert.Empty(doc.FollowFaces());
                    var mesh = bar.LocalMesh();
                    // the boss and the rib stand above the top: the top itself is still in its own plane
                    double? at = change.Key.EndsWith("on the top", StringComparison.Ordinal) && way.Z > 0 ? 5 : (double?)null;
                    var again = Pick(mesh, way, at);
                    Assert.NotEmpty(again);
                    Assert.True(again.SequenceEqual(study.Fixtures[0].Faces), change.Key + ", " + way + ": " + string.Join(",", study.Fixtures[0].Faces) + " beside " + string.Join(",", again));
                    double? otherAt = change.Key.EndsWith("on the top", StringComparison.Ordinal) && way.Z < 0 ? 5 : (double?)null;
                    Assert.Equal(Pick(mesh, -way, otherAt), study.Loads[0].Faces);
                    kept++;
                    if (again.Count != 1 || again[0] != before) renumbered++;
                }
            }

            _out.WriteLine(kept + " followed, " + renumbered + " of them under other numbers");
            Assert.True(renumbered > 20, "the changes hardly move the numbers: " + renumbered);
        }

        /// <summary>The case that was silently wrong: a 2 mm chamfer took the load off the bar's end, and 32.4 MPa became 0.39.</summary>
        [Fact]
        public void AChamferedBarStillBendsUnderItsLoad()
        {
            var (doc, bar) = Bar();
            var study = Study(doc, bar, Pick(bar.LocalMesh(), Ways[0]), Pick(bar.LocalMesh(), Ways[1]));
            Changes["chamfer on a long edge"](doc, bar);
            doc.FollowFaces();
            var r = PartStudyRunner.Run(bar.LocalMesh(), study);
            double tip = 1000 * r.MaxDisplacement;
            _out.WriteLine((r.MaxVonMises / 1e6).ToString("0.00") + " MPa, " + tip.ToString("0.0000") + " mm");

            // F·L³/(3·E·I) of the whole section is 0.1 mm at 200 GPa; the chamfer takes a little of the stiffness
            Assert.InRange(tip, 0.095, 0.115);
            Assert.InRange(r.MaxVonMises / 1e6, 27, 45);   // 6·F·L/(b·h²) = 30 MPa at the root
            var byHand = new PartStudy { Material = study.Material, ElementSize = study.ElementSize };
            byHand.Fixtures.Add(new StudyFixture { Faces = Pick(bar.LocalMesh(), Ways[0]) });
            byHand.Loads.Add(new StudyLoad { Faces = Pick(bar.LocalMesh(), Ways[1]), Kind = StudyLoad.Force, Magnitude = 100, Z = -1 });
            var h = PartStudyRunner.Run(bar.LocalMesh(), byHand);
            Assert.Equal(h.MaxVonMises, r.MaxVonMises);
            Assert.Equal(h.MaxDisplacement, r.MaxDisplacement);
        }

        /// <summary>Several changes one after another, a measure and a new step at once among them.</summary>
        [Fact]
        public void ALongHistoryKeepsTheSurfaces()
        {
            var (doc, bar) = Bar();
            var study = Study(doc, bar, Pick(bar.LocalMesh(), Ways[0]), Pick(bar.LocalMesh(), Ways[5]));
            foreach (string name in new[] { "hole through the top", "chamfer on a long edge", "hole through the side", "slot across the top" })
            {
                Changes[name](doc, bar);
                Assert.Empty(doc.FollowFaces());
            }

            Assert.Equal(Pick(bar.LocalMesh(), Ways[5]), study.Loads[0].Faces);
            // longer with all those steps on it: the chamfer's edge is not where it was, so the faces come in another number too
            bar.Primitive!.Set("x", 118);
            Assert.Empty(doc.FollowFaces());
            Assert.Equal(Pick(bar.LocalMesh(), Ways[0]), study.Fixtures[0].Faces);
            Assert.Equal(Pick(bar.LocalMesh(), Ways[5]), study.Loads[0].Faces);

            // the steps left out one by one: the surface grows whole again
            while (bar.Features!.Count > 0)
            {
                bar.Features.RemoveAt(bar.Features.Count - 1);
                Assert.Empty(doc.FollowFaces());
                Assert.Equal(Pick(bar.LocalMesh(), Ways[5]), study.Loads[0].Faces);
            }

            // baked, turned and moved as a mesh: the same faces
            bar.Transform.Rotation = new Vec3(0, 0, 180);
            Assert.True(ModelOps.ApplyTransform(doc, bar));
            Assert.Empty(doc.FollowFaces());
            Assert.Equal(Pick(bar.LocalMesh(), Ways[1]), study.Fixtures[0].Faces);
            ModelOps.OriginToGeometry(doc, bar);
            Assert.Empty(doc.FollowFaces());
            Assert.Equal(Pick(bar.LocalMesh(), Ways[1]), study.Fixtures[0].Faces);
        }

        /// <summary>A surface that is cut away is said to be lost and nothing is solved; it is found again when the cut is taken back.</summary>
        [Fact]
        public void ASurfaceCutAwayIsSaidSo()
        {
            var (doc, bar) = Bar();
            var study = Study(doc, bar, Pick(bar.LocalMesh(), Ways[0]), Pick(bar.LocalMesh(), Ways[1]));
            Tool(doc, bar, BooleanOp.Difference, new Vec3(50, 0, 0), 30, 40, 30);
            var lost = doc.FollowFaces();
            Assert.Equal("Load 1 has lost its surface on the part: pick it again.", Assert.Single(lost).English);
            Assert.Empty(study.Loads[0].Faces);
            Assert.Empty(doc.FollowFaces());   // said once
            var check = PartStudyRunner.Check(bar.LocalMesh(), study);
            Assert.Equal(new[] { "1. yükün yüzeyi parçada bulunamadı: yeniden seçin." }, check.Errors);
            Assert.Throws<InvalidOperationException>(() => PartStudyRunner.Run(bar.LocalMesh(), study));

            // saved and opened meanwhile, it still knows what it had
            var back = ModelDocument.FromJson(doc.ToJson());
            back.Objects[0].Features![0].Suppressed = true;
            Assert.Empty(back.FollowFaces());
            Assert.Equal(Pick(back.Objects[0].LocalMesh(), Ways[1]), back.Studies![0].Loads[0].Faces);
            Assert.True(PartStudyRunner.Check(back.Objects[0].LocalMesh(), back.Studies[0]).Ready);

            // a fixture lost says so too, and not that there is none
            Tool(doc, bar, BooleanOp.Difference, new Vec3(-50, 0, 0), 30, 40, 30);
            doc.FollowFaces();
            Assert.Equal(2, PartStudyRunner.Check(bar.LocalMesh(), study).Errors.Count);
        }

        /// <summary>A surface that becomes a small part of a larger one is not taken for it.</summary>
        [Fact]
        public void ASurfaceMergedIntoALargerOneIsNotGuessed()
        {
            var (doc, bar) = Bar(20, 20, 10);
            var study = Study(doc, bar, Pick(bar.LocalMesh(), Ways[4]), Pick(bar.LocalMesh(), Ways[5]));
            Tool(doc, bar, BooleanOp.Union, new Vec3(60, 0, 0), 110, 20, 10);   // a bar beside it, flush with its top
            doc.FollowFaces();
            var mesh = bar.LocalMesh();
            var top = Pick(mesh, Ways[5]);
            if (top.Count == 1) Assert.Equal(1, study.Loads[0].Surface!.Lost);   // one face of 130 × 20 mm
            else Assert.InRange(study.Loads[0].Faces.Sum(mesh.FaceArea), 399, 401);   // still a face of its own
        }

        /// <summary>A hole's wall: the wall alone after a chamfer elsewhere, its pieces after a hole across it, lost when the hole is taken out.</summary>
        [Fact]
        public void ARoundWallIsFollowedInPieces()
        {
            var (doc, bar) = Bar(60, 40, 20);
            Hole(doc, bar, new Vec3(0, 0, 10), Vec3.UnitZ, "M8");
            var mesh = bar.LocalMesh();
            List<int> Wall(PolyMesh m) => Enumerable.Range(0, m.Faces.Count).Where(f => Math.Abs(m.FaceNormal(f).Z) < 1e-6 && Math.Sqrt(Math.Pow(m.FaceCenter(f).X, 2) + Math.Pow(m.FaceCenter(f).Y, 2)) < 6
                && m.FaceNormal(f).Dot(new Vec3(m.FaceCenter(f).X, m.FaceCenter(f).Y, 0)) < 0).ToList();
            var study = Study(doc, bar, Pick(mesh, Ways[0]), Wall(mesh));
            study.Loads[0].Kind = StudyLoad.Bearing;
            study.Loads[0].X = 1;
            study.Loads[0].Z = 0;
            double whole = study.Loads[0].Faces.Sum(mesh.FaceArea);
            Assert.InRange(whole, 555, 566);   // π·d·h with d = 9 mm, an M8's clearance hole (its forty sides a little less)
            Assert.NotNull(RoundWall.Of(mesh, study.Loads[0].Faces));

            Chamfer(bar, new Vec3(-30, 20, 10), new Vec3(30, 20, 10));
            Assert.Empty(doc.FollowFaces());
            mesh = bar.LocalMesh();
            Assert.Equal(Wall(mesh), study.Loads[0].Faces);

            Hole(doc, bar, new Vec3(0, -20, 0), new Vec3(0, -1, 0), "M4");   // across it
            Assert.Empty(doc.FollowFaces());
            mesh = bar.LocalMesh();
            double left = study.Loads[0].Faces.Sum(mesh.FaceArea);
            Assert.InRange(left, 0.9 * whole, 0.99 * whole);
            Assert.True(PartStudyRunner.Check(mesh, study).Ready);

            bar.Features!.RemoveAt(0);
            Assert.Single(doc.FollowFaces());
            Assert.False(PartStudyRunner.Check(bar.LocalMesh(), study).Ready);
        }

        /// <summary>A file from before the places were kept: they are taken as it is opened, before anything changes the part.</summary>
        [Fact]
        public void AnOlderFileIsFollowedFromItsOpening()
        {
            var (doc, bar) = Bar();
            Study(doc, bar, Pick(bar.LocalMesh(), Ways[0]), Pick(bar.LocalMesh(), Ways[1]));
            doc.Studies![0].Fixtures[0].Surface = null;
            doc.Studies[0].Loads[0].Surface = null;
            string file = Path.Combine(Path.GetTempPath(), "rw-yuzey-" + Guid.NewGuid().ToString("N") + ModelDocument.Extension);
            try
            {
                doc.Save(file);
                Assert.DoesNotContain("\"surface\"", doc.ToJson(), StringComparison.OrdinalIgnoreCase);
                var back = ModelDocument.Load(file);
                Changes["chamfer on a long edge"](back, back.Objects[0]);
                Assert.Empty(back.FollowFaces());
                Assert.Equal(Pick(back.Objects[0].LocalMesh(), Ways[1]), back.Studies![0].Loads[0].Faces);

                // its clone and its copy in a study's own hand carry the places on
                Assert.NotNull(back.Studies[0].Clone().Loads[0].Surface);
                back.Save(file);
                Assert.Equal(back.ToJson(), ModelDocument.Load(file).ToJson());
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>A flexible band goes to the world as the band it was, whatever was done to the part since, and a picked one again starts afresh.</summary>
        [Fact]
        public void AFlexibleRegionStaysTheBand()
        {
            var (doc, bar) = Bar(60, 20, 2);
            Tool(doc, bar, BooleanOp.Difference, new Vec3(0, 0, 1), 4, 40, 3);   // a groove: the hinge is its floor
            var mesh = bar.LocalMesh();
            var floor = Pick(mesh, Ways[5], -0.5);
            Assert.NotEmpty(floor);
            bar.Regions = new List<MeshRegion> { new MeshRegion { Name = "Menteşe", Faces = floor } };
            Assert.Empty(doc.FollowFaces());

            Hole(doc, bar, new Vec3(20, 0, 1), Vec3.UnitZ, "M4");
            Chamfer(bar, new Vec3(-30, -10, 1), new Vec3(-30, 10, 1), 0.5);
            Assert.Empty(doc.FollowFaces());
            mesh = bar.LocalMesh();
            Assert.Equal(Pick(mesh, Ways[5], -0.5), bar.Regions[0].Faces);
            var world = ModelOps.ToMeshModel(doc, new[] { bar }, "parça", out var regions);
            Assert.Null(Assert.Single(regions).Surface);
            double area = regions[0].Faces.Sum(t => { var (a, b, c) = world.Triangle(t); return (b - a).Cross(c - a).Length / 2; });
            Assert.Equal(4e-3 * 20e-3, area, 9);

            bar.Regions[0].Faces = Pick(mesh, Ways[4]);
            Assert.Empty(doc.FollowFaces());
            Assert.Equal(Pick(mesh, Ways[4]), bar.Regions[0].Faces);
            Assert.Equal(0, bar.Regions[0].Surface!.Lost);
        }

        /// <summary>A mirrored part carries its picks to the mirrored side, a parametric one too, and its steps with it.</summary>
        [Fact]
        public void AMirroredPartMirrorsItsPicks()
        {
            foreach (bool drilled in new[] { false, true })
            {
                var (doc, bar) = Bar();
                if (drilled) Hole(doc, bar, new Vec3(30, 0, 5), Vec3.UnitZ);
                var study = Study(doc, bar, Pick(bar.LocalMesh(), Ways[0]), Pick(bar.LocalMesh(), Ways[1]));
                bar.Regions = new List<MeshRegion> { new MeshRegion { Name = "B", Faces = Pick(bar.LocalMesh(), Ways[1]) } };
                doc.FollowFaces();
                bar.Transform.Position = new Vec3(200, 0, 0);
                double hole = HoleAt(doc, bar);
                var copy = ModelOps.MirrorCopy(doc, new[] { bar }, Axis.X, Vec3.Zero)[0];
                ModelOps.MirrorInPlace(doc, new[] { bar }, Axis.X, Vec3.Zero);
                Assert.Empty(doc.FollowFaces());
                var world = doc.WorldMesh(bar);
                // the held end was the nearer one, at x = 150: mirrored it is at -150
                Assert.All(study.Fixtures[0].Faces, f => Assert.Equal(-150, world.FaceCenter(f).X, 6));
                Assert.All(study.Loads[0].Faces, f => Assert.Equal(-250, world.FaceCenter(f).X, 6));
                Assert.NotEmpty(study.Loads[0].Faces);
                var beside = doc.WorldMesh(copy);
                Assert.All(copy.Regions![0].Faces, f => Assert.Equal(-250, beside.FaceCenter(f).X, 6));
                Assert.NotEmpty(copy.Regions[0].Faces);
                if (drilled)
                {
                    Assert.Equal(-hole, HoleAt(doc, bar), 6);
                    Assert.Equal(-hole, HoleAt(doc, copy), 6);
                }
            }
        }

        /// <summary>Where along x the part's material is missing (its middle of mass against the box's, scaled up).</summary>
        private static double HoleAt(ModelDocument doc, ModelObject o)
        {
            var m = doc.WorldMesh(o);
            var walls = Enumerable.Range(0, m.Faces.Count).Where(f => Math.Abs(m.FaceNormal(f).Z) < 1e-6 && Math.Abs(m.FaceNormal(f).X) is > 1e-3 and < 0.9999).ToList();
            return walls.Count == 0 ? 0 : walls.Average(f => m.FaceCenter(f).X);
        }

        /// <summary>Two halves of a cut part: a region goes with the half its faces are on.</summary>
        [Fact]
        public void ASlicedPartsRegionsGoWithTheirHalves()
        {
            var (doc, bar) = Bar();
            bar.Regions = new List<MeshRegion>
            {
                new MeshRegion { Name = "Sol", Faces = Pick(bar.LocalMesh(), Ways[0]) }, new MeshRegion { Name = "Sağ", Faces = Pick(bar.LocalMesh(), Ways[1]) },
                new MeshRegion { Name = "Üst", Faces = Pick(bar.LocalMesh(), Ways[5]) },
            };
            doc.FollowFaces();
            var other = ModelOps.Slice(doc, bar, new Vec3(10, 0, 0), Vec3.UnitX)!;
            Assert.Empty(doc.FollowFaces());
            Assert.Equal(new[] { "Sol", "Üst" }, bar.Regions!.Select(r => r.Name));
            Assert.Equal(new[] { "Sağ", "Üst" }, other.Regions!.Select(r => r.Name));
            Assert.Equal(Pick(other.LocalMesh(), Ways[1]), other.Regions![0].Faces);
            Assert.Equal(Pick(bar.LocalMesh(), Ways[5]), bar.Regions![1].Faces);
        }
    }
}
