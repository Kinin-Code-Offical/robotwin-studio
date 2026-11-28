using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[nvs] An ESP32's flash through a power cut: kept with the world between runs, and through a new upload.</summary>
    public class Esp32FlashKeepingTests
    {
        private readonly ITestOutputHelper _out;

        public Esp32FlashKeepingTests(ITestOutputHelper output) => _out = output;

        private const string Counter = @"
#include <Preferences.h>
#include <LittleFS.h>
Preferences p;
void setup() {
  Serial.begin(115200);
  p.begin(""app"", false);
  int boots = p.getInt(""boots"", 0) + 1;
  p.putInt(""boots"", boots);
  LittleFS.begin(true);
  File f = LittleFS.open(""/log.txt"", ""a"");
  f.print(""x"");
  f.close();
  File r = LittleFS.open(""/log.txt"");
  Serial.printf(""boots=%d log=%u\n"", boots, (unsigned)r.size());
  r.close();
}
void loop() { delay(100); }
";

        [Esp32Fact]
        public void TheFlashIsThereAgainAfterTheWorldIsStoppedSavedAndRunAgain()
        {
            var w = new WorldDocument();
            var esp = w.AddComponent(PartLibrary.Default, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "sayac.ino", Source = Counter };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-keep-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };

            string Run(WorldDocument world)
            {
                using var r = new WorldRunner(world, options);
                r.Step(0.6);
                foreach (var e in r.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
                return string.Concat(r.ReadSerial(null, false).Values);
            }

            string first = Run(w);
            Assert.Contains("boots=1 log=1", first);
            Assert.NotNull(w.Find(esp.Id)!.Flash);
            _out.WriteLine("kept: " + w.Find(esp.Id)!.Flash!.Values.Single().Summary());

            // saved and opened again (the file), then run: the board was off in between
            var reopened = WorldDocument.FromJson(w.ToJson());
            string second = Run(reopened);
            Assert.Contains("boots=2 log=2", second);
            // RW_FLASH_WORLD_SAVE=<file.rwworld>: the world with its kept flash, to open in the app (its inspector shows it)
            if (Environment.GetEnvironmentVariable("RW_FLASH_WORLD_SAVE") is { Length: > 0 } save) reopened.Save(save);

            // erased (the inspector's "Erase flash"): a fresh chip again
            reopened.Find(esp.Id)!.Flash = null;
            Assert.Contains("boots=1 log=1", Run(reopened));
        }

        /// <summary>
        /// A partition table as esptool writes it at 0x8000: NVS 0x9000 (20 KiB), the program at 0x10000, a file system at
        /// 0x290000; the rest erased.
        /// </summary>
        private static byte[] Image(byte programByte)
        {
            var image = new byte[0x300000];
            Array.Fill(image, (byte)0xFF);
            void Entry(int index, byte type, byte subtype, uint offset, uint size)
            {
                int at = 0x8000 + index * 32;
                image[at] = 0xAA;
                image[at + 1] = 0x50;
                image[at + 2] = type;
                image[at + 3] = subtype;
                BitConverter.GetBytes(offset).CopyTo(image, at + 4);
                BitConverter.GetBytes(size).CopyTo(image, at + 8);
            }

            Entry(0, 1, 2, 0x9000, 0x5000);       // nvs
            Entry(1, 0, 0x10, 0x10000, 0x140000);  // app
            Entry(2, 1, 0x82, 0x290000, 0x70000); // spiffs (shortened)
            for (int i = 0x10000; i < 0x11000; i++) image[i] = programByte;
            return image;
        }

        [Fact]
        public void ANewUploadKeepsTheDataPartitionsAndTakesItsOwnProgram()
        {
            var oldImage = Image(0x11);
            var flash = new byte[RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc.FlashSize];
            Array.Fill(flash, (byte)0xFF);
            Array.Copy(oldImage, flash, oldImage.Length);
            flash[0x9000] = 0x42;      // an NVS page written
            flash[0x290010] = 0x77;    // a file
            flash[0x10000] = 0x99;     // the program changed (an OTA write): not a data partition, not kept

            Assert.Equal(new[] { (0x9000u, 0x5000u), (0x290000u, 0x70000u) }, Esp32FlashKeeping.DataPartitions(oldImage));
            string? sectors = Esp32FlashKeeping.ChangedSectors(flash, oldImage);
            Assert.NotNull(sectors);
            Assert.Equal("2 flash sektörü", new BoardFlash { Sectors = sectors }.Summary());

            var merged = Esp32FlashKeeping.Merge(Image(0x22), sectors!);   // a new build uploaded
            Assert.Equal(0x42, merged[0x9000]);
            Assert.Equal(0x77, merged[0x290010]);
            Assert.Equal(0x22, merged[0x10000]);   // the new program, as an upload writes it
            Assert.Equal(0xFF, merged[0x3F0000]);
        }
    }
}
