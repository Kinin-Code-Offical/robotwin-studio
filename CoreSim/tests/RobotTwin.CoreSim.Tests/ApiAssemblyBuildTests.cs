using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[montaj-kur-api] A project's assembly put together from its circuit through the API, and kept up to date with it.</summary>
    public sealed class ApiAssemblyBuildTests : IDisposable
    {
        private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "rw-apimontaj-" + Guid.NewGuid().ToString("N"))).FullName;

        public void Dispose() => Directory.Delete(_dir, true);

        private static JsonNode Ok(ApiSession s, string method, object? p = null)
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Call(ApiSession s, string method, object? p) => JsonNode.Parse(s.Handle(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = System.Text.Json.JsonSerializer.SerializeToNode(p ?? new { })
        }.ToJsonString())!)!;

        private static object Op(string op, string? part = null, string? a = null, string? b = null, string? net = null, string? @ref = null) =>
            part != null ? new { op, part } : a != null ? new { op, a, b, net } : (object)new { op, @ref };

        /// <summary>The draft as a file, read back.</summary>
        private ProjectPackage Saved(ApiSession s, string name = "taslak")
        {
            string path = Path.Combine(_dir, name + ".rwproj");
            Ok(s, "circuit.save", new { path });
            return ProjectPackage.Load(path);
        }

        private static void Lamp(ApiSession s, string title)
        {
            Ok(s, "circuit.new", new { title });
            Ok(s, "circuit.edit", new { ops = new[] {
                Op("add_part", "bat-9v"), Op("add_part", "resistor"), Op("add_part", "led5-red"),
                Op("connect", a: "BT1.+", b: "R1.A", net: "VBAT"), Op("connect", a: "R1.B", b: "D1.A", net: "LED"), Op("connect", a: "D1.K", b: "BT1.-", net: "GND") } });
        }

        private static WorldDocument Montaj(ProjectPackage p) => WorldDocument.FromBytes(p.Montaj!);

        [Fact]
        public void ACircuitIsPutTogetherAsTheAppPutsItAndASecondCallChangesNothing()
        {
            using var s = new ApiSession();
            Lamp(s, "Lamba");
            var r = Ok(s, "assembly.sync");
            Assert.True((bool)r["changed"]!);
            Assert.Equal(3, (int)r["added"]!);
            Assert.Equal(3, (int)r["objects"]!);
            Assert.True((int)r["cables_added"]! > 0);
            Assert.True((bool)r["projects"]![0]!["own"]!);
            Assert.Equal("Lamba", (string)r["projects"]![0]!["title"]!);

            var saved = Saved(s);
            var made = Montaj(saved);
            WorldDocument app;
            using (NewNames.In(true)) app = ProjectAssembly.Build(saved, PartLibrary.Default);   // [adsiz-adlar] the app names its parts in its own language
            Assert.True(made.IsAssembly);
            Assert.Equal(saved.Schematic.ProjectId, made.ProjectId);
            string Row(WorldObject o) => FormattableString.Invariant($"{o.Name} {o.ProjectRef} {o.Pose.X:F6} {o.Pose.Y:F6} {o.Pose.Z:F6}");
            Assert.Equal(app.Objects.Select(Row), made.Objects.Select(Row));
            Assert.Equal(app.Cables.Select(c => c.ProjectNet), made.Cables.Select(c => c.ProjectNet));

            var again = Ok(s, "assembly.sync");
            Assert.False((bool)again["changed"]!);
            Assert.Equal(saved.Montaj, Saved(s).Montaj);
        }

        [Fact]
        public void ItFollowsTheCircuitAndWhatWasMovedInItStays()
        {
            using var s = new ApiSession();
            Lamp(s, "Lamba");
            Ok(s, "assembly.sync");
            var battery = Ok(s, "assembly.open")["objects"]!.AsArray().Single(o => ((string)o!["name"]!).StartsWith("BT1", StringComparison.Ordinal))!;
            Ok(s, "world.edit", new { ops = new object[] { new { op = "set", id = (string)battery["id"]!, position = new[] { 0.5, 0.25, 0.02 } } } });
            Ok(s, "assembly.save");

            Ok(s, "circuit.edit", new { ops = new[] { Op("remove", @ref: "D1"), Op("add_part", "buzzer-5v") } });
            var look = Ok(s, "assembly.sync", new { dry_run = true });
            Assert.Equal((1, 1), ((int)look["added"]!, (int)look["removed"]!));
            Assert.Equal(3, Montaj(Saved(s)).Objects.Count(o => o.Name.StartsWith("BT1", StringComparison.Ordinal) || o.Name.StartsWith("R1", StringComparison.Ordinal) || o.Name.StartsWith("D1", StringComparison.Ordinal)));

            var r = Ok(s, "assembly.sync");
            Assert.Equal((1, 1), ((int)r["added"]!, (int)r["removed"]!));
            Assert.Equal("D1", (string)r["left"]![0]!["ref"]!);
            Assert.False((bool)r["left"]![0]!["on_pcb"]!);
            var made = Montaj(Saved(s));
            Assert.DoesNotContain(made.Objects, o => o.Name.StartsWith("D1", StringComparison.Ordinal));
            Assert.Equal(0.5, made.Objects.Single(o => o.Name.StartsWith("BT1", StringComparison.Ordinal)).Pose.X, 9);

            // taken back and done again as any edit of the draft
            Ok(s, "edit.undo");
            Assert.Contains(Montaj(Saved(s)).Objects, o => o.Name.StartsWith("D1", StringComparison.Ordinal));
            Ok(s, "edit.redo");
            Assert.DoesNotContain(Montaj(Saved(s)).Objects, o => o.Name.StartsWith("D1", StringComparison.Ordinal));
        }

        [Theory]
        [InlineData("obstacle-avoider")]
        [InlineData("line-follower")]
        public void AReadyVehicleIsPutTogetherOnItsChassis(string example)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new { example, firmware = false });
            Ok(s, "circuit.open");   // the loaded vehicle's own circuit
            var r = Ok(s, "assembly.sync");
            Assert.True((bool)r["vehicle"]!);
            Assert.True((int)r["joints"]! >= 4, r.ToJsonString());
            Assert.Empty(r["notes"]!.AsArray());
            Assert.False((bool)Ok(s, "assembly.sync")["changed"]!);
            var opened = Ok(s, "assembly.open");
            Assert.Equal((int)r["objects"]!, opened["objects"]!.AsArray().Count);
            Ok(s, "sim.step", new { dt = 0.05 });
        }

        [Fact]
        public void AskedWhatWouldChangeItLeavesTheDraftAsItWas()
        {
            using var s = new ApiSession();
            Lamp(s, "Lamba");
            var r = Ok(s, "assembly.sync", new { dry_run = true });
            Assert.Equal(3, (int)r["added"]!);
            Assert.Null(Saved(s).Montaj);
        }

        [Fact]
        public void AnotherProjectComesInBesideItAndGoesOutAgain()
        {
            using var s = new ApiSession();
            Lamp(s, "Zil");
            Saved(s, "zil");
            Lamp(s, "Lamba");
            Ok(s, "assembly.sync");
            var alone = Saved(s).Montaj;
            string path = Path.Combine(_dir, "zil.rwproj");

            var r = Ok(s, "assembly.add", new { path });
            Assert.Equal(3, (int)r["added"]!);
            Assert.Equal(6, (int)r["objects"]!);
            var other = r["projects"]!.AsArray().Single(p => !(bool)p!["own"]!)!;
            Assert.Equal(("Zil", true), ((string)other["title"]!, (bool)other["found"]!));
            Assert.False((bool)Ok(s, "assembly.sync")["changed"]!);

            // its file gone, the assembly keeps what it has of it and says so
            File.Move(path, path + ".yok");
            var missing = Ok(s, "assembly.sync");
            Assert.False((bool)missing["changed"]!);
            Assert.False((bool)missing["projects"]!.AsArray().Single(p => !(bool)p!["own"]!)!["found"]!);

            var gone = Ok(s, "assembly.remove", new { project = "Zil" });
            Assert.Equal((3, 3), ((int)gone["removed"]!, (int)gone["objects"]!));
            Assert.Equal(Names(alone!), Names(Saved(s).Montaj!));

            static string[] Names(byte[] w) => WorldDocument.FromBytes(w).Objects.Select(o => o.Name).ToArray();
        }

        [Theory]
        [InlineData("assembly.sync", "{\"form\":\"flat\"}", "form")]
        [InlineData("assembly.add", "{\"path\":\"yok.rwproj\"}", null)]
        [InlineData("assembly.remove", "{\"project\":\"Yok\"}", null)]
        [InlineData("assembly.sync", "{\"dryrun\":true}", "dryrun")]
        public void WhatItCannotDoIsRefusedAndTheAssemblyStays(string method, string p, string? param)
        {
            using var s = new ApiSession();
            Lamp(s, "Lamba");
            Ok(s, "assembly.sync");
            var before = Saved(s).Montaj;
            var error = Call(s, method, JsonNode.Parse(p))["error"];
            Assert.NotNull(error);
            if (param != null) Assert.Equal(param, (string?)error!["data"]?["param"]);
            Assert.Equal(before, Saved(s).Montaj);
        }

        [Fact]
        public void ItsOwnProjectIsNotAddedToIt()
        {
            using var s = new ApiSession();
            Lamp(s, "Lamba");
            Ok(s, "assembly.sync");
            Saved(s, "kendi");
            var error = Call(s, "assembly.add", new { path = Path.Combine(_dir, "kendi.rwproj") })["error"];
            Assert.Contains("assembly.sync", (string)error!["message"]!);
        }
    }
}
