using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Firmware;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-yazilim-dongusu] A sketch built and loaded through the API: GCC's messages by file, line and column; a build that
    /// fails is an answer, not an error; one that builds runs on the board at once (an Arduino blinking its LED). The
    /// compiler here is a stand-in that answers as arduino-cli does, so the test needs no toolchain and never runs one of the
    /// computer's own.
    /// </summary>
    public sealed class FirmwareBuildTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-fwbuild-" + Guid.NewGuid().ToString("N"));

        public FirmwareBuildTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose() => Directory.Delete(_dir, true);

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string? Python()
        {
            foreach (var name in new[] { "python3", "python" })
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
                {
                    if (dir.Length == 0) continue;
                    foreach (var ext in RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? new[] { ".exe" } : new[] { string.Empty })
                    {
                        string p = Path.Combine(dir, name + ext);
                        if (File.Exists(p) && !p.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) return p;
                    }
                }

            return null;
        }

        /// <summary>A stand-in arduino-cli: a sketch that says BROKEN fails with GCC's messages, any other gets the given HEX.</summary>
        private string? FakeCli(string hexPath)
        {
            string? python = Python();
            if (python == null) return null;
            string script = Path.Combine(_dir, "fake_cli.py");
            File.WriteAllText(script, string.Join("\n",
                "import os, shutil, sys",
                "args = sys.argv[1:]",
                "out = args[args.index('--output-dir') + 1]",
                "sketch = os.path.join(args[-1], 'sketch.ino')",
                "src = open(sketch, encoding='utf-8').read()",
                "if 'BROKEN' in src:",
                "    sys.stderr.write(sketch + \":3:5: error: 'BROKEN' was not declared in this scope\\n\")",
                "    sys.stderr.write(sketch + ':1:1: warning: unused variable x\\n')",
                "    sys.exit(1)",
                "shutil.copy(" + JsonValue.Create(hexPath)!.ToJsonString() + ", os.path.join(out, 'sketch.ino.hex'))",
                "print('Sketch uses 2134 bytes (6%) of program storage space. Maximum is 32256 bytes.')",
                "print('Global variables use 214 bytes (10%) of dynamic memory, leaving 1834 bytes for local variables.')",
                ""));
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                string cmd = Path.Combine(_dir, "arduino-cli.cmd");
                File.WriteAllText(cmd, "@\"" + python + "\" \"" + script + "\" %*\r\n");
                return cmd;
            }

            string sh = Path.Combine(_dir, "arduino-cli");
            File.WriteAllText(sh, "#!/bin/sh\nexec \"" + python + "\" \"" + script + "\" \"$@\"\n");
            File.SetUnixFileMode(sh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return sh;
        }

        private static string BlinkHex()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string candidate = Path.Combine(d.FullName, "Studio", "RobotWin.Studio", "Firmware", "blink-serial.hex");
                if (File.Exists(candidate)) return candidate;
            }

            throw new FileNotFoundException("blink-serial.hex");
        }

        [Fact]
        public void GccsMessagesAreReadByTheirPlace()
        {
            string log = "C:\\Temp\\b\\sketch\\sketch.ino:12:7: error: expected ';' before '}' token\n"
                + "/tmp/b/sketch/helpers.h:4:1: warning: 'x' defined but not used [-Wunused-variable]\n"
                + "In file included from somewhere:\n"
                + "/usr/lib/avr/include/stdio.h:9:2: fatal error: missing.h: No such file or directory\n";
            var d = ArduinoCli.Parse(log, "C:\\Temp\\b\\sketch");
            Assert.Equal(3, d.Count);
            Assert.Equal(("sketch.ino", 12, 7, "error"), (d[0].File, d[0].Line, d[0].Column, d[0].Severity));
            Assert.Equal("expected ';' before '}' token", d[0].Message);
            Assert.Equal(("helpers.h", "warning"), (d[1].File, d[1].Severity));
            Assert.Equal(("stdio.h", "error"), (d[2].File, d[2].Severity));
            Assert.Equal(new[] { "sketch.ino", "helpers.h", "stdio.h" }, ArduinoCli.Parse(log).Select(x => x.File));   // no folder: by the file's name, Linux paths too
            Assert.Equal("arduino:avr:uno", ArduinoCli.FqbnFor("arduino-uno"));
        }

        [Fact]
        public void ASketchIsBuiltAndRunsOnTheBoard()
        {
            string? cli = FakeCli(BlinkHex());
            if (cli == null)
            {
                _out.WriteLine("no Python for the stand-in compiler: skipped");
                return;
            }

            using var s = new ApiSession(new ApiHostOptions { ArduinoCli = cli, ArduinoCliFromPath = false });
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"arduino-uno\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":220}},"
                + "{\"op\":\"add_part\",\"part\":\"led5-green\"},{\"op\":\"connect\",\"a\":\"U1.D13\",\"b\":\"R1.1\"},{\"op\":\"connect\",\"a\":\"R1.2\",\"b\":\"D1.A\"},"
                + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"U1.GND1\"],\"name\":\"GND\"}]}");
            Ok(s, "circuit.run");

            // a sketch with a mistake: the answer says where, the board keeps running what it had
            var broken = Ok(s, "firmware.build", "{\"board\":\"U1\",\"source\":\"void setup() {}\\nvoid loop() {\\n  BROKEN;\\n}\\n\"}");
            _out.WriteLine(broken.ToJsonString());
            Assert.False((bool)broken["ok"]!);
            Assert.False((bool)broken["applied"]!);
            var error = broken["diagnostics"]![0]!;
            Assert.Equal(("sketch.ino", 3, 5, "error"), ((string)error["file"]!, (int)error["line"]!, (int)error["column"]!, (string)error["severity"]!));
            Assert.Equal("warning", (string)broken["diagnostics"]![1]!["severity"]!);

            // one that builds is loaded at once: the LED's pin goes high in the sketch's first second
            var built = Ok(s, "firmware.build", "{\"board\":\"U1\",\"source\":\"void setup() { pinMode(13, OUTPUT); }\\nvoid loop() { digitalWrite(13, HIGH); }\\n\"}");
            _out.WriteLine(built.ToJsonString());
            Assert.True((bool)built["ok"]!);
            Assert.True((bool)built["applied"]!);
            Assert.Equal(2134, (long)built["flash_bytes"]!);
            Assert.Equal(214, (long)built["ram_bytes"]!);
            Assert.Equal(0.0, (double)Ok(s, "sim.status")["time"]!);   // the board started again with its new code
            Ok(s, "sim.step", "{\"dt\":0.05,\"steps\":10}");
            Assert.True((double)Ok(s, "pin.read", "{\"pin\":\"D13\"}")["voltage"]! > 4);

            Assert.Equal("invalid_param", (string)Request(s, "firmware.build", "{\"board\":\"U1\"}")["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void WithoutACompilerItSaysSo()
        {
            using var s = new ApiSession(new ApiHostOptions { ArduinoCli = Path.Combine(_dir, "nothing-here"), ArduinoCliFromPath = false });
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"arduino-uno\"}]}");
            Ok(s, "circuit.run", "{\"firmware\":false}");
            var r = Request(s, "firmware.build", "{\"source\":\"void setup() {}\\nvoid loop() {}\\n\"}");
            if (Environment.GetEnvironmentVariable("ROBOTWIN_ARDUINO_CLI") is { Length: > 0 }) return;   // a compiler named for the whole machine
            Assert.Equal("no_toolchain", (string)r["error"]!["data"]!["reason"]!);
        }
    }
}
