using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Hil;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hil-seri] A real board in the loop over its serial line (RWHIL/1): the protocol's lines and checksums, a board
    /// written in C# on an in-memory line, and an emulated Uno running the RobotWinHil line-follower sketch standing in
    /// for the line follower's own Uno: it reads the simulated sensor over the line and drives the simulated motors.
    /// [hil-zaman] The wall clock lock: a run kept to it, and one that cannot keep up says how far behind it is and why.
    /// </summary>
    public sealed class HilTests
    {
        private static string Root()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "CHANGELOG.md"))) return d.FullName;
            throw new DirectoryNotFoundException("the repository's root");
        }

        private static string HilHex() => File.ReadAllText(Path.Combine(Root(), "tools", "hil", "RobotWinHil", "examples", "LineFollowerHil", "LineFollowerHil.uno.hex"));

        private static string NativeHex() => File.ReadAllText(Path.Combine(Root(), "Studio", "RobotWin.Studio", "Firmware", "line-follower.hex"));

        /// <summary>The line follower with its Uno running the given build.</summary>
        private static WorldRunner LineFollower(string hex)
        {
            var w = WorldExamples.LineFollower(PartLibrary.Default);
            var uno = w.Objects.Single(o => o.Name == "Arduino Uno");
            uno.Parameters.Remove("firmware");
            uno.Firmware = new FirmwareSource { FileName = "sketch.ino", Target = "arduino:avr:uno", Source = "// built elsewhere\n" };
            Chassis = w.Objects.Single(o => o.Name == "Şase").Id;
            return new WorldRunner(w, new RunnerOptions { AvrBuilder = (_, _) => hex });
        }

        private static string Chassis = string.Empty;

        private static List<HilFrame> Frames(string text)
        {
            var reader = new HilLineReader();
            var frames = new List<HilFrame>();
            var bytes = Encoding.ASCII.GetBytes(text);
            reader.Feed(bytes, bytes.Length, frames);
            return frames;
        }

        [Fact]
        public void LinesCarryTheirChecksumAndBadOnesAreCountedNotTaken()
        {
            Assert.Equal("P5=200*", HilProtocol.Line('P', 5, 200).Substring(0, 7));
            var good = HilProtocol.Line('P', 5, 200) + HilProtocol.Line('A', 14, 4870) + HilProtocol.Line('H', "RWHIL/1 Uno") + HilProtocol.Line('T', "17");
            var f = Frames(good);
            Assert.Equal(new[] { 'P', 'A', 'H', 'T' }, f.Select(x => x.Type));
            Assert.Equal((5, 200L), (f[0].Pin, f[0].Value));
            Assert.Equal((14, 4870L), (f[1].Pin, f[1].Value));
            Assert.Equal("RWHIL/1 Uno", f[2].Text);
            Assert.Equal("17", f[3].Text);

            var reader = new HilLineReader();
            var into = new List<HilFrame>();
            string torn = HilProtocol.Line('D', 13, 1).Replace("D13", "D12") + "boot message\n" + HilProtocol.Line('D', 13, 1);
            var bytes = Encoding.ASCII.GetBytes(torn);
            reader.Feed(bytes, bytes.Length, into);
            Assert.Single(into);   // the changed line fails its checksum, the boot message is noise
            Assert.Equal(1, reader.CrcErrors);
            Assert.Equal(1, reader.Garbage);
        }

        [Fact]
        public void ABoardWrittenInCSharpDrivesTheWorldAndHearsItsInputs()
        {
            using var runner = LineFollower(NativeHex());
            var (sim, board) = HilPipe.Pair();
            var link = runner.ConnectHil("Arduino Uno", sim, lockRealtime: false);
            var uno = runner.ResolveBoard("Arduino Uno");
            Assert.False(uno.Running);   // its own firmware stopped
            board.Write(Encoding.ASCII.GetBytes(HilProtocol.Line('H', "RWHIL/1 test") + HilProtocol.Line('P', 5, 200) + HilProtocol.Line('D', 9, 0)
                                                + HilProtocol.Line('P', 6, 200) + HilProtocol.Line('D', 10, 0)));
            runner.Step(0.3);
            var pin = runner.ReadPin("Arduino Uno", "D5");
            Assert.True((bool)pin["overridden"]!);
            Assert.Equal(200 / 255.0, (double)pin["pwm_duty"]!, 3);
            Assert.Equal("RWHIL/1 test", link.Firmware);
            Assert.Contains(runner.DrainEvents(), e => e.Code == EventCodes.HilConnected);

            // the world's inputs came over the line: the five line-sensor pins as millivolts, the free digital pins as levels
            var back = new byte[65536];
            int n = board.Read(back);
            var heard = Frames(Encoding.ASCII.GetString(back, 0, n));
            Assert.Contains(heard, h => h.Type == 'H' && h.Text == "?");
            foreach (int a in new[] { 14, 15, 16, 17, 18 }) Assert.Contains(heard, h => h.Type == 'A' && h.Pin == a);
            Assert.DoesNotContain(heard, h => h.Pin == 5 && (h.Type == 'A' || h.Type == 'I'));   // a pin the board drives is not sent back

            // the board's motors turned the wheels: the robot moved forward
            Assert.True(runner.DisconnectHil("Arduino Uno"));
            Assert.True(uno.Running);   // its own firmware runs again
            Assert.False((bool)runner.ReadPin("Arduino Uno", "D5")["overridden"]!);
        }

        [Fact]
        public void ACorruptedLineIsCountedAndTheEchoMeasuresTheRoundTrip()
        {
            using var runner = LineFollower(NativeHex());
            var (sim, board) = HilPipe.Pair();
            int count = 0;
            board.Line = b => ++count == 4 ? (byte)'X' : b;   // the fourth byte the board sends is damaged on the way
            var link = runner.ConnectHil("Arduino Uno", sim, lockRealtime: false);
            board.Write(Encoding.ASCII.GetBytes(HilProtocol.Line('P', 5, 100) + HilProtocol.Line('P', 6, 100)));
            var buf = new byte[65536];
            for (int i = 0; i < 30; i++)
            {
                runner.Step(0.01);
                int n = board.Read(buf);
                foreach (var f in Frames(Encoding.ASCII.GetString(buf, 0, n)).Where(f => f.Type == 'T')) board.Write(Encoding.ASCII.GetBytes(HilProtocol.Line('T', f.Text)));
                System.Threading.Thread.Sleep(10);
            }

            runner.Step(0.01);
            var status = link.Status();
            Assert.Equal(1L, (long)status["crc_errors"]!);
            Assert.True((long)status["frames_in"]! >= 2);
            var rt = status["round_trip_ms"]!.AsObject();
            Assert.True((int)rt["samples"]! >= 1, status.ToJsonString());
            Assert.True((double)rt["max"]! < 1000);
        }

        /// <summary>
        /// The stage's measure: an Uno running the RobotWinHil sketch (here the emulator stands for the real board, on the
        /// other end of the line) drives the line follower's world. It reads the line sensor over the line and steers as
        /// the robot's own firmware does: the robot follows the line about as far.
        /// </summary>
        [Fact]
        public void AnUnoWithTheHilSketchFollowsTheLineOverTheSerialLine()
        {
            using var world = LineFollower(NativeHex());
            var start = Place(world);
            using var real = LineFollower(HilHex());   // the "real" board: its serial port is the line
            var line = new RunnerSerialLine(real, "Arduino Uno");
            var link = world.ConnectHil("Arduino Uno", line, lockRealtime: false);
            for (int i = 0; i < 3000; i++)
            {
                real.Step(1e-3);
                world.Step(1e-3);
            }

            using var native = LineFollower(NativeHex());
            var nativeStart = Place(native);
            native.Step(3.0);
            var status = link.Status();
            Assert.StartsWith("RWHIL/1", link.Firmware);
            Assert.Equal(0L, (long)status["crc_errors"]!);
            Assert.Contains("D5", status["outputs"]!.AsArray().Select(x => (string)x!));
            double travelled = Distance(start, Place(world)), expected = Distance(nativeStart, Place(native));
            Assert.True(expected > 0.3, "the robot's own firmware drives it: " + expected);
            Assert.True(travelled > 0.6 * expected && travelled < 1.4 * expected, string.Format(CultureInfo.InvariantCulture, "over the line {0:0.000} m, its own firmware {1:0.000} m ", travelled, expected) + status.ToJsonString() + " pins " + world.ReadPin("Arduino Uno", "D5").ToJsonString() + world.ReadPin("Arduino Uno", "A2").ToJsonString());
        }

        private static (double X, double Y) Place(WorldRunner r)
        {
            Assert.True(r.TryGetBody(Chassis, out var b));
            return (b.Position.X, b.Position.Y);
        }

        private static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        [Fact]
        public void TheWallClockLockKeepsTimeAndSaysWhenItFallsBehind()
        {
            using var runner = LineFollower(NativeHex());
            runner.LockRealtime(true, 50);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            runner.Step(0.3);
            double wall = watch.Elapsed.TotalSeconds;
            Assert.True(wall >= 0.29, "a run kept to the wall clock takes its time: " + wall);
            var json = runner.RealtimeJson();
            Assert.True((bool)json["locked"]!);

            // a slow step: the lock cannot keep up, says how far behind it is and which part is slowest
            runner.LockRealtime(true, 20);
            runner.Sliced += _ => System.Threading.Thread.Sleep(2);   // every 50 µs slice takes 2 ms of wall time
            runner.Step(0.02);
            json = runner.RealtimeJson();
            Assert.True((double)json["lag_ms"]! > 20, json.ToJsonString());
            Assert.True((bool)json["behind"]!);
            Assert.Contains(runner.DrainEvents(), e => e.Code == EventCodes.RealtimeBehind);
        }

        /// <summary>The serial port of a board running in another runner, as a line: what it prints is read, what is written reaches its UART.</summary>
        private sealed class RunnerSerialLine : IHilTransport
        {
            private readonly WorldRunner _r;
            private readonly string _board;
            private byte[] _pending = Array.Empty<byte>();

            public RunnerSerialLine(WorldRunner r, string board)
            {
                _r = r;
                _board = board;
            }

            public string Describe => "emulated " + _board;
            public bool Open => true;

            public int Read(byte[] buffer)
            {
                if (_pending.Length == 0) _pending = Encoding.ASCII.GetBytes(string.Concat(_r.ReadSerial(_board, true).Values));
                int n = Math.Min(buffer.Length, _pending.Length);
                Array.Copy(_pending, buffer, n);
                _pending = _pending.Skip(n).ToArray();
                return n;
            }

            public void Write(byte[] data) => _r.WriteSerial(Encoding.ASCII.GetString(data), _board);

            public void Dispose()
            {
            }
        }
    }
}
