using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>How the schematic editor draws a part.</summary>
    public enum SymbolKind
    {
        Resistor, Potentiometer, Thermistor, Photoresistor, Fuse,
        Capacitor, PolarCapacitor, Inductor,
        Diode, Zener, Schottky, Led,
        Npn, Pnp, Nmos, Pmos, Darlington,
        OpAmp, Regulator, Gate,
        Battery, VoltageSource, CurrentSource, SignalSource,
        Ground, PowerRail,
        PushButton, Switch, Relay,
        Motor, Servo, Buzzer, Lamp,
        Ammeter, Voltmeter,
        Connector, Module, Board,
        Multimeter, BenchSupply
    }

    public sealed class PinDefinition
    {
        public PinDefinition(string name, string pad, double x, double y)
        {
            Name = name;
            Pad = pad;
            X = x;
            Y = y;
        }

        public string Name { get; }

        /// <summary>Footprint pad number this pin is soldered to.</summary>
        public string Pad { get; }

        /// <summary>Pin tip position in symbol coordinates (grid units, 1 = 0.1 in).</summary>
        public double X { get; }
        public double Y { get; }
    }

    public sealed class ParameterDefinition
    {
        public ParameterDefinition(string key, string label, string defaultValue, string unit = "", string[]? choices = null)
        {
            Key = key;
            Label = label;
            DefaultValue = defaultValue;
            Unit = unit;
            Choices = choices;
        }

        public string Key { get; }
        public string Label { get; }
        public string DefaultValue { get; }
        public string Unit { get; }
        public string[]? Choices { get; }

        /// <summary>[ui-anahtar] A yes/no setting (its choices "true" and "false"): an editor shows it as a switch.</summary>
        public bool IsYesNo => Choices is { Length: 2 } c
                               && Array.TrueForAll(c, x => x.Equals("true", StringComparison.OrdinalIgnoreCase) || x.Equals("false", StringComparison.OrdinalIgnoreCase))
                               && !c[0].Equals(c[1], StringComparison.OrdinalIgnoreCase);

        /// <summary>[uncluttered] Shown only while another parameter has this value (the OPC UA port while OPC UA is on …).</summary>
        public (string Key, string Value)? ShownWhen { get; init; }

        /// <summary>[pil-gecmisi] Shown only while one of these numbers is more than nought (how a cell's years were, once it has some).</summary>
        public string[]? ShownWith { get; init; }

        /// <summary>Whether an editor shows it beside the part's values as they are.</summary>
        public bool IsShown(PartDefinition part, IReadOnlyDictionary<string, string> values)
        {
            string Of(string key) => (values.TryGetValue(key, out var v) ? v : part.DefaultParameter(key)).Trim();
            return (ShownWhen is not { } when || Of(when.Key) == when.Value) && (ShownWith == null || Array.Exists(ShownWith, k => SiValue.Parse(Of(k), 0) > 0));
        }
    }

    /// <summary>Everything a part builder needs to emit devices for one placed part.</summary>
    public sealed class PartBuildContext
    {
        private readonly Func<string, int> _pinNode;
        private readonly IReadOnlyDictionary<string, string> _parameters;

        private readonly Func<string, bool>? _wired;

        internal PartBuildContext(string refDes, AnalogCircuit circuit, Func<string, int> pinNode,
            IReadOnlyDictionary<string, string> parameters, List<AnalogDevice> devices, Func<string, bool>? wired = null)
        {
            _wired = wired;
            RefDes = refDes;
            Circuit = circuit;
            _pinNode = pinNode;
            _parameters = parameters;
            Devices = devices;
        }

        /// <summary>[hucre-yangini] The part's resolved parameters.</summary>
        internal IReadOnlyDictionary<string, string> Parameters => _parameters;

        public string RefDes { get; }
        public AnalogCircuit Circuit { get; }
        public List<AnalogDevice> Devices { get; }

        /// <summary>[oda-isisi] The temperature of the room it is built for (°C).</summary>
        public double AmbientC { get; internal set; } = 25;

        public int Pin(string name) => _pinNode(name);

        /// <summary>[kesme-ucu] Whether a wire, a cable or a label goes to the pin: what only drives such a pin is left out without one.</summary>
        public bool Wired(string name) => _wired?.Invoke(name) ?? true;

        public int Internal(string suffix) => Circuit.InternalNode(RefDes, suffix);

        public string Text(string key) => _parameters.TryGetValue(key, out var value) ? value : string.Empty;

        public double Num(string key, double fallback = 0.0) =>
            _parameters.TryGetValue(key, out var value) ? SiValue.Parse(value, fallback) : fallback;

        public bool Flag(string key)
        {
            string v = Text(key).Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "yes" || v == "on" || v == "closed";
        }

        public T Add<T>(T device) where T : AnalogDevice
        {
            Circuit.Add(device);
            Devices.Add(device);
            return device;
        }

        /// <summary>Id for a sub-device: the part itself for single-device parts, "R1.x" otherwise.</summary>
        public string Sub(string suffix) => RefDes + "." + suffix;
    }

    public sealed class PartDefinition
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string RefPrefix { get; set; } = "U";
        public SymbolKind Symbol { get; set; }

        /// <summary>Extra drawing hint: gate function, LED colour, board name...</summary>
        public string SymbolVariant { get; set; } = string.Empty;

        /// <summary>Half-size of the symbol body in grid units (used for box symbols and hit testing).</summary>
        public double HalfWidth { get; set; } = 2.0;
        public double HalfHeight { get; set; } = 1.0;

        public List<PinDefinition> Pins { get; } = new List<PinDefinition>();

        /// <summary>[kodlayicili-motor] The two leads of a part that is a motor, a gear motor with an encoder too; null for any other part.</summary>
        public (string A, string B)? MotorLeads =>
            Symbol == SymbolKind.Motor ? ("A", "B") : string.Equals(Id, SensingParts.EncoderMotorId, StringComparison.OrdinalIgnoreCase) ? ("M1", "M2") : ((string, string)?)null;
        public string Footprint { get; set; } = string.Empty;
        public List<ParameterDefinition> Parameters { get; } = new List<ParameterDefinition>();

        /// <summary>Parameter shown under the reference designator ("220Ω", "LM358").</summary>
        public string ValueKey { get; set; } = string.Empty;

        /// <summary>Pins that are connected inside the part (all GND pins of a board...).</summary>
        public List<string[]> InternalConnections { get; } = new List<string[]>();

        /// <summary>Name of the net this part forces (ground and power-rail symbols).</summary>
        public string? NetName { get; set; }

        /// <summary>Emits the analog devices. Null for purely mechanical/connectivity parts.</summary>
        public Action<PartBuildContext>? Build { get; set; }

        public PinDefinition? FindPin(string name) =>
            Pins.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        public string DefaultParameter(string key) =>
            Parameters.FirstOrDefault(p => p.Key == key)?.DefaultValue ?? string.Empty;

        /// <summary>
        /// Footprint pad for a pin, honouring a "pinmap" parameter ("OUT:1,IN-:2") or a
        /// "pinout" letter string for three-leg packages ("EBC", "GDS", "IGO").
        /// </summary>
        public string ResolvePad(PinDefinition pin, IReadOnlyDictionary<string, string>? parameters)
        {
            if (parameters != null)
            {
                if (parameters.TryGetValue("pinmap", out var map) && !string.IsNullOrWhiteSpace(map))
                {
                    foreach (var entry in map.Split(','))
                    {
                        int colon = entry.LastIndexOf(':');
                        if (colon <= 0) continue;
                        if (string.Equals(entry.Substring(0, colon).Trim(), pin.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            return entry.Substring(colon + 1).Trim();
                        }
                    }
                }

                if (parameters.TryGetValue("pinout", out var pinout) && !string.IsNullOrWhiteSpace(pinout))
                {
                    char first = char.ToUpperInvariant(pin.Name[0]);
                    int index = pinout.ToUpperInvariant().IndexOf(first);
                    if (index >= 0) return (index + 1).ToString(CultureInfo.InvariantCulture);
                }
            }

            return pin.Pad;
        }

        /// <summary>Footprint id, honouring a "footprint" parameter override.</summary>
        public string ResolveFootprint(IReadOnlyDictionary<string, string>? parameters) =>
            parameters != null && parameters.TryGetValue("footprint", out var fp) && !string.IsNullOrWhiteSpace(fp)
                ? fp
                : Footprint;
    }

    /// <summary>A catalog entry: a part definition with a set of parameter values (a real part number).</summary>
    public sealed class PartPreset
    {
        public PartPreset(string id, string name, string partId, string category, string description,
            IReadOnlyDictionary<string, string> parameters)
        {
            Id = id;
            Name = name;
            PartId = partId;
            Category = category;
            Description = description;
            Parameters = parameters;
        }

        public string Id { get; }
        public string Name { get; }
        public string PartId { get; }
        public string Category { get; }
        public string Description { get; }
        public IReadOnlyDictionary<string, string> Parameters { get; }
    }

    /// <summary>
    /// The component catalog: generic parts plus real part numbers built on them. One library (<see cref="Default"/>) is
    /// shared by the whole app, and parts join it while it is in use (a project's own parts, the SDK's, a user library):
    /// lookups take no lock, and the lists are snapshots, made again when one is read after a change, so that a reader sees
    /// one whole list and never "collection was modified". [parca-al-api] Every part added used to copy all the others: a
    /// library of twenty thousand took as long to add as to read.
    /// </summary>
    public sealed class PartLibrary
    {
        private readonly object _gate = new object();
        private readonly ConcurrentDictionary<string, PartDefinition> _parts = new ConcurrentDictionary<string, PartDefinition>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, PartPreset> _presetById = new ConcurrentDictionary<string, PartPreset>(StringComparer.OrdinalIgnoreCase);

        // under the gate: both in the order they came in, and how many presets rest on each part
        private readonly List<PartDefinition> _partList = new List<PartDefinition>();
        private readonly List<PartPreset> _presetList = new List<PartPreset>();
        private readonly Dictionary<string, int> _uses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // the lists as readers have them; null after a change, until one is read again
        private volatile PartDefinition[]? _partsRead;
        private volatile PartPreset[]? _presetsRead;

        private static readonly Lazy<PartLibrary> DefaultLibrary = new Lazy<PartLibrary>(() =>
        {
            var lib = new PartLibrary();
            StandardParts.Register(lib);
            return lib;
        });

        public static PartLibrary Default => DefaultLibrary.Value;

        public IEnumerable<PartDefinition> Parts
        {
            get
            {
                if (_partsRead is { } read) return read;
                lock (_gate) return _partsRead ??= _partList.ToArray();
            }
        }

        public IReadOnlyList<PartPreset> Presets
        {
            get
            {
                if (_presetsRead is { } read) return read;
                lock (_gate) return _presetsRead ??= _presetList.ToArray();
            }
        }

        public IEnumerable<string> Categories =>
            Presets.Select(p => p.Category).Distinct(StringComparer.OrdinalIgnoreCase);

        public void Add(PartDefinition part)
        {
            lock (_gate)
            {
                if (!_parts.TryAdd(part.Id, part)) throw new InvalidOperationException($"'{part.Id}' parçası kütüphanede iki kez var.");
                _partList.Add(part);
                _partsRead = null;
            }
        }

        public void AddPreset(PartPreset preset)
        {
            lock (_gate)
            {
                if (!_parts.ContainsKey(preset.PartId))
                {
                    throw new InvalidOperationException($"'{preset.Id}' hazır ayarı bilinmeyen '{preset.PartId}' parçasına bağlı.");
                }

                if (!_presetById.TryAdd(preset.Id, preset)) throw new InvalidOperationException($"'{preset.Id}' hazır ayarı iki kez var.");
                _presetList.Add(preset);
                _uses[preset.PartId] = (_uses.TryGetValue(preset.PartId, out int uses) ? uses : 0) + 1;
                _presetsRead = null;
            }
        }

        public PartDefinition? Find(string id) => _parts.TryGetValue(id, out var part) ? part : null;

        /// <summary>[libs] Removes a preset (user library disabled/removed); returns false if unknown.</summary>
        public bool RemovePreset(string id)
        {
            lock (_gate)
            {
                if (!_presetById.TryRemove(id, out var preset)) return false;
                _presetList.Remove(preset);
                _uses[preset.PartId]--;
                _presetsRead = null;
                _own.TryRemove(id, out _);
                return true;
            }
        }

        /// <summary>[libs] Removes a part definition no preset uses any more; returns false if unknown or still used.</summary>
        public bool Remove(string partId)
        {
            lock (_gate)
            {
                if (_uses.TryGetValue(partId, out int uses) && uses > 0 || !_parts.TryRemove(partId, out var part)) return false;
                _partList.Remove(part);
                _partsRead = null;
                return true;
            }
        }

        private readonly ConcurrentDictionary<string, Formats.CustomPart> _own = new ConcurrentDictionary<string, Formats.CustomPart>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[parca-al-api] The part as its file had it, for a preset that came from one (the user's own, an import, a document's); null for the catalogue's.</summary>
        public Formats.CustomPart? OwnPart(string? presetId) => presetId != null && _own.TryGetValue(presetId, out var part) ? part : null;

        internal void Own(Formats.CustomPart part) => _own[part.Id] = part;

        /// <summary>
        /// [parca-al-api] This library without the parts that came from files: an importer names its parts against it, so that the
        /// same file gives the same names however often it is read.
        /// </summary>
        internal PartLibrary Catalogue()
        {
            var made = new HashSet<string>(_own.Values.Where(p => p.Definition != null || p.Module != null).Select(p => p.BasePartId), StringComparer.OrdinalIgnoreCase);
            var catalogue = new PartLibrary();
            foreach (var part in Parts)
                if (!made.Contains(part.Id)) catalogue.Add(part);
            foreach (var preset in Presets)
                if (!_own.ContainsKey(preset.Id)) catalogue.AddPreset(preset);
            return catalogue;
        }

        /// <summary>
        /// [parca-al-api] Puts the parts a design uses that came from files among those it carries, as they are now: a document
        /// saved with them opens where nobody has the library.
        /// </summary>
        internal void Carry(List<Formats.CustomPart> carried, IEnumerable<(string? Preset, string? Part)> used) =>
            Carry(carried, used, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        private void Carry(List<Formats.CustomPart> carried, IEnumerable<(string? Preset, string? Part)> used, HashSet<string> seen)
        {
            if (_own.IsEmpty) return;
            foreach (var (preset, part) in used.Distinct().ToList())
            {
                var own = OwnPart(preset) ?? (preset == null && part != null ? Maker(part) : null);
                if (own == null || !seen.Add(own.Id)) continue;
                if (own.Definition == null && own.Module == null && Maker(own.BasePartId) is { } model) Carry(carried, new[] { ((string?)model.Id, (string?)null) }, seen);   // [parca-yolculugu] the values of one's own model
                int at = carried.FindIndex(p => string.Equals(p.Id, own.Id, StringComparison.OrdinalIgnoreCase));
                if (at < 0) carried.Add(own);
                else carried[at] = own;
                if (own.Module != null) Carry(carried, own.Module.Inner().Parts.Select(p => (p.PresetId, (string?)p.PartId)), seen);
            }
        }

        /// <summary>The part that came with this model of its own (its pins, or its module's circuit).</summary>
        private Formats.CustomPart? Maker(string definition) =>
            _own.Values.FirstOrDefault(p => (p.Definition != null || p.Module != null) && string.Equals(p.BasePartId, definition, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// [kayip-parca] What a circuit names and this library does not have, inside its modules too: a part (nothing is solved for it),
        /// or a ready part (<c>Solved</c>: what the drawing does not give is its model's default). A project whose 47 kΩ was one's own
        /// ran with 1 kΩ on another computer and nothing said so.
        /// </summary>
        internal IEnumerable<(SchematicPart Part, string Ref, string Id, bool Solved)> Unknown(IEnumerable<SchematicPart> parts, int depth = 0)
        {
            foreach (var part in parts)
            {
                bool solved = Find(part.PartId) != null;
                if (!solved || !string.IsNullOrWhiteSpace(part.PresetId) && FindPreset(part.PresetId!) == null)
                    yield return (part, part.RefDes, solved ? part.PresetId! : part.PartId, solved);
                if (_own.IsEmpty || depth >= 4 || (OwnPart(part.PresetId) ?? (part.PresetId == null ? Maker(part.PartId) : null))?.Module is not { } module) continue;
                foreach (var inside in Unknown(module.Inner().Parts, depth + 1)) yield return (part, part.RefDes + "/" + inside.Ref, inside.Id, inside.Solved);
            }
        }

        /// <summary>[okunmayan-deger] What the part takes no notice of, of its own values and of those a ready part of one's own gives it.</summary>
        internal IEnumerable<(ParameterDefinition Of, string Key, string Value, bool Near)> Unread(SchematicPart part)
        {
            if (Find(part.PartId) is not { } model) return Array.Empty<(ParameterDefinition, string, string, bool)>();
            IEnumerable<KeyValuePair<string, string>> given = part.Parameters;
            if (OwnPart(part.PresetId) is { Definition: null, Module: null } own) given = given.Concat(own.Parameters.Where(p => !part.Parameters.ContainsKey(p.Key)));
            return PartValues.Unread(model, given);
        }

        /// <summary>[kayip-parca] This library and the parts a document brings, apart from it: what the document is judged with, nothing being added here.</summary>
        internal PartLibrary With(IReadOnlyCollection<Formats.CustomPart> brought)
        {
            if (brought.All(p => _presetById.ContainsKey(p.Id))) return this;
            var all = Catalogue();
            Formats.ProjectPackage.RegisterParts(_own.Values.Concat(brought).Select(p => p.Bare()), all);
            return all;
        }

        public PartPreset? FindPreset(string id) => _presetById.TryGetValue(id, out var preset) ? preset : null;

        public PartDefinition Get(string id) =>
            Find(id) ?? throw new KeyNotFoundException($"Bilinmeyen parça '{id}'.");

        /// <summary>Full parameter set for a part: definition defaults, then preset values, then overrides.</summary>
        public Dictionary<string, string> ResolveParameters(PartDefinition part, PartPreset? preset,
            IReadOnlyDictionary<string, string>? overrides)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in part.Parameters) result[p.Key] = p.DefaultValue;
            if (preset != null)
            {
                foreach (var kv in preset.Parameters) result[kv.Key] = Understood(part, kv.Key, kv.Value);
            }

            if (overrides != null)
            {
                foreach (var kv in overrides) result[kv.Key] = Understood(part, kv.Key, kv.Value);
            }

            return result;
        }

        /// <summary>
        /// [deger-yazimi] A quantity as the circuit reads it: "45°", "20*2" or "R47" out of a file or a script was fine for the rule
        /// check and nothing for the circuit, which took the part's default without a word.
        /// </summary>
        private static string Understood(PartDefinition part, string key, string value)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return value;
            foreach (var p in part.Parameters)
                if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                    return p.Choices != null || p.Unit.Length == 0 ? value : PartValues.Read(p, value) ?? value;
            return value;
        }

        internal static string Inv(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    }
}
