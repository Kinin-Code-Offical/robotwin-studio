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
        /// <param name="vehicle">[arac-alani] They are a vehicle's own ground's: it has things of any shape and an uneven ground of its own, and no moist air.</param>
        private static void SetEnvironment(WorldDocument world, JsonObject e, Action<string> note, bool vehicle = false)
        {
            // [api-fields] a mistyped field ("ambient") was left out and the world ran at its own; any other of the world's
            // settings an experiment can vary (air_density, wind_x … or their names as written, AirDensity) is taken too,
            // where it was left out silently before
            var named = WorldSurroundings.Groups.Concat(new[] { "clear_obstacles", "obstacles", "patches", vehicle ? "terrain" : "humidity" }).ToArray();
            var settable = typeof(WorldSpec).GetProperties()
                .Where(pr => pr.CanWrite && (pr.PropertyType == typeof(double) || pr.PropertyType == typeof(double?) || pr.PropertyType == typeof(bool) || pr.PropertyType == typeof(string)) && !(vehicle && WorldsOnly.Contains(pr.Name)))
                .ToDictionary(pr => SnakeCase(pr.Name), pr => pr, StringComparer.Ordinal);
            var asWritten = new JsonObject();
            foreach (var kv in e) asWritten[named.Contains(kv.Key) ? kv.Key : SnakeCase(kv.Key)] = kv.Value?.DeepClone();
            if (!vehicle && asWritten.ContainsKey("terrain")) throw ApiException.BadParam("terrain", "is a vehicle's ground's; a world's is shaped by terrain.create and terrain.brush");
            if (vehicle && asWritten.FirstOrDefault(kv => kv.Key == "humidity" || WorldsOnly.Any(w => SnakeCase(w) == kv.Key)).Key is { } alien)
                throw ApiException.BadParam(alien, "is a world's; a vehicle's own ground has none");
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
            SetPatches(env, asWritten);
            if (vehicle && asWritten.ContainsKey("terrain")) env.Terrain = TerrainOf(J.Get(asWritten, "terrain"));
            if (J.Bool(asWritten, "clear_obstacles", false)) env.Obstacles.Clear();
            if (J.Get(asWritten, "obstacles") is not { } raw) return;
            if (!(raw is JsonArray obstacles)) throw ApiException.BadParam("obstacles", "expected a list of obstacles");
            for (int i = 0; i < obstacles.Count; i++) env.Obstacles.Add(ObstacleOf(obstacles[i], "obstacles[" + i + "]", vehicle));
        }

        /// <summary>[arac-alani] The settings only a world's run has a use for.</summary>
        private static readonly string[] WorldsOnly = { nameof(WorldSpec.StepMode), nameof(WorldSpec.StepTolerance), nameof(WorldSpec.Fracture) };

        /// <summary>
        /// [arac-alani] A vehicle's own ground (docs/gelistirici/tasarim/arac-alani.md): the ready arena it stands on becomes its own with
        /// the first setting, and is changed from there.
        /// </summary>
        private static void SetGround(AssemblyDocument vehicle, JsonNode? given, Action<string> note)
        {
            if (!(given is JsonObject e)) throw ApiException.BadParam("environment", "expected settings, as {gravity: 1.62, friction: 0.5}");
            var world = new WorldDocument { Environment = GroundOf(vehicle) };
            if (J.Get(e, "light") is JsonObject light)
                foreach (string view in new[] { "room_light", "exposure_ev100" })
                    if (light.ContainsKey(view)) throw ApiException.BadParam("light." + view, "is a world's view's; a vehicle's own ground has none");
            SetEnvironment(world, e, note, vehicle: true);
            vehicle.World = world.Environment;
            vehicle.Arena = "custom";
        }

        /// <summary>[arac-alani] The ground a vehicle stands on, in a copy: its own, or the ready arena written as one.</summary>
        private static WorldSpec GroundOf(AssemblyDocument vehicle)
        {
            if (!(vehicle is { Arena: "custom", World: { } own }))
            {
                var ready = WorldSpec.FromPreset(vehicle.Arena);
                ready.Name = Arena.Create(vehicle.Arena).Name;
                return ready;
            }

            var json = Formats.RobotWinFormats.Json;
            return System.Text.Json.JsonSerializer.Deserialize<WorldSpec>(System.Text.Json.JsonSerializer.Serialize(own, json), json)!;
        }

        /// <summary>[arac-alani] The patches of the floor of another material, all of them (as "tapes").</summary>
        private static void SetPatches(WorldSpec env, JsonObject e)
        {
            if (J.Get(e, "patches") is not { } raw) return;
            if (!(raw is JsonArray list)) throw ApiException.BadParam("patches", "expected a list of patches ({x, y, size_x, size_y, material})");
            if (list.Count > 1000) throw ApiException.BadParam("patches", "at most 1000 patches");
            env.Regions = list.Select((p, i) =>
            {
                string at = "patches[" + i + "]";
                if (!(p is JsonObject o)) throw ApiException.BadParam(at, "expected a patch ({x, y, size_x, size_y, material})");
                ApiException.OnlyFields(o, at, "x", "y", "size_x", "size_y", "material");
                return new WorldRegion
                {
                    X = J.Num(o, "x", -1e6, 1e6) ?? 0, Y = J.Num(o, "y", -1e6, 1e6) ?? 0, SizeX = J.Num(o, "size_x", 0.01, 1e5) ?? 0.5, SizeY = J.Num(o, "size_y", 0.01, 1e5) ?? 0.5,
                    Material = MaterialOf(o) ?? throw ApiException.BadParam(at + ".material", "required: what this patch of the floor is of (ice, carpet, sand …)")
                };
            }).ToList();
        }

        private static readonly string[] Grounds = { "flat", "slope", "hills", "heightmap" };

        /// <summary>[arac-alani] A vehicle's uneven ground; null: level.</summary>
        private static WorldTerrain? TerrainOf(JsonNode? raw)
        {
            if (raw == null) return null;
            if (!(raw is JsonObject t)) throw ApiException.BadParam("terrain", "expected {kind: flat | slope | hills | heightmap, …}, or null for a level one");
            string word = J.Str(t, "kind") ?? throw ApiException.BadParam("terrain.kind", "required: " + string.Join(" | ", Grounds));
            string kind = Grounds.FirstOrDefault(g => string.Equals(g, word.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.UnknownName("terrain", word, Grounds, "terrain.kind", "invalid_param");
            ApiException.OnlyFields(t, "'terrain' (" + kind + ")", kind switch
            {
                "slope" => new[] { "kind", "slope_deg", "direction_deg" },
                "hills" => new[] { "kind", "amplitude", "wavelength" },
                "heightmap" => new[] { "kind", "columns", "rows", "cell_size", "heights" },
                _ => new[] { "kind" }
            });
            if (kind == "flat") return null;
            var ground = new WorldTerrain { Kind = kind };
            ground.SlopeDeg = J.Num(t, "slope_deg", -60, 60) ?? ground.SlopeDeg;
            ground.DirectionDeg = J.Num(t, "direction_deg", -360, 360) ?? ground.DirectionDeg;
            ground.Amplitude = J.Num(t, "amplitude", 0, 1000) ?? ground.Amplitude;
            ground.Wavelength = J.Num(t, "wavelength", 0.05, 1e5) ?? ground.Wavelength;
            if (kind != "heightmap") return ground;
            ground.Columns = J.Int(t, "columns", 0);
            ground.Rows = J.Int(t, "rows", 0);
            ground.CellSize = J.Num(t, "cell_size", 1e-3, 1000) ?? ground.CellSize;
            if (ground.Columns < 2 || ground.Rows < 2 || (long)ground.Columns * ground.Rows > 1_000_000) throw ApiException.BadParam("terrain.columns", "columns and rows: at least 2 each, a million heights at the most");
            if (!(J.Get(t, "heights") is JsonArray heights) || heights.Count != ground.Columns * ground.Rows)
                throw ApiException.BadParam("terrain.heights", "columns × rows (" + ground.Columns * ground.Rows + ") heights in m, row by row from the corner at the least x and y");
            ground.Heights = heights.Select(h => J.TryNumber(h, out double z) && Math.Abs(z) <= 1e4 ? z : throw ApiException.BadParam("terrain.heights", "each a height in m, within ±10000")).ToList();
            return ground;
        }

        /// <summary>[arac-alani] A world's or a vehicle's ground, in the names <see cref="SetEnvironment"/> takes back.</summary>
        internal static void DescribeSettings(WorldSpec env, JsonObject into, bool vehicle)
        {
            into["name"] = env.Name;
            into["width"] = J.N(env.Width);
            into["depth"] = J.N(env.Depth);
            into["endless"] = env.Endless;   // [sonsuz-taban]
            into["walls"] = env.HasWalls;
            into["wall_height"] = J.N(env.WallHeight);
            into["gravity"] = J.N(env.Gravity);
            into["friction"] = J.N(env.Friction);
            into["floor_material"] = env.FloorMaterial;   // [api-ortam] null: the friction alone
            into["track"] = env.Track;
            into["track_scale"] = J.N(env.TrackScale);
            into["line_width"] = J.N(env.LineWidth);
            into["ambient_c"] = J.N(env.AmbientC);
            into["air_density"] = J.N(env.AirDensity ?? double.NaN);   // null: the air at ambient_c
            into["wind_x"] = J.N(env.WindX);
            into["wind_y"] = J.N(env.WindY);
            into["wind_z"] = J.N(env.WindZ);
            into["gust"] = J.N(env.Gust);
            into["start_x"] = J.N(env.StartX);
            into["start_y"] = J.N(env.StartY);
            into["start_yaw"] = J.N(env.StartYaw);
            into["obstacles"] = new JsonArray(env.Obstacles.Select(o => (JsonNode)ObstacleJson(o, vehicle)).ToArray());
            into["patches"] = new JsonArray(env.Regions.Select(r => (JsonNode)new JsonObject
            {
                ["x"] = J.N(r.X), ["y"] = J.N(r.Y), ["size_x"] = J.N(r.SizeX), ["size_y"] = J.N(r.SizeY), ["material"] = r.Material
            }).ToArray());
        }

        private static JsonObject ObstacleJson(WorldObstacle o, bool vehicle)
        {
            var told = new JsonObject { ["x"] = J.N(o.X), ["y"] = J.N(o.Y), ["size_x"] = J.N(o.SizeX), ["size_y"] = J.N(o.SizeY), ["height"] = J.N(o.Height) };
            if (!vehicle) return told;
            told["shape"] = ShapeOf(o);
            told["yaw_deg"] = J.N(o.Yaw);
            told["elevation"] = J.N(o.Elevation);
            told["movable"] = o.Dynamic;
            told["mass_g"] = o.Dynamic && o.Mass > 0 ? J.N(1000 * o.Mass) : null;   // null: its material's
            told["material"] = string.IsNullOrEmpty(o.Material) ? "wood" : o.Material;
            if (!string.IsNullOrEmpty(o.Name)) told["name"] = o.Name;
            return told;
        }

        private static string ShapeOf(WorldObstacle o) => (o.Shape ?? "box").ToLowerInvariant() switch
        {
            "ramp" or "rampa" => "ramp",
            "cylinder" or "silindir" => "cylinder",
            "sphere" or "ball" or "top" or "küre" => "sphere",
            _ => "box"
        };

        private static JsonObject GroundJson(AssemblyDocument vehicle)
        {
            var env = GroundOf(vehicle);
            var told = new JsonObject();
            DescribeSettings(env, told, vehicle: true);
            var t = env.Terrain;
            told["terrain"] = (t?.Kind ?? "flat").ToLowerInvariant() switch
            {
                "slope" => new JsonObject { ["kind"] = "slope", ["slope_deg"] = J.N(t!.SlopeDeg), ["direction_deg"] = J.N(t.DirectionDeg) },
                "hills" => new JsonObject { ["kind"] = "hills", ["amplitude"] = J.N(t!.Amplitude), ["wavelength"] = J.N(t.Wavelength) },
                "heightmap" => new JsonObject { ["kind"] = "heightmap", ["columns"] = t!.Columns, ["rows"] = t.Rows, ["cell_size"] = J.N(t.CellSize), ["heights"] = J.Arr(t.Heights) },
                _ => null
            };
            WorldSurroundings.Describe(new WorldDocument { Environment = env }, told);
            foreach (string view in new[] { "room_light", "exposure_ev100" }) told["light"]!.AsObject().Remove(view);
            if (env.MeshObstacles.Count > 0)
                told["models"] = new JsonArray(env.MeshObstacles.Select(m => (JsonNode)new JsonObject { ["name"] = m.Name, ["x"] = J.N(m.X), ["y"] = J.N(m.Y), ["yaw_deg"] = J.N(m.Yaw) }).ToArray());
            return told;
        }

        /// <summary>[arac-alani] circuit.edit's "environment": the ground of the draft's vehicle.</summary>
        private JsonObject EnvironmentOp(Schematic doc, PartLibrary library, JsonObject op)
        {
            if (doc.Assembly == null || doc.Assembly.Kind == VehicleKind.None)
                throw new ApiException(ApiException.Unsupported, "The circuit is no vehicle yet, and has no ground: {op: \"vehicle\", kind: \"rover\"} makes it one", "not_a_vehicle");
            var given = (JsonObject)op.DeepClone();
            given.Remove("op");
            if (given.Count == 0) throw ApiException.BadParam("environment", "at least one setting (as world.load's environment takes them)");
            SetGround(doc.Assembly, given, Warn);
            return VehicleJson(doc, library);
        }

        private static string? EnvironmentWord(string setting, string param, string? given)
        {
            if (string.IsNullOrWhiteSpace(given)) return setting is nameof(WorldSpec.FloorMaterial) or nameof(WorldSpec.StepMode) ? null : setting == nameof(WorldSpec.Track) ? "none" : string.Empty;
            if (setting == nameof(WorldSpec.FloorMaterial))
                return EnvironmentValues.IsMaterial(given!) ? given : throw ApiException.UnknownMaterial(given!, Analysis.Fem.StructuralMaterial.Names.Concat(Materials.Names), param);
            return EnvironmentValues.Word(setting, given!) ?? throw ApiException.UnknownName(param.Replace('_', ' '), given!, EnvironmentValues.WordsOf(setting)!, param, "invalid_param");
        }

        private static readonly string[] ObstacleShapes = { "box", "ramp", "cylinder", "sphere" };

        private static WorldObstacle ObstacleOf(JsonNode? raw, string at, bool vehicle)
        {
            if (!(raw is JsonObject o)) throw ApiException.BadParam(at, "expected an obstacle ({x, y, size_x, size_y, height" + (vehicle ? ", shape, yaw_deg, elevation, movable, mass_g, material, name" : string.Empty) + "})");
            // a world stands them on its floor, as boxes; any other shape is a body there (world.edit). A vehicle's ground has no bodies of its own beside them
            ApiException.OnlyFields(o, at, vehicle ? new[] { "x", "y", "size_x", "size_y", "height", "shape", "yaw_deg", "elevation", "movable", "mass_g", "material", "name" } : new[] { "x", "y", "size_x", "size_y", "height" });
            var made = new WorldObstacle
            {
                X = J.Num(o, "x", -1e6, 1e6) ?? 0, Y = J.Num(o, "y", -1e6, 1e6) ?? 0,
                SizeX = J.Num(o, "size_x", 1e-4, 1e5) ?? 0.2, SizeY = J.Num(o, "size_y", 1e-4, 1e5) ?? 0.2, Height = J.Num(o, "height", 1e-4, 1e5) ?? 0.15
            };
            if (!vehicle) return made;
            if (J.Str(o, "shape") is { } shape)
                made.Shape = ObstacleShapes.FirstOrDefault(s => string.Equals(s, shape.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.UnknownName("shape", shape, ObstacleShapes, at + ".shape", "invalid_param");
            if (made.Shape is "sphere" or "cylinder")
            {
                // a round one is as wide as size_x: another width asked of it would be lost
                if (J.Num(o, "size_y", 1e-4, 1e5) is { } across && across != made.SizeX) throw ApiException.BadParam(at + ".size_y", "a " + made.Shape + " is size_x across");
                if (made.Shape == "sphere" && J.Num(o, "height", 1e-4, 1e5) is { } high && high != made.SizeX) throw ApiException.BadParam(at + ".height", "a sphere is size_x across");
                made.SizeY = made.SizeX;
                if (made.Shape == "sphere") made.Height = made.SizeX;
            }

            made.Yaw = J.Num(o, "yaw_deg", -3600, 3600) ?? 0;
            made.Elevation = J.Num(o, "elevation", 0, 1e4) ?? 0;
            made.Dynamic = J.Bool(o, "movable", false);
            if (J.Num(o, "mass_g", 1e-3, 1e9) is { } grams) made.Mass = made.Dynamic ? grams / 1000 : throw ApiException.BadParam(at + ".mass_g", "of a movable one; this one stands fast");
            made.Material = MaterialOf(o);
            made.Name = J.Str(o, "name") is { } name && name.Trim().Length > 0 ? name.Trim() : null;
            return made;
        }

        /// <summary>world.load "arena" for vehicles: oval, eight, obstacles, empty … (the Montaj page's arenas).</summary>
        private static void ApplyArena(Schematic sch, JsonObject p)
        {
            if (!(J.Str(p, "arena") is { } arena) || sch.Assembly == null) return;   // (and "environment" changes it: SetGround)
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
            if (runner is CircuitRunner) Note("environment", "it is a world's or a vehicle's, and this is " + kind);
            if (!(runner is VehicleRunner)) Note("arena", "it is a vehicle project's, and this is " + kind + (runner is WorldRunner ? " (its ground is set in 'environment')" : string.Empty));
            if (runner is WorldRunner) Note("ambient", "it is a circuit's or a vehicle's, and this is a world (its room is 'environment': {ambient_c})");
            if (runner is VehicleRunner { Schematic: { Assembly: { Arena: "custom", World: { } } } }) Note("ambient", "this vehicle stands in a world of its own, which says how warm it is");
        }
    }
}
