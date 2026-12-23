using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Debug;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [per-surec] The run as a host with its own work uses it (the app's window): taken in pieces that end where the host
    /// says, its boards side by side, their states, and what an event is about.
    /// </summary>
    public class RunnerHostTests
    {
        private static string Hex => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "servo-arm-debug.hex"));

        /// <summary>What a run stands at, by its bits: the bodies, the circuit, what its boards printed.</summary>
        private static string Digest(WorldRunner r)
        {
            var sb = new StringBuilder();
            void Put(double v) => sb.Append(BitConverter.DoubleToInt64Bits(v)).Append(' ');
            Put(r.Time);
            foreach (var b in r.Physics!.Scene.Bodies)
            {
                Put(b.Position.X);
                Put(b.Position.Z);
                Put(b.Orientation.W);
                Put(b.Velocity.Z);
            }

            foreach (var s in r.Simulator!.Signals.OrderBy(s => s.Key, StringComparer.Ordinal)) Put(s.Value);
            foreach (var s in r.ReadSerial(null, false).OrderBy(s => s.Key, StringComparer.Ordinal)) sb.Append(s.Key).Append('=').Append(s.Value);
            return sb.ToString();
        }

        private static WorldDocument Arm()
        {
            var w = WorldCatalog.Build("servo-arm", PartLibrary.Default)!;
            var uno = w.Objects.Single(o => o.Name.Contains("Uno"));
            uno.Firmware = new FirmwareSource { Hex = Hex };
            return w;
        }

        /// <summary>A step ended after any of its slices and gone on with is the run of one step: the bodies and the ropes left running between pieces too.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARunTakenInPiecesIsTheSameRun(bool bodiesBeside)
        {
            RunnerOptions Options() => new RunnerOptions { RopesBeside = true, SideBySide = bodiesBeside };
            using var whole = new WorldRunner(Arm(), Options());
            using var pieces = new WorldRunner(Arm(), Options());
            const double seconds = 0.3;
            whole.Step(seconds);
            var random = new Random(5);
            long slices = (long)Math.Round(seconds / pieces.Slice), done = 0;
            int calls = 0;
            while (done < slices)
            {
                int left = random.Next(1, 40);
                double covered = pieces.Step((slices - done) * pieces.Slice, () => --left == 0, settle: false);
                done += (long)Math.Round(covered / pieces.Slice);
                calls++;
            }

            pieces.Settle();
            Assert.True(calls > 50, $"{calls} pieces");
            Assert.NotEmpty(whole.ReadSerial(null, false).Values.Single());
            Assert.Equal(Digest(whole), Digest(pieces));
        }

        private sealed class NeverStops : IMcuDebugHook
        {
            public bool ShouldStop(int pc) => false;
        }

        /// <summary>From four Unos on, their slices run side by side: the run and what each printed come out as one board after the other.</summary>
        [Fact]
        public void ManyUnosSideBySideRunAsOneAfterTheOther()
        {
            WorldRunner Built(bool oneByOne)
            {
                var w = new WorldDocument();
                for (int i = 0; i < WorldSizes; i++)
                {
                    var uno = w.AddComponent(PartLibrary.Default, "arduino-uno", new WorldPose { X = 0.15 * i });
                    uno.Firmware = new FirmwareSource { Hex = Hex };
                }

                var r = new WorldRunner(w, new RunnerOptions());
                // a board a debugger watches has to be able to stop the circuit: those run in turn
                if (oneByOne) foreach (var b in r.Boards) b.Avr!.Mcu.DebugHook = new NeverStops();
                return r;
            }

            using var beside = Built(false);
            using var row = Built(true);
            var said = new List<string>();
            beside.SerialWritten += (b, text) => said.Add(b.RefDes + text);
            var saidInRow = new List<string>();
            row.SerialWritten += (b, text) => saidInRow.Add(b.RefDes + text);
            beside.Step(0.25);
            row.Step(0.25);
            Assert.Equal(WorldSizes, beside.ReadSerial(null, false).Count(s => s.Value.Length > 0));
            Assert.Equal(Digest(row), Digest(beside));
            Assert.Equal(saidInRow, said);   // in the boards' order, slice by slice
        }

        private const int WorldSizes = SimRunner.ParallelBoardsFrom + 1;

        [Fact]
        public void EachBoardSaysHowItsProgramFared()
        {
            var w = new WorldDocument();
            WorldObject Board(string part, FirmwareSource? code)
            {
                var o = w.AddComponent(PartLibrary.Default, part, new WorldPose { X = 0.15 * w.Objects.Count });
                o.Firmware = code;
                return o;
            }

            var runs = Board("arduino-uno", new FirmwareSource { Hex = Hex });
            var empty = Board("arduino-uno", null);
            var broken = Board("arduino-uno", new FirmwareSource { Hex = ":nothex" });
            var unbuilt = Board("arduino-uno", new FirmwareSource { Source = "void setup() {}\nvoid loop() {}\n" });
            var esp = Board("esp32-devkitc", null);

            using (var r = new WorldRunner(w, new RunnerOptions { AvrBuilder = (_, _) => null }))
            {
                string State(WorldObject o) => r.Boards.Single(b => b.ObjectId == o.Id).State;
                Assert.Equal(BoardInfo.Runs, State(runs));
                Assert.Equal(BoardInfo.NoCode, State(empty));
                Assert.Equal(BoardInfo.LoadFailed, State(broken));
                Assert.Equal(BoardInfo.BuildFailed, State(unbuilt));
                Assert.Equal(BoardInfo.NoCode, State(esp));
                Assert.Equal(new[] { runs.Id }, r.Boards.Where(b => b.Running).Select(b => b.ObjectId));
                Assert.Equal("running", r.Boards[0].ToJson()["state"]!.GetValue<string>());
                r.Reset();
                Assert.Equal(BoardInfo.Runs, State(runs));
            }

            using var off = new WorldRunner(w, new RunnerOptions { Firmware = false });
            Assert.All(off.Boards, b => Assert.Equal(BoardInfo.Off, b.State));
        }

        /// <summary>A part that burns says which device of the circuit it is, for a host that marks its object.</summary>
        [Fact]
        public void AFailureNamesTheCircuitsDevice()
        {
            var w = new WorldDocument();
            var cell = w.AddComponent(PartLibrary.Default, "bat-9v", new WorldPose());
            var led = w.AddComponent(PartLibrary.Default, "led", new WorldPose { X = 0.1 });
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "+" }, new CableEnd { ObjectId = led.Id, Pin = "A" });
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "-" }, new CableEnd { ObjectId = led.Id, Pin = "K" });
            using var r = new WorldRunner(w, new RunnerOptions());
            r.Step(2);
            var burnt = r.DrainEvents().First(e => e.Kind == RunnerEventKind.Failure);
            Assert.True(burnt.OfCircuit);
            Assert.StartsWith(led.Id, burnt.ObjectId);
            Assert.Contains(led.Id, r.Failed);
        }

        /// <summary>What time it is in the world is the run's own: given, or the computer's when the run is built, and the same after a reset.</summary>
        [Fact]
        public void TheWorldsClockIsTheRunsOwn()
        {
            const double noon = 1_790_000_000;
            var w = WorldCatalog.Build("esp32-internet", PartLibrary.Default)!;
            double Served(WorldRunner r) => r.Radio!.Servers.Single().EpochAtStart;
            using (var r = new WorldRunner(w, new RunnerOptions { Firmware = false, Clock = noon }))
            {
                Assert.Equal(noon, Served(r));
                r.Step(0.01);
                r.Reset();
                Assert.Equal(noon, Served(r));
            }

            double before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
            using var now = new WorldRunner(w, new RunnerOptions { Firmware = false });
            Assert.InRange(Served(now), before, before + 60);
            Assert.Equal(now.Clock, Served(now));
        }

        /// <summary>A render replaying a run's inputs starts at that run's time, and keeps it with its settings.</summary>
        [Fact]
        public void ARecordKeepsTheTimeItsRunStartedAt()
        {
            var journal = InputJournal.FromJson(new InputJournal { Clock = 1_790_000_000.125 }.ToJson());
            Assert.Equal(1_790_000_000.125, journal.Clock);
            var w = new WorldDocument();
            w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.05 }, "PLA");
            RobotTwin.CoreSim.Analysis.AnalysisSettings Settings(InputJournal? inputs) =>
                new RobotTwin.CoreSim.Analysis.AnalysisSettings { Duration = 0.02, OutputRate = 200, Accuracy = RobotTwin.CoreSim.Analysis.AccuracyPreset.Fast, Inputs = inputs };
            Assert.Equal(1_790_000_000.125, RobotTwin.CoreSim.Analysis.AnalysisRun.Run(w, Settings(journal)).Settings.Clock);
            var fresh = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(w, Settings(null)).Settings;
            Assert.NotNull(fresh.Clock);
            Assert.Equal(fresh.Clock, RobotTwin.CoreSim.Analysis.AnalysisSettings.FromJson(fresh.ToJson()).Clock);
        }

        [Fact]
        public void TheKeptFlashIsSaidInBothLanguages()
        {
            var flash = new BoardFlash { Fast = new Dictionary<string, string> { ["nvs/sayac"] = "1", ["eeprom"] = "AA==", ["nvs/wifi.sta"] = "x" } };
            Assert.Equal("1 NVS anahtarı, EEPROM, kayıtlı Wi-Fi ağı", flash.Summary());
            Assert.Equal(new[] { "1 NVS key", "EEPROM", "a saved Wi-Fi network" }, flash.SummaryParts(true));
        }
    }
}
