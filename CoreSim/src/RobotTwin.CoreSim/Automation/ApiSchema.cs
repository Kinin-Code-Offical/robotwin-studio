using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-sozlesme] The JSON Schema (2020-12) of what an agent reads and sends every step: the sensors' readings, the
    /// observations, the actions, the events and sim.step's answer. It is versioned: a field added raises the minor version,
    /// a field taken away or renamed raises the major; a client reads <see cref="Version"/> in hello, says the version it was
    /// written for (hello {schema_version}) and is told whether it still fits. A client ignores fields it does not know, so an
    /// added one never breaks it. docs/schema/robotwin-api.schema.json is this document as published; a test keeps the two
    /// the same and every reading of a run valid against it.
    /// </summary>
    public static class ApiSchema
    {
        public const string Version = "1.8.0";

        public const string Id = "https://kinin-code-offical.github.io/robotwin-studio/schema/robotwin-api.schema.json";

        /// <summary>Whether a client written for <paramref name="client"/> reads this server's documents: the same major version.</summary>
        public static bool Compatible(string client, out string note)
        {
            var mine = Parse(Version);
            if (Parse(client) is not { } theirs)
            {
                note = "'" + client + "' is not a version (major.minor.patch)";
                return false;
            }

            if (theirs.Major != mine!.Value.Major)
            {
                note = "the schema is " + Version + ": a client written for " + client + " may read fields that changed (major " + theirs.Major + " → " + mine.Value.Major + ")";
                return false;
            }

            note = theirs.Minor > mine.Value.Minor
                ? "the schema is " + Version + ", older than " + client + ": fields added since are missing"
                : theirs.Minor < mine.Value.Minor ? "the schema is " + Version + ": it has fields " + client + " does not know (ignore them)" : "same version";
            return true;
        }

        private static (int Major, int Minor, int Patch)? Parse(string v)
        {
            var p = v.Trim().Split('.');
            return p.Length == 3 && int.TryParse(p[0], out int a) && int.TryParse(p[1], out int b) && int.TryParse(p[2], out int c) ? (a, b, c) : null;
        }

        // ------------------------------------------------------------------ the document

        private static JsonObject Num() => new JsonObject { ["type"] = new JsonArray("number", "null") };
        private static JsonObject Int() => new JsonObject { ["type"] = "integer" };
        private static JsonObject Str() => new JsonObject { ["type"] = "string" };
        private static JsonObject Bool() => new JsonObject { ["type"] = "boolean" };
        private static JsonObject Ref(string def) => new JsonObject { ["$ref"] = "#/$defs/" + def };
        private static JsonObject Const(JsonNode value) => new JsonObject { ["const"] = value };
        private static JsonObject Enum(params string[] values) => new JsonObject { ["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray()) };

        private static JsonObject Arr(JsonObject items, int? count = null)
        {
            var o = new JsonObject { ["type"] = "array", ["items"] = items };
            if (count is int n)
            {
                o["minItems"] = n;
                o["maxItems"] = n;
            }

            return o;
        }

        private static JsonObject Obj(string description, (string Name, JsonObject Schema, bool Required)[] props)
        {
            var properties = new JsonObject();
            var required = new JsonArray();
            foreach (var (name, schema, req) in props)
            {
                properties[name] = schema;
                if (req) required.Add(name);
            }

            var o = new JsonObject { ["description"] = description, ["type"] = "object", ["properties"] = properties };
            if (required.Count > 0) o["required"] = required;
            return o;
        }

        private static (string, JsonObject, bool) R(string name, JsonObject schema) => (name, schema, true);
        private static (string, JsonObject, bool) O(string name, JsonObject schema) => (name, schema, false);

        private static JsonObject Described(JsonObject schema, string description)
        {
            schema["description"] = description;
            return schema;
        }

        private static (string, JsonObject, bool)[] Valid(params (string, JsonObject, bool)[] rest) =>
            new[] { R("valid", Const(true)), R("frame", Str()), O("time", Num()) }.Concat(rest).ToArray();

        /// <summary>The whole document, its definitions in a stable order.</summary>
        public static JsonObject Document()
        {
            var defs = new JsonObject
            {
                ["vec3"] = Described(Arr(Num(), 3), "x, y, z (null where the value is not a number)"),
                ["quaternion"] = Described(Arr(Num(), 4), "x, y, z, w"),
                ["pose"] = Obj("An object's pose (pose:<object>, object.get_pose): world frame, m, rad, m/s, rad/s.", new[]
                {
                    R("id", Str()), R("position", Ref("vec3")), R("orientation", Ref("quaternion")), R("rpy", Ref("vec3")),
                    R("linear_velocity", Ref("vec3")), R("angular_velocity", Ref("vec3")),
                }),
                ["reading_invalid"] = Obj("A mounted sensor whose object is not in the world.", new[] { R("valid", Const(false)), O("frame", Str()), O("time", Num()) }),
                ["reading_imu"] = Obj("imu: orientation, body rates (rad/s) and specific force (m/s²) in the sensor frame.",
                    Valid(R("orientation", Ref("quaternion")), R("rpy", Ref("vec3")), R("angular_velocity", Ref("vec3")), R("linear_acceleration", Ref("vec3")))),
                ["reading_gps"] = Obj("gps: a fix around the origin (degrees, m), ENU position and velocity, the noise's variances.",
                    Valid(R("latitude", Num()), R("longitude", Num()), R("altitude", Num()), R("position_enu", Ref("vec3")), R("velocity_enu", Ref("vec3")),
                          R("covariance_diagonal", Ref("vec3")))),
                ["reading_odometry"] = Obj("odometry / pose: ground-truth pose, twist in the body frame and the world's.",
                    Valid(R("position", Ref("vec3")), R("orientation", Ref("quaternion")), R("rpy", Ref("vec3")), R("linear_velocity", Ref("vec3")),
                          R("angular_velocity", Ref("vec3")), R("linear_velocity_world", Ref("vec3")))),
                ["reading_lidar"] = Obj("lidar: ranges (m) layer after layer, each layer from angle_min; null where nothing was hit.",
                    Valid(R("angle_min", Num()), R("angle_max", Num()), R("angle_increment", Num()), R("range_min", Num()), R("range_max", Num()),
                          R("layers", Int()), R("vfov", Num()), O("elevation_min", Num()), R("hits", Int()), R("ranges", Arr(Num())))),
                ["reading_range"] = Obj("range: one beam along +x (m), null when nothing is within range_max; what it hit.",
                    Valid(O("status", Enum("ok", "no_return")), R("range", Num()), R("range_min", Num()), R("range_max", Num()), R("hit_object", new JsonObject { ["type"] = new JsonArray("string", "null") }))),
                ["reading_contact"] = Obj("contact: what presses on the sensor's object: every surface, and the whole force (N); points, normals and forces in the world's axes, the forces those on the object.",
                    Valid(R("touching", Bool()), R("force", Ref("vec3")), R("force_n", Num()), R("contacts", Arr(Obj("A surface that presses on it", new[]
                    {
                        R("object", Str()), R("name", Str()), R("position", Ref("vec3")), R("normal", Ref("vec3")), R("force", Ref("vec3")), R("depth", Num()),
                    }))))),
                ["reading_line"] = Obj("line: the floor's reflectance under it (0 black … 1 white) and whether that is the line.",
                    Valid(R("value", Num()), R("on_line", Bool()))),
                ["reading_camera"] = Obj("camera, depth, segmentation, instance, pointcloud: the picture, base64 in data, row-major from the top-left (rgb8, 32FC1 metres, mono16 ids, or x y z float32 points: count). Depth is along the optical axis; cx, cy count from the first pixel's centre.",
                    Valid(R("width", Int()), R("height", Int()), R("encoding", Str()), R("step", Int()), R("fx", Num()), R("fy", Num()), R("cx", Num()), R("cy", Num()),
                          R("data", Str()), O("count", Int()), O("distortion", Obj("The lens's Brown–Conrady distortion", new[] { R("k1", Num()), R("k2", Num()), R("p1", Num()), R("p2", Num()) })),
                          O("classes", Arr(Obj("A class seen", new[] { R("id", Int()), R("name", Str()) }))),
                          O("instances", Arr(Obj("An object seen", new[] { R("id", Int()), R("object", Str()), R("name", Str()) }))))),
                ["reading_ultrasonic"] = Obj("An HC-SR04 part in the world: the distance its beam measures (m) and the echo pulse (s) the firmware gets.", new[]
                {
                    R("frame", Str()), R("range", Num()), R("in_range", Bool()), R("range_min", Num()), R("range_max", Num()), R("echo_pulse", Num()),
                    O("from", Ref("vec3")), O("to", Ref("vec3")), O("time", Num()),
                }),
                ["reading_encoder"] = Obj("A motor's or a servo's shaft (<object>.encoder, on a vehicle and in a circuit <designator>.encoder): its angle (rad), its speed (rad/s) and its encoder's ticks, 1440 a turn without one.", new[]
                {
                    R("frame", Str()), R("valid", Bool()), O("angle", Num()), O("velocity", Num()), O("ticks", Int()), O("time", Num()),
                }),
                ["reading_vehicle"] = Obj("A vehicle's sensor (line, obstacle, ultrasonic, imu): its value and whether it triggered; a line module's eyes one by one, an IMU as its module tells it.", new[]
                {
                    R("frame", Str()), R("value", Num()), R("triggered", Bool()), O("range", Num()), O("linear_acceleration", Ref("vec3")),
                    O("angular_velocity", Ref("vec3")), O("time", Num()), O("valid", Bool()), O("powered", Bool()), O("measured_at", Num()), O("temperature_c", Num()),
                    O("channels", Arr(Obj("One of a line module's eyes: what the floor sends back (0 … 1), how far it is (m), its output (V) and whether its digital pin is low", new[]
                    {
                        R("reflectance", Num()), R("distance", Num()), R("voltage", Num()), R("low", Bool()),
                    }))),
                }),
                ["reading_module"] = Obj("What a sensor module's own chip measured last (sensor.list's module), its noise in it: a LiDAR's whole turn as reading_lidar has it, a line module's channels, a GPS's fix, a compass's field, an IMU's acceleration and rates, a pressure module's pressure and temperature, an accelerometer's acceleration, a camera's frame as reading_camera has it, with what the board gets of it (format, bytes), its number, the frames a second it makes, its exposure and gain. valid is false before its first measurement, without a supply and without a fix.", new[]
                {
                    R("frame", Str()), R("valid", Bool()), O("powered", Bool()), O("measured_at", Num()), O("time", Num()),
                    O("scan_rate", Num()), O("angle_min", Num()), O("angle_max", Num()), O("angle_increment", Num()), O("range_min", Num()), O("range_max", Num()),
                    O("layers", Int()), O("vfov", Num()), O("elevation_min", Num()), O("hits", Int()), O("ranges", Arr(Num())),
                    O("channels", Arr(Obj("One of a line module's eyes: what the floor sends back (0 … 1), how far it is (m), its output (V) and whether its digital pin is low", new[]
                    {
                        R("reflectance", Num()), R("distance", Num()), R("voltage", Num()), R("low", Bool()),
                    }))),
                    O("satellites", Int()), O("latitude", Num()), O("longitude", Num()), O("altitude", Num()), O("speed", Num()), O("course_deg", Num()), O("hdop", Num()),
                    O("field_gauss", Ref("vec3")), O("heading_deg", Num()),
                    O("linear_acceleration", Ref("vec3")), O("angular_velocity", Ref("vec3")), O("temperature_c", Num()), O("pressure_pa", Num()),
                    O("width", Int()), O("height", Int()), O("encoding", Str()), O("step", Int()), O("fx", Num()), O("fy", Num()), O("cx", Num()), O("cy", Num()), O("data", Str()),
                    O("format", Str()), O("bytes", Int()), O("frame_number", Int()), O("fps", Num()), O("exposure_ms", Num()), O("gain", Num()),
                }),
                ["sensor_reading"] = new JsonObject
                {
                    ["description"] = "What sensor.read gives for one sensor, by its type.",
                    ["anyOf"] = new JsonArray(new[] { "reading_invalid", "reading_imu", "reading_gps", "reading_odometry", "reading_lidar", "reading_range", "reading_contact", "reading_line",
                        "reading_camera", "reading_ultrasonic", "reading_encoder", "reading_vehicle", "reading_module" }.Select(d => (JsonNode)Ref(d)).ToArray()),
                },
                ["observation"] = new JsonObject
                {
                    ["description"] = "sim.step's observation: each name asked for (a sensor, pose:<object>, machine:<object>, part:<ref>, pin:<board>.<pin>, status, flight) with its reading; a sensor's by sensor_reading, a pose by pose.",
                    ["type"] = "object",
                    ["additionalProperties"] = new JsonObject { ["anyOf"] = new JsonArray(Ref("sensor_reading"), Ref("pose"), new JsonObject { ["type"] = "object" }) },
                },
                ["action"] = new JsonObject
                {
                    ["description"] = "One of sim.step's actions, applied before its steps.",
                    ["oneOf"] = new JsonArray(
                        Obj("Drive an actuator: voltage (V), duty (0 … 1), speed (rad/s), torque (N·m), angle (degrees) or release.", new[]
                        {
                            O("actuator", Str()), O("name", Str()), R("mode", Enum("voltage", "duty", "speed", "torque", "angle", "release")), O("value", Num()),
                            O("max_torque", Num()), O("supply", Num()),
                        }).Also(o => o["anyOf"] = new JsonArray(new JsonObject { ["required"] = new JsonArray("actuator") }, new JsonObject { ["required"] = new JsonArray("name") })),
                        Obj("Hold a board's pin: high, low, input, pullup, pwm (duty 0 … 1, frequency Hz), servo (angle 0 … 180°) or release.", new[]
                        {
                            R("pin", Str()), O("board", Str()), R("mode", Str()), O("duty", Num()), O("frequency", Num()), O("angle", Num()),
                        }),
                        Obj("Differential drive: v (m/s) and w (rad/s).", new[]
                        {
                            R("drive", Obj("The drive's command", new[] { R("v", Num()), O("w", Num()) })),
                        }),
                        Obj("A flight command: armed, throttle 0 … 1, roll / pitch / yaw −1 … 1, mode, target_altitude.", new[] { R("flight", new JsonObject { ["type"] = "object" }) }),
                        Obj("Any of the API's acting methods by name.", new[]
                        {
                            R("method", Enum("actuator.set", "actuator.release", "pin.write", "drive.differential", "drive.stop", "flight.arm", "flight.set", "flight.motors", "serial.write", "object.set_pose", "joint.target", "control.set")),
                            O("params", new JsonObject { ["type"] = "object" }),
                        })),
                },
                ["event"] = Obj("Something that happened in the run (events.poll, sim.step events, events.subscribe); keyed on code, not on the words.", new[]
                {
                    R("time", Num()), R("source", Str()), R("kind", Enum("info", "warning", "failure", "impact")), R("code", Str()), R("message", Str()),
                    O("message_tr", Str()), O("value", Num()), O("area", Str()),
                }),
                ["step_result"] = Obj("sim.step's answer.", new[]
                {
                    R("time", Num()), R("steps", Int()), R("sim_time", Num()), R("wall_time", Num()), R("rtf", Num()), R("halted", Bool()),
                    R("failed", Arr(Str())), R("events_pending", Int()), R("truncated", Bool()), R("cancelled", Bool()),
                    O("observation", Ref("observation")), O("events", Arr(Ref("event"))),
                }),
            };

            return new JsonObject
            {
                ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
                ["$id"] = Id,
                ["title"] = "RobotWin Studio API: observations, actions and events",
                ["description"] = "What an agent reads and sends every step. A client ignores fields it does not know: a field added raises the minor version, one taken away or renamed the major.",
                ["version"] = Version,
                ["$defs"] = defs,
            };
        }

        /// <summary>The document as published (indented, \n line ends on every system).</summary>
        public static string Text() => Document().ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n") + "\n";

        private static JsonObject Also(this JsonObject o, Action<JsonObject> change)
        {
            change(o);
            return o;
        }
    }
}
