using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kayit-eksik] What is saved is what is opened: every property of a world, a part, a circuit, a library part, an
    /// experiment and the rest set to a value of its own, written and read back; and an analysis's result, which was opened
    /// without its tolerance runs' bounds, its impacts' numbers and its inputs.
    /// </summary>
    public sealed class SavedFilesTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "rw-saved-" + Guid.NewGuid().ToString("N"));

        public SavedFilesTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_folder);
        }

        public void Dispose() => Directory.Delete(_folder, true);

        private string File(string extension) => Path.Combine(_folder, "a" + extension);

        private void Same<T>(int fields, Func<T, T?> through, Action<T>? valid = null, params string[] left) where T : class
        {
            for (int seed = 1; seed <= 3; seed++)
            {
                var fill = new SavedWhole(seed);
                var one = fill.New<T>();
                valid?.Invoke(one);
                Assert.True(fill.Filled >= fields, typeof(T).Name + ": only " + fill.Filled + " properties set");
                var lost = SavedWhole.Lost(one, through(one), typeof(T).Name, left);
                Assert.True(lost.Count == 0, string.Join("\n", lost.Take(20)));
                if (seed == 1) _out.WriteLine(typeof(T).Name + ": " + fill.Filled);
            }
        }

        [Fact]
        public void AWorldAPartAndACircuitComeBackWithEveryProperty()
        {
            Same<WorldDocument>(2000, w => WorldDocument.FromJson(w.ToJson()));
            Same<ModelDocument>(1000, m => ModelDocument.FromJson(m.ToJson()));
            Same<Schematic>(800, c => Schematic.FromJson(c.ToJson()), c => c.Version = Schematic.FormatVersion);
        }

        [Fact]
        public void TheOtherFilesComeBackWithEveryProperty()
        {
            Same<CustomPart>(80, x =>
            {
                x.Save(File(".rwpart"));
                return CustomPart.Load(File(".rwpart"));
            });
            Same<CustomFootprint>(30, x =>
            {
                x.Save(File(".rwfoot"));
                return CustomFootprint.Load(File(".rwfoot"));
            });
            Same<PartLibraryFile>(150, x =>
            {
                x.Save(File(".rwlib"));
                return PartLibraryFile.Load(File(".rwlib"));
            });
            Same<WorldFragment>(600, x => WorldFragment.FromJson(x.ToJson()));
            Same<ExperimentSpec>(40, x => ExperimentSpec.FromJson(x.ToJson()));
            Same<OptimizeSpec>(40, x => OptimizeSpec.FromJson(x.ToJson()));
            Same<InputJournal>(25, x => InputJournal.FromJson(x.ToJson()));
            Same<MeasureGraph>(8, x => MeasureGraph.FromJson(x.ToJson()));
            Same<AnalysisSettings>(50, x => AnalysisSettings.FromJson((JsonObject)JsonNode.Parse(x.ToJson().ToJsonString())!), null, "AnalysisSettings.Inputs");   // (the result's file keeps them beside)
        }

        /// <summary>The project and the world as files: their boards' circuits and code, their parts and their pictures are parts of the file of their own.</summary>
        [Fact]
        public void AProjectAndAWorldFileComeBackWithEveryProperty()
        {
            Same<ProjectPackage>(1000, x =>
            {
                x.Save(File(ProjectPackage.Extension));
                return ProjectPackage.Load(File(ProjectPackage.Extension));
            }, Readable);
            Same<WorldDocument>(3000, x =>
            {
                x.Save(File(WorldDocument.Extension));
                return WorldDocument.Load(File(WorldDocument.Extension));
            }, x =>
            {
                x.Designs.ForEach(d => Readable(d.Package));
                x.Sdk.Behaviors.ForEach(b => b.ObjectId = x.Objects[0].Id);   // (one of an object the world does not have is taken out on opening)
                x.Sdk.ObjectAero.ForEach(a => a.ObjectId = x.Objects[0].Id);
            });

            static void Readable(ProjectPackage x)
            {
                x.Schematic.Version = Schematic.FormatVersion;
                x.Footprints.Clear();   // the file keeps those its parts stand on, and reading them makes them known to every other test: ProjectFootprintTests has them
                foreach (var m in x.Parts.Where(c => c.Module != null)) m.Module!.SchematicJson = new Schematic().ToJson();
            }
        }

        /// <summary>A glass strip a ball breaks: loads, stress, its pieces' stress, the impacts and the breaks, all measured.</summary>
        private static AnalysisResult BrokenGlass()
        {
            var w = new WorldDocument { Title = "Cam" };
            w.Environment.Fracture = true;
            foreach (double x in new[] { -0.12, 0.12 }) w.AddBody("box", 0.02, 0.08, 0.12, new WorldPose { X = x, Z = 0.06 }, "AHŞAP").IsStatic = true;
            var strip = w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = 0.123 }, "CAM");
            w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = 0.004, Z = 0.206 }, "ÇELİK");
            return AnalysisRun.Run(w, new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.2, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false,
                Stress = true, StressObjects = { strip.Id }, StressInstants = 2, StressTargetCells = 200, UncertaintyRuns = 1, TimeStepCheck = true, OrderCheck = true
            });
        }

        [Fact]
        public void AnAnalysisIsOpenedAsItWasSaved()
        {
            var r = BrokenGlass();
            Assert.NotEmpty(r.Stress);
            Assert.NotEmpty(r.PieceStress);
            Assert.NotEmpty(r.Bands);
            Assert.NotNull(r.Breaks);
            Assert.Contains(r.Events, e => e.Data?.ContainsKey("impulse_ns") == true);
            Assert.All(r.HeatFields, f => Assert.True(f.Conductivity > 0));

            // and what this world has none of
            var fill = new SavedWhole(5);
            r.WorldPath = "C:/w/cam.rwworld";
            r.Settings.Inputs = fill.New<InputJournal>();
            r.FlowConvection["govde"] = 12.5;
            r.Serial.Add(fill.New<SerialLine>());
            r.Logic.Add(fill.New<LogicTrack>());
            r.Interrupts.Add(fill.New<InterruptSpan>());
            r.BoardNames["U1"] = "Kart";
            r.DeviceParts["R1"] = "direnç";
            r.Cables.Add(fill.New<CableTrack>());
            r.Lidars.Add(fill.New<LidarTrack>());
            r.Vapour = new VapourTrack();
            r.Vapour.Add(0, Array.Empty<WorldPhysics.VapourParcel>());
            r.Vapour.Add(0.1, Array.Empty<WorldPhysics.VapourParcel>(), new[] { (new Vec3(1, 2, 3), Vec3.UnitZ, 1e-6, "water") });
            r.EnergyAccounts.Add(("bilinmeyen", 1, double.NaN, double.PositiveInfinity, double.NegativeInfinity));   // JSON has no such numbers: the file could not be written
            r.OrderCheck!.LoadRelative = 0.03;
            r.OrderCheck.LoadObject = "Cam";
            r.Save(File(AnalysisResult.Extension));
            _out.WriteLine(new FileInfo(File(AnalysisResult.Extension)).Length / 1024 + " KB, " + r.Bands.Count + " bands, " + r.Events.Count + " events");
            var back = AnalysisResult.Load(File(AnalysisResult.Extension));
            var lost = SavedWhole.Lost(r, back, "R", "R.Costs", "R.Vapour.Steam", "R.Vapour.Solved");   // (the costs are this session's; the solved air's lists are made as long as the frames)
            Assert.True(lost.Count == 0, string.Join("\n", lost.Take(30)));
            Assert.Equal(r.Provenance!.ToJsonString(), back.Provenance!.ToJsonString());
        }

        /// <summary>A film of an opened result goes to its impacts, as one of the run itself; both skipped them all with their places lost.</summary>
        [Fact]
        public void AnOpenedAnalysisHasTheSameMoments()
        {
            var w = new WorldDocument { Title = "Düşen" };
            w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { Z = 0.1 }, "ÇELİK");
            var r = AnalysisRun.Run(w, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.25, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false });
            r.Save(File(AnalysisResult.Extension));
            var back = AnalysisResult.Load(File(AnalysisResult.Extension));
            var was = FilmDirector.MomentsOf(r, w, 0, 1, 5, null, 0.01);
            var now = FilmDirector.MomentsOf(back, w, 0, 1, 5, null, 0.01);
            Assert.NotEmpty(was);
            Assert.True(was[0].Energy > 0);
            Assert.Equal(was.Select(m => (m.Time, m.Kind, m.Energy, m.Speed, m.Point)), now.Select(m => (m.Time, m.Kind, m.Energy, m.Speed, m.Point)));
        }
    }
}
