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
    /// [video-cikti] WebM films of VP8. The encoder's films were decoded by an independent decoder (ffmpeg 9.1's VP8): 1872 pictures
    /// of 80 random films (noise, waves, a moving ball; 2 to 200 pixels a side, odd and even; every quality; up to 60 pictures, the
    /// ones coded from the last as well as the key ones) came out as the encoder says a decoder has them, to the bit. The films here
    /// are three of them: their frames (the blocks' bytes) and pictures are what that decoder was shown and gave.
    /// </summary>
    public class WebmFileTests
    {
        private readonly ITestOutputHelper _out;

        public WebmFileTests(ITestOutputHelper output) => _out = output;

        /// <summary>Noise; waves carried along; a ball over a shaded, grainy ground.</summary>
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

        private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

        [Theory]
        [InlineData("noise", 162, 98, 70, 24, "c75694b13aef67d77138e5c4fbec93b3287abda9347119233f895992869a0f4a", "6b66bd8a731775a4e75ca31b8c3cfc516e14b5951b92e6cee43b9be85561332c")]
        [InlineData("waves", 50, 34, 95, 5, "d65fd4ddcff0454637ca4211f7ace28e4ac30bc1f77b237cbd754e11c2241923", "596039ce7bf6030ea443157efd88f60e7ca7a5fa9e9e5ef730f31515b52fdc2a")]
        [InlineData("ball", 130, 66, 30, 12, "671226e8bf85d04b65f2d8ba53c3d021572aef6df274ad8c6cb7655de9ec3082", "15d7a529ef1c476703dc785db7ceb322f8ed0fbcd7159df226d2bacb2f4d8089")]
        public void AFilmsBytesAreTheOnesADecoderTook(string kind, int w, int h, int quality, int pictures, string bytes, string decoded)
        {
            using var file = new MemoryStream();
            using var seen = new MemoryStream();
            double error = 0;
            using (var film = new WebmFile(file, w, h, 10, quality))
            {
                for (int k = 0; k < pictures; k++)
                {
                    var rgb = Picture(kind, w, h, k);
                    film.Add(rgb);
                    var have = film.Encoder.Decoded();
                    seen.Write(have, 0, have.Length);
                    for (int i = 0; i < w * h; i++) error += Math.Pow(have[i] - (16 + (16843 * rgb[3 * i] + 33030 * rgb[3 * i + 1] + 6423 * rgb[3 * i + 2]) / 65536.0), 2);
                }
            }

            double psnr = 10 * Math.Log10(255.0 * 255 / (error / (w * h * pictures)));
            _out.WriteLine($"{kind} {w}x{h} at {quality}: {file.Length} bytes of {w * h * 3 * pictures}, {psnr:F1} dB");
            if (Environment.GetEnvironmentVariable("VIDDIR") is { } dir)   // (to be shown to a decoder again)
            {
                File.WriteAllBytes(Path.Combine(dir, kind + ".webm"), file.ToArray());
                File.WriteAllBytes(Path.Combine(dir, kind + ".yuv"), seen.ToArray());
            }

            if (kind != "noise") Assert.True(psnr > (quality >= 70 ? 38 : 26), $"{psnr:F1} dB");
            _out.WriteLine($"frames {Hash(Frames(file.ToArray()))}");
            Assert.Equal(bytes, Hash(Frames(file.ToArray())));
            Assert.Equal(decoded, Hash(seen.ToArray()));
        }

        /// <summary>The VP8 frames a film's blocks carry, one after the other: what a decoder is given of it.</summary>
        private static byte[] Frames(byte[] b)
        {
            var all = new MemoryStream();
            var head = Element(b, 0);
            var segment = Element(b, head.Body + (int)head.Size);
            for (int at = segment.Body; at < b.Length;)
            {
                var e = Element(b, at);
                if (e.Id == 0x1F43B675)
                    for (int i = e.Body; i < e.Body + e.Size;)
                    {
                        var f = Element(b, i);
                        if (f.Id == 0xA3) all.Write(b, f.Body + 4, (int)f.Size - 4);
                        i = f.Body + (int)f.Size;
                    }

                at = e.Body + (int)e.Size;
            }

            return all.ToArray();
        }

        /// <summary>One EBML element: its ID, where its body starts and how long it is (−1: to the end).</summary>
        private static (uint Id, int Body, long Size) Element(byte[] b, int at)
        {
            int n = 1;
            while ((b[at] & (0x80 >> (n - 1))) == 0) n++;
            uint id = 0;
            for (int i = 0; i < n; i++) id = id << 8 | b[at + i];
            at += n;
            int m = 1;
            while ((b[at] & (0x80 >> (m - 1))) == 0) m++;
            long size = b[at] & (0xFF >> m);
            bool unknown = size == (0xFF >> m);
            for (int i = 1; i < m; i++)
            {
                size = size << 8 | b[at + i];
                unknown &= b[at + i] == 0xFF;
            }

            return (id, at + m, unknown ? -1 : size);
        }

        /// <summary>
        /// The file is an EBML header naming webm, then one segment that fills the rest: a SeekHead saying where its parts are, its
        /// info (milliseconds, the film's length), one VP8 track of the film's size and rate, clusters of a second each (and one at
        /// every key picture) whose blocks are the pictures, a key picture every two seconds, and the cues of the key pictures.
        /// </summary>
        [Fact]
        public void TheFileIsOneSegmentOfAVp8TrackAndClustersOfASecond()
        {
            using var ms = new MemoryStream();
            using (var film = new WebmFile(ms, 63, 47, 24, 60))
                for (int k = 0; k < 50; k++) film.Add(Picture("ball", 63, 47, k));
            var b = ms.ToArray();
            var head = Element(b, 0);
            Assert.Equal(0x1A45DFA3u, head.Id);
            Assert.Contains("webm", Encoding.ASCII.GetString(b, head.Body, (int)head.Size));
            var segment = Element(b, head.Body + (int)head.Size);
            Assert.Equal(0x18538067u, segment.Id);
            Assert.Equal(b.Length, segment.Body + segment.Size);
            var seen = new List<uint>();
            int clusters = 0, blocks = 0;
            double duration = 0;
            long lastMs = -1;
            for (int at = segment.Body; at < b.Length;)
            {
                var e = Element(b, at);
                seen.Add(e.Id);
                if (e.Id == 0x1549A966)
                    for (int i = e.Body; i < e.Body + e.Size;)
                    {
                        var f = Element(b, i);
                        if (f.Id == 0x4489) duration = BitConverter.ToDouble(b.Skip(f.Body).Take(8).Reverse().ToArray(), 0);
                        i = f.Body + (int)f.Size;
                    }

                if (e.Id == 0x1654AE6B) Assert.Contains("V_VP8", Encoding.ASCII.GetString(b, e.Body, (int)e.Size));
                if (e.Id == 0x1F43B675)
                {
                    clusters++;
                    long start = 0;
                    for (int i = e.Body; i < e.Body + e.Size;)
                    {
                        var f = Element(b, i);
                        if (f.Id == 0xE7)
                            for (int j = 0; j < f.Size; j++) start = start << 8 | b[f.Body + j];
                        if (f.Id == 0xA3)
                        {
                            blocks++;
                            Assert.Equal(0x81, b[f.Body]);
                            bool key = blocks % 48 == 1;   // two seconds at 24 a second
                            Assert.Equal(key ? 0x80 : 0x00, b[f.Body + 3]);
                            Assert.Equal(key ? 0 : 1, b[f.Body + 4] & 1);   // the frame's own mark
                            long ms2 = start + (short)(b[f.Body + 1] << 8 | b[f.Body + 2]);
                            Assert.True(ms2 > lastMs);
                            lastMs = ms2;
                            if (key) Assert.Equal(0x9d, b[f.Body + 4 + 3]);   // a VP8 key frame's start code
                        }

                        i = f.Body + (int)f.Size;
                    }
                }

                at = e.Body + (int)e.Size;
            }

            _out.WriteLine($"{b.Length} bytes: {clusters} clusters, {blocks} pictures, {duration} ms");
            Assert.Equal(new uint[] { 0x114D9B74, 0xEC, 0x1549A966, 0x1654AE6B }, seen.Take(4));   // the SeekHead in its room, what is left of it
            Assert.Equal(0x1C53BB6Bu, seen.Last());
            // the SeekHead says where the info, the tracks and the cues are; each cue is a cluster that begins with a key picture
            var place = new Dictionary<uint, long>();
            var seekHead = Element(b, segment.Body);
            for (int i = seekHead.Body; i < seekHead.Body + seekHead.Size;)
            {
                var entry = Element(b, i);
                uint id = 0;
                long position = 0;
                for (int j = entry.Body; j < entry.Body + entry.Size;)
                {
                    var f = Element(b, j);
                    if (f.Id == 0x53AB) for (int k = 0; k < f.Size; k++) id = id << 8 | b[f.Body + k];
                    if (f.Id == 0x53AC) for (int k = 0; k < f.Size; k++) position = position << 8 | b[f.Body + k];
                    j = f.Body + (int)f.Size;
                }

                place[id] = position;
                i = entry.Body + (int)entry.Size;
            }

            foreach (var id in new uint[] { 0x1549A966, 0x1654AE6B, 0x1C53BB6B }) Assert.Equal(id, Element(b, segment.Body + (int)place[id]).Id);
            var cues = Element(b, segment.Body + (int)place[0x1C53BB6B]);
            var keys = new List<long>();
            for (int i = cues.Body; i < cues.Body + cues.Size;)
            {
                var point = Element(b, i);
                long time = -1, cluster = -1;
                for (int j = point.Body; j < point.Body + point.Size;)
                {
                    var f = Element(b, j);
                    if (f.Id == 0xB3) for (int k = 0; k < f.Size; k++) time = (time < 0 ? 0 : time) << 8 | b[f.Body + k];
                    if (f.Id == 0xB7)
                        for (int k = f.Body; k < f.Body + f.Size;)
                        {
                            var g = Element(b, k);
                            if (g.Id == 0xF1) for (int q = 0; q < g.Size; q++) cluster = (cluster < 0 ? 0 : cluster) << 8 | b[g.Body + q];
                            k = g.Body + (int)g.Size;
                        }

                    j = f.Body + (int)f.Size;
                }

                var c = Element(b, segment.Body + (int)cluster);
                Assert.Equal(0x1F43B675u, c.Id);
                var timecode = Element(b, c.Body);
                var block = Element(b, timecode.Body + (int)timecode.Size);
                Assert.Equal(0x80, b[block.Body + 3]);   // it begins with a key picture
                keys.Add(time);
                i = point.Body + (int)point.Size;
            }

            Assert.Equal(new long[] { 0, 2000 }, keys);   // 50 pictures, a key one every 48
            Assert.Equal(50, blocks);
            Assert.Equal(3, clusters);   // 50 pictures at 24 a second, the third beginning at the second key picture
            Assert.Equal(50 * 1000 / 24.0, duration, 6);
        }

        private static JsonNode Ok(ApiSession s, string method, string p)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>The live run and a recording's replay are filmed as WebM where the path says so, of odd sides as well.</summary>
        [Fact]
        public void TheApiFilmsAWebmWhereThePathSaysSo()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-webm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.1,0.1,0.1],\"name\":\"Top\",\"position\":[0,0,0.5]}]}");
                string live = Path.Combine(dir, "live.webm").Replace("\\", "/");
                Ok(s, "render.record", "{\"path\":\"" + live + "\",\"fps\":10,\"width\":95,\"height\":63}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":50}");
                var stopped = Ok(s, "render.record_stop", "{}");
                var b = File.ReadAllBytes(live);
                _out.WriteLine($"live: {stopped["frames"]} pictures, {b.Length} bytes");
                Assert.Equal(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }, b.Take(4));
                Assert.True((int)stopped["frames"]! >= 5);
                Assert.Contains("V_VP8", Encoding.ASCII.GetString(b));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
