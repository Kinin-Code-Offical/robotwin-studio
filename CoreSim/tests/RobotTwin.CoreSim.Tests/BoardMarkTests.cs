using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kart-isareti] A sketch marked for an STM32 or a Pico W is built as that board's by the build cache the app and the API share, with
    /// its other files, and an error is on the line it was written on.
    /// </summary>
    public sealed class BoardMarkTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-kart-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }

        private const string Ends = "void setup() {}\nvoid loop() {}\n";

        [Esp32Theory]
        [InlineData(Stm32Parts.Marker, "defined(ARDUINO_ARCH_STM32) && defined(STM32F1xx)", "HardwareTimer *t = new HardwareTimer(TIM1);\n")]
        [InlineData(Stm32Parts.NucleoMarker, "defined(ARDUINO_ARCH_STM32) && defined(STM32F4xx)", "HardwareTimer *t = new HardwareTimer(TIM1);\n")]
        [InlineData(Rp2040Parts.PicoWMarker, "defined(ARDUINO_RASPBERRY_PI_PICO_W)", "")]
        public void AMarkedSketchIsBuiltForItsBoard(string mark, string board, string uses)
        {
            var build = Esp32SketchCache.Builder(_dir, Array.Empty<string>(), "rp2040");
            var sketch = new FirmwareSource { Source = "#include \"own.h\"\n#if !(" + board + ")\n#error another board\n#endif\n" + uses + "int k = kept;\n" + Ends };
            sketch.Files.Add(new FirmwareFile { Path = "own.h", Content = "static int kept = 1;\n" });
            Assert.True(build(mark + sketch.Bundle()) != null, Esp32SketchCache.LastError);

            Assert.Null(build(mark + "int a = 1;\nint b = 2;\nNothing c;\n" + Ends));
            Assert.StartsWith("sketch.ino:3:", Esp32SketchCache.LastError);
        }
    }
}
