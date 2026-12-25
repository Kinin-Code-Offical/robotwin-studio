using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[api-ortam] world.load's "environment" (a world's) and "arena" (a vehicle project's), each value checked before the world takes it.</summary>
    public sealed partial class ApiSession
    {
        /// <summary>What world.load was given and did not use, or may have been meant otherwise; told in its answer's warnings.</summary>
        private List<string>? _loadNotes;

        private void ApplyEnvironment(WorldDocument world, JsonObject p)
        {
            LocalServersOnly(world);
            TakeScripts(world);   // [davranis-api]
            if (J.Get(p, "environment") is JsonObject e) SetEnvironment(world, e, note => (_loadNotes ??= new List<string>()).Add(note));
        }

        /// <summary>[cevre-api] A world's settings as world.load's "environment" and world.edit's edit of that name give them; what is left out stays.</summary>
        private static void SetEnvironment(WorldDocument world, JsonObject e, Action<string> note)
        {
            // [api-fields] a mistyped field ("ambient") was left out and the world ran at its own; any other of the world's
            // settings an experiment can vary (air_density, wind_x … or their names as written, AirDensity) is taken too,
            // where it was left out silently before
            var named = WorldSurroundings.Groups.Concat(new[] { "humidity", "clear_obstacles", "obstacles" }).ToArray();
            var settable = typeof(WorldSpec).GetProperties()
                .Where(pr => pr.CanWrite && (pr.PropertyType == typeof(double) || pr.PropertyType == typeof(double?) || pr.PropertyType == typeof(bool) || pr.PropertyType == typeof(string)))
                .ToDictionary(pr => SnakeCase(pr.Name), pr => pr, StringComparer.Ordinal);
            var asWritten = new JsonObject();
            foreach (var kv in e) asWritten[named.Contains(kv.Key) ? kv.Key : SnakeCase(kv.Key)] = kv.Value?.DeepClone();
            ApiException.OnlyFields(asWritten, "'environment'", named.Concat(settable.Keys).ToArray());
            var env = world.Environment;
            foreach (var kv in asWritten)
            {
                if (named.Contains(kv.Key) || !settable.TryGetValue(kv.Key, out var prop)) continue;
                var (least, most) = EnvironmentValues.Range(prop.Name);
                object? value = prop.PropertyType == typeof(double?) ? J.Num(asWritten, kv.Key, least, most)   // null: the world works it out
                    : prop.PropertyType == typeof(double) ? (object)(J.Num(asWritten, kv.Key, least, most) ?? throw ApiException.BadParam(kv.Key, "a number"))
                    : prop.PropertyType == typeof(bool) ? J.Bool(asWritten, kv.Key, false)
                    : EnvironmentWord(prop.Name, kv.Key, J.Str(asWritten, kv.Key));
                prop.SetValue(env, value);
            }

            // [sonsuz-taban] a new world's ground is endless: walls or a size asked of it are a bounded floor's, unless it is said to be endless
            if (J.Has(asWritten, "endless"))
            {
                if (env.Endless && J.Bool(asWritten, "walls", false)) throw ApiException.BadParam("walls", "an endless ground has no edge for walls to stand on");
            }
            else if (J.Bool(asWritten, "walls", false) || J.Has(asWritten, "width") || J.Has(asWritten, "depth")) env.Endless = false;

            if (J.Has(asWritten, "gravity") && env.Gravity < 0)
                note("'gravity' is how hard things are drawn down (9.81 on the Earth): below 0 they are drawn up");
            WorldSurroundings.Set(world, asWritten);
            // [vapour] the room's relative humidity (0 … 1): evaporation, dew and mist follow it; a world built here had none (0)
            if (J.Num(asWritten, "humidity", 0, 1) is { } rh) world.Sdk.Atmosphere.Humidity = rh;
            if (J.Bool(asWritten, "clear_obstacles", false)) env.Obstacles.Clear();
            if (J.Get(asWritten, "obstacles") is not { } raw) return;
            if (!(raw is JsonArray obstacles)) throw ApiException.BadParam("obstacles", "expected a list of obstacles");
            for (int i = 0; i < obstacles.Count; i++) env.Obstacles.Add(ObstacleOf(obstacles[i], "obstacles[" + i + "]"));
        }

        private static string? EnvironmentWord(string setting, string param, string? given)
        {
            if (string.IsNullOrWhiteSpace(given)) return setting is nameof(WorldSpec.FloorMaterial) or nameof(WorldSpec.StepMode) ? null : setting == nameof(WorldSpec.Track) ? "none" : string.Empty;
            if (setting == nameof(WorldSpec.FloorMaterial))
                return EnvironmentValues.IsMaterial(given!) ? given : throw ApiException.UnknownMaterial(given!, Analysis.Fem.StructuralMaterial.Names.Concat(Materials.Names), param);
            return EnvironmentValues.Word(setting, given!) ?? throw ApiException.UnknownName(param.Replace('_', ' '), given!, EnvironmentValues.WordsOf(setting)!, param, "invalid_param");
        }

        private static WorldObstacle ObstacleOf(JsonNode? raw, string at)
        {
            if (!(raw is JsonObject o)) throw ApiException.BadParam(at, "expected an obstacle ({x, y, size_x, size_y, height})");
            ApiException.OnlyFields(o, at, "x", "y", "size_x", "size_y", "height");   // a world stands them on its floor, as boxes; any other shape is a body (world.edit)
            return new WorldObstacle
            {
                X = J.Num(o, "x", -1e6, 1e6) ?? 0, Y = J.Num(o, "y", -1e6, 1e6) ?? 0,
                SizeX = J.Num(o, "size_x", 1e-4, 1e5) ?? 0.2, SizeY = J.Num(o, "size_y", 1e-4, 1e5) ?? 0.2, Height = J.Num(o, "height", 1e-4, 1e5) ?? 0.15
            };
        }

        /// <summary>world.load "arena" for vehicles: oval, eight, obstacles, empty … (the Montaj page's arenas).</summary>
        private static void ApplyArena(Schematic sch, JsonObject p)
        {
            if (!(J.Str(p, "arena") is { } arena) || sch.Assembly == null) return;
            var names = sch.Assembly.World != null ? Arena.PresetNames.Append("custom").ToArray() : Arena.PresetNames.ToArray();
            sch.Assembly.Arena = names.FirstOrDefault(n => string.Equals(n, arena.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.UnknownName("arena", arena, names, "arena", "invalid_param");
        }

        /// <summary>
        /// [api-ortam] A setting of world.load that what was loaded has no use for is told: a line follower loaded as a vehicle with
        /// {gravity: 1.62} ran on the Earth, and said nothing.
        /// </summary>
        private void NoteUnused(SimRunner runner, JsonObject p)
        {
            void Note(string name, string why)
            {
                if (J.Has(p, name)) (_loadNotes ??= new List<string>()).Add("'" + name + "' was not used: " + why);
            }

            string kind = runner is WorldRunner ? "a world" : runner is VehicleRunner ? "a vehicle project" : "a circuit";
            if (!(runner is WorldRunner)) Note("environment", "it is a world's, and this is " + kind + (runner is VehicleRunner ? " (its ground is its 'arena'; an example is loaded as a world with world: true)" : string.Empty));
            if (!(runner is VehicleRunner)) Note("arena", "it is a vehicle project's, and this is " + kind + (runner is WorldRunner ? " (its ground is set in 'environment')" : string.Empty));
            if (runner is WorldRunner) Note("ambient", "it is a circuit's or a vehicle's, and this is a world (its room is 'environment': {ambient_c})");
            if (runner is VehicleRunner { Schematic: { Assembly: { Arena: "custom", World: { } } } }) Note("ambient", "this vehicle stands in a world of its own, which says how warm it is");
        }
    }
}
