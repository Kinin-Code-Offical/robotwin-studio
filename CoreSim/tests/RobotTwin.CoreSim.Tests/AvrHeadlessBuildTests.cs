using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [avr-basliksiz] An Uno whose code came as source only runs headless: the sketch built for the run (and kept), the
    /// line-follower's serial output and drive the same as with its build; without a compiler the run says why.
    /// </summary>
    public sealed class AvrHeadlessBuildTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-avr-" + Guid.NewGuid().ToString("N"));

        public AvrHeadlessBuildTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
        }

        /// <summary>The app's own sketches and their builds.</summary>
        internal static string FirmwareFolder()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string candidate = Path.Combine(d.FullName, "Studio", "RobotWin.Studio", "Firmware");
                if (File.Exists(Path.Combine(candidate, "line-follower.hex"))) return candidate;
            }

            throw new DirectoryNotFoundException("Studio/RobotWin.Studio/Firmware");
        }

        /// <summary>The line follower with its Uno's code as the given sketch (no build, no builtin file).</summary>
        private static WorldDocument SourceOnly(string sketch)
        {
            var w = WorldExamples.LineFollower(PartLibrary.Default);
            var uno = w.Objects.Single(o => o.Name == "Arduino Uno");
            uno.Parameters.Remove("firmware");
            uno.Firmware = new FirmwareSource { FileName = "line-follower.ino", Target = "arduino:avr:uno", Source = sketch };
            return w;
        }

        /// <summary>What a run shows of the code: its serial output, every body's place and the motors' speeds.</summary>
        private static (string Serial, string Places, List<RunnerEvent> Events) Run(WorldDocument w, RunnerOptions options, double seconds = 1.5)
        {
            using var runner = new WorldRunner(w, options);
            runner.Step(seconds);
            var serial = string.Concat(runner.ReadSerial(null, false).OrderBy(k => k.Key).Select(k => k.Key + ":" + k.Value));
            var places = new StringBuilder();
            foreach (var id in runner.ObjectIds().OrderBy(x => x, StringComparer.Ordinal))
                if (runner.TryGetBody(id, out var b))
                    places.Append(id).Append(' ').Append(b.Position.X.ToString("R", CultureInfo.InvariantCulture)).Append(' ').Append(b.Position.Y.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            return (serial, places.ToString(), runner.DrainEvents());
        }

        [Fact]
        public void AnUnosSourceIsBuiltForTheRunAndDrivesAsItsBuildDoes()
        {
            string fw = FirmwareFolder();
            string hex = File.ReadAllText(Path.Combine(fw, "line-follower.hex"));
            var built = new List<(string Source, string Fqbn)>();
            var asShipped = new RunnerOptions();
            asShipped.FirmwareSearchPath.Add(fw);
            var shipped = Run(WorldExamples.LineFollower(PartLibrary.Default), asShipped);
            var fromSource = Run(SourceOnly("// the sketch\n"), new RunnerOptions
            {
                AvrBuilder = (source, fqbn) =>
                {
                    built.Add((source, fqbn));
                    return hex;
                },
            });

            Assert.Equal(("// the sketch\n", "arduino:avr:uno"), built.Single());
            Assert.NotEmpty(shipped.Serial);
            Assert.Equal(shipped.Serial, fromSource.Serial);   // the same code: the same serial output
            Assert.Equal(shipped.Places, fromSource.Places);   // and the same drive, bit for bit
            Assert.DoesNotContain(fromSource.Events, e => e.Code == EventCodes.FirmwareMissing || e.Code == EventCodes.FirmwareBuildFailed);
        }

        [Fact]
        public void WithoutABuildTheRunSaysWhy()
        {
            var none = Run(SourceOnly("void setup() {}\nvoid loop() {}\n"), new RunnerOptions(), 0.05);
            var e = Assert.Single(none.Events, x => x.Code == EventCodes.FirmwareBuildFailed);
            Assert.Contains("AvrBuilder", e.English);

            var noCli = Run(SourceOnly("void setup() {}\nvoid loop() {}\n"),
                new RunnerOptions { AvrBuilder = (s, f) => AvrSketchCache.Build(s, f, _dir, null, Array.Empty<string>()) }, 0.05);
            e = Assert.Single(noCli.Events, x => x.Code == EventCodes.FirmwareBuildFailed);
            Assert.Contains("arduino-cli was not found", e.English);
            Assert.DoesNotContain(noCli.Events, x => x.Code == EventCodes.FirmwareMissing);   // one warning, the one that says why

            var w = WorldExamples.LineFollower(PartLibrary.Default);
            w.Objects.Single(o => o.Name == "Arduino Uno").Parameters["firmware"] = "builtin:no-such.hex";
            var missing = Run(w, new RunnerOptions(), 0.05);
            Assert.Contains("no-such.hex", Assert.Single(missing.Events, x => x.Code == EventCodes.FirmwareMissing).English);
        }

        [Fact]
        public void ABuildIsKeptAndAFailedOneRemembered()
        {
            string? cli = FakeCli(File.ReadAllText(Path.Combine(FirmwareFolder(), "blink-serial.hex")));
            if (cli == null) return;   // no Python for the stand-in compiler
            string root = Path.Combine(_dir, "cache");
            string? hex = AvrSketchCache.Build("void setup() {}\nvoid loop() {}\n", "arduino:avr:uno", root, cli, Array.Empty<string>());
            Assert.NotNull(hex);
            Assert.Null(AvrSketchCache.LastError);
            Assert.Equal(1, Calls());
            Assert.Equal(hex, AvrSketchCache.Build("void setup() {}\nvoid loop() {}\n", "arduino:avr:uno", root, cli, Array.Empty<string>()));
            Assert.Equal(1, Calls());   // from the cache

            Assert.Null(AvrSketchCache.Build("BROKEN", "arduino:avr:uno", root, cli, Array.Empty<string>()));
            Assert.Equal("sketch.ino:3: 'BROKEN' was not declared in this scope", AvrSketchCache.LastError);
            Assert.Null(AvrSketchCache.Build("BROKEN", "arduino:avr:uno", root, cli, Array.Empty<string>()));
            Assert.Equal(2, Calls());   // not compiled again for nothing
            Assert.Equal("sketch.ino:3: 'BROKEN' was not declared in this scope", AvrSketchCache.LastError);

            // a sketch of several files is built with all of them
            var multi = new FirmwareSource { Source = "#include \"pins.h\"\nvoid setup() {}\nvoid loop() {}\n" };
            multi.Files.Add(new FirmwareFile { Path = "pins.h", Content = "#define LED 13\n" });
            Assert.NotNull(AvrSketchCache.Build(multi.Bundle(), "arduino:avr:uno", root, cli, Array.Empty<string>()));
            Assert.Equal("#define LED 13", File.ReadAllText(Path.Combine(_dir, "last-pins.h")).Trim());
        }

        private int Calls() => File.Exists(Path.Combine(_dir, "calls.txt")) ? File.ReadAllLines(Path.Combine(_dir, "calls.txt")).Length : 0;

        /// <summary>
        /// A real arduino-cli with the AVR core, where this computer has one: the line follower's own sketch built for the
        /// run drives the robot and prints as the app's build of it does.
        /// </summary>
        [Fact]
        public void TheLineFollowersSketchBuiltHeadlessRunsAsTheAppsBuild()
        {
            string? cli = ArduinoCli.Find();
            if (cli == null || ArduinoCli.BundledData(cli) == null && !Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arduino15", "packages", "arduino", "hardware", "avr")))
                return;   // no compiler with the AVR core here (CI): the stand-in tests cover the run
            string fw = FirmwareFolder();
            var asShipped = new RunnerOptions();
            asShipped.FirmwareSearchPath.Add(fw);
            var shipped = Run(WorldExamples.LineFollower(PartLibrary.Default), asShipped, 3);
            var fromSource = Run(SourceOnly(File.ReadAllText(Path.Combine(fw, "line-follower.ino"))),
                new RunnerOptions { AvrBuilder = AvrSketchCache.Builder(Path.Combine(_dir, "cache"), cli) }, 3);
            Assert.DoesNotContain(fromSource.Events, e => e.Code == EventCodes.FirmwareBuildFailed);
            Assert.NotEmpty(shipped.Serial);
            Assert.Equal(shipped.Serial, fromSource.Serial);
            Assert.Equal(shipped.Places, fromSource.Places);
        }

        /// <summary>A stand-in arduino-cli: counts its builds, keeps a sketch's pins.h, fails a BROKEN sketch with GCC's message.</summary>
        private string? FakeCli(string hex)
        {
            string? python = null;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
                foreach (var name in new[] { "python3", "python", "python.exe", "python3.exe" })
                {
                    string p = Path.Combine(dir.Trim('"'), name);
                    if (dir.Length > 0 && File.Exists(p) && !p.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
                    {
                        python ??= p;
                    }
                }

            if (python == null) return null;
            File.WriteAllText(Path.Combine(_dir, "sketch.hex"), hex);
            string script = Path.Combine(_dir, "fake_cli.py");
            string q(string s) => "r'" + s + "'";
            File.WriteAllText(script, string.Join("\n",
                "import os, shutil, sys",
                "args = sys.argv[1:]",
                "open(" + q(Path.Combine(_dir, "calls.txt")) + ", 'a').write('x\\n')",
                "out = args[args.index('--output-dir') + 1]",
                "folder = args[-1]",
                "src = open(os.path.join(folder, 'sketch.ino'), encoding='utf-8').read()",
                "if os.path.exists(os.path.join(folder, 'pins.h')): shutil.copy(os.path.join(folder, 'pins.h'), " + q(Path.Combine(_dir, "last-pins.h")) + ")",
                "if 'BROKEN' in src:",
                "    sys.stderr.write(os.path.join(folder, 'sketch.ino') + \":3:5: error: 'BROKEN' was not declared in this scope\\n\")",
                "    sys.exit(1)",
                "shutil.copy(" + q(Path.Combine(_dir, "sketch.hex")) + ", os.path.join(out, 'sketch.ino.hex'))",
                ""));
            if (OperatingSystem.IsWindows())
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
    }
}
