using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[proje-donusturme] An older version's document: its version read, and what this version's form changes.</summary>
    public class ProjectUpgradeTests
    {
        [Theory]
        [InlineData("0.12.0", "0.13.0", true)]
        [InlineData("0.13.0", "0.13.0", false)]
        [InlineData("0.13.1", "0.13.0", false)]
        [InlineData("0.9.4", "0.13.0", true)]
        [InlineData("0.13.0-beta", "0.13.0+abc", false)]
        public void Versions_are_compared_by_number(string saved, string current, bool older) =>
            Assert.Equal(older, ProjectUpgrade.IsOlder(saved, current));

        [Fact]
        public void A_world_from_an_older_version_says_what_its_new_form_drops_and_adds()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-upgrade-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "eski" + WorldDocument.Extension);
                var w = new WorldDocument { Title = "Eski" };
                w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.05 });
                w.Save(path);
                Assert.Null(ProjectUpgrade.Check(path, RobotWinFormats.AppVersion));   // this version's own file: nothing to convert

                // as an older version wrote it: its manifest's version, a field this version does not know, one it writes
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    var manifest = JsonNode.Parse(Read(zip, "manifest.json"))!;
                    manifest["appVersion"] = "0.10.0";
                    Write(zip, "manifest.json", manifest.ToJsonString());
                    var world = JsonNode.Parse(Read(zip, "world.json"))!.AsObject();
                    world["oldSetting"] = 3;
                    world.Remove("roomLight");
                    Write(zip, "world.json", world.ToJsonString());
                }

                Assert.Equal("0.10.0", ProjectUpgrade.SavedWith(path));
                var report = ProjectUpgrade.Check(path, "0.13.0");
                Assert.NotNull(report);
                Assert.Equal("0.10.0", report!.SavedWith);
                Assert.Contains("oldSetting", report.DroppedFields);
                Assert.Contains("roomLight", report.AddedFields);
                Assert.True(report.Dropped >= 1 && report.Added >= 1);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>An older version's file that this one writes the same way is not converted: no notice, no change mark, no copy aside.</summary>
        [Fact]
        public void An_older_file_in_the_same_form_is_not_a_conversion()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-upgrade-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string world = Path.Combine(dir, "aynı" + WorldDocument.Extension);
                var w = new WorldDocument { Title = "Aynı" };
                w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.05 });
                w.Save(world);
                string project = Path.Combine(dir, "aynı" + RobotWinFormats.ProjectExtension);
                var package = new ProjectPackage();
                package.Schematic.AddPart(RobotTwin.CoreSim.Design.PartLibrary.Default, "res-470", new RobotTwin.CoreSim.Design.GridPoint(10, 10));
                package.Save(project);
                foreach (string path in new[] { world, project })
                {
                    using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                    {
                        var manifest = JsonNode.Parse(Read(zip, "manifest.json"))!;
                        manifest["appVersion"] = "0.10.0";
                        Write(zip, "manifest.json", manifest.ToJsonString());
                    }

                    Assert.Equal("0.10.0", ProjectUpgrade.SavedWith(path));
                    Assert.Null(ProjectUpgrade.Check(path, RobotWinFormats.AppVersion));
                }
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private static string Read(ZipArchive zip, string name)
        {
            using var r = new StreamReader(zip.GetEntry(name)!.Open());
            return r.ReadToEnd();
        }

        private static void Write(ZipArchive zip, string name, string text)
        {
            zip.GetEntry(name)?.Delete();
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(text);
        }
    }
}
