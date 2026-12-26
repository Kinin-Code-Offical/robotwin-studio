using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [kabuk-hava] Hollow parts in a render's air: a box shell stands in the wind with its walls, and the wind goes through a tube. The air had the shell's floor
    /// alone, a sheet, and the tube as a full cylinder.
    /// </summary>
    public class HollowPartAirTests
    {
        private readonly ITestOutputHelper _out;

        public HollowPartAirTests(ITestOutputHelper output) => _out = output;

        private double Push(Action<WorldDocument> add, double area, string name)
        {
            var w = new WorldDocument();
            w.Environment.WindX = 5;
            add(w);
            var r = AnalysisRun.Run(w, new AnalysisSettings
            {
                // (on the coarsest cells the tube's walls, a cell and a half thick, all but shut it)
                Preset = AnalysisPreset.Custom, Duration = 0.12, OutputRate = 200, Accuracy = AccuracyPreset.Fast, AirAccuracy = AccuracyPreset.Standard, Firmware = false, Aero = true, Aero3D = true
            });
            var late = r.AeroFrames.Skip(r.AeroFrames.Count / 2).ToList();
            double cd = late.Average(f => f.Force.X) / (0.5 * 1.2 * 25 * area);
            _out.WriteLine($"{name}: {cd:F2} of ½ρv²·A, finest cells {r.AeroFrames[^1].Dx * 1000:F1} mm");
            return cd;
        }

        [Fact]
        public void TheEddiesStrengthIsTheFlowsOwnUnlessGiven()
        {
            // [girdap-gucu] a section and a 3D flow each have their own; one that is given (the API's cfd.smagorinsky) holds in both, and is kept with the recording
            var w = new WorldDocument();
            w.Environment.WindX = 5;
            w.AddBody("sphere", 0.05, 0.05, 0.05, new WorldPose { Z = 0.5 }, "PLA").IsStatic = true;
            double Taken(double? strength)
            {
                var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.04, OutputRate = 200, Accuracy = AccuracyPreset.Fast, AirAccuracy = AccuracyPreset.Fast, Firmware = false, Aero = true, Aero3D = true, AeroSmagorinsky = strength };
                Assert.Equal(strength, AnalysisSettings.FromJson(s.ToJson()).AeroSmagorinsky);
                return AnalysisRun.Run(w, s).AeroFrames[^1].Force.X;
            }

            double own = Taken(null), strong = Taken(0.4);
            _out.WriteLine($"own {own:G4} N, 0.4 {strong:G4} N");
            Assert.True(strong > 1.1 * own, $"{strong:G4} N at 0.4, {own:G4} N at its own");
        }

        [Fact]
        public void ABoxShellTakesTheWindWithItsWalls()
        {
            void Box(WorldDocument w, bool hollow)
            {
                var box = w.AddBody("box", 0.12, 0.08, 0.04, new WorldPose { Z = 0.5 }, "ABS");
                box.IsStatic = true;
                if (hollow) (box.Parameters["shell"], box.Parameters["wall"]) = ("true", "0.002");
            }

            double full = Push(w => Box(w, false), 0.08 * 0.04, "a full block"), shell = Push(w => Box(w, true), 0.08 * 0.04, "a box open at its top");
            Assert.InRange(shell / full, 0.8, 1.3);
        }

        [Fact]
        public void TheWindGoesThroughATube()
        {
            void Tube(WorldDocument w, bool hollow)
            {
                var tube = w.AddBody("cylinder", 0.06, 0.06, 0.08, new WorldPose { Z = 0.5, Pitch = 90 }, "ABS");
                tube.IsStatic = true;
                if (hollow) tube.Parameters["tube.wall"] = "0.002";
            }

            double area = Math.PI * 0.03 * 0.03, full = Push(w => Tube(w, false), area, "a full cylinder along the wind"), open = Push(w => Tube(w, true), area, "a tube");
            Assert.InRange(open / full, 0.1, 0.75);
        }

        /// <summary>As the air's cells have it, a wall is a cell and a half thick where it is thinner, into the hollow alone: its outside and its holes stay.</summary>
        [Fact]
        public void ThinWallsThickenIntoTheHollow()
        {
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.12, 0.08, 0.04, new WorldPose(), "ABS");
            (box.Parameters["shell"], box.Parameters["wall"], box.Parameters["holes"]) = ("true", "0.002", "+x");
            var tube = w.AddBody("cylinder", 0.06, 0.06, 0.08, new WorldPose { X = 0.3 }, "ABS");
            (tube.Parameters["tube.wall"], tube.Parameters["tube.bottom"]) = ("0.001", "0.002");
            var runner = new RobotTwin.CoreSim.Automation.WorldRunner(w);
            PartOfWorld(box.Id, 0.12 * 0.08 * 0.04, s => (s.Contains(new Vec3(0.0595, 0.02, 0.02)), s.Contains(new Vec3(0.059, 0, 0.018)), s.Contains(new Vec3(0, 0, 0.02))));
            PartOfWorld(tube.Id, Math.PI * 0.03 * 0.03 * 0.08, s => (s.Contains(new Vec3(0.0295, 0, 0)), false, s.Contains(Vec3.Zero)));

            void PartOfWorld(string id, double full, Func<Solid, (bool Wall, bool Hole, bool Middle)> at)
            {
                var part = AnalysisRun.PartOf(w, runner.Physics!.Scene, id, runner.Physics)!;
                foreach (double cell in new[] { 0.0005, 0.004 })
                {
                    var solid = part.On(cell);
                    _out.WriteLine($"{id}, cells of {cell * 1000} mm: {solid.Bounds.Size * 1000}, {at(solid)}");
                    Assert.True((solid.Bounds.Size - part.Solid.Bounds.Size).Length < 1e-9);
                    Assert.Equal((true, false, false), at(solid));
                }

                Assert.True(part.On(0.05).Contains((part.Solid.Bounds.Min + part.Solid.Bounds.Max) * 0.5));   // smaller than a cell: full
            }
        }
    }
}
