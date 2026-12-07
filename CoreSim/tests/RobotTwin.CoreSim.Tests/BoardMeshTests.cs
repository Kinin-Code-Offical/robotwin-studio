using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [belge-goruntu-kalan] A board in 3D: as large as its outline and as thick as its stack-up, each part's body where it
    /// is placed and as tall as its footprint says, clear of its pins; seen from above, the mask, a track under it, the
    /// pads' gold, a hole and a body each where the layout puts them; doc.render's pcb3d is that picture.
    /// </summary>
    public sealed class BoardMeshTests
    {
        private readonly ITestOutputHelper _out;

        public BoardMeshTests(ITestOutputHelper output) => _out = output;

        private static (int R, int G, int B) Rgb(uint c) => ((int)(c >> 16 & 0xFF), (int)(c >> 8 & 0xFF), (int)(c & 0xFF));

        [Fact]
        public void ABoardIsItsLayoutInThreeDimensions()
        {
            var board = new BoardDocument { Width = 50, Height = 30 };
            var u1 = new BoardComponent { RefDes = "U1", FootprintId = "DIP-8", X = 15, Y = 15 };
            var r1 = new BoardComponent { RefDes = "R1", FootprintId = "R0805", X = 38, Y = 10, Rotation = 90 };
            board.Components.Add(u1);
            board.Components.Add(r1);
            board.Tracks.Add(new Track { Layer = CopperLayer.Top, X1 = 5, Y1 = 25, X2 = 45, Y2 = 25, Width = 1 });
            board.MountingHoles.Add(new MountingHole { X = 45, Y = 5, Drill = 3.2 });
            var m = BoardMesh.Build(board);
            var b = m.Mesh.Bounds;
            var dip = FootprintLibrary.Get("DIP-8")!;
            double t = m.Thickness;
            _out.WriteLine($"{m.Mesh.TriangleCount} triangles; x {b.Min.X * 1e3:F3} … {b.Max.X * 1e3:F3} mm, y {b.Min.Y * 1e3:F3} … {b.Max.Y * 1e3:F3}, z {b.Min.Z * 1e3:F3} … {b.Max.Z * 1e3:F3}");
            Assert.Equal(-0.025, b.Min.X, 9);
            Assert.Equal(0.025, b.Max.X, 9);
            Assert.Equal(-0.015, b.Min.Y, 9);
            Assert.Equal(0.015, b.Max.Y, 9);
            Assert.Equal(1.6e-3, t, 12);
            Assert.InRange(b.Max.Z - (t + dip.Height * 1e-3), 0, 2e-4);   // the DIP's top, just over the copper
            Assert.Equal(m.Mesh.TriangleCount, m.Colours.Count);

            // the DIP's body amid its pins and clear of both rows of them
            var body = m.Bodies.Single(x => x.RefDes == "U1");
            var mid = (body.Min + body.Max) / 2;
            var pins = dip.Pads.Select(p => u1.ToBoard(p.X, p.Y)).ToList();
            var at = m.At(pins.Average(p => p.X), pins.Average(p => p.Y));
            Assert.Equal(at.X, mid.X, 6);
            Assert.Equal(at.Y, mid.Y, 6);
            foreach (var pad in dip.Pads)
            {
                var p = u1.ToBoard(pad.X, pad.Y);
                var q = m.At(p.X, p.Y);
                Assert.False(q.X > body.Min.X && q.X < body.Max.X && q.Y > body.Min.Y && q.Y < body.Max.Y, "a pin under the body");
            }

            // seen from above
            var pic = MeshPicture.Render(m.Mesh, m.Colours, new Vec3(0, 0, -1), Vec3.UnitY, 1000, 600);
            uint Look(double x, double y, double z)
            {
                var a = m.At(x, y);
                var (px, py) = pic.PixelOf(new Vec3(a.X, a.Y, z));
                return pic.At((int)px, (int)py);
            }

            var pin = u1.ToBoard(dip.Pads[0].X, dip.Pads[0].Y);
            var mask = Rgb(Look(28, 18, t));
            var track = Rgb(Look(25, 25, t));
            var gold = Rgb(Look(pin.X, pin.Y + dip.Pads[0].Height * 0.4, t));
            var hole = Rgb(Look(45, 5, t));
            var top = Rgb(Look(pins.Average(p => p.X), pins.Average(p => p.Y), t));
            _out.WriteLine($"mask {mask}, track {track}, pad {gold}, hole {hole}, body {top}");
            Assert.True(mask.G > mask.R + 40 && mask.G > mask.B + 20, "the mask green");
            Assert.True(track.G > mask.G && track.G > track.R + 40, "a track a lighter green under the mask");
            Assert.True(gold.R > 150 && gold.G > 120 && gold.B < 110 && gold.R > gold.B + 80, "the pad's gold");
            Assert.True(hole.R < 40 && hole.G < 40 && hole.B < 40, "the hole dark");
            Assert.True(top.R < 70 && top.G < 70 && top.B < 70, "the body black");
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheDraftsBoardIsAPictureIn3D()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"LED karti\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\"}},"
                + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\",\"net\":\"VBAT\"},"
                + "{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"LED\"},{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}");
            Ok(s, "pcb.layout");
            var r = Ok(s, "doc.render", "{\"kind\":\"pcb3d\",\"width\":320,\"height\":200}");
            var png = Convert.FromBase64String((string)r["data"]!);
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png.Take(4).ToArray());
            Assert.Equal("iso", (string)r["view"]!);
            Assert.True((int)r["bodies"]! >= 2);
            var again = Ok(s, "doc.render", "{\"kind\":\"pcb3d\",\"width\":320,\"height\":200}");
            Assert.Equal((string)r["digest"]!, (string)again["digest"]!);   // the same picture every time
            var e = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"doc.render\",\"params\":{\"kind\":\"pcb3d\",\"format\":\"svg\"}}")!)!;
            Assert.Equal("unsupported", (string)e["error"]!["data"]!["reason"]!);
        }
    }
}
