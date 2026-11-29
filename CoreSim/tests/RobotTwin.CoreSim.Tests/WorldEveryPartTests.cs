using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// Every part of the library as a world holds it: put down on its own on the ground, built into the world's circuit
    /// and bodies and run for a moment. What the part library lists the World page lets one place, so each must stand up
    /// there without an error, a failure or a crash of its own (a part left alone may warn: a board without code, a
    /// motor without a driver).
    /// </summary>
    public class WorldEveryPartTests
    {
        private readonly ITestOutputHelper _out;

        public WorldEveryPartTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void EveryPresetStandsAloneInAWorld()
        {
            var lib = PartLibrary.Default;
            var failures = new List<string>();
            int ran = 0;
            foreach (var preset in lib.Presets)
            {
                try
                {
                    var w = new WorldDocument();
                    w.AddComponent(lib, preset.Id, new WorldPose());
                    using var runner = new WorldRunner(w);
                    runner.Step(0.05);
                    var bad = runner.DrainEvents().Where(e => e.Kind == RunnerEventKind.Failure).ToList();
                    if (bad.Count > 0) failures.Add($"{preset.Id}: " + string.Join("; ", bad.Select(e => $"[{e.Time:0.000}] {e.Source}: {e.Message}")));
                    ran++;
                }
                catch (Exception ex)
                {
                    failures.Add($"{preset.Id}: {ex.GetType().Name}: {ex.Message}");
                }
            }

            _out.WriteLine($"{ran} of {lib.Presets.Count} presets ran in a world");
            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }
    }
}
