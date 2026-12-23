using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [basliksiz-render-kumas] The headless camera draws a cloth by its particles, a flexible body bent, open water by its
    /// waves, a liquid in its glass and generated CAD geometry, as the app does; the same world, seed and camera give the
    /// same picture (its digest is kept here and checked on every platform), and the cloth, the flexible body and the
    /// generated geometry come out the same bit for bit from run to run.
    /// </summary>
    public class HeadlessRenderTests
    {
        private readonly ITestOutputHelper _out;

        public HeadlessRenderTests(ITestOutputHelper output) => _out = output;

        private static JsonNode? Call(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"];
        }

        private static JsonArray V(double x, double y, double z) => new JsonArray(x, y, z);

        /// <summary>The cameras the pictures are taken from (eye, target), each world's own.</summary>
        private static readonly Dictionary<string, (JsonArray Eye, JsonArray Target)> Cameras = new Dictionary<string, (JsonArray, JsonArray)>
        {
            ["cloth"] = (V(-1.4, -1.2, 1.5), V(-0.2, 0, 0.7)),
            ["lake"] = (V(-2.6, -2.2, 2.2), V(0, 0, 0.9)),
            ["su-bardagi"] = (V(-0.25, -0.25, 0.3), V(0.02, -0.015, 0.05)),
            ["esnek-govdeler"] = (V(-0.6, -0.48, 0.53), V(-0.06, 0, 0.05)),
            ["cad"] = (V(-0.045, -0.05, 0.075), V(-0.002, 0, 0.008)),
        };

        /// <summary>A world loaded (an example, or the CAD part's world) and run for <paramref name="seconds"/>.</summary>
        private static ApiSession Load(string name, double seconds)
        {
            var s = new ApiSession();
            var load = name == "cad" ? new JsonObject { ["world_json"] = CadWorld().ToJson(), ["seed"] = 3 } : new JsonObject { ["example"] = name, ["world"] = true, ["seed"] = 3 };
            Call(s, "world.load", load);
            if (seconds > 0) Call(s, "sim.step", new JsonObject { ["duration"] = seconds });
            return s;
        }

        private static (byte[] Data, int W, int H) Frame(ApiSession s, string name, string output = "rgb")
        {
            var (eye, target) = Cameras[name];
            var ask = new JsonObject { ["eye"] = eye.DeepClone(), ["target"] = target.DeepClone(), ["width"] = 160, ["height"] = 120, ["output"] = output };
            if (output == "rgb") ask["style"] = "flat";
            var r = Call(s, "render.frame", ask)!;
            var raw = Convert.FromBase64String((string)r["data"]!);
            return (raw, (int)r["width"]!, (int)r["height"]!);
        }

        /// <summary>The instance picture's id of an object (by name) and how many pixels show it.</summary>
        private static int PixelsOf(ApiSession s, string name, string objectName)
        {
            var (eye, target) = Cameras[name];
            var r = Call(s, "render.frame", new JsonObject { ["eye"] = eye.DeepClone(), ["target"] = target.DeepClone(), ["width"] = 160, ["height"] = 120, ["output"] = "instance" })!;
            var data = Convert.FromBase64String((string)r["data"]!);
            var ids = ((JsonArray)r["instances"]!).Select(x => x!.AsObject()).Where(x => (string)x["name"]! == objectName).Select(x => (int)x["id"]!).ToHashSet();
            int n = 0;
            for (int k = 0; k + 1 < data.Length; k += 2)
                if (ids.Contains(data[k] | (data[k + 1] << 8))) n++;
            return n;
        }

        /// <summary>
        /// A digest every platform gives for the same picture: the picture in 8 × 8 blocks, each block's mean colour in 16
        /// steps (a last-bit difference of a platform's sine moves no block from its step), hashed.
        /// </summary>
        private static string Digest((byte[] Data, int W, int H) f)
        {
            var sb = new StringBuilder();
            for (int by = 0; by < f.H; by += 8)
                for (int bx = 0; bx < f.W; bx += 8)
                {
                    long r = 0, g = 0, b = 0, n = 0;
                    for (int y = by; y < Math.Min(f.H, by + 8); y++)
                        for (int x = bx; x < Math.Min(f.W, bx + 8); x++)
                        {
                            int k = (y * f.W + x) * 3;
                            r += f.Data[k];
                            g += f.Data[k + 1];
                            b += f.Data[k + 2];
                            n++;
                        }

                    sb.Append((char)('a' + r / n / 16)).Append((char)('a' + g / n / 16)).Append((char)('a' + b / n / 16));
                }

            return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(sb.ToString()))).Substring(0, 16).ToLowerInvariant();
        }

        private static string Exact(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

        /// <summary>A part made with every kind of generated geometry: a boss joined, a pocket cut, a drilled M3 hole and a filleted edge.</summary>
        private static ModelDocument CadPart(out ModelObject block)
        {
            var doc = new ModelDocument();
            block = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            block.Primitive!.Set("x", 40);
            block.Primitive.Set("y", 30);
            block.Primitive.Set("z", 12);
            block.Transform.Position = new Vec3(0, 0, 6);
            var boss = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
            boss.Transform.Position = new Vec3(10, 0, 14);
            ModelFeatures.AddBoolean(doc, block, new[] { boss }, BooleanOp.Union);
            var pocket = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            pocket.Primitive!.Set("x", 12);
            pocket.Primitive.Set("y", 12);
            pocket.Primitive.Set("z", 8);
            pocket.Transform.Position = new Vec3(-10, 0, 12);
            ModelFeatures.AddBoolean(doc, block, new[] { pocket }, BooleanOp.Difference);
            ModelFeatures.AddHole(doc, block, new Vec3(-10, 8, 12), new Vec3(0, 0, -1), new DrillSpec { Size = "M3" });
            var m = block.LocalMesh();   // the block's own frame: its top face at z = 6
            var b = m.Bounds;
            var edge = m.Edges().Where(e =>
            {
                var p = m.Vertices[e.A];
                var q = m.Vertices[e.B];
                return Math.Abs(p.Y - b.Min.Y) < 1e-6 && Math.Abs(q.Y - b.Min.Y) < 1e-6 && Math.Abs(p.Z - 6) < 1e-6 && Math.Abs(q.Z - 6) < 1e-6;
            }).Select(e => (e.A, e.B)).ToArray();
            Assert.NotEmpty(edge);
            ModelFeatures.AddBevel(block, m, edge, 3, 6);   // a fillet: six segments round
            return doc;
        }

        private static WorldDocument CadWorld()
        {
            var doc = CadPart(out var block);
            var w = new WorldDocument { Title = "CAD" };
            var o = w.AddModel(ModelOps.ToMeshModel(doc, new[] { block }, "Parça"), "Parça", new WorldPose { Z = 0.0 });
            o.IsStatic = true;
            return w;
        }

        [Fact]
        public void EachIsDrawnAsTheAppDrawsIt()
        {
            // the cloth over the table, by its particles: it hangs down the table's sides
            using (var s = Load("cloth", 1.5))
            {
                int cloth = PixelsOf(s, "cloth", "Masa örtüsü"), flag = PixelsOf(s, "cloth", "Bayrak");
                _out.WriteLine($"cloth {cloth} px, flag {flag} px");
                Assert.True(cloth > 600, "the tablecloth is drawn: " + cloth);
                Assert.True(flag > 20, "the flag is drawn: " + flag);
            }

            // the lake's water over its floor, clear: the floor's checker shows through its colour
            using (var s = Load("lake", 0.5))
            {
                int water = PixelsOf(s, "lake", "Göl");
                _out.WriteLine($"lake {water} px");
                Assert.True(water > 8000, "the lake's water is drawn: " + water);
            }

            // the water in its glass, seen through the glass
            using (var s = Load("su-bardagi", 0.3))
            {
                var rgb = Frame(s, "su-bardagi");
                int bluer = 0;
                for (int k = 0; k < rgb.Data.Length; k += 3)
                    if (rgb.Data[k + 2] > rgb.Data[k] + 25) bluer++;
                _out.WriteLine($"glass: {bluer} bluish px");
                Assert.True(bluer > 80, "the water shows in the glass: " + bluer);
            }

            // the flexible bodies bent, and the generated part with its pocket and hole
            using (var s = Load("esnek-govdeler", 1.0)) Assert.True(Frame(s, "esnek-govdeler").Data.Length > 0);
            using (var s = Load("cad", 0))
            {
                int part = PixelsOf(s, "cad", "Parça");
                _out.WriteLine($"CAD part {part} px");
                Assert.True(part > 2500, "the part is drawn: " + part);
            }
        }

        /// <summary>
        /// The analysis' replay (analysis.frame, analysis.video) draws what the recording kept, as the app's playback does:
        /// the tablecloth fallen over the table at the end, not flat where it started.
        /// </summary>
        [Fact]
        public void AReplayDrawsTheRecordedCloth()
        {
            using var s = new ApiSession();
            Call(s, "world.load", new JsonObject { ["example"] = "cloth", ["world"] = true, ["seed"] = 3 });
            Call(s, "analysis.run", new JsonObject { ["seconds"] = 1.0, ["accuracy"] = "fast", ["rate"] = 50 });
            var (eye, target) = Cameras["cloth"];
            int Cloth(double t)
            {
                var r = Call(s, "analysis.frame", new JsonObject { ["time"] = t, ["eye"] = eye.DeepClone(), ["target"] = target.DeepClone(), ["width"] = 160, ["height"] = 120, ["output"] = "instance" })!;
                var data = Convert.FromBase64String((string)r["data"]!);
                var ids = ((JsonArray)r["instances"]!).Select(x => x!.AsObject()).Where(x => (string)x["name"]! == "Masa örtüsü").Select(x => (int)x["id"]!).ToHashSet();
                int n = 0;
                for (int k = 0; k + 1 < data.Length; k += 2)
                    if (ids.Contains(data[k] | (data[k + 1] << 8))) n++;
                return n;
            }

            int start = Cloth(0), end = Cloth(1.0);
            _out.WriteLine($"replayed tablecloth: {start} px at 0 s, {end} px at 1 s");
            Assert.True(start > 300 && end > 300, "the replay draws the cloth");
            Assert.NotEqual(start, end);   // the recorded particles, not the cloth where it started
        }

        [Fact]
        public void TheSameWorldSeedAndCameraGiveTheSamePicture()
        {
            foreach (var (name, seconds) in new[] { ("cloth", 0.6), ("lake", 0.6), ("su-bardagi", 0.3), ("esnek-govdeler", 0.6), ("cad", 0.0) })
            {
                string a, b;
                using (var s = Load(name, seconds)) a = Exact(Frame(s, name).Data);
                using (var s = Load(name, seconds)) b = Exact(Frame(s, name).Data);
                Assert.True(a == b, name + ": two runs drew two pictures");
            }
        }

        /// <summary>
        /// The pictures' digests at the start, kept: Windows and Linux draw them alike (the camera's maths is the same on
        /// both; a platform's last-bit sine moves no 8 × 8 block from its colour step).
        /// </summary>
        [Fact]
        public void ThePicturesDigestsAreKept()
        {
            var kept = new Dictionary<string, string>
            {
                ["cloth"] = "430249cc81f77a07",
                ["lake"] = "d5b768de6b838f71",
                ["su-bardagi"] = "ea57859c96a8b916",   // its battery holder and its servo have their models' shapes [govde-zarf]
                ["esnek-govdeler"] = "8ad23edd66a112b2",
                ["cad"] = "a82084b2fa061d38",
            };
            var got = new List<string>();
            foreach (var name in kept.Keys)
            {
                using var s = Load(name, 0);
                string d = Digest(Frame(s, name));
                _out.WriteLine($"[\"{name}\"] = \"{d}\",");
                if (d != kept[name]) got.Add(name + " " + d);
            }

            Assert.True(got.Count == 0, "digests changed:\n" + string.Join("\n", got));
        }

        [Fact]
        public void ClothFlexAndGeneratedGeometryAreTheSameBitForBit()
        {
            string ClothState()
            {
                using var s = Load("cloth", 0.4);
                var r = (WorldRunner)s.Runner!;
                var sb = new StringBuilder();
                foreach (var sheet in r.Physics!.Cloths)
                    foreach (var p in sheet.Positions) sb.Append(BitConverter.DoubleToInt64Bits(p.X)).Append(BitConverter.DoubleToInt64Bits(p.Y)).Append(BitConverter.DoubleToInt64Bits(p.Z));
                return Exact(Encoding.ASCII.GetBytes(sb.ToString()));
            }

            string FlexState()
            {
                using var s = Load("esnek-govdeler", 0.4);
                var r = (WorldRunner)s.Runner!;
                var sb = new StringBuilder();
                foreach (var o in r.World.Objects.Where(WorldPhysics.IsFlexible))
                    foreach (var (pos, turn, _) in r.Physics!.FlexPieces(o.Id) ?? new List<(Vec3, Quat, double)>())
                        sb.Append(BitConverter.DoubleToInt64Bits(pos.X)).Append(BitConverter.DoubleToInt64Bits(pos.Z)).Append(BitConverter.DoubleToInt64Bits(turn.W));
                Assert.True(sb.Length > 0, "flexible bodies' pieces");
                return Exact(Encoding.ASCII.GetBytes(sb.ToString()));
            }

            string Geometry()
            {
                CadPart(out var block);
                var m = block.LocalMesh();
                var sb = new StringBuilder();
                foreach (var v in m.Vertices) sb.Append(BitConverter.DoubleToInt64Bits(v.X)).Append(BitConverter.DoubleToInt64Bits(v.Y)).Append(BitConverter.DoubleToInt64Bits(v.Z));
                sb.Append('|').Append(m.Vertices.Count);
                return Exact(Encoding.ASCII.GetBytes(sb.ToString()));
            }

            Assert.Equal(ClothState(), ClothState());
            Assert.Equal(FlexState(), FlexState());
            Assert.Equal(Geometry(), Geometry());
        }
    }
}
