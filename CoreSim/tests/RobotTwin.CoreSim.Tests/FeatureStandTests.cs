using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [islem-yuz] A part's size changes and its features go with it: a hole stays on its face and as far from the nearest edges, a bevel
    /// on its edges, what is built on it with its side; and a hole left closed inside the part is told.
    /// </summary>
    public class FeatureStandTests
    {
        private readonly ITestOutputHelper _out;

        public FeatureStandTests(ITestOutputHelper output) => _out = output;

        private static (ModelDocument Doc, ModelObject Part) Block(double x, double y, double z)
        {
            var doc = new ModelDocument();
            var o = doc.Add(new ModelObject { Name = "Blok", Primitive = new PrimitiveSpec { Kind = PrimitiveKind.Box } });
            foreach (var (key, v) in new[] { ("x", x), ("y", y), ("z", z), ("fillet", 0.0), ("chamfer", 0.0) }) o.Primitive.Set(key, v);
            return (doc, o);
        }

        private static ModelFeature Drill(ModelDocument doc, ModelObject o, Vec3 at, Vec3 normal, string size = "M3", double depth = 0) =>
            ModelFeatures.AddHole(doc, o, at, normal, new DrillSpec { Size = size, Depth = depth });

        private static void Resize(ModelObject o, params (string Key, double Value)[] to) =>
            ModelFeatures.KeepFoot(o, () =>
            {
                foreach (var (key, v) in to) o.Primitive!.Set(key, v);
            });

        private static void At(Vec3 expected, ModelFeature f, double tol = 1e-9)
        {
            var d = f.Placement.Translation - expected;
            Assert.True(d.Length < tol, $"{f.Name}: {f.Placement.Translation} instead of {expected}");
        }

        private static double Volume(ModelObject o) => Math.Abs(o.LocalMesh().Volume());

        private static void Works(ModelObject o)
        {
            Assert.True(o.LocalMesh().IsClosed);
            Assert.All(o.FeatureNotesTold, n => Assert.Null(n?.English));
        }

        /// <summary>The bar of the finding: 100 × 20 × 10 with an M3 hole 10 deep in its end, an M5 hole 10 from the end, a long edge bevelled.</summary>
        [Fact]
        public void ABarsHolesAndBevelStayOnItWhateverItsSize()
        {
            foreach (var (x, y, z) in new[] { (160.0, 20.0, 10.0), (80.0, 20.0, 10.0), (100.0, 32.0, 10.0), (100.0, 20.0, 17.0), (130.0, 26.0, 14.0) })
            {
                var (doc, o) = Block(100, 20, 10);
                var end = Drill(doc, o, new Vec3(50, 0, 0), Vec3.UnitX, "M3", 10);
                var through = Drill(doc, o, new Vec3(-40, 3, 5), Vec3.UnitZ, "M5");
                var mesh = o.LocalMesh();
                var edge = mesh.Edges().Where(e => new[] { e.A, e.B }.All(v => Math.Abs(mesh.Vertices[v].Y + 10) < 1e-9 && Math.Abs(mesh.Vertices[v].Z - 5) < 1e-9)).ToList();
                Assert.Single(edge);
                ModelFeatures.AddBevel(o, mesh, edge, 2, 1);
                Works(o);
                Resize(o, ("x", x), ("y", y), ("z", z));
                At(new Vec3(x / 2, 0, 0), end);
                At(new Vec3(-x / 2 + 10, 3, z / 2), through);
                Works(o);

                // the same part made at that size at once
                var (doc2, fresh) = Block(x, y, z);
                Drill(doc2, fresh, new Vec3(x / 2, 0, 0), Vec3.UnitX, "M3", 10);
                Drill(doc2, fresh, new Vec3(-x / 2 + 10, 3, z / 2), Vec3.UnitZ, "M5");
                Assert.Equal(Volume(fresh) - 2 * x, Volume(o), 6);   // less the bevel's 2 × 2 / 2 along all of it
            }
        }

        [Fact]
        public void ASizeTakenThroughATinyOneAndBackLeavesThePartAsItWas()
        {
            var (doc, o) = Block(100, 60, 12);
            var a = Drill(doc, o, new Vec3(38, 21, 6), Vec3.UnitZ);
            var b = Drill(doc, o, new Vec3(0, -20, 6), Vec3.UnitZ);
            double volume = Volume(o);
            foreach (double x in new[] { 1.0, 16, 160, 3, 100 })
            {
                Resize(o, ("x", x));
                At(new Vec3(x / 2 - 12, 21, 6), a);
                At(new Vec3(0, -20, 6), b);
                // as a program that reads the file each time does
                var copy = ModelDocument.FromJson(doc.ToJson());
                Assert.Equal(3, copy.Objects[0].Features![0].Stand!.Count);
            }

            Assert.Equal(volume, Volume(o), 9);
            // put elsewhere by hand it is kept from what it is near to now
            Assert.Null(ModelFeatures.SetDimension(doc, o, a, "at.x", -45));
            Resize(o, ("x", 140));
            At(new Vec3(-65, 21, 6), a);
        }

        [Fact]
        public void WhatStandsOnABossOrInAPocketGoesWithIt()
        {
            var (doc, o) = Block(80, 50, 10);
            var boss = new ModelFeature { Kind = FeatureKind.Join, OnFace = true, Primitive = Cylinder(20, 8), Placement = HoleWizard.Frame(new Vec3(25, 5, 5), Vec3.UnitZ), Name = "boss" };
            var pocket = new ModelFeature { Kind = FeatureKind.Cut, OnFace = true, Primitive = Box(20, 16, 4), Placement = HoleWizard.Frame(new Vec3(-20, 0, 5), Vec3.UnitZ * -1), Name = "pocket" };
            o.Features = new List<ModelFeature> { boss, pocket };
            var top = Drill(doc, o, new Vec3(27, 6, 13), Vec3.UnitZ, "M4", 6);
            var floor = Drill(doc, o, new Vec3(-20, 0, 1), Vec3.UnitZ);
            Works(o);

            Assert.Null(ModelFeatures.SetDimension(doc, o, boss, "depth", 14));
            At(new Vec3(27, 6, 19), top);
            Assert.Null(ModelFeatures.SetDimension(doc, o, pocket, "depth", 7));
            At(new Vec3(-20, 0, -2), floor);
            Works(o);

            Assert.Null(ModelFeatures.SetDimension(doc, o, boss, "at.x", 20));   // the hole in it goes along, the others stay
            At(new Vec3(22, 6, 19), top);
            At(new Vec3(-20, 0, -2), floor);

            Resize(o, ("x", 120), ("z", 16));
            At(new Vec3(40, 5, 8), boss);
            At(new Vec3(42, 6, 22), top);
            At(new Vec3(-40, 0, 8), pocket);
            At(new Vec3(-40, 0, 1), floor);
            Works(o);
        }

        private static PrimitiveSpec Cylinder(double d, double h)
        {
            var c = new PrimitiveSpec { Kind = PrimitiveKind.Cylinder };
            foreach (var s in PrimitiveSchema.For(PrimitiveKind.Cylinder)) c.Set(s.Key, s.Default);
            c.Set("d", d);
            c.Set("h", h);
            return c;
        }

        private static PrimitiveSpec Box(double x, double y, double z)
        {
            var c = new PrimitiveSpec { Kind = PrimitiveKind.Box };
            foreach (var (key, v) in new[] { ("x", x), ("y", y), ("z", z), ("fillet", 0.0), ("chamfer", 0.0) }) c.Set(key, v);
            return c;
        }

        [Fact]
        public void ARoundPartsHolesStayOnItsSkinAndRoundItsMiddle()
        {
            var doc = new ModelDocument();
            var o = doc.Add(new ModelObject { Name = "Flanş", Primitive = Cylinder(60, 20) });
            var bolt = Drill(doc, o, new Vec3(18, 9, 10), Vec3.UnitZ, "M4");
            var mesh = o.LocalMesh();
            int side = Enumerable.Range(0, mesh.Faces.Count).Where(i => Math.Abs(mesh.FaceNormal(i).Z) < 1e-9 && mesh.FaceNormal(i).X > 0.3 && mesh.FaceNormal(i).Y > 0.3 && mesh.Faces[i].Length == 4).First();
            var n = mesh.FaceNormal(side);
            var c = mesh.FaceCenter(side);
            var skin = Drill(doc, o, new Vec3(c.X, c.Y, 6), n, "M3", 5);
            Works(o);
            // the rim's bevel: every edge of the bottom circle
            mesh = o.LocalMesh();
            var rim = mesh.Edges().Where(e => Math.Abs(mesh.Vertices[e.A].Z + 10) < 1e-9 && Math.Abs(mesh.Vertices[e.B].Z + 10) < 1e-9
                && new[] { e.A, e.B }.All(v => Math.Abs(new Vec3(mesh.Vertices[v].X, mesh.Vertices[v].Y, 0).Length - 30) < 1e-6)).ToList();
            Assert.True(rim.Count > 20);
            ModelFeatures.AddBevel(o, mesh, rim, 1.5, 1);
            Works(o);

            Resize(o, ("d", 90), ("h", 26));
            At(new Vec3(18, 9, 13), bolt);
            At(new Vec3(c.X * 1.5, c.Y * 1.5, 9), skin);
            Assert.True(skin.Placement.ApplyVector(Vec3.UnitZ).Dot(n) > 1 - 1e-12);
            Works(o);
        }

        [Fact]
        public void ABevelAfterAFilletAndTheRimOfAHoleAreFoundAgain()
        {
            var (doc, o) = Block(60, 40, 10);
            ModelFeatures.AddBevel(o, o.LocalMesh(), ModelFeatures.SharpEdges(o.LocalMesh(), "vertical"), 6, 4);
            Drill(doc, o, new Vec3(-18, 8, 5), Vec3.UnitZ, "M6");
            var mesh = o.LocalMesh();
            // the top's whole outline (straight pieces and the fillets' arcs), and the hole's mouth
            var top = ModelFeatures.SharpEdges(mesh).Where(e => Math.Abs(mesh.Vertices[e.A].Z - 5) < 1e-9 && Math.Abs(mesh.Vertices[e.B].Z - 5) < 1e-9).ToList();
            Assert.True(top.Count > 40);
            ModelFeatures.AddBevel(o, mesh, top, 0.8, 1);
            Works(o);
            Resize(o, ("x", 90), ("y", 52), ("z", 15));
            Works(o);

            var (doc2, fresh) = Block(90, 52, 15);
            ModelFeatures.AddBevel(fresh, fresh.LocalMesh(), ModelFeatures.SharpEdges(fresh.LocalMesh(), "vertical"), 6, 4);
            Drill(doc2, fresh, new Vec3(-33, 8, 7.5), Vec3.UnitZ, "M6");
            var m2 = fresh.LocalMesh();
            ModelFeatures.AddBevel(fresh, m2, ModelFeatures.SharpEdges(m2).Where(e => Math.Abs(m2.Vertices[e.A].Z - 7.5) < 1e-9 && Math.Abs(m2.Vertices[e.B].Z - 7.5) < 1e-9), 0.8, 1);
            Assert.Equal(Volume(fresh), Volume(o), 6);
        }

        /// <summary>A bracket of two plates: the wall joined to the end stays at the end, on the top, with its hole.</summary>
        [Fact]
        public void AWallJoinedAtTheEndStaysAtTheEnd()
        {
            var (doc, o) = Block(100, 40, 5);
            var wall = doc.Add(new ModelObject { Name = "Duvar", Primitive = Box(5, 40, 40) });
            wall.Transform.Position = new Vec3(47.5, 0, 22.5);
            ModelFeatures.AddBoolean(doc, o, new[] { wall }, BooleanOp.Union);
            var hole = Drill(doc, o, new Vec3(45, 0, 30), Vec3.UnitX * -1);
            Works(o);
            Resize(o, ("x", 160), ("z", 8));
            Works(o);
            At(new Vec3(75, 0, 31.5), hole);
            var b = o.LocalMesh().Bounds;
            Assert.Equal(80, b.Max.X, 9);
            Assert.Equal(44, b.Max.Z, 9);
            Assert.InRange(160 * 40 * 8 + 5 * 40 * 40 - Volume(o), 40, 50);   // less the hole: 5 × π·1.7²
        }

        /// <summary>A motor's four holes round the middle of a plate, and a ring of eight that reaches near its edges, keep their distances.</summary>
        [Fact]
        public void AMotorsHolesAndABoltCircleKeepTheirDistances()
        {
            var (doc, o) = Block(100, 100, 8);
            var four = new[] { (15.5, 15.5), (-15.5, 15.5), (-15.5, -15.5), (15.5, -15.5) }.Select(p => Drill(doc, o, new Vec3(p.Item1, p.Item2, 4), Vec3.UnitZ)).ToList();
            var one = Drill(doc, o, new Vec3(42, 0, 4), Vec3.UnitZ, "M4");
            var ring = ModelFeatures.AddPattern(o, new[] { one }, new FeaturePattern { Kind = PatternKind.Circular, Count = 8, Axis = new[] { 0, 0, 4.0, 0, 0, 1 } });
            Works(o);
            double drilled = 100 * 100 * 8 - Volume(o);
            foreach (var (x, y, z) in new[] { (180.0, 130.0, 8.0), (20.0, 30.0, 8.0), (100.0, 100.0, 5.0), (140.0, 100.0, 8.0) })
            {
                Resize(o, ("x", x), ("y", y), ("z", z));
                foreach (var (f, p) in four.Zip(new[] { (15.5, 15.5), (-15.5, 15.5), (-15.5, -15.5), (15.5, -15.5) })) At(new Vec3(p.Item1, p.Item2, z / 2), f);
                At(new Vec3(42, 0, z / 2), one);
                Assert.Equal(new[] { 0, 0, z / 2 }, ring.Pattern!.Axis!.Take(3).Select(v => Math.Round(v, 9)));
            }

            Works(o);
            Assert.Equal(drilled, 140 * 100 * 8 - Volume(o), 6);

            // a ring near one end goes there with its axis
            var (doc2, bar) = Block(200, 60, 8);
            var first = Drill(doc2, bar, new Vec3(90, 0, 4), Vec3.UnitZ);
            var six = ModelFeatures.AddPattern(bar, new[] { first }, new FeaturePattern { Kind = PatternKind.Circular, Count = 6, Axis = new[] { 72, 0, 0, 0, 0, 1.0 } });
            Resize(bar, ("x", 260));
            At(new Vec3(120, 0, 4), first);
            Assert.Equal(102, six.Pattern!.Axis![0], 9);
        }

        /// <summary>A plate with its own holes, divided anew at every size, and a formula that makes a part thicker from its foot.</summary>
        [Fact]
        public void APlateDividedAnewAndAPartThatStandsOnItsFootKeepTheirHoles()
        {
            var doc = new ModelDocument();
            var plate = ModelOps.AddPrimitive(doc, PrimitiveKind.Plate);
            double x = plate.Primitive!.Get("x"), y = plate.Primitive.Get("y"), t = plate.Primitive.Get("t");
            var hole = Drill(doc, plate, doc.WorldMatrix(plate).Apply(new Vec3(x / 2 - 15, 0, t / 2)), Vec3.UnitZ, "M3", 1);
            Works(plate);
            foreach (var (w, h) in new[] { (x * 0.9, t), (x * 1.6, t * 2), (x * 1.3, t * 3) })
            {
                Resize(plate, ("x", w), ("t", h));
                At(new Vec3(w / 2 - 15, 0, h / 2), hole);
                Works(plate);
                Assert.Equal(0, ModelOps.WorldBounds(doc, new[] { plate }).Min.Z, 9);
            }

            doc.Parameters = new List<ModelParameter> { new ModelParameter { Name = "kalin", Expression = "9" } };
            plate.Primitive.Expressions = new Dictionary<string, string> { ["t"] = "kalin" };
            Assert.Empty(ModelParameters.Apply(doc));
            At(new Vec3(x * 1.3 / 2 - 15, 0, 4.5), hole);
        }

        [Fact]
        public void AHoleClosedInsideThePartIsTold()
        {
            var (doc, o) = Block(100, 20, 10);
            Drill(doc, o, new Vec3(20, 0, 0), Vec3.UnitX, "M3", 10);
            Assert.Contains("closed inside", o.FeatureNotesTold[0]!.Value.English);
            Assert.False(ModelFeatures.SaysFailed(o.FeatureNotesTold[0]));
            Drill(doc, o, new Vec3(15, 0, 5), Vec3.UnitZ, "M4");   // crosses it: the first is still closed when it is made
            Assert.Null(o.FeatureNotesTold[1]);
            o.Features!.Reverse();   // made second it opens into the other
            o.Invalidate();
            Assert.All(o.FeatureNotesTold, n => Assert.Null(n?.English));
        }

        /// <summary>The same through the API: a part that stands on its foot, its sizes changed call by call, and a drawn outline.</summary>
        [Fact]
        public void ThroughTheApiAPartKeepsItsHolesAndItsBevel()
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, string p)
            {
                var r = JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(p.Replace('\'', '"')) }.ToJsonString())!)!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            // a feature's place, told in the model's millimetres
            void Is(JsonNode part, int feature, double x, double y, double z)
            {
                var v = part["features"]![feature]!["values"]!;
                Assert.Equal(new[] { x, y, z }, new[] { "at.x", "at.y", "at.z" }.Select(k => Math.Round((double)v[k]!, 6)));
                Assert.All((JsonArray)part["features"]!, f => Assert.Null((string?)f!["note"]));
            }

            JsonNode Part(string id) => Ok("model.feature", "{'id':'" + id + "','kind':'unsuppress','feature':0}");   // changes nothing, tells the part

            Ok("model.new", "{}");
            Ok("model.edit", "{'ops':[{'op':'add_shape','kind':'box','name':'Lama','params':{'x':100,'y':20,'z':10}}]}");
            Ok("model.feature", "{'id':'Lama','kind':'hole','size':'M3','depth':10,'at':[50,0,5],'direction':[-1,0,0]}");
            Ok("model.feature", "{'id':'Lama','kind':'hole','size':'M5','at':[40,0,10]}");
            double drilled = (double)Part("Lama")["volume_mm3"]!;
            Is(Part("Lama"), 0, 50, 0, 5);
            foreach (double x in new[] { 160.0, 12, 80, 100 })
            {
                Ok("model.edit", "{'ops':[{'op':'set','id':'Lama','params':{'x':" + x + "}}]}");
                if (x >= 80) Is(Part("Lama"), 0, x / 2, 0, 5);
                if (x >= 80) Is(Part("Lama"), 1, x / 2 - 10, 0, 10);
            }

            Assert.Equal(drilled, (double)Part("Lama")["volume_mm3"]!, 6);
            Ok("model.feature", "{'id':'Lama','kind':'chamfer','size':1,'edges':[[0,-10,10]]}");
            Assert.Equal(drilled - 50, (double)Part("Lama")["volume_mm3"]!, 6);
            Ok("model.edit", "{'ops':[{'op':'set','id':'Lama','params':{'z':18,'y':30}}]}");
            Is(Part("Lama"), 0, 50, 0, 9);
            Is(Part("Lama"), 1, 40, 0, 18);

            // a drawn plate: its side moves with the sketch's dimension, the hole with its side and with the plate's height
            Ok("model.sketch", "{'make':'extrude','name':'Levha','height':6,'points':{'a':[0,0],'b':[60,0],'c':[60,40],'d':[0,40]},"
                + "'entities':[{'id':'alt','line':['a','b']},{'id':'sag','line':['b','c']},{'id':'ust','line':['c','d']},{'id':'sol','line':['d','a']}],"
                + "'constraints':[{'kind':'fix','a':'a'},{'kind':'horizontal','a':'alt'},{'kind':'horizontal','a':'ust'},{'kind':'vertical','a':'sol'},{'kind':'vertical','a':'sag'},"
                + "{'id':'en','kind':'length','a':'alt','value':60},{'id':'boy','kind':'length','a':'sol','value':40}]}");
            Ok("model.feature", "{'id':'Levha','kind':'hole','size':'M4','at':[52,20,6]}");
            Is(Part("Levha"), 0, 52, 20, 6);
            Ok("model.sketch", "{'id':'Levha','set':{'en':95,'boy':50},'height':10}");
            Is(Part("Levha"), 0, 87, 25, 10);
        }

        /// <summary>Random blocks with random holes: each way each is as far from its side, or from the middle, as it was: at every size in turn.</summary>
        [Fact]
        public void RandomBlocksKeepTheirHolesWhereTheirSidesPutThem()
        {
            var rnd = new Random(4917);
            int checkedHoles = 0;
            for (int trial = 0; trial < 60; trial++)
            {
                double[] size = Enumerable.Range(0, 3).Select(_ => Math.Round(10 + 90 * rnd.NextDouble(), 1)).ToArray();
                var (doc, o) = Block(size[0], size[1], size[2]);
                var holes = new List<(ModelFeature F, int Axis, int Sign, (int Side, double Off)[] Kept)>();
                for (int i = 0; i < 4; i++)
                {
                    int axis = rnd.Next(3), sign = rnd.Next(2) * 2 - 1;
                    var p = new double[3];
                    var rest = new (int, double)[3];
                    for (int k = 0; k < 3; k++)
                    {
                        if (k == axis) p[k] = sign * size[k] / 2;
                        else if (rnd.Next(4) == 0) rest[k] = (0, 0);   // in the middle
                        else
                        {
                            p[k] = Math.Round((rnd.NextDouble() - 0.5) * 0.8 * size[k], 2);
                            int side = p[k] < 0 ? -1 : 1;
                            rest[k] = Math.Abs(p[k]) < size[k] / 4 - 1e-6 ? (0, p[k]) : (side, p[k] - side * size[k] / 2);
                        }
                    }

                    var n = new Vec3(axis == 0 ? sign : 0, axis == 1 ? sign : 0, axis == 2 ? sign : 0);
                    holes.Add((Drill(doc, o, new Vec3(p[0], p[1], p[2]), n, "M2", 2), axis, sign, rest));
                }

                for (int step = 0; step < 4; step++)
                {
                    for (int k = 0; k < 3; k++)
                        if (rnd.Next(3) > 0) size[k] = Math.Round(3 + 150 * rnd.NextDouble(), 1);
                    Resize(o, ("x", size[0]), ("y", size[1]), ("z", size[2]));
                    foreach (var h in holes)
                    {
                        double Want(int k) => k == h.Axis ? h.Sign * size[k] / 2 : h.Kept[k].Side * size[k] / 2 + h.Kept[k].Off;
                        At(new Vec3(Want(0), Want(1), Want(2)), h.F, 1e-7);
                        checkedHoles++;
                    }
                }
            }

            _out.WriteLine(checkedHoles + " places checked");
            Assert.Equal(960, checkedHoles);
        }
    }
}
