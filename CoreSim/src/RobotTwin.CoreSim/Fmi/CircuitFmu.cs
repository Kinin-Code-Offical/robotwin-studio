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
    /// [fmu-export] A circuit as an FMI 2.0 co-simulation FMU. Its ports are the root sheet's input and output labels
    /// (KiCad's label shapes): an input label's net is driven against ground by an ideal source at the value the importer
    /// sets (held over each communication step), an output label's net voltage is read. The FMU carries the schematic
    /// (resources/circuit.json), its ports (resources/interface.json) and RobotWin's own solver compiled to a native
    /// binary (binaries/win64/&lt;id&gt;.dll, built with NativeAOT from tools/RobotWin.FmuRuntime): the importer needs
    /// nothing installed.
    /// </summary>
    public static class CircuitFmuExporter
    {
        /// <summary>The ports a schematic offers: its root sheet's input and output labels, one per name.</summary>
        public static List<CircuitFmuPort> Ports(Schematic schematic)
        {
            var ports = new List<CircuitFmuPort>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint vr = 0;
            foreach (var l in schematic.Labels.Where(l => l.Sheet == null && !l.IsDirective && !string.IsNullOrWhiteSpace(l.Name)))
            {
                if (l.Shape != LabelShape.Input && l.Shape != LabelShape.Output) continue;
                if (!seen.Add(l.Name)) continue;
                ports.Add(new CircuitFmuPort { Name = l.Name, Input = l.Shape == LabelShape.Input, ValueReference = vr++ });
            }

            return ports;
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
            sb.AppendLine("  <UnitDefinitions><Unit name=\"V\"><BaseUnit kg=\"1\" m=\"2\" s=\"-3\" A=\"-1\"/></Unit></UnitDefinitions>");
            sb.AppendLine(string.Format(c, "  <DefaultExperiment startTime=\"0\" stepSize=\"{0}\"/>", iface.Step));
            sb.AppendLine("  <ModelVariables>");
            foreach (var p in iface.Ports)
            {
                string causality = p.Input ? "input" : "output";
                string start = p.Input ? " start=\"0\"" : string.Empty;
                string initial = p.Input ? string.Empty : " initial=\"calculated\"";
                sb.AppendLine($"    <ScalarVariable name=\"{E(p.Name)}\" valueReference=\"{p.ValueReference}\" causality=\"{causality}\" variability=\"continuous\"{initial} description=\"{(p.Input ? "gerilim girişi (GND'ye göre)" : "ağın gerilimi (GND'ye göre)")}\"><Real unit=\"V\"{start}/></ScalarVariable>");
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

        /// <summary>
        /// Packs the FMU: the description, the schematic and its ports in resources, and <paramref name="runtimeDll"/> (the
        /// NativeAOT runtime) as the binary under the model's identifier.
        /// </summary>
        public static byte[] Export(Schematic schematic, string modelName, string runtimeDll, double step = 1e-4)
        {
            var ports = Ports(schematic);
            if (ports.Count == 0) throw new InvalidOperationException("Devrede giriş ya da çıkış etiketi yok: FMU'nun girişleri ve çıkışları kök sayfadaki giriş / çıkış biçimli etiketlerdir.");
            var iface = new CircuitFmuInterface { Guid = "{" + System.Guid.NewGuid() + "}", ModelName = modelName, Step = step, Ports = ports };
            string id = Identifier(modelName);
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                void Text(string path, string text)
                {
                    using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                    w.Write(text);
                }

                Text("modelDescription.xml", ModelDescription(iface, id, $"RobotWin devresi: {schematic.Title}"));
                Text("resources/circuit.json", schematic.ToJson());
                Text("resources/interface.json", JsonSerializer.Serialize(iface, new JsonSerializerOptions { WriteIndented = true }));
                zip.CreateEntryFromFile(runtimeDll, $"binaries/win64/{id}.dll");
            }

            return ms.ToArray();
        }
    }

    /// <summary>
    /// [fmu-export] The exported FMU's model, run by its native binary: the schematic compiled with the built-in parts, an
    /// ideal source on every input net, the solver started at the operating point and stepped over each communication step
    /// with the inputs held.
    /// </summary>
    public sealed class CircuitFmuModel
    {
        private readonly Schematic _schematic;
        private readonly Dictionary<uint, DcWaveform> _inputs = new Dictionary<uint, DcWaveform>();
        private readonly Dictionary<uint, string> _outputs = new Dictionary<uint, string>();
        private AnalogSimulator? _sim;
        private CompiledCircuit? _compiled;

        public CircuitFmuModel(CircuitFmuInterface iface, Schematic schematic)
        {
            Interface = iface;
            _schematic = schematic;
        }

        public CircuitFmuInterface Interface { get; }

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
                        ?? throw new InvalidDataException("interface.json okunamadı");
            string circuit = File.ReadAllText(Path.Combine(resources, "circuit.json"));
            return new CircuitFmuModel(iface, schematicInfo != null ? Schematic.FromJson(circuit, schematicInfo) : Schematic.FromJson(circuit));
        }

        /// <summary>Compiles the circuit with its input sources, and starts it at the operating point with the inputs given so far.</summary>
        public void Initialise(double startTime)
        {
            var levels = _inputs.ToDictionary(kv => kv.Key, kv => kv.Value.Level);
            _inputs.Clear();
            _outputs.Clear();
            _compiled = CircuitCompiler.Compile(_schematic, PartLibrary.Default, new CompileOptions());
            Warnings.AddRange(_compiled.Warnings);
            var circuit = _compiled.Circuit;
            foreach (var p in Interface.Ports)
            {
                int node = _compiled.NodeByNet.TryGetValue(p.Name, out int n) ? n : circuit.Node(p.Name);
                if (p.Input)
                {
                    var level = new DcWaveform(levels.TryGetValue(p.ValueReference, out double v) ? v : 0);
                    circuit.Add(new VoltageSource("FMU." + p.Name, node, AnalogCircuit.Ground, level));
                    _inputs[p.ValueReference] = level;
                }
                else _outputs[p.ValueReference] = p.Name;
            }

            _sim = new AnalogSimulator(circuit, new AnalogOptions { MaxStep = Math.Min(Interface.Step, 1e-4) });
            _sim.Initialize(InitialState.OperatingPoint);
            Time = startTime;
        }

        /// <summary>Before initialisation an input only remembers its value; after it, the source takes it at once.</summary>
        public bool Set(uint vr, double value)
        {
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
            if (_inputs.TryGetValue(vr, out var w))
            {
                value = w.Level;
                return true;
            }

            if (_sim != null && _outputs.TryGetValue(vr, out string? name))
            {
                value = _sim.NodeVoltage(name);
                return true;
            }

            value = 0;
            return Interface.Ports.Any(p => p.ValueReference == vr);
        }

        /// <summary>One communication step: the solver runs from the current time over <paramref name="h"/>.</summary>
        public void DoStep(double h)
        {
            var sim = _sim ?? throw new InvalidOperationException("FMU başlatılmadı");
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
