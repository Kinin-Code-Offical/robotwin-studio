using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hazir-ornek] The ready-made examples do what they show on a machine with nothing added: their sketches need no
    /// library to install, the obstacle avoider keeps driving, sketches build side by side, and a run's seed reaches the
    /// noise drawn inside its circuit.
    /// </summary>
    public sealed class ReadyExampleTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public ReadyExampleTests(ITestOutputHelper output)
        {
            _out = output;
        }

        internal static string FirmwareDir()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware");
                if (Directory.Exists(candidate)) return candidate;
            }

            throw new DirectoryNotFoundException("Studio/RobotWin.Studio/Firmware");
        }

        private static VehicleRunner Avoider(int seed = 0)
        {
            var options = new RunnerOptions { Firmware = true, Seed = seed };
            options.FirmwareSearchPath.Add(FirmwareDir());
            return new VehicleRunner(VehicleRunner.Template("obstacle-avoider", Lib)!, null, options);
        }

        /// <summary>
        /// It turned right with a wall on its right, and from its third second it stood with its nose against that wall: its
        /// motors drive forward only, so it could not back out.
        /// </summary>
        [Fact]
        public void TheObstacleAvoiderKeepsDriving()
        {
            using var runner = Avoider();
            var at = runner.Mechanics!.Body.Position;
            for (int second = 1; second <= 15; second++)
            {
                double way = 0;
                for (int i = 0; i < 10; i++)
                {
                    runner.Step(0.1);
                    var now = runner.Mechanics!.Body.Position;
                    way += (now - at).Length;
                    at = now;
                }

                _out.WriteLine($"{second} s: {way:F2} m, at {at.X:F2}, {at.Y:F2}");
                Assert.True(way > 0.1, $"the robot stood in its second {second}: {way * 1000:F0} mm");
            }
        }

        /// <summary>
        /// [geri-cekil] Put together on its chassis it has real corners: in the arena's corner, which its sensor sees askew and too
        /// late, it stood from its fourth second on, pushing. It backs off now: at once where it sees the wall, and where it is too close
        /// to hear an echo after 41 readings that say the same, 2.6 s at 64 ms each.
        /// </summary>
        [Fact]
        public void TheObstacleAvoiderPutTogetherKeepsDriving()
        {
            var host = new ApiHostOptions();
            host.FirmwareSearchPath.Add(FirmwareDir());
            using var s = new ApiSession(host);
            System.Text.Json.Nodes.JsonNode Ok(string method, string p = "{}") => s.Call(method, (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(p)!)!;
            Ok("world.load", "{\"example\":\"obstacle-avoider\"}");
            Ok("circuit.open");
            Ok("assembly.sync");
            var car = Ok("assembly.open", "{\"firmware\":true}")["objects"]!.AsArray().First(o => (string)o!["name"]! is "Şase" or "Chassis")!;
            string id = (string)car["id"]!;
            (double X, double Y) At() => Ok("object.get_pose", "{\"id\":\"" + id + "\"}")["position"] is { } p ? ((double)p[0]!, (double)p[1]!) : default;
            var at = At();
            double whole = 0;
            int stood = 0;
            for (int second = 1; second <= 20; second++)
            {
                double way = 0;
                for (int i = 0; i < 5; i++)
                {
                    Ok("sim.step", "{\"dt\":0.2}");
                    var now = At();
                    way += Math.Sqrt((now.X - at.X) * (now.X - at.X) + (now.Y - at.Y) * (now.Y - at.Y));
                    at = now;
                }

                whole += way;
                _out.WriteLine($"{second} s: {way:F2} m, at {at.X:F2}, {at.Y:F2}");
                stood = way > 0.03 ? 0 : stood + 1;
                Assert.True(stood < 3, $"the robot still stands in its second {second}");
            }

            Assert.True(whole > 4, $"{whole:F2} m in 20 s");
        }

        /// <summary>The seed is said to be that of everything random; an HC-SR04 read the same distances whatever it was.</summary>
        [Fact]
        public void TheSeedReachesTheUltrasonicSensor()
        {
            static string Read(int seed)
            {
                using var runner = Avoider(seed);
                for (int i = 0; i < 8; i++) runner.Step(0.1);
                return runner.ReadSerial("U1", false)["U1"];
            }

            string first = Read(3), again = Read(3), other = Read(4);
            Assert.Contains("mesafe", first);
            Assert.Equal(first, again);
            Assert.NotEqual(first, other);
        }

        /// <summary>
        /// The compiler the installer brings has the board's own libraries only. The glider's sketch asked for Servo.h, so its
        /// board idled wherever that library had not been added by hand.
        /// </summary>
        [Fact]
        public void TheReadySketchesNeedNoLibraryToInstall()
        {
            var brought = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Arduino.h", "Wire.h", "SPI.h", "EEPROM.h", "SoftwareSerial.h", "HID.h" };
            var asked = new List<string>();
            int sketches = 0;
            void Look(string where, string source)
            {
                sketches++;
                foreach (Match m in Regex.Matches(source, "^\\s*#include\\s*[<\"]([^>\"]+)[>\"]", RegexOptions.Multiline))
                    if (!brought.Contains(m.Groups[1].Value) && !m.Groups[1].Value.StartsWith("avr/", StringComparison.Ordinal)) asked.Add(where + ": " + m.Groups[1].Value);
            }

            foreach (string name in WorldCatalog.Names)
                foreach (var o in WorldCatalog.Build(name, Lib)!.Objects)
                    if (o.Firmware is { } f && f.Target.StartsWith("arduino:", StringComparison.OrdinalIgnoreCase)) Look(name + " · " + o.Name, f.Source);
            foreach (string hex in Directory.GetFiles(FirmwareDir(), "*.hex").Where(f => !f.EndsWith(".en.hex", StringComparison.OrdinalIgnoreCase)))
                if (Path.ChangeExtension(hex, ".ino") is { } ino && File.Exists(ino)) Look(Path.GetFileName(ino), File.ReadAllText(ino));
            Assert.True(sketches > 3, "sketches looked at: " + sketches);
            Assert.Empty(asked);
        }

        /// <summary>
        /// Every build has a temporary folder of its own: the compiler's ctags names its scratch file by the clock, and of five
        /// sketches built at once three ended with "exit status 1". A stand-in for arduino-cli says which folder it was given.
        /// </summary>
        [Fact]
        public void BuildsStartedTogetherDoNotShareATemporaryFolder()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-cli-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string cli = Path.Combine(dir, OperatingSystem.IsWindows() ? "arduino-cli.cmd" : "arduino-cli");
                File.WriteAllText(cli, OperatingSystem.IsWindows()
                    ? "@echo off\r\nif exist \"%TMP%\\\" echo folder=%TMP%\r\nif not \"%TMP%\"==\"%TEMP%\" echo differs\r\n"
                    : "#!/bin/sh\n[ -d \"$TMPDIR\" ] && echo \"folder=$TMPDIR\"\n[ \"$TMP\" = \"$TMPDIR\" ] || echo differs\n");
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(cli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                var folders = Enumerable.Range(0, 3).AsParallel().Select(_ => ArduinoCli.Compile(cli, "void setup(){} void loop(){}", "arduino:avr:uno", TimeSpan.FromSeconds(30)).Log)
                    .Select(log => log.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList()).ToList();
                Assert.All(folders, f => Assert.StartsWith("folder=", Assert.Single(f)));
                Assert.Equal(3, folders.Select(f => f[0]).Distinct().Count());
                Assert.All(folders, f => Assert.False(Directory.Exists(f[0].Substring(7)), "left behind: " + f[0]));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
