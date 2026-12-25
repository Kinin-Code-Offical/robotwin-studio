using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [cevre-api] What a world's sensors and cameras find round them, by the names world.describe gives them: the light (sun,
    /// room, the view's exposure), the place on the Earth (GPS origin, sky, magnetic field), the floor's look to an infrared
    /// eye, and the tapes on it. The limits are the World page's own.
    /// </summary>
    internal static class WorldSurroundings
    {
        public static readonly string[] Groups = { "light", "site", "floor", "tapes" };

        private static readonly string[] Skies = { "open", "urban", "indoor" };

        /// <summary>A world without settings of its own has the workshop's dark floor (<see cref="FloorOptics"/>); the first one set keeps it.</summary>
        private static SensingEnvironment Plain() => new SensingEnvironment { FloorReflectance = 0.3, FloorGloss = 0.02 };

        public static void Set(WorldDocument world, JsonObject e)
        {
            var env = world.Environment;
            SensingEnvironment Se() => env.Sensing ??= Plain();
            if (Group(e, "light", "sun_elevation_deg", "sun_azimuth_deg", "sun_lux", "ambient_lux", "ambient_ir", "room_light", "exposure_ev100") is { } light)
            {
                if (J.Num(light, "sun_elevation_deg", 0, 90) is { } elevation) Se().LightElevationDeg = elevation;
                if (J.Num(light, "sun_azimuth_deg", -360, 360) is { } azimuth) Se().LightAzimuthDeg = azimuth;
                if (J.Num(light, "sun_lux", 0, 150000) is { } sun) Se().SunLux = sun;
                if (J.Num(light, "ambient_lux", 0, 150000) is { } ambient) Se().AmbientLux = ambient;
                if (J.Num(light, "ambient_ir", 0, 2) is { } ir) Se().AmbientIr = ir;
                if (J.Num(light, "room_light", 0, 3) is { } room) world.RoomLight = room;
                if (light.ContainsKey("exposure_ev100")) world.Exposure = J.Num(light, "exposure_ev100", -6, 20);   // null: each light by its own again
            }

            if (Group(e, "site", "latitude", "longitude", "altitude_m", "sky", "magnetic_ut", "magnetic_dip_deg", "magnetic_declination_deg") is { } site)
            {
                if (J.Num(site, "latitude", -89.9, 89.9) is { } latitude) Se().OriginLatitude = latitude;
                if (J.Num(site, "longitude", -180, 180) is { } longitude) Se().OriginLongitude = longitude;
                if (J.Num(site, "altitude_m", -400, 9000) is { } altitude) Se().OriginAltitude = altitude;
                if (J.Str(site, "sky") is { } sky)
                    Se().Sky = Skies.FirstOrDefault(s => string.Equals(s, sky.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.UnknownName("sky", sky, Skies, "sky", "invalid_param");
                if (J.Num(site, "magnetic_ut", 0, 1000) is { } field) Se().MagneticFieldMicroTesla = field;
                if (J.Num(site, "magnetic_dip_deg", -90, 90) is { } dip) Se().MagneticInclinationDeg = dip;
                if (J.Num(site, "magnetic_declination_deg", -180, 180) is { } declination) Se().MagneticDeclinationDeg = declination;
            }

            bool look = false;
            if (Group(e, "floor", "reflectance", "gloss") is { } floor)
            {
                if (J.Num(floor, "reflectance", 0, 1) is { } reflectance)
                {
                    Se().FloorReflectance = reflectance;
                    look = true;
                }

                if (J.Num(floor, "gloss", 0, 1) is { } gloss) Se().FloorGloss = gloss;
            }

            if (J.Get(e, "tapes") is not { } raw) return;
            if (!(raw is JsonArray list)) throw ApiException.BadParam("tapes", "expected a list of tapes");
            if (list.Count > 1000) throw ApiException.BadParam("tapes", "at most 1000 tapes");
            var tapes = list.Select((t, i) => TapeOf(t, "tapes[" + i + "]", i)).ToList();
            var se = Se();
            // the first tape is laid on a white floor, as the World page lays it: a dark one would read as the tape does
            if (tapes.Count > 0 && se.Tapes.Count == 0 && !look) se.FloorReflectance = Math.Max(se.FloorReflectance, 0.85);
            se.Tapes = tapes;
        }

        private static JsonObject? Group(JsonObject e, string name, params string[] fields)
        {
            if (J.Get(e, name) is not { } raw) return null;
            if (!(raw is JsonObject group)) throw ApiException.BadParam(name, "expected an object: {" + string.Join(", ", fields) + "}");
            ApiException.OnlyFields(group, "'" + name + "'", fields);
            return group;
        }

        private static FloorTape TapeOf(JsonNode? raw, string at, int index)
        {
            if (!(raw is JsonObject t)) throw ApiException.BadParam(at, "expected a tape ({points: [[x, y], …], width, finish})");
            ApiException.OnlyFields(t, "'" + at + "'", "name", "points", "width", "finish", "reflectance", "gloss", "wear", "seed");
            var tape = new FloorTape { Name = J.Str(t, "name") ?? "Bant " + (index + 1) };
            if (!(J.Get(t, "points") is JsonArray points) || points.Count < 2 || points.Count > 20000) throw ApiException.BadParam(at + ".points", "the middle line it is laid along, 2 … 20000 points [x, y] in m");
            foreach (var q in points)
            {
                if (!(q is JsonArray { Count: 2 } xy) || !J.TryNumber(xy[0], out double x) || !J.TryNumber(xy[1], out double y) || !(Math.Abs(x) <= 1e4 && Math.Abs(y) <= 1e4))
                    throw ApiException.BadParam(at + ".points", "each point is [x, y] in m, within ±10000");
                tape.Points.Add(new[] { x, y });
            }

            tape.Width = J.Num(t, "width", 0.001, 10) ?? tape.Width;
            bool own = J.Has(t, "reflectance") || J.Has(t, "gloss");
            var names = Enum.GetNames(typeof(TapeFinish)).Select(n => n.ToLowerInvariant()).ToArray();
            if (J.Str(t, "finish") is { } finish)
            {
                int k = Array.IndexOf(names, finish.Trim().ToLowerInvariant());
                if (k < 0) throw ApiException.UnknownName("finish", finish, names, at + ".finish", "invalid_param");
                tape.Finish = (TapeFinish)k;
            }
            else if (own) tape.Finish = TapeFinish.Custom;
            if (own && tape.Finish != TapeFinish.Custom) throw ApiException.BadParam(at + (J.Has(t, "reflectance") ? ".reflectance" : ".gloss"), "a custom finish's; a " + names[(int)tape.Finish] + " tape has its own");
            if (J.Has(t, "wear") && tape.Finish != TapeFinish.Faded) throw ApiException.BadParam(at + ".wear", "a faded tape's (finish: faded)");
            tape.Reflectance = J.Num(t, "reflectance", 0, 1) ?? tape.Reflectance;
            tape.Gloss = J.Num(t, "gloss", 0, 1) ?? tape.Gloss;
            tape.Wear = J.Num(t, "wear", 0, 1) ?? tape.Wear;
            tape.Seed = J.Int(t, "seed", tape.Seed);
            return tape;
        }

        /// <summary>The world's surroundings put into its description, in the names <see cref="Set"/> takes back.</summary>
        public static void Describe(WorldDocument world, JsonObject into)
        {
            var se = world.Environment.Sensing ?? Plain();
            into["light"] = new JsonObject   // [isik] the sun, the room's light, the view's exposure
            {
                ["sun_elevation_deg"] = J.N(se.LightElevationDeg), ["sun_azimuth_deg"] = J.N(se.LightAzimuthDeg), ["sun_lux"] = J.N(se.SunLux), ["ambient_lux"] = J.N(se.AmbientLux),
                ["ambient_ir"] = J.N(se.AmbientIr), ["room_light"] = J.N(world.RoomLight), ["exposure_ev100"] = world.Exposure is { } ev ? J.N(ev) : null
            };
            into["site"] = new JsonObject
            {
                ["latitude"] = J.N(se.OriginLatitude), ["longitude"] = J.N(se.OriginLongitude), ["altitude_m"] = J.N(se.OriginAltitude), ["sky"] = se.Sky,
                ["magnetic_ut"] = J.N(se.MagneticFieldMicroTesla), ["magnetic_dip_deg"] = J.N(se.MagneticInclinationDeg), ["magnetic_declination_deg"] = J.N(se.MagneticDeclinationDeg)
            };
            into["floor"] = new JsonObject { ["reflectance"] = J.N(se.FloorReflectance), ["gloss"] = J.N(se.FloorGloss) };
            if (se.Tapes.Count > 0) into["tapes"] = new JsonArray(se.Tapes.Select(t => (JsonNode)DescribeTape(t)).ToArray());
        }

        private static JsonObject DescribeTape(FloorTape t)
        {
            var o = new JsonObject
            {
                ["name"] = t.Name, ["points"] = new JsonArray(t.Points.Select(q => (JsonNode)J.Arr(q)).ToArray()), ["width"] = J.N(t.Width), ["finish"] = t.Finish.ToString().ToLowerInvariant()
            };
            if (t.Finish == TapeFinish.Custom) (o["reflectance"], o["gloss"]) = (J.N(t.Reflectance), J.N(t.Gloss));
            if (t.Finish == TapeFinish.Faded) o["wear"] = J.N(t.Wear);
            o["seed"] = t.Seed;
            return o;
        }
    }
}
