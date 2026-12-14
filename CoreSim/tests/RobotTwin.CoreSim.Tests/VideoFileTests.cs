using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [video-cikti] Films without a screen. The encoder's streams were decoded by an independent decoder (ffmpeg 7.1): 326 pictures
    /// of 40 random films (noise, cuts, fast motion, every quality, odd numbers of blocks) came out as the encoder says a decoder has
    /// them, to the bit, colours included. The films here are three of those kinds, and their bytes are what that decoder was shown.
    /// </summary>
    public class VideoFileTests
    {
        private readonly ITestOutputHelper _out;

        public VideoFileTests(ITestOutputHelper output) => _out = output;

        /// <summary>A ball over a shaded, grainy ground; then noise; then waves carried along.</summary>
        private static byte[] Picture(string kind, int w, int h, int k)
        {
            var rgb = new byte[w * h * 3];
            uint dice = (uint)(k * 7919 + 1);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            for (int c = 0; c < 3; c++)
            {
                int v;
                if (kind == "noise")
                {
                    dice ^= dice << 13;
                    dice ^= dice >> 17;
                    dice ^= dice << 5;
                    v = (int)(dice >> 24);
                }
                else if (kind == "waves") v = 2 * Math.Abs((x + 5 * k + 11 * c) % 128 - 64) + 2 * Math.Abs((y + 3 * k) % 126 - 63) - 1;
                else
                {
                    int dx = x - 20 - 4 * k, dy = y - h / 2;
                    v = dx * dx + dy * dy < 225 ? c == 0 ? 220 : 40 + (x * 7 + y * 3) % 60 : (c == 0 ? x * 120 / w : c == 1 ? y * 120 / h : 120) + (x * 31 + y * 17) % 9;
                }

                rgb[(y * w + x) * 3 + c] = (byte)Math.Max(0, Math.Min(255, v));
            }

            return rgb;
        }

        [Theory]
        [InlineData("ball", 162, 98, 70, 24)]
        [InlineData("noise", 50, 34, 95, 5)]
        [InlineData("waves", 130, 66, 30, 12)]
        public void AFilmsBytesAreTheOnesADecoderTook(string kind, int w, int h, int quality, int pictures)
        {
            var encoder = new H264Encoder(w, h, quality, 10);
            using var all = new MemoryStream();
            using var decoded = new MemoryStream();
            void Unit(byte[] u)
            {
                all.Write(new byte[] { 0, 0, 0, 1 }, 0, 4);
                all.Write(u, 0, u.Length);
            }

            Unit(encoder.SequenceParameters());
            Unit(encoder.PictureParameters());
            double error = 0;
            int keys = 0;
            for (int k = 0; k < pictures; k++)
            {
                var rgb = Picture(kind, w, h, k);
                Unit(encoder.Encode(rgb, out bool key));
                if (key) keys++;
                var have = encoder.Decoded();
                decoded.Write(have, 0, have.Length);
                for (int i = 0; i < w * h; i++) error += Math.Pow(have[i] - (16 + (11966 * rgb[3 * i] + 40254 * rgb[3 * i + 1] + 4064 * rgb[3 * i + 2]) / 65536.0), 2);
            }

            double psnr = 10 * Math.Log10(255.0 * 255 / (error / (w * h * pictures)));
            string hash = Convert.ToHexString(SHA256.HashData(all.ToArray())).Substring(0, 16);
            _out.WriteLine($"{kind} {w}x{h} at {quality}: {all.Length} bytes of {w * h * 3 * pictures}, {psnr:F1} dB, {hash}");
            if (Environment.GetEnvironmentVariable("VIDDIR") is { } dir)   // (to be shown to a decoder again)
            {
                File.WriteAllBytes(Path.Combine(dir, kind + ".h264"), all.ToArray());
                File.WriteAllBytes(Path.Combine(dir, kind + ".yuv"), decoded.ToArray());
            }

            Assert.Equal((pictures + 9) / 10, keys);
            Assert.True(psnr > (quality >= 70 ? 38 : 30), $"{psnr:F1} dB");
            Assert.Equal(Shown[kind], hash);
        }

        private static readonly Dictionary<string, string> Shown = new Dictionary<string, string> { ["ball"] = "A0936E63B4CC2FD4", ["noise"] = "87B1F2BF00E9E149", ["waves"] = "FCE5D6D36718139F" };

        private static int Int(byte[] b, int at) => b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];

        private static int Find(byte[] b, string box)
        {
            var name = Encoding.ASCII.GetBytes(box);
            for (int i = 4; i + 4 <= b.Length; i++)
                if (b[i] == name[0] && b[i + 1] == name[1] && b[i + 2] == name[2] && b[i + 3] == name[3]) return i - 4;
            return -1;
        }

        /// <summary>The file's boxes fill it, its index is before its pictures, and says where and how long each one is.</summary>
        [Fact]
        public void TheFilesIndexSaysWhereItsPicturesAre()
        {
            using var ms = new MemoryStream();
            using (var film = new Mp4File(ms, 64, 48, 24, 60))
                for (int k = 0; k < 50; k++) film.Add(Picture("ball", 64, 48, k));
            var b = ms.ToArray();
            var boxes = new List<string>();
            for (int at = 0; at < b.Length; at += Int(b, at))
            {
                Assert.True(Int(b, at) >= 8);
                boxes.Add(Encoding.ASCII.GetString(b, at + 4, 4));
            }

            Assert.Equal(new[] { "ftyp", "moov", "mdat" }, boxes);
            int stsz = Find(b, "stsz"), n = Int(b, stsz + 16), data = Find(b, "mdat") + 8;
            Assert.Equal(50, n);
            Assert.Equal(data, Int(b, Find(b, "stco") + 16));
            int place = data;
            for (int k = 0; k < n; k++)
            {
                int size = Int(b, stsz + 20 + 4 * k);
                Assert.Equal(size - 4, Int(b, place));   // each picture is one unit after its length
                Assert.Equal(k % 48 == 0 ? 0x65 : 0x61, b[place + 4]);
                place += size;
            }

            Assert.Equal(b.Length, place);
            Assert.Equal(24000, Int(b, Find(b, "mdhd") + 20));
            Assert.Equal(50 * 1000, Int(b, Find(b, "mdhd") + 24));
        }

        private static JsonObject Request(ApiSession s, string method, JsonObject p) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, JsonObject p)
        {
            var r = Request(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>The live run filmed into a file as it steps, kept pictures made one, and an analysis' replay; what cannot be is said.</summary>
        [Fact]
        public void ARunAndAReplayAreFilmed()
        {
            string dir = Directory.CreateTempSubdirectory("rw-film").FullName;
            try
            {
                using var s = new ApiSession();
                Ok(s, "world.load", new JsonObject { ["example"] = "sarkac", ["world"] = true });
                string live = Path.Combine(dir, "a", "live.mp4"), kept = Path.Combine(dir, "kept.mp4"), replay = Path.Combine(dir, "replay.mp4");
                Assert.Equal("invalid_param", (string)Request(s, "render.record", new JsonObject { ["path"] = live, ["width"] = 63 })["error"]!["data"]!["reason"]!);
                Ok(s, "render.record", new JsonObject { ["path"] = live, ["width"] = 64, ["height"] = 48, ["fps"] = 60, ["style"] = "real" });
                Ok(s, "sim.step", new JsonObject { ["duration"] = 0.5 });
                var stopped = Ok(s, "render.record_stop", new JsonObject());
                Assert.InRange((int)stopped["frames"]!, 30, 31);
                Assert.Equal(new FileInfo(live).Length, (long)stopped["bytes"]!);
                Ok(s, "render.record", new JsonObject { ["width"] = 64, ["height"] = 48, ["fps"] = 30 });
                Ok(s, "sim.step", new JsonObject { ["duration"] = 0.2 });
                Ok(s, "render.record_stop", new JsonObject { ["path"] = kept, ["quality"] = 90 });
                Ok(s, "analysis.run", new JsonObject());
                var film = Ok(s, "analysis.video", new JsonObject { ["path"] = replay, ["from"] = 0, ["to"] = 0.5, ["width"] = 64, ["height"] = 48, ["fps"] = 24, ["speed"] = 0.5, ["style"] = "real" });
                Assert.InRange((int)film["frames"]!, 24, 25);   // half a second, twice as slow, at 24 a second
                foreach (string f in new[] { live, kept, replay })
                {
                    var b = File.ReadAllBytes(f);
                    Assert.Equal("ftyp", Encoding.ASCII.GetString(b, 4, 4));
                    _out.WriteLine($"{Path.GetFileName(f)}: {b.Length} bytes, {Int(b, Find(b, "stsz") + 16)} pictures");
                }

                Assert.Equal((int)stopped["frames"]!, Int(File.ReadAllBytes(live), Find(File.ReadAllBytes(live), "stsz") + 16));
                Assert.Equal("invalid_param", (string)Request(s, "analysis.video", new JsonObject { ["path"] = replay, ["height"] = 47 })["error"]!["data"]!["reason"]!);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
