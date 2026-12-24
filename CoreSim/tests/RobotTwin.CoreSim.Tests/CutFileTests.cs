using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Aero;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yarim-dosya] A download that stopped or a disk that filled leaves the front of a file. Every kind that says how much there should
    /// be is cut at a hundred places: what is left is refused or told, never taken for the whole. An OBJ file says nothing of the kind.
    /// </summary>
    public sealed class CutFileTests
    {
        private readonly ITestOutputHelper _out;

        public CutFileTests(ITestOutputHelper output) => _out = output;

        private static byte[] Saved(Action<MeshModel, Stream> save)
        {
            var s = new MemoryStream();
            save(MeshModel.CreateSphere(0.01, 16, 8), s);
            return s.ToArray();
        }

        private static string Drill()
        {
            var t = new StringBuilder("M48\nMETRIC,TZ\nT1C0.800\nT2C1.000\n%\nT1\n");
            for (int i = 0; i < 30; i++) t.Append(i == 15 ? "T2\n" : string.Empty).Append($"X{i}.0Y{i % 7}.5\n");
            return t.Append("M30\n").ToString();
        }

        private static int Triangles(byte[] b, MeshFileFormat f) => MeshModel.Load(new MemoryStream(b), f).TriangleCount;

        public static IEnumerable<object[]> Kinds() => new[] { "stl", "stl-text", "stl-solid", "stl-pipe", "ply", "ply-text", "hex", "eng", "drill" }.Select(k => new object[] { k });

        private static (byte[] Whole, Func<byte[], (int Count, bool Told)> Read) Kind(string kind)
        {
            switch (kind)
            {
                case "stl": return (Saved((m, s) => m.SaveStl(s)), b => (Triangles(b, MeshFileFormat.Stl), false));
                case "stl-text": return (Saved((m, s) => m.SaveStl(s, new MeshSaveOptions { Binary = false })), b => (Triangles(b, MeshFileFormat.Stl), false));
                case "stl-solid":   // a binary file that begins as a text one does
                {
                    var b0 = Saved((m, s) => m.SaveStl(s));
                    Encoding.ASCII.GetBytes("solid part").CopyTo(b0, 0);
                    return (b0, b => (Triangles(b, MeshFileFormat.Stl), false));
                }
                case "stl-pipe": return (Saved((m, s) => m.SaveStl(s)), b => (MeshModel.Load(new Pipe(b), MeshFileFormat.Stl).TriangleCount, false));
                case "ply": return (Saved((m, s) => m.SavePly(s)), b => (Triangles(b, MeshFileFormat.Ply), false));
                case "ply-text": return (Saved((m, s) => m.SavePly(s, new MeshSaveOptions { Binary = false })), b => (Triangles(b, MeshFileFormat.Ply), false));
                case "hex": return (File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "arduino-compat.hex")), b => (IntelHex.Parse(Encoding.ASCII.GetString(b)).Sum(x => x.Data.Length), false));
                case "eng": return (Encoding.ASCII.GetBytes(MotorLibrary.EstesD12), b => ((int)(1e6 * ThrustCurve.Parse(Encoding.ASCII.GetString(b)).TotalImpulse), false));
                default: return (Encoding.ASCII.GetBytes(Drill()), b => GerberReader.ParseExcellon(Encoding.ASCII.GetString(b)) is var r ? (r.Holes.Count, r.Warnings.Contains("dosya M30 ile bitmiyor")) : default);
            }
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public void WhatIsLeftOfAFileIsNotTheFile(string kind)
        {
            var (whole, read) = Kind(kind);
            var (count, told) = read(whole);
            Assert.True(count > 0);
            Assert.False(told);
            int refused = 0;
            // the mark at the end may lose its line break, and nothing else
            int last = whole.Length;
            while (whole[last - 1] is (byte)'\n' or (byte)'\r' && kind is not ("stl" or "stl-solid" or "stl-pipe" or "ply")) last--;
            Assert.Equal(count, read(whole.Take(last).ToArray()).Count);
            for (int k = 1; k <= 100; k++)
            {
                int n = kind.StartsWith("stl", StringComparison.Ordinal) && kind != "stl-text" && k % 2 == 0
                    ? 84 + 50 * ((whole.Length - 84) / 50 * k / 101)   // between two triangles
                    : Math.Min((int)((long)whole.Length * k / 101), last - 4);
                if (k % 2 == 0 && kind is "stl-text" or "hex" or "eng" or "drill") n = Math.Max(1, Array.LastIndexOf(whole, (byte)'\n', n - 1) + 1);   // between two lines
                try
                {
                    var got = read(whole.Take(n).ToArray());
                    Assert.True(got.Told, $"{kind} cut at {n} of {whole.Length} bytes was taken: {got.Count} of {count}");
                }
                catch (Exception ex) when (ex is FormatException || ex is InvalidDataException)
                {
                    refused++;
                    if (k % 25 == 0) _out.WriteLine($"{n}: {ex.Message}");
                }
            }

            _out.WriteLine($"{kind}: {refused} refused, {100 - refused} told");
        }

        /// <summary>Damage inside a line is a refusal or a remark with the line, not a failure of the reader.</summary>
        [Fact]
        public void ALineThatIsNotUnderstoodIsNamed()
        {
            foreach (string hex in new[] { ":\n", ":0\n", ":0000000\n", ":0200000G1F\n", ":0000000200\n", ":02000000FFFF0\n" })
                Assert.StartsWith("HEX satır 1:", Assert.Throws<InvalidDataException>(() => IntelHex.Parse(hex)).Message, StringComparison.Ordinal);
            var (holes, warnings) = GerberReader.ParseExcellon("M48\nMETRIC,TZ\nT1C0.8.0\nT2C0.8\nT99999999999C1\n%\nT2\nX1.0Y\nX\nX1.2.3Y4\nX2.0Y3.0\nM30\n");
            Assert.Equal((0.8, 2.0, 3.0), Assert.Single(holes));
            Assert.Equal(new[] { "T1C0.8.0", "T99999999999C1", "X1.0Y", "X", "X1.2.3Y4" }.Select(l => "anlaşılmayan satır: " + l), warnings);
            foreach (string head in new[] { "element", "element vertex", "element vertex many", "element vertex 3\nproperty", "element vertex 3\nproperty float", "element vertex 3\nproperty list uchar int" })
                Assert.StartsWith("PLY: başlık satırı anlaşılmadı", Assert.Throws<FormatException>(() => Triangles(Encoding.ASCII.GetBytes("ply\nformat ascii 1.0\n" + head + "\nend_header\n"), MeshFileFormat.Ply)).Message, StringComparison.Ordinal);
        }

        /// <summary>[bozuk-kayit] The published check value of the sum, and the same for every length and place to begin.</summary>
        [Fact]
        public void TheChecksumIsTheOneZipsKeep()
        {
            Assert.Equal(0xCBF43926u, Crc32.Of(Encoding.ASCII.GetBytes("123456789")));
            var b = new byte[70];
            new Random(3).NextBytes(b);
            for (int n = 0; n < b.Length; n++)
            {
                uint one = 0xFFFFFFFFu;
                for (int i = 0; i < n; i++) one = Crc32.Continue(one, b.AsSpan(i, 1));
                Assert.Equal(~one, Crc32.Of(b.AsSpan(0, n)));
            }
        }

        /// <summary>[bozuk-kayit] A wrong bit on the disk: the world, the project or the saved analysis opens as it was saved, or not at all.</summary>
        [Fact]
        public void AWrongBitDoesNotOpenAsAnotherWorld()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-bit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using var s = new ApiSession();
                JsonNode Ask(string method, string p) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}")!)!;
                string At(string name) => JsonValue.Create(Path.Combine(dir, name))!.ToJsonString();
                Assert.Null(Ask("world.load", "{\"example\":\"shell-box\"}")["error"]);
                Assert.Null(Ask("world.save", "{\"path\":" + At("a.rwworld") + "}")["error"]);
                Assert.Null(Ask("analysis.run", "{\"seconds\":0.05}")["error"]);
                Assert.Null(Ask("analysis.save", "{\"path\":" + At("a.rwanalysis") + "}")["error"]);
                var package = new ProjectPackage();
                package.Schematic.Title = "Bits";
                package.Save(Path.Combine(dir, "a.rwproj"));
                var kinds = new (string Name, int Trials, Func<byte[], string> Open)[]
                {
                    ("a.rwworld", 1500, b => WorldDocument.FromBytes(b).ToJson()),
                    ("a.rwproj", 1500, b => ProjectPackage.FromBytes(b).Schematic.ToJson()),
                    ("a.rwanalysis", 120, b =>
                    {
                        File.WriteAllBytes(Path.Combine(dir, "b.rwanalysis"), b);
                        var r = Ask("analysis.open", "{\"path\":" + At("b.rwanalysis") + "}");
                        if (r["error"] is not { } e) return r["result"]!.ToJsonString().Replace("b.rwanalysis", "a.rwanalysis");
                        Assert.True((int)e["code"]! != ApiException.InternalError, e.ToJsonString());
                        throw new InvalidDataException((string)e["message"]!);
                    }),
                };
                var rnd = new Random(11);
                foreach (var (name, trials, open) in kinds)
                {
                    var whole = File.ReadAllBytes(Path.Combine(dir, name));
                    string asSaved = open(whole);
                    int same = 0;
                    for (int k = 0; k < trials; k++)
                    {
                        var d = (byte[])whole.Clone();
                        int at = rnd.Next(d.Length - 4);
                        if (k % 2 == 0) d[at] ^= (byte)(1 << rnd.Next(8));
                        else for (int i = 0; i < 4; i++) d[at + i] = (byte)rnd.Next(256);
                        try
                        {
                            Assert.Equal(asSaved, open(d));
                            same++;
                        }
                        catch (Exception ex) when (ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is NotSupportedException)
                        {
                        }
                    }

                    _out.WriteLine($"{name}: {whole.Length} bytes, {trials - same} of {trials} refused, {same} as saved");
                }
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>A stream that cannot say its length, as one from a network or a zip.</summary>
        private sealed class Pipe : MemoryStream
        {
            public Pipe(byte[] b) : base(b) { }
            public override bool CanSeek => false;
            public override long Length => throw new NotSupportedException();
        }
    }
}
