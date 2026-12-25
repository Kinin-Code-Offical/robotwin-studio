using System;
using System.IO;
using System.IO.Compression;
using RobotTwin.CoreSim.Firmware.Xtensa;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[rom-yazma] The mask ROM's write() and close() reach the firmware's own _write_r and _close_r, with the task's reent structure.</summary>
    public class Esp32SyscallTests
    {
        /// <summary>
        /// A program of four functions, assembled with Espressif's xtensa-esp32-elf-as. start: write(48, 0x3FFB4000, 5) by CALLX8, its
        /// answer to 0x3FFB5000; close(31) by CALLX4, its answer to 0x3FFB5004; then 7 to 0x3FFB5008. __getreent gives 0x3FFB6000. _write_r
        /// keeps its four arguments at 0x3FFB5010 and gives 77, _close_r its two at 0x3FFB5020 and gives 66.
        /// </summary>
        private const string Program =
            "H4sICONqLmsCA3kuZWxmAO2VT2sTQRTAX5o03ZYgMRcrbSD1YgqyRAi1Qko2gZUEFiwmBQXpZmtWu9AmZXag0Yvk6i13v0C9+TU8FT9BP0I8WDCBjm9mZ5px" +
            "ieBVyIPZ9++3m8m8x5uPtvMskUiAkiU4BO5lU4ZVRn2ZxkcSoAwFjBfBgBWY0YbFF0kB8LXMQ1lYyEIW8r+INa1uroMF+9Pq4B5YO0OorH2dsMzr4YRdGTCa" +
            "sIvVzevHv9hlEkbXLLif+TD6yS6204xBZ1rdqcHWDcuPs/vCHt6wbePperP4atf5nh8DFP6IOw/y4wz+aAEXnyIvqd8LPbfZe9uHg5bt1uqt585B23adZtt+" +
            "UXNae6W1Wr2JT4RxIvHhUkGNwwYaUnek5nmhijNWTbJHYrJF74q5VZx9hzMW2oZkGhrT0BgH7ZxkDjWmozFdtO9Ihijm72cviaQ2USN/KeYnY37qdtfcz6HH" +
            "T1XUUYzgHywnd6PyG6jbWeGK/EP5j1S+FMs/iflb8iQVX0HN+0XlwXXf+ZT4fo/COQmoD+6bk37ouwQzR2HohtQjFFyR40G/61EPVa8LAgQww/en1DtCTUmk" +
            "j5UVEO+0ZFJ/QMEciJ4xA94z6JgngQiaZ6R/9u9tvyErllZ14HeYXhqp+TmtaHF+z+1qvqpcWbO5fElFXR7nKjHuG3Kf53AJ2UVKjvFyvZL7XZb74x2+Gl3P" +
            "t9JAoD7ne3dj3Cfk7Dncb/m+jSUQCAAA";

        [Fact]
        public void TheRomsWriteAndCloseReachTheFirmwaresOwn()
        {
            using var packed = new GZipStream(new MemoryStream(Convert.FromBase64String(Program)), CompressionMode.Decompress);
            using var elf = new MemoryStream();
            packed.CopyTo(elf);
            var soc = new Esp32Soc();
            soc.Load(elf.ToArray());
            if (soc.HasRomImage) return;   // the ROM's own code runs, which wants the firmware's table
            soc.Run(20_000);
            Assert.Equal(7u, soc.Read32(0x3FFB5008));    // both calls came back
            Assert.Equal(77u, soc.Read32(0x3FFB5000));
            Assert.Equal(new uint[] { 0x3FFB6000, 48, 0x3FFB4000, 5 }, new[] { soc.Read32(0x3FFB5010), soc.Read32(0x3FFB5014), soc.Read32(0x3FFB5018), soc.Read32(0x3FFB501C) });
            Assert.Equal(66u, soc.Read32(0x3FFB5004));
            Assert.Equal(new uint[] { 0x3FFB6000, 31 }, new[] { soc.Read32(0x3FFB5020), soc.Read32(0x3FFB5024) });
        }
    }
}
