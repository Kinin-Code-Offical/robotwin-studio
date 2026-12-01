using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d19-8] [d16-3] Files the released versions really saved open and run in this one. Fixtures/legacy/&lt;version&gt;
    /// holds every world example and vehicle project as 0.8.0 and 1.7.0 wrote them (saved by those versions' own CoreSim,
    /// built from their tags): each world opens, runs a fifth of a second and saves again, each project opens and its
    /// circuit is checked. A new file format version is guarded below: it needs a migration step and the previous
    /// version's files added here.
    /// </summary>
    public class LegacyFilesTests
    {
        private static string Folder(string version) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy", version);

        public static IEnumerable<object[]> Worlds() =>
            new[] { "v0.8.0", "v1.7.0" }.SelectMany(v => Directory.GetFiles(Folder(v), "*.rwworld").Select(f => new object[] { v, Path.GetFileName(f) }));

        public static IEnumerable<object[]> Projects() =>
            new[] { "v0.8.0", "v1.7.0" }.SelectMany(v => Directory.GetFiles(Folder(v), "*.rwproj").Select(f => new object[] { v, Path.GetFileName(f) }));

        [Theory]
        [MemberData(nameof(Worlds))]
        public void AWorldAnOlderVersionSavedOpensRunsAndSavesAgain(string version, string file)
        {
            var world = WorldDocument.Load(Path.Combine(Folder(version), file));
            Assert.NotEmpty(world.Objects);
            using (var r = new WorldRunner(world, new RunnerOptions { Firmware = false }))
            {
                r.Step(0.2);
                Assert.False(r.Halted, $"{version}/{file}: {r.HaltReason}");
                Assert.True(r.Time > 0.19, $"{version}/{file}: {r.Time}");
            }

            string again = Path.Combine(Path.GetTempPath(), "legacy-" + Guid.NewGuid().ToString("N") + ".rwworld");
            try
            {
                world.Save(again);
                var back = WorldDocument.Load(again);
                Assert.Equal(world.Objects.Count, back.Objects.Count);
                Assert.Equal(world.Cables.Count, back.Cables.Count);
                Assert.Equal(world.Joints.Count, back.Joints.Count);
            }
            finally
            {
                if (File.Exists(again)) File.Delete(again);
            }
        }

        [Theory]
        [MemberData(nameof(Projects))]
        public void AProjectAnOlderVersionSavedOpensAndItsCircuitChecks(string version, string file)
        {
            var project = ProjectPackage.Load(Path.Combine(Folder(version), file));
            Assert.NotEmpty(project.Schematic.Parts);
            var violations = ElectricalRulesChecker.Check(project.Schematic, PartLibrary.Default);
            Assert.DoesNotContain(violations, v => v.Code == "unknown-part");
        }

        [Fact]
        public void ANewFormatVersionComesWithItsMigrationAndTheOldFiles()
        {
            // Raising one of these: add the step that reads the old version, and its files under Fixtures/legacy.
            Assert.Equal(1, WorldDocument.FormatVersion);
            Assert.Equal(2, ProjectPackage.FormatVersion);
            Assert.True(Directory.GetFiles(Folder("v0.8.0")).Length >= 20);
        }
    }
}
