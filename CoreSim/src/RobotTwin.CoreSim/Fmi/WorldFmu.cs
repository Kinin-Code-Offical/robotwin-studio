using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>[fmu-disa] What an FMU's native runtime drives: a circuit or a world, the same calls either way.</summary>
    public interface IFmuModel
    {
        string Guid { get; }
        double Time { get; }
        List<string> Warnings { get; }
        void Initialise(double startTime);
        bool Set(uint vr, double value);
        bool Get(uint vr, out double value);
        void DoStep(double h);
    }

    /// <summary>[fmu-disa] One variable of a world exported as an FMU.</summary>
    public sealed class WorldFmuPort
    {
        public string Name { get; set; } = string.Empty;
        public uint ValueReference { get; set; }
        public bool Input { get; set; }
        public string Unit { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }

    /// <summary>[fmu-disa] What a world FMU's runtime reads from its resources (interface.json beside world.json).</summary>
    public sealed class WorldFmuInterface
    {
        public string Guid { get; set; } = string.Empty;
        public string ModelName { get; set; } = string.Empty;

        /// <summary>The simulation's own step inside a communication step (s).</summary>
        public double Step { get; set; } = 0.01;

        public bool Firmware { get; set; }
        public int Seed { get; set; } = 1;
        public List<WorldFmuPort> Ports { get; set; } = new List<WorldFmuPort>();
    }

    /// <summary>
    /// [fmu-disa] A world as an FMI 2.0 co-simulation FMU's model: the engine itself, in the FMU's binary, runs the world
    /// (world.load on its document), and each communication step is sim.step after the inputs are set. Inputs:
    /// <c>actuator.mode</c> (an actuator by name, mode voltage, duty, speed, torque or angle) and <c>pin.PIN</c> (a pin's PWM
    /// duty, 0 … 1). Outputs: <c>sensor.field</c> (a field of a sensor's reading, dots into it, numbers into lists),
    /// <c>actuator.field</c> (a field of actuator.list: speed_rpm, current_a …),
    /// <c>object.x|y|z|vx|vy|vz|wx|wy|wz|roll|pitch|yaw</c> (a body's state, m, m/s, rad/s, rad), <c>pin.PIN.voltage</c> and
    /// <c>time</c>.
    /// </summary>
    public sealed class WorldFmuModel : IFmuModel, IDisposable
    {
        private static readonly string[] Modes = { "voltage", "duty", "speed", "torque", "angle" };
        private static readonly string[] BodyFields = { "x", "y", "z", "vx", "vy", "vz", "wx", "wy", "wz", "roll", "pitch", "yaw" };
        private readonly string _worldJson;
        private readonly Dictionary<uint, double> _inputs = new Dictionary<uint, double>();
        private readonly Dictionary<uint, double> _outputs = new Dictionary<uint, double>();
        private readonly HashSet<uint> _changed = new HashSet<uint>();
        private ApiSession? _session;

        public WorldFmuModel(WorldFmuInterface iface, string worldJson)
        {
            Interface = iface;
            _worldJson = worldJson;
            foreach (var p in iface.Ports.Where(p => p.Input)) _inputs[p.ValueReference] = 0;
        }

        public WorldFmuInterface Interface { get; }
        public string Guid => Interface.Guid;
        public double Time { get; private set; }
        public List<string> Warnings { get; } = new List<string>();

        public static bool IsWorld(string resources) => File.Exists(Path.Combine(resources, "world.json"));

        public static WorldFmuModel Load(string resources, System.Text.Json.Serialization.Metadata.JsonTypeInfo<WorldFmuInterface>? interfaceInfo = null)
        {
            string ifaceJson = File.ReadAllText(Path.Combine(resources, "interface.json"));
            var iface = (interfaceInfo != null ? JsonSerializer.Deserialize(ifaceJson, interfaceInfo) : JsonSerializer.Deserialize<WorldFmuInterface>(ifaceJson))
                        ?? throw new InvalidDataException("interface.json could not be read");
            return new WorldFmuModel(iface, File.ReadAllText(Path.Combine(resources, "world.json")));
        }

        private JsonNode Call(string method, JsonObject p)
        {
            var s = _session ?? throw new InvalidOperationException("the FMU was not initialised");
            var line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString();
            var answer = JsonNode.Parse(s.Handle(line)!)!;
            if (answer["error"] is JsonNode e) throw new InvalidOperationException(method + ": " + (string?)e["message"]);
            return answer["result"]!;
        }

        public void Initialise(double startTime)
        {
            _session?.Dispose();
            _session = new ApiSession();
            Call("world.load", new JsonObject { ["world_json"] = _worldJson, ["firmware"] = Interface.Firmware, ["seed"] = Interface.Seed });
            Time = startTime;
            _changed.UnionWith(_inputs.Keys);
            Apply();
            Read();
        }

        public bool Set(uint vr, double value)
        {
            if (!_inputs.ContainsKey(vr)) return false;
            _inputs[vr] = value;
            _changed.Add(vr);
            return true;
        }

        public bool Get(uint vr, out double value)
        {
            if (_inputs.TryGetValue(vr, out value)) return true;
            if (_outputs.TryGetValue(vr, out value)) return true;
            value = 0;
            return Interface.Ports.Any(p => p.ValueReference == vr);
        }

        public void DoStep(double h)
        {
            Apply();
            int steps = Math.Max(1, (int)Math.Round(h / Math.Max(1e-9, Interface.Step)));
            Call("sim.step", new JsonObject { ["dt"] = h / steps, ["steps"] = steps });
            Time += h;
            Read();
        }

        private void Apply()
        {
            foreach (uint vr in _changed.OrderBy(x => x))
            {
                var port = Interface.Ports.First(p => p.ValueReference == vr);
                double v = _inputs[vr];
                var (head, tail) = Split(port.Name);
                if (head == "pin") Call("pin.write", new JsonObject { ["pin"] = tail, ["mode"] = "pwm", ["duty"] = Math.Max(0, Math.Min(1, v)) });
                else Call("actuator.set", new JsonObject { ["name"] = head, ["mode"] = tail, ["value"] = v });
            }

            _changed.Clear();
        }

        private void Read()
        {
            var readings = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            foreach (var port in Interface.Ports.Where(p => !p.Input)) _outputs[port.ValueReference] = Value(port.Name, readings);
        }

        /// <summary>An output's value now (the same names <see cref="Check"/> accepts).</summary>
        private double Value(string name, Dictionary<string, JsonNode> cache)
        {
            if (name == "time") return Time;
            var (head, tail) = Split(name);
            if (head == "pin")
            {
                int dot = tail.LastIndexOf('.');
                string pin = dot > 0 ? tail.Substring(0, dot) : tail, field = dot > 0 ? tail.Substring(dot + 1) : "voltage";
                return Number(Call("pin.read", new JsonObject { ["pin"] = pin })[field], name);
            }

            if (!cache.TryGetValue(head, out var reading))
            {
                bool sensor = ((JsonArray)Call("sensor.list", new JsonObject())).Any(x => (string?)x?["name"] == head);
                var actuator = sensor ? null : ((JsonArray)Call("actuator.list", new JsonObject())).FirstOrDefault(x => (string?)x?["name"] == head || (string?)x?["id"] == head);
                reading = sensor ? Call("sensor.read", new JsonObject { ["name"] = head })
                    : actuator != null && !BodyFields.Contains(tail) ? actuator
                    : Call("object.get_pose", new JsonObject { ["id"] = head });
                cache[head] = reading;
            }

            if (BodyFields.Contains(tail) && reading["position"] is JsonArray pos)
            {
                JsonNode? Pick(string key, int i) => reading[key] is JsonArray a && a.Count > i ? a[i] : null;
                return tail switch
                {
                    "x" => Number(pos[0], name), "y" => Number(pos[1], name), "z" => Number(pos[2], name),
                    "vx" => Number(Pick("linear_velocity", 0), name), "vy" => Number(Pick("linear_velocity", 1), name), "vz" => Number(Pick("linear_velocity", 2), name),
                    "wx" => Number(Pick("angular_velocity", 0), name), "wy" => Number(Pick("angular_velocity", 1), name), "wz" => Number(Pick("angular_velocity", 2), name),
                    "roll" => Number(Pick("rpy", 0), name), "pitch" => Number(Pick("rpy", 1), name), _ => Number(Pick("rpy", 2), name)
                };
            }

            JsonNode? node = reading;
            foreach (string part in tail.Split('.'))
                node = node is JsonArray a && int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? (i < a.Count ? a[i] : null) : node?[part];
            return Number(node, name);
        }

        private static double Number(JsonNode? node, string name)
        {
            if (node is JsonValue v)
            {
                if (v.TryGetValue(out double d)) return d;
                if (v.TryGetValue(out bool b)) return b ? 1 : 0;
            }

            throw new InvalidOperationException(name + ": not a number in the reading");
        }

        private static (string Head, string Tail) Split(string name)
        {
            int dot = name.IndexOf('.');
            return dot <= 0 ? (name, string.Empty) : (name.Substring(0, dot), name.Substring(dot + 1));
        }

        /// <summary>A port's unit and what it is, or why the name is not one this model can drive or read.</summary>
        public static (string Unit, string Description) Describe(string name, bool input)
        {
            var (head, tail) = Split(name);
            if (input)
            {
                if (head == "pin" && tail.Length > 0) return (string.Empty, "PWM duty of pin " + tail + " (0 … 1)");
                if (!Modes.Contains(tail)) throw new ArgumentException(name + ": an input is actuator.mode (voltage, duty, speed, torque, angle) or pin.PIN");
                return (tail switch { "voltage" => "V", "torque" => "N.m", "speed" => "rad/s", "angle" => "deg", _ => string.Empty }, head + " " + tail);
            }

            if (name == "time") return ("s", "simulated time");
            if (head == "pin") return (tail.EndsWith(".level", StringComparison.Ordinal) ? string.Empty : "V", "pin " + tail);
            if (BodyFields.Contains(tail))
                return (tail.StartsWith("v", StringComparison.Ordinal) ? "m/s" : tail.StartsWith("w", StringComparison.Ordinal) ? "rad/s" : tail.Length == 1 ? "m" : "rad", head + " " + tail);
            if (tail.Length == 0) throw new ArgumentException(name + ": an output is sensor.field, object.x|y|z|vx|vy|vz|wx|wy|wz|roll|pitch|yaw, pin.PIN.voltage or time");
            return (string.Empty, head + " " + tail);
        }

        /// <summary>Starts the model once and reads every output: a name it cannot read fails here, not in the importer.</summary>
        public void Check()
        {
            Initialise(0);
            Apply();
        }

        public void Dispose() => _session?.Dispose();
    }

    /// <summary>[fmu-disa] Packs a world as an FMI 2.0 co-simulation FMU around the NativeAOT runtime.</summary>
    public static class WorldFmuExporter
    {
        public static WorldFmuInterface Interface(string modelName, IEnumerable<string> inputs, IEnumerable<string> outputs, double step, bool firmware, int seed)
        {
            var iface = new WorldFmuInterface { Guid = "{" + System.Guid.NewGuid() + "}", ModelName = modelName, Step = step, Firmware = firmware, Seed = seed };
            uint vr = 0;
            foreach (var (name, input) in inputs.Select(n => (n, true)).Concat(outputs.Select(n => (n, false))))
            {
                if (iface.Ports.Any(p => p.Name == name)) throw new ArgumentException(name + ": named twice");
                var (unit, what) = WorldFmuModel.Describe(name, input);
                iface.Ports.Add(new WorldFmuPort { Name = name, ValueReference = vr++, Input = input, Unit = unit, Description = what });
            }

            return iface;
        }

        private static readonly Dictionary<string, string> BaseUnits = new Dictionary<string, string>
        {
            ["V"] = "kg=\"1\" m=\"2\" s=\"-3\" A=\"-1\"", ["m"] = "m=\"1\"", ["m/s"] = "m=\"1\" s=\"-1\"", ["rad"] = "rad=\"1\"", ["rad/s"] = "rad=\"1\" s=\"-1\"",
            ["N.m"] = "kg=\"1\" m=\"2\" s=\"-2\"", ["deg"] = "rad=\"1\" factor=\"0.017453292519943295\"", ["s"] = "s=\"1\""
        };

        public static string ModelDescription(WorldFmuInterface iface, string identifier, string description)
        {
            var c = CultureInfo.InvariantCulture;
            string E(string s) => SecurityElement.Escape(s) ?? string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine($"<fmiModelDescription fmiVersion=\"2.0\" modelName=\"{E(iface.ModelName)}\" guid=\"{E(iface.Guid)}\" description=\"{E(description)}\"");
            sb.AppendLine($"                     generationTool=\"RobotWin Studio\" generationDateAndTime=\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\" variableNamingConvention=\"structured\" numberOfEventIndicators=\"0\">");
            sb.AppendLine($"  <CoSimulation modelIdentifier=\"{E(identifier)}\" canHandleVariableCommunicationStepSize=\"true\" canNotUseMemoryManagementFunctions=\"true\"/>");
            var units = iface.Ports.Select(p => p.Unit).Where(u => u.Length > 0).Distinct().OrderBy(u => u, StringComparer.Ordinal).ToList();
            if (units.Count > 0)
            {
                sb.AppendLine("  <UnitDefinitions>");
                foreach (var u in units) sb.AppendLine($"    <Unit name=\"{E(u)}\"><BaseUnit {BaseUnits[u]}/></Unit>");
                sb.AppendLine("  </UnitDefinitions>");
            }

            sb.AppendLine(string.Format(c, "  <DefaultExperiment startTime=\"0\" stepSize=\"{0}\"/>", iface.Step));
            sb.AppendLine("  <ModelVariables>");
            foreach (var p in iface.Ports)
            {
                string causality = p.Input ? "input" : "output";
                string start = p.Input ? " start=\"0\"" : string.Empty;
                string initial = p.Input ? string.Empty : " initial=\"calculated\"";
                string unit = p.Unit.Length > 0 ? $" unit=\"{E(p.Unit)}\"" : string.Empty;
                sb.AppendLine($"    <ScalarVariable name=\"{E(p.Name)}\" valueReference=\"{p.ValueReference}\" causality=\"{causality}\" variability=\"continuous\"{initial} description=\"{E(p.Description)}\"><Real{unit}{start}/></ScalarVariable>");
            }

            sb.AppendLine("  </ModelVariables>");
            sb.AppendLine("  <ModelStructure>");
            var outputs = iface.Ports.Select((p, i) => (p, i)).Where(x => !x.p.Input).ToList();
            if (outputs.Count > 0)
            {
                sb.AppendLine("    <Outputs>");
                foreach (var (_, i) in outputs) sb.AppendLine($"      <Unknown index=\"{i + 1}\"/>");
                sb.AppendLine("    </Outputs>");
                sb.AppendLine("    <InitialUnknowns>");
                foreach (var (_, i) in outputs) sb.AppendLine($"      <Unknown index=\"{i + 1}\"/>");
                sb.AppendLine("    </InitialUnknowns>");
            }

            sb.AppendLine("  </ModelStructure>");
            sb.AppendLine("</fmiModelDescription>");
            return sb.ToString();
        }

        /// <summary>[fmu-disa] FMI 3.0's independent variable: the "time" output when one was asked, else a reference past the ports.</summary>
        public static uint TimeReference(WorldFmuInterface iface) =>
            iface.Ports.FirstOrDefault(p => !p.Input && p.Name == "time") is { } t ? t.ValueReference : iface.Ports.Count == 0 ? 0u : iface.Ports.Max(p => p.ValueReference) + 1;

        /// <summary>[fmu-disa] The FMI 3.0 description: Float64 ports with their units, time the independent variable.</summary>
        public static string ModelDescription3(WorldFmuInterface iface, string identifier, string description)
        {
            var c = CultureInfo.InvariantCulture;
            string E(string s) => SecurityElement.Escape(s) ?? string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine($"<fmiModelDescription fmiVersion=\"3.0\" modelName=\"{E(iface.ModelName)}\" instantiationToken=\"{E(iface.Guid)}\" description=\"{E(description)}\"");
            sb.AppendLine($"                     generationTool=\"RobotWin Studio\" generationDateAndTime=\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\" variableNamingConvention=\"structured\">");
            sb.AppendLine($"  <CoSimulation modelIdentifier=\"{E(identifier)}\" canHandleVariableCommunicationStepSize=\"true\" canGetAndSetFMUState=\"false\" canSerializeFMUState=\"false\" hasEventMode=\"false\" providesIntermediateUpdate=\"false\"/>");
            var units = iface.Ports.Select(p => p.Unit).Append("s").Where(u => u.Length > 0 && BaseUnits.ContainsKey(u)).Distinct().OrderBy(u => u, StringComparer.Ordinal).ToList();
            if (units.Count > 0)
            {
                sb.AppendLine("  <UnitDefinitions>");
                foreach (var u in units) sb.AppendLine($"    <Unit name=\"{E(u)}\"><BaseUnit {BaseUnits[u]}/></Unit>");
                sb.AppendLine("  </UnitDefinitions>");
            }

            sb.AppendLine(string.Format(c, "  <DefaultExperiment startTime=\"0\" stepSize=\"{0}\"/>", iface.Step));
            sb.AppendLine("  <ModelVariables>");
            uint time = TimeReference(iface);
            if (!iface.Ports.Any(p => p.ValueReference == time))
                sb.AppendLine($"    <Float64 name=\"time\" valueReference=\"{time}\" causality=\"independent\" variability=\"continuous\" unit=\"s\" description=\"simulated time\"/>");
            foreach (var p in iface.Ports)
            {
                string unit = p.Unit.Length > 0 ? $" unit=\"{E(p.Unit)}\"" : string.Empty;
                string attributes = p.ValueReference == time ? "causality=\"independent\" variability=\"continuous\""
                    : p.Input ? "causality=\"input\" variability=\"continuous\" start=\"0\"" : "causality=\"output\" variability=\"continuous\" initial=\"calculated\"";
                sb.AppendLine($"    <Float64 name=\"{E(p.Name)}\" valueReference=\"{p.ValueReference}\" {attributes}{unit} description=\"{E(p.Description)}\"/>");
            }

            sb.AppendLine("  </ModelVariables>");
            sb.AppendLine("  <ModelStructure>");
            foreach (var p in iface.Ports.Where(p => !p.Input && p.ValueReference != time)) sb.AppendLine($"    <Output valueReference=\"{p.ValueReference}\"/>");
            foreach (var p in iface.Ports.Where(p => !p.Input && p.ValueReference != time)) sb.AppendLine($"    <InitialUnknown valueReference=\"{p.ValueReference}\"/>");
            sb.AppendLine("  </ModelStructure>");
            sb.AppendLine("</fmiModelDescription>");
            return sb.ToString();
        }

        /// <summary>
        /// The FMU: description, the world and its interface in resources, the runtime (it answers FMI 2.0 and 3.0 alike) as
        /// binaries/win64/&lt;id&gt;.dll for 2.0, binaries/x86_64-windows/&lt;id&gt;.dll for 3.0; [esp32-linux] its Linux build
        /// (.so) under binaries/linux64 and binaries/x86_64-linux.
        /// </summary>
        public static byte[] Export(string worldJson, WorldFmuInterface iface, string runtimeDll, string title, int fmiVersion = 2)
        {
            if (fmiVersion != 2 && fmiVersion != 3) throw new ArgumentOutOfRangeException(nameof(fmiVersion), "FMI 2.0 or 3.0");
            string id = CircuitFmuExporter.Identifier(iface.ModelName);
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                void Text(string path, string text)
                {
                    using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                    w.Write(text);
                }

                Text("modelDescription.xml", fmiVersion == 3 ? ModelDescription3(iface, id, "RobotWin dünyası: " + title) : ModelDescription(iface, id, "RobotWin dünyası: " + title));
                Text("resources/world.json", worldJson);
                Text("resources/interface.json", JsonSerializer.Serialize(iface, new JsonSerializerOptions { WriteIndented = true }));
                CircuitFmuExporter.AddRuntime(zip, runtimeDll, id, fmiVersion);
            }

            return ms.ToArray();
        }
    }
}
