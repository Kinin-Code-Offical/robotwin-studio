using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [mesh-bolge] A part flexible where its picked faces are: a box with its lid open flat, one mesh, the lid joined to
    /// the box's top edge by a thin band (40 mm wide, 1.5 mm across, 0.4 mm thick). Its band's faces picked as a region in
    /// the part document go to the world as triangles of its mesh; the physics splits the part into the box and the lid
    /// (closed over the cuts), measures the band from its faces and bends it as a living hinge between them.
    /// </summary>
    public class MeshRegionTests
    {
        private readonly ITestOutputHelper _out;

        public MeshRegionTests(ITestOutputHelper output) => _out = output;

        private const double Wd = 40;   // mm, the box's width along y

        /// <summary>
        /// The box with its lid open flat as one closed mesh (mm): its side profile (the box 20 × 20, the band from x 20 to
        /// 21.5 and z 19.6 to 20, the lid 20 long and 2 thick) run along y. The band's faces (its two ends, its top and its
        /// underside) are returned apart.
        /// </summary>
        private static (PolyMesh Mesh, List<int> Band, List<int> BoxTop) BoxWithLid()
        {
            var profile = new (double X, double Z)[]
            {
                (0, 0), (20, 0), (20, 19.6), (21.5, 19.6), (21.5, 18), (41.5, 18), (41.5, 20), (21.5, 20), (20, 20), (0, 20)
            };
            var m = new PolyMesh();
            int n = profile.Length;
            var near = new int[n];
            var far = new int[n];
            for (int i = 0; i < n; i++)
            {
                near[i] = m.AddVertex(new Vec3(profile[i].X, 0, profile[i].Z));
                far[i] = m.AddVertex(new Vec3(profile[i].X, Wd, profile[i].Z));
            }

            var band = new List<int>();
            var top = new List<int>();
            // the ends (y = 0 facing −y, y = 40 facing +y): the box, the band and the lid apart
            int[][] ends = { new[] { 0, 1, 2, 8, 9 }, new[] { 2, 3, 7, 8 }, new[] { 4, 5, 6, 7, 3 } };
            for (int k = 0; k < ends.Length; k++)
            {
                int a = m.AddFace(ends[k].Select(i => near[i]).ToArray());
                int b = m.AddFace(ends[k].Reverse().Select(i => far[i]).ToArray());
                if (k == 1) band.AddRange(new[] { a, b });
            }

            // the profile's edges run along y
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                int f = m.AddFace(near[i], far[i], far[j], near[j]);
                if (i == 2 || i == 7) band.Add(f);   // the band's underside (20, 19.6)→(21.5, 19.6) and top (21.5, 20)→(20, 20)
                if (i == 8) top.Add(f);
            }

            return (m, band, top);
        }

        private static (WorldPhysics Physics, WorldObject Part, List<MeshRegion> Regions) World(List<int> faces, string? bandMaterial = "PP", double mass = 0.2)
        {
            var (mesh, _, _) = BoxWithLid();
            var doc = new ModelDocument();
            var o = doc.Add(new ModelObject { Id = "M1", Name = "Kutu", Material = "PP" });
            o.SetMesh(mesh);
            o.Regions = new List<MeshRegion> { new MeshRegion { Name = "menteşe", Faces = faces, Material = bandMaterial } };
            var model = ModelOps.ToMeshModel(doc, doc.Objects, "Kutu", out var regions);
            var w = new WorldDocument();
            var part = w.AddModel(model, "Kutu", new WorldPose { Z = 0.3 }, "PP");
            part.Regions = regions;
            part.MassKg = mass;
            part.IsStatic = true;   // the box held, its lid free
            var geometry = new ApproximateGeometry(w, PartLibrary.Default);
            var p = WorldPhysics.Build(w, geometry.GeometryOf, null);
            return (p, part, regions);
        }

        [Fact]
        public void ThePickedFacesGoToTheWorldAsTheirTriangles()
        {
            var (mesh, band, _) = BoxWithLid();
            var tri = mesh.Triangulate(out var triangleFace);
            var regions = MeshRegion.ToTriangles(new[] { new MeshRegion { Name = "menteşe", Faces = band } }, triangleFace);
            var r = Assert.Single(regions);
            _out.WriteLine($"{band.Count} faces → {r.Faces.Count} triangles");
            Assert.Equal(8, r.Faces.Count);   // four quads, two triangles each
            foreach (int t in r.Faces)
            {
                var (a, b, c) = tri.Triangle(t);
                foreach (var v in new[] { a, b, c }) Assert.InRange(v.X, 20 - 1e-9, 21.5 + 1e-9);   // all on the band
            }

            // kept by both documents' copies
            var o = new ModelObject { Regions = new List<MeshRegion> { new MeshRegion { Faces = band, Thickness = 0.0004 } } };
            Assert.Equal(band, o.Clone().Regions![0].Faces);
            var wo = new WorldObject { Kind = WorldObjectKind.Model, Regions = regions };
            Assert.Equal(r.Faces, wo.Clone().Regions![0].Faces);
        }

        /// <summary>
        /// The lid open flat hangs on the band: the part splits into the box (held) and the lid, the band measured from its
        /// faces (0.4 mm thick, 1.5 mm across, 40 mm wide, its fold line along y, its pivot in its middle), and the lid's
        /// weight bends it by its moment over E·w·t³/(12·L) (polypropylene), elastic.
        /// </summary>
        [Fact]
        public void TheLidHangsOnItsBandAsALivingHinge()
        {
            var (_, band, _) = BoxWithLid();
            var (p, part, _) = World(band);
            var layout = p.RegionLayoutOf(part.Id);
            Assert.NotNull(layout);
            Assert.Empty(p.RegionProblems);
            Assert.Equal(2, layout!.Pieces.Count);
            var b = Assert.Single(layout.Bands);
            _out.WriteLine($"band: {b.Thickness * 1000:F4} × {b.Length * 1000:F4} × {b.Width * 1000:F4} mm, axis {b.Axis}, pivot {b.Pivot * 1000}");
            ValidationRecord.Cells("region.band", ValidationRecord.Cell.Of("0,4 × 1,5 × 40 mm", "0.4 × 1.5 × 40 mm"),   // [d21-1b]
                ValidationRecord.Text("{0} × {1} × {2} mm (dünya modeli float32 tutar)", "{0} × {1} × {2} mm (a world keeps its model in float32)",
                    ValidationRecord.Num(b.Thickness * 1000, "0.########"), ValidationRecord.Num(b.Length * 1000, "0.########"), ValidationRecord.Num(b.Width * 1000, "0.########")),
                ValidationRecord.Text("{0} nm", "{0} nm", ValidationRecord.Num(Math.Max(Math.Abs(b.Thickness - 0.0004), Math.Max(Math.Abs(b.Length - 0.0015), Math.Abs(b.Width - 0.040))) * 1e9, "0.0")),
                ValidationRecord.Cell.Of("—"));
            Assert.Equal(0.0004, b.Thickness, 8);   // the world keeps a mesh in float32
            Assert.Equal(0.0015, b.Length, 8);
            Assert.Equal(0.040, b.Width, 8);
            Assert.True(Math.Abs(b.Axis.Y) > 1 - 1e-9, "the fold line runs along the band's edges");

            // the pieces share the part's mass by their volumes (box 16 000 mm³, lid 1 600)
            var bodies = p.Scene.Bodies.Where(x => ReferenceEquals(x.Tag, part)).ToList();
            Assert.Equal(2, bodies.Count);
            var lid = bodies.Single(x => !x.IsStatic);
            double total = bodies.Sum(x => x.Mass);
            _out.WriteLine($"pieces {string.Join(", ", bodies.Select(x => $"{x.Id} {x.Mass * 1000:F2} g"))}; lid's share {lid.Mass / total:F5} (volumes 1/11 = {1.0 / 11:F5})");
            Assert.Equal(0.2, total, 9);
            ValidationRecord.Cells("region.share", ValidationRecord.Text("1/11 = {0}", "1/11 = {0}", ValidationRecord.Num(1.0 / 11, "0.00000")), new ValidationRecord.Cell(lid.Mass / total, "0.00000"),   // [d21-1b]
                new ValidationRecord.Cell(lid.Mass / total - 1.0 / 11, "+0.00000"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(lid.Mass / total, 1.0 / 11 * 0.999, 1.0 / 11 * 1.001);

            var hinge = Assert.Single(p.LivingHingesOf(part.Id)!);
            var pp = StructuralMaterial.For("PP");
            double k = pp.E * 0.040 * Math.Pow(0.0004, 3) / (12 * 0.0015);
            Assert.InRange(hinge.Stiffness / k, 1 - 1e-5, 1 + 1e-5);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            var anchor = hinge.Joint.WorldAnchor;
            double lever = lid.Position.X - anchor.X, moment = lid.Mass * 9.81 * lever;
            double theory = moment / k;
            _out.WriteLine($"sag {Math.Abs(hinge.Angle) * 1000:F3} mrad, theory {theory * 1000:F3} mrad (weight's moment {moment:E3} N·m, k {k:F4} N·m/rad, lever {lever * 1000:F2} mm); yielded {hinge.Yielded}");
            Assert.False(hinge.Yielded);
            ValidationRecord.Cells("region.sag", new ValidationRecord.Cell(theory * 1000, "0.000", "mrad"), new ValidationRecord.Cell(Math.Abs(hinge.Angle) * 1000, "0.000", "mrad"),   // [d21-1b]
                new ValidationRecord.Cell((Math.Abs(hinge.Angle) - theory) * 1000, "+0.000", "mrad"), new ValidationRecord.Cell((Math.Abs(hinge.Angle) / theory - 1) * 100, "+0.00", "", percentFirst: true));
            Assert.InRange(Math.Abs(hinge.Angle) / theory, 0.98, 1.02);

            // where each piece is drawn: the box as placed, the lid turned by the sag about the fold line
            var poses = p.RegionPosesOf(part.Id)!;
            Assert.Equal(2, poses.Length);
            var turned = poses.Select(x => 2 * Math.Acos(Math.Min(1, Math.Abs(x.Orientation.W)))).ToList();
            _out.WriteLine($"pieces turned {string.Join(", ", turned.Select(a => $"{a * 1000:F3} mrad"))}");
            Assert.Contains(turned, a => a < 1e-9);
            Assert.Contains(turned, a => Math.Abs(a - Math.Abs(hinge.Angle)) < 1e-4);
        }

        /// <summary>
        /// Through the API: a model's band picked by its triangles (region.set), read back measured (region.list), bending as
        /// a living hinge (hinge.list, hinge.get, an experiment's hinge: metric); a triangle the model does not have is refused.
        /// </summary>
        [Fact]
        public void ARegionIsPickedAndReadThroughTheApi()
        {
            var (_, band, _) = BoxWithLid();
            var (_, part, regions) = World(band);
            var w = new WorldDocument();
            var copy = part.Clone();
            copy.Regions = null;
            w.Objects.Add(copy);
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"world_json\":" + System.Text.Json.JsonSerializer.Serialize(w.ToJson()) + ",\"firmware\":false}");
            Assert.Empty((JsonArray)Ok(s, "hinge.list"));
            var before = Ok(s, "region.list", "{\"id\":\"Kutu\"}");
            Assert.Empty((JsonArray)before["bands"]!);

            string faces = "[" + string.Join(",", regions[0].Faces) + "]";
            var after = Ok(s, "region.set", "{\"id\":\"Kutu\",\"regions\":[{\"name\":\"menteşe\",\"faces\":" + faces + ",\"material\":\"PP\"}]}");
            _out.WriteLine(after.ToJsonString());
            var b = after["bands"]![0]!;
            Assert.Equal(2, ((JsonArray)after["pieces"]!).Count);
            Assert.Equal(0.0004, (double)b["thickness_m"]!, 8);
            Assert.Equal(0.0015, (double)b["length_m"]!, 8);
            Assert.Equal(0.040, (double)b["width_m"]!, 8);
            var pp = StructuralMaterial.For("PP");
            Assert.InRange((double)b["stiffness_nm_per_rad"]! / (pp.E * 0.040 * Math.Pow(0.0004, 3) / (12 * 0.0015)), 1 - 1e-5, 1 + 1e-5);

            var listed = Assert.Single((JsonArray)Ok(s, "hinge.list"));
            Assert.Equal(1, (int)listed!["bands"]!);
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":30}");
            var h = Ok(s, "hinge.get", "{\"id\":\"Kutu\"}");
            Assert.Equal(0.0004, (double)h["thickness_m"]!, 8);
            var hb = h["bands"]![0]!;
            Assert.Null(hb["at_m"]);   // not at a cut along an axis
            Assert.True(Math.Abs((double)hb["angle_deg"]!) > 0.1, "the lid sags on its band");

            var ex = Ok(s, "experiment.run", "{\"spec\":{\"duration\":0.3,\"repeats\":1,\"firmware\":false,\"metrics\":[{\"name\":\"sag\",\"source\":\"hinge:Kutu.1.angle\",\"reduce\":\"final\"}]}}");
            double sag = (double)ex["runs"]![0]!["values"]!["sag"]!;
            _out.WriteLine($"sag {sag:F4}°");
            Assert.InRange(Math.Abs(sag), 0.1, 5);

            var bad = Request(s, "region.set", "{\"id\":\"Kutu\",\"regions\":[{\"faces\":[99999]}]}");
            Assert.NotNull(bad["error"]);
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>A region that does not split the part (the box's top face) is reported and the part stays one rigid body.</summary>
        [Fact]
        public void ARegionThatDoesNotSplitThePartStaysRigid()
        {
            var (_, _, top) = BoxWithLid();
            var (p, part, _) = World(top);
            var problem = Assert.Single(p.RegionProblems);
            _out.WriteLine($"{problem.Message} / {problem.English}");
            bool oneBody = p.Scene.Bodies.Count(x => ReferenceEquals(x.Tag, part)) == 1;   // [d21-1b]
            ValidationRecord.Cells("region.rigid", ValidationRecord.Cell.Of("bildirilir, rijit", "reported, rigid"),
                oneBody ? ValidationRecord.Cell.Of("bildirilir, tek gövde", "reported, one body") : ValidationRecord.Cell.Of("bildirilir, bölünmüş", "reported, split"), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.Equal(part.Id, problem.ObjectId);
            Assert.Null(p.RegionLayoutOf(part.Id));
            Assert.Null(p.LivingHingesOf(part.Id));
            Assert.Single(p.Scene.Bodies.Where(x => ReferenceEquals(x.Tag, part)));
        }
    }
}
