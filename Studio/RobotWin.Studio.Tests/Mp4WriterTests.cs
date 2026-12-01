using System;
using System.IO;
using System.Text;
using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[r-disari] The render's MP4: Windows' own H.264 encoder writes a playable file (where Media Foundation exists).</summary>
    public class Mp4WriterTests
    {
        [Fact]
        public void FramesBecomeAnMp4File()
        {
            if (!OperatingSystem.IsWindows()) return;
            string path = Path.Combine(Path.GetTempPath(), "rw-film-" + Guid.NewGuid().ToString("N") + ".mp4");
            const int w = 160, h = 96;
            try
            {
                Mp4Writer writer;
                try
                {
                    writer = new Mp4Writer(path, w, h, 30);
                }
                catch (NotSupportedException)
                {
                    return;   // a Windows without Media Foundation (some server editions): nothing to test
                }

                using (writer)
                {
                    var frame = new byte[w * h * 4];
                    for (int k = 0; k < 30; k++)
                    {
                        for (int y = 0; y < h; y++)
                            for (int x = 0; x < w; x++)
                            {
                                int i = (y * w + x) * 4;
                                frame[i] = (byte)(x * 255 / w);
                                frame[i + 1] = (byte)(y * 255 / h);
                                frame[i + 2] = (byte)(k * 8);
                                frame[i + 3] = 255;
                            }

                        writer.Write(frame);
                    }
                }

                var bytes = File.ReadAllBytes(path);
                Assert.True(bytes.Length > 1000, $"{bytes.Length} bytes");
                Assert.Equal("ftyp", Encoding.ASCII.GetString(bytes, 4, 4));
                Assert.Contains("moov", Encoding.ASCII.GetString(bytes));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void AnOddSizeIsRefused() =>
            Assert.Throws<ArgumentException>(() => new Mp4Writer(Path.Combine(Path.GetTempPath(), "x.mp4"), 161, 96, 30));
    }
}
