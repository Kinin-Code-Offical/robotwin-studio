using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>[fmu-export] One port of a circuit exported as an FMU: an input or output label's net.</summary>
    public sealed class CircuitFmuPort
    {
        public string Name { get; set; } = string.Empty;

        public uint ValueReference { get; set; }

        public bool Input { get; set; }
    }

    /// <summary>[fmu-export] What the exported FMU's runtime reads from its resources: the ports and the step.</summary>
    public sealed class CircuitFmuInterface
    {
        public string Guid { get; set; } = string.Empty;

        public string ModelName { get; set; } = string.Empty;

        public double Step { get; set; } = 1e-4;

        public List<CircuitFmuPort> Ports { get; set; } = new List<CircuitFmuPort>();
    }

    /// <summary>
    /// [fmu-export] A circuit as an FMI 2.0 co-simulation FMU. Its ports are the root sheet's global labels shaped as inputs and outputs
    /// (KiCad's label shapes): an input label's net is driven against ground by an ideal source at the value the importer
    /// sets (held over each communication step), an output label's net voltage is read. The FMU carries the schematic
    /// (resources/circuit.json), its ports (resources/interface.json), the parts of it that came from files
    /// (resources/parts.json) and RobotWin's own solver compiled to a native
    /// binary (binaries/win64/&lt;id&gt;.dll, built with NativeAOT from tools/RobotWin.FmuRuntime): the importer needs
    /// nothing installed.
    /// </summary>
    public static class CircuitFmuExporter
    {
        /// <summary>
        /// The ports a schematic offers: its root sheet's global labels shaped as inputs and outputs, one per name. [fmu-uclari] A plain
        /// label has no shape (what it is saved with reads as "input": every net named was driven, the ground too); a name is an output
        /// when any of its labels says so.
        /// </summary>
        public static List<CircuitFmuPort> Ports(Schematic schematic)
        {
            var ports = new List<CircuitFmuPort>();
            foreach (var l in schematic.Labels.Where(l => l.Sheet == null && (l.Global || l.Hierarchical) && !l.IsDirective && !string.IsNullOrWhiteSpace(l.Name)))
            {
                if (l.Shape != LabelShape.Input && l.Shape != LabelShape.Output || Schematic.IsGroundName(l.Name)) continue;
                var port = ports.Find(p => string.Equals(p.Name, l.Name, StringComparison.OrdinalIgnoreCase));
                if (port == null) ports.Add(port = new CircuitFmuPort { Name = l.Name, Input = true, ValueReference = (uint)ports.Count });
                port.Input &= l.Shape == LabelShape.Input;
            }

            return ports;
        }

        /// <summary>[fmu-oda] The room's temperature in an export, a parameter set before the run: the value reference after time's.</summary>
        public static uint AmbientReference(CircuitFmuInterface iface) => TimeReference(iface) + 1;

        /// <summary>A variable's name that no port has: "ambient", or "ambient_" beside a label of that name.</summary>
        private static string Free(CircuitFmuInterface iface, string name)
        {
            while (iface.Ports.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) name += "_";
            return name;
        }

        /// <summary>The FMU's model identifier: letters, digits and underscores, starting with a letter.</summary>
        public static string Identifier(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name) sb.Append(c < 128 && char.IsLetterOrDigit(c) ? c : '_');
            string id = sb.ToString().Trim('_');
            if (id.Length == 0 || !char.IsLetter(id[0])) id = "circuit_" + id;
            return id;
        }

        public static string ModelDescription(CircuitFmuInterface iface, string identifier, string description)
        {
            var c = CultureInfo.InvariantCulture;
            string E(string s) => SecurityElement.Escape(s) ?? string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine($"<fmiModelDescription fmiVersion=\"2.0\" modelName=\"{E(iface.ModelName)}\" guid=\"{E(iface.Guid)}\" description=\"{E(description)}\"");
            sb.AppendLine($"                     generationTool=\"RobotWin Studio\" generationDateAndTime=\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\" variableNamingConvention=\"flat\" numberOfEventIndicators=\"0\">");
            sb.AppendLine($"  <CoSimulation modelIdentifier=\"{E(identifier)}\" canHandleVariableCommunicationStepSize=\"true\" canNotUseMemoryManagementFunctions=\"true\"/>");
            sb.AppendLine("  <UnitDefinitions><Unit name=\"V\"><BaseUnit kg=\"1\" m=\"2\" s=\"-3\" A=\"-1\"/></Unit><Unit name=\"degC\"><BaseUnit K=\"1\" offset=\"273.15\"/></Unit></UnitDefinitions>");
            sb.AppendLine(string.Format(c, "  <DefaultExperiment startTime=\"0\" stepSize=\"{0}\"/>", iface.Step));
            sb.AppendLine("  <ModelVariables>");
            foreach (var p in iface.Ports)
            {
                string causality = p.Input ? "input" : "output";
                string start = p.Input ? " start=\"0\"" : string.Empty;
                string initial = p.Input ? string.Empty : " initial=\"calculated\"";
                sb.AppendLine($"    <ScalarVariable name=\"{E(p.Name)}\" valueReference=\"{p.ValueReference}\" causality=\"{causality}\" variability=\"continuous\"{initial} description=\"{(p.Input ? "voltage in, against GND" : "the net's voltage against GND")}\"><Real unit=\"V\"{start}/></ScalarVariable>");
            }

            sb.AppendLine($"    <ScalarVariable name=\"{E(Free(iface, "ambient"))}\" valueReference=\"{AmbientReference(iface)}\" causality=\"parameter\" variability=\"fixed\" initial=\"exact\" description=\"the room's temperature\"><Real unit=\"degC\" start=\"25\"/></ScalarVariable>");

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

        /// <summary>[fmi3] The independent variable's (time's) value reference in an FMI 3.0 export: the one after the ports'.</summary>
        public static uint TimeReference(CircuitFmuInterface iface) => iface.Ports.Count == 0 ? 0u : iface.Ports.Max(p => p.ValueReference) + 1;

        /// <summary>
        /// [fmi3] The FMI 3.0 description of the same model: a co-simulation FMU without event mode, its ports as Float64
        /// variables in volts, time as the independent variable, the outputs as initial unknowns.
        /// </summary>
        public static string ModelDescription3(CircuitFmuInterface iface, string identifier, string description)
        {
            var c = CultureInfo.InvariantCulture;
            string E(string s) => SecurityElement.Escape(s) ?? string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine($"<fmiModelDescription fmiVersion=\"3.0\" modelName=\"{E(iface.ModelName)}\" instantiationToken=\"{E(iface.Guid)}\" description=\"{E(description)}\"");
            sb.AppendLine($"                     generationTool=\"RobotWin Studio\" generationDateAndTime=\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\" variableNamingConvention=\"flat\">");
            sb.AppendLine($"  <CoSimulation modelIdentifier=\"{E(identifier)}\" canHandleVariableCommunicationStepSize=\"true\" canGetAndSetFMUState=\"false\" canSerializeFMUState=\"false\" hasEventMode=\"false\" providesIntermediateUpdate=\"false\"/>");
            sb.AppendLine("  <UnitDefinitions><Unit name=\"V\"><BaseUnit kg=\"1\" m=\"2\" s=\"-3\" A=\"-1\"/></Unit><Unit name=\"s\"><BaseUnit s=\"1\"/></Unit><Unit name=\"degC\"><BaseUnit K=\"1\" offset=\"273.15\"/></Unit></UnitDefinitions>");
            sb.AppendLine(string.Format(c, "  <DefaultExperiment startTime=\"0\" stepSize=\"{0}\"/>", iface.Step));
            sb.AppendLine("  <ModelVariables>");
            sb.AppendLine($"    <Float64 name=\"{E(Free(iface, "time"))}\" valueReference=\"{TimeReference(iface)}\" causality=\"independent\" variability=\"continuous\" unit=\"s\" description=\"simulated time\"/>");
            foreach (var p in iface.Ports)
            {
                string attributes = p.Input ? "causality=\"input\" variability=\"continuous\" start=\"0\"" : "causality=\"output\" variability=\"continuous\" initial=\"calculated\"";
                sb.AppendLine($"    <Float64 name=\"{E(p.Name)}\" valueReference=\"{p.ValueReference}\" {attributes} unit=\"V\" description=\"{(p.Input ? "voltage in, against GND" : "the net's voltage against GND")}\"/>");
            }

            sb.AppendLine($"    <Float64 name=\"{E(Free(iface, "ambient"))}\" valueReference=\"{AmbientReference(iface)}\" causality=\"parameter\" variability=\"fixed\" start=\"25\" unit=\"degC\" description=\"the room's temperature\"/>");

            sb.AppendLine("  </ModelVariables>");
            sb.AppendLine("  <ModelStructure>");
            foreach (var p in iface.Ports.Where(p => !p.Input)) sb.AppendLine($"    <Output valueReference=\"{p.ValueReference}\"/>");
            foreach (var p in iface.Ports.Where(p => !p.Input)) sb.AppendLine($"    <InitialUnknown valueReference=\"{p.ValueReference}\"/>");
            sb.AppendLine("  </ModelStructure>");
            sb.AppendLine("</fmiModelDescription>");
            return sb.ToString();
        }

        /// <summary>
        /// Packs the FMU: the description, the schematic and its ports in resources, and <paramref name="runtimeDll"/> (the
        /// NativeAOT runtime, which answers FMI 2.0 and 3.0 alike) as the binary under the model's identifier, where the version
        /// asked looks for it (<see cref="AddRuntime"/>).
        /// </summary>
        public static byte[] Export(Schematic schematic, string modelName, string runtimeDll, double step = 1e-4, int fmiVersion = 2) =>
            Export(schematic, PartLibrary.Default, Interface(modelName, Ports(schematic), step), runtimeDll, fmiVersion);

        /// <summary>What an FMU says of itself: its name, its ports and a GUID of its own.</summary>
        public static CircuitFmuInterface Interface(string modelName, List<CircuitFmuPort> ports, double step = 1e-4) =>
            new CircuitFmuInterface { Guid = "{" + System.Guid.NewGuid() + "}", ModelName = modelName, Step = step, Ports = ports };

        /// <summary>
        /// [fmu-parca] The same with a library that holds more than the catalogue: the parts of the circuit that came from files
        /// (one's own, a module, an import) go along. A port is a net's name or a pin's ("U1.OUT").
        /// </summary>
        public static byte[] Export(Schematic schematic, PartLibrary library, CircuitFmuInterface iface, string runtimeDll, int fmiVersion = 2)
        {
            if (fmiVersion != 2 && fmiVersion != 3) throw new ArgumentOutOfRangeException(nameof(fmiVersion), "FMI 2.0 ya da 3.0");
            var unknown = schematic.Parts.Where(p => library.Find(p.PartId) == null).Select(p => p.RefDes + " (" + p.PartId + ")").ToList();
            if (unknown.Count > 0) throw Told.Invalid("Bilinmeyen parça: " + string.Join(", ", unknown), "not a known part: " + string.Join(", ", unknown));
            if (iface.Ports.All(p => p.Input)) throw Told.Invalid("Devrede FMU'nun çıkışı yok.", "The circuit has no output for the FMU.");
            string id = Identifier(iface.ModelName);
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                void Text(string path, string text)
                {
                    using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                    w.Write(text);
                }

                string described = $"RobotWin circuit: {schematic.Title}";
                Text("modelDescription.xml", fmiVersion == 3 ? ModelDescription3(iface, id, described) : ModelDescription(iface, id, described));
                Text("resources/circuit.json", schematic.ToJson());
                if (Carried(schematic, library) is { } parts) Text("resources/parts.json", parts);
                Text("resources/interface.json", JsonSerializer.Serialize(iface, new JsonSerializerOptions { WriteIndented = true }));
                AddRuntime(zip, runtimeDll, id, fmiVersion);
            }

            return ms.ToArray();
        }

        /// <summary>The circuit's parts that came from files, as they are solved: without their 3D models and footprints.</summary>
        private static string? Carried(Schematic schematic, PartLibrary library)
        {
            var own = new List<CustomPart>();
            library.Carry(own, schematic.Parts.Select(p => (p.PresetId, (string?)p.PartId)));
            if (own.Count == 0) return null;
            var parts = JsonSerializer.SerializeToNode(own, RobotWinFormats.Json)!.AsArray();
            foreach (var part in parts)
                foreach (string shape in new[] { nameof(CustomPart.Model3D), nameof(CustomPart.Footprint) }) part!.AsObject().Remove(JsonNamingPolicy.CamelCase.ConvertName(shape));
            return parts.ToJsonString();
        }

        /// <summary>
        /// [esp32-linux] The runtime as the FMU's binary where FMI looks for it: a .dll under binaries/win64 (2.0) or
        /// binaries/x86_64-windows (3.0), a .so under binaries/linux64 or binaries/x86_64-linux; the other system's build,
        /// when it lies beside the one given (robotwin_fmu.dll and robotwin_fmu.so), goes in too, so the FMU runs on both.
        /// </summary>
        internal static void AddRuntime(ZipArchive zip, string runtime, string id, int fmiVersion)
        {
            string stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(runtime)) ?? ".", Path.GetFileNameWithoutExtension(runtime));
            bool any = false;
            foreach (var (ext, fmi2, fmi3) in new[] { (".dll", "win64", "x86_64-windows"), (".so", "linux64", "x86_64-linux") })
            {
                string path = string.Equals(Path.GetExtension(runtime), ext, StringComparison.OrdinalIgnoreCase) ? runtime : stem + ext;
                if (!File.Exists(path)) continue;
                zip.CreateEntryFromFile(path, $"binaries/{(fmiVersion == 3 ? fmi3 : fmi2)}/{id}{ext}");
                any = true;
            }

            if (!any) throw new FileNotFoundException("the FMU runtime is not a .dll or a .so", runtime);
        }
    }

    /// <summary>
    /// [fmu-export] The exported FMU's model, run by its native binary: the schematic compiled with its parts, an
    /// ideal source on every input net, the solver started at the operating point and stepped over each communication step
    /// with the inputs held.
    /// </summary>
    public sealed class CircuitFmuModel : IFmuModel
    {
        private readonly Schematic _schematic;
        private readonly PartLibrary _library;
        private readonly Dictionary<uint, DcWaveform> _inputs = new Dictionary<uint, DcWaveform>();
        private readonly Dictionary<uint, int> _outputs = new Dictionary<uint, int>();
        private AnalogSimulator? _sim;
        private CompiledCircuit? _compiled;
        private double _ambient = 25;
        private bool _ran;

        public CircuitFmuModel(CircuitFmuInterface iface, Schematic schematic, PartLibrary? library = null)
        {
            Interface = iface;
            _schematic = schematic;
            _library = library ?? PartLibrary.Default;
        }

        public CircuitFmuInterface Interface { get; }

        public string Guid => Interface.Guid;

        public double Time { get; private set; }

        public List<string> Warnings { get; } = new List<string>();

        /// <summary>
        /// Reads the model from an unpacked FMU's resources folder; a NativeAOT binary passes its source-generated metadata
        /// (reflection cannot make the serializer's generic types there).
        /// </summary>
        public static CircuitFmuModel Load(string resources, System.Text.Json.Serialization.Metadata.JsonTypeInfo<CircuitFmuInterface>? interfaceInfo = null,
            System.Text.Json.Serialization.Metadata.JsonTypeInfo<Schematic>? schematicInfo = null)
        {
            string ifaceJson = File.ReadAllText(Path.Combine(resources, "interface.json"));
            var iface = (interfaceInfo != null ? JsonSerializer.Deserialize(ifaceJson, interfaceInfo) : JsonSerializer.Deserialize<CircuitFmuInterface>(ifaceJson))
                        ?? throw new InvalidDataException("interface.json could not be read");
            string circuit = File.ReadAllText(Path.Combine(resources, "circuit.json")), parts = Path.Combine(resources, "parts.json");
            PartLibrary? library = null;
            if (File.Exists(parts))
            {
                library = PartLibrary.Default.Catalogue();   // (another FMU in the same tool may have parts of the same names)
                ProjectPackage.RegisterParts(JsonSerializer.Deserialize<List<CustomPart>>(File.ReadAllText(parts), RobotWinFormats.Json) ?? new List<CustomPart>(), library);
            }

            return new CircuitFmuModel(iface, schematicInfo != null ? Schematic.FromJson(circuit, schematicInfo) : Schematic.FromJson(circuit), library);
        }

        /// <summary>The node of a port: a net of its name, or a pin ("U1.OUT"); -1 when the circuit has neither.</summary>
        internal static int NodeOf(CompiledCircuit compiled, string port) =>
            compiled.NodeByNet.TryGetValue(port, out int net) ? net : compiled.NodeByPin.TryGetValue(port, out int pin) ? pin : -1;

        /// <summary>Compiles the circuit with its input sources, and starts it at the operating point with the inputs given so far.</summary>
        public void Initialise(double startTime)
        {
            var levels = _inputs.ToDictionary(kv => kv.Key, kv => kv.Value.Level);
            _inputs.Clear();
            _outputs.Clear();
            Warnings.Clear();   // (asked for an output, the importer starts it again when the initialisation ends)
            _ran = false;
            _compiled = CircuitCompiler.Compile(_schematic, _library, new CompileOptions { Tolerances = _schematic.Tolerances, AmbientC = _ambient });   // [gercek-deger]
            var circuit = _compiled.Circuit;
            // a pin alone on an input port's net is not left open: the port's source drives that net
            var portNodes = new HashSet<int>(Interface.Ports.Where(p => p.Input).Select(p => NodeOf(_compiled, p.Name)));
            foreach (var w in _compiled.WarningsTold)
            {
                var open = System.Text.RegularExpressions.Regex.Match(w.Turkish, @"^(\S+) hiçbir yere bağlı değil\.$");
                if (open.Success && _compiled.NodeByPin.TryGetValue(open.Groups[1].Value, out int pinNode) && portNodes.Contains(pinNode)) continue;
                Warnings.Add(w.English);   // [api-dil] the log of the tool that runs the FMU
            }
            foreach (var p in Interface.Ports)
            {
                int node = NodeOf(_compiled, p.Name) is >= 0 and var known ? known : circuit.Node(p.Name);
                if (p.Input)
                {
                    var level = new DcWaveform(levels.TryGetValue(p.ValueReference, out double v) ? v : 0);
                    circuit.Add(new VoltageSource("FMU." + p.Name, node, AnalogCircuit.Ground, level));
                    _inputs[p.ValueReference] = level;
                }
                else _outputs[p.ValueReference] = node;
            }

            _sim = new AnalogSimulator(circuit, new AnalogOptions { MaxStep = Math.Min(Interface.Step, 1e-4), AmbientTempC = _ambient });
            _sim.Initialize(InitialState.OperatingPoint);
            Time = startTime;
        }

        /// <summary>Before initialisation an input only remembers its value; after it, the source takes it at once. The room's temperature is given before the first step.</summary>
        public bool Set(uint vr, double value)
        {
            if (vr == CircuitFmuExporter.AmbientReference(Interface))
            {
                if (_ran || !(value >= -273.15 && value <= 1000)) return false;
                if (value == _ambient) return true;
                _ambient = value;
                if (_sim != null) Initialise(Time);   // an output was asked before it
                return true;
            }

            if (_inputs.TryGetValue(vr, out var w))
            {
                w.Level = value;
                return true;
            }

            var port = Interface.Ports.FirstOrDefault(p => p.ValueReference == vr && p.Input);
            if (port == null) return false;
            _inputs[vr] = new DcWaveform(value);
            return true;
        }

        public bool Get(uint vr, out double value)
        {
            if (vr == CircuitFmuExporter.AmbientReference(Interface))
            {
                value = _ambient;
                return true;
            }

            if (_inputs.TryGetValue(vr, out var w))
            {
                value = w.Level;
                return true;
            }

            if (_sim != null && _outputs.TryGetValue(vr, out int node))
            {
                value = _sim.NodeVoltage(node);
                return true;
            }

            value = 0;
            return Interface.Ports.Any(p => p.ValueReference == vr);
        }

        /// <summary>One communication step: the solver runs from the current time over <paramref name="h"/>.</summary>
        public void DoStep(double h)
        {
            var sim = _sim ?? throw new InvalidOperationException("the FMU was not initialised");
            _ran = true;
            double done = 0;
            while (done < h - 1e-15)
            {
                double dt = Math.Min(h - done, 1e-3);
                sim.Step(dt);
                done += dt;
            }

            Time += h;
        }
    }
}
