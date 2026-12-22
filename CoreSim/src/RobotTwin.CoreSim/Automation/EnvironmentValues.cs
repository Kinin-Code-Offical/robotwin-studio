using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-ortam] What a world's environment can be set to from outside the app (world.load's environment, an experiment's
    /// "environment.Setting"): the least and the most of each number, and the words of those that are told in words. A room at −500 °C,
    /// a friction below nothing and a track called "ovall" were taken, and the world ran on them.
    /// </summary>
    public static class EnvironmentValues
    {
        private static readonly Dictionary<string, (double Least, double Most)> Limits = new Dictionary<string, (double, double)>(StringComparer.Ordinal)
        {
            [nameof(WorldSpec.Width)] = (0.1, 1e5), [nameof(WorldSpec.Depth)] = (0.1, 1e5), [nameof(WorldSpec.WallHeight)] = (0.01, 100),
            [nameof(WorldSpec.Friction)] = (0, 10),
            [nameof(WorldSpec.Gravity)] = (-WorldSpec.MaxGravity, WorldSpec.MaxGravity),
            [nameof(WorldSpec.AmbientC)] = (-190, 2000),   // where air is still a gas, and the hottest furnace
            [nameof(WorldSpec.AirDensity)] = (0, 2000),    // the void … a world under water
            [nameof(WorldSpec.WindX)] = (-1000, 1000), [nameof(WorldSpec.WindY)] = (-1000, 1000), [nameof(WorldSpec.WindZ)] = (-1000, 1000),
            [nameof(WorldSpec.Gust)] = (0, 1000),
            [nameof(WorldSpec.TrackScale)] = (0.01, 1000), [nameof(WorldSpec.LineWidth)] = (1e-4, 10),
            [nameof(WorldSpec.StartX)] = (-1e6, 1e6), [nameof(WorldSpec.StartY)] = (-1e6, 1e6),
            [nameof(WorldSpec.StepTolerance)] = (1e-6, 1),   // what a run holds it within
        };

        private static readonly Dictionary<string, string[]> Words = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [nameof(WorldSpec.Track)] = new[] { "none", "oval", "eight", "custom" },
            [nameof(WorldSpec.StepMode)] = new[] { "fixed", "adaptive" },
        };

        /// <summary>The least and the most a setting takes; any finite number when nothing is told of it.</summary>
        public static (double Least, double Most) Range(string setting) => Limits.TryGetValue(setting, out var l) ? l : (-1e300, 1e300);

        /// <summary>The words a setting is one of; null when it takes any text.</summary>
        public static IReadOnlyList<string>? WordsOf(string setting) => Words.TryGetValue(setting, out var w) ? w : null;

        /// <summary>The setting's own word for the one given ("Oval" is "oval"), or null when it is none of them.</summary>
        public static string? Word(string setting, string given) =>
            WordsOf(setting) is { } words ? words.FirstOrDefault(w => string.Equals(w, given.Trim(), StringComparison.OrdinalIgnoreCase)) : given;

        /// <summary>A floor's material: one the physics has values for.</summary>
        public static bool IsMaterial(string name) => Analysis.Fem.StructuralMaterial.IsKnown(name) || Materials.IsKnown(name);
    }
}
