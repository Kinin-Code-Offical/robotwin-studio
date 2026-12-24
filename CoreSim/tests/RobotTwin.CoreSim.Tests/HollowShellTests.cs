using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ic-bosluk] [ag-birim] A part taken out as a mesh and brought back is the same part: its hollows hollow, its size its own.</summary>
    public class HollowShellTests
    {
        private readonly ITestOutputHelper _out;

        public HollowShellTests(ITestOutputHelper output) => _out = output;

        private static readonly double Ball = PrimitiveBuilder.Sphere(5, 48, 24).Volume();

        /// <summary>A 30 mm cube with a ball hollowed out of it, and in the hollow a loose 3 mm cube.</summary>
        private static PolyMesh Rattle()
        {
            var m = Csg.Difference(PrimitiveBuilder.Box(30, 30, 30), PrimitiveBuilder.Sphere(5, 48, 24).Translate(new Vec3(4, -3, 2)));
            m.Append(PrimitiveBuilder.Box(3, 3, 3).Translate(new Vec3(4, -3, 2)));
            return m;
        }

        public static IEnumerable<object[]> Spoilt() => new[] { "as it is", "every face turned", "every third face turned", "only the hollow turned round", "a triangle left out of the wall" }.Select(s => new object[] { s });

        [Theory]
        [MemberData(nameof(Spoilt))]
        public void AHollowStaysAHollow(string how)
        {
            double want = 27000 - Ball + 27;
            var m = PolyMesh.FromMeshModel(Rattle().Triangulate(), 1);
            Assert.Equal(want, m.Volume(), 3);
            var random = new Random(5);
            for (int f = m.Faces.Count - 1; f >= 0; f--)
            {
                bool hollow = m.Faces[f].All(v => Math.Abs((m.Vertices[v] - new Vec3(4, -3, 2)).Length - 5) < 1e-6);
                if (how == "every face turned" || how == "every third face turned" && random.Next(3) == 0 || how == "only the hollow turned round" && hollow) m.FlipFace(f);
                if (how == "a triangle left out of the wall" && f == 3) m.Faces.RemoveAt(f);
            }

            var report = MeshRepair.Repair(m, 1e-6);
            _out.WriteLine($"{how}: {m.Volume():F3} mm³ ({want:F3}); {report.Summary()}");
            Assert.True(m.IsClosed);
            // a ball turned round is a second body inside the first, as the file has it
            Assert.Equal(how == "only the hollow turned round" ? 27000 + Ball + 27 : want, m.Volume(), 3);
            Assert.Equal(0, MeshEdit.RecalculateNormals(m));
        }

        [Fact]
        public void AMeshBroughtBackThroughTheApiHasItsSizeAndItsHollow()
        {
            string dir = Directory.CreateTempSubdirectory("robotwin-hollow-").FullName;
            try
            {
                using var s = new ApiSession();
                JsonNode Call(string method, string p)
                {
                    var answer = JsonNode.Parse(s.Handle($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\",\"params\":{p.Replace('\'', '"')}}}")!)!;
                    Assert.True(answer["error"] == null, method + ": " + answer["error"]?.ToJsonString());
                    return answer["result"]!;
                }

                foreach (string ext in new[] { "stl", "obj", "ply" })
                {
                    Call("model.new", "{}");
                    var model = Call("model.edit", "{'ops':[{'op':'add_shape','kind':'box','name':'box','params':{'x':40,'y':20,'z':20}},{'op':'add_shape','kind':'sphere','name':'ball','at':[0,0,5],'params':{'d':10}},{'op':'boolean','target':'box','tools':['ball'],'mode':'difference'}]}");
                    double own = model["objects"]![0]!["volume_mm3"]!.GetValue<double>();
                    Assert.Equal(16000 - Ball, own, 1);
                    string path = Path.Combine(dir, "part." + ext).Replace('\\', '/');
                    Call("model.export", $"{{'path':'{path}'}}");
                    var back = Call("model.import", $"{{'path':'{path}'}}");
                    _out.WriteLine($"{ext}: {back.ToJsonString()}");
                    Assert.Equal(new[] { 40.0, 20, 20 }, back["size"]!.AsArray().Select(v => Math.Round(v!.GetValue<double>(), 3)));
                    Assert.Equal(own, back["volume_mm3"]!.GetValue<double>(), 1);
                    Assert.Equal(40000, Call("model.import", $"{{'path':'{path}','units':'m'}}")["size"]![0]!.GetValue<double>(), 1);   // a unit given goes before the file's
                }
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
