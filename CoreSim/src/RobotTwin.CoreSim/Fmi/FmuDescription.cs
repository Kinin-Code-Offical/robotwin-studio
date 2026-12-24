using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace RobotTwin.CoreSim.Fmi
{
    public enum FmuCausality
    {
        Parameter,
        CalculatedParameter,
        Input,
        Output,
        Local,
        Independent
    }

    public enum FmuType
    {
        Real,
        Integer,
        Boolean,
        String,
        Enumeration
    }

    /// <summary>[fmi] One of an FMU's scalar variables: what it is called, its value reference, its role and its type.</summary>
    public sealed class FmuVariable
    {
        public string Name { get; set; } = string.Empty;
        public uint ValueReference { get; set; }
        public FmuCausality Causality { get; set; } = FmuCausality.Local;
        public string Variability { get; set; } = "continuous";
        public FmuType Type { get; set; } = FmuType.Real;

        /// <summary>The start value, when it has one (booleans 0/1).</summary>
        public double? Start { get; set; }

        public string Unit { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;

        /// <summary>[fmi3] The FMI 3.0 type as named (Float64, Float32, Int8 … UInt64, Boolean, Enumeration), or empty in 2.0.</summary>
        public string Fmi3Type { get; set; } = string.Empty;

        public override string ToString() => $"{Name} ({Causality}, {Type}, vr {ValueReference})";
    }

    /// <summary>
    /// [fmi] An FMU's <c>modelDescription.xml</c> (FMI 2.0): the model's name and GUID, its co-simulation interface (the
    /// binary's identifier, whether it takes a varying step), the default experiment and its variables.
    /// </summary>
    public sealed class FmuDescription
    {
        public string FmiVersion { get; set; } = string.Empty;

        /// <summary>[fmi3] An FMI 3.0 description (its binary is binaries/x86_64-windows, its token the instantiation token).</summary>
        public bool IsFmi3 => FmiVersion.StartsWith("3.", StringComparison.Ordinal);
        public string ModelName { get; set; } = string.Empty;
        public string Guid { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string GenerationTool { get; set; } = string.Empty;

        /// <summary>The co-simulation binary's name (binaries/win64/&lt;id&gt;.dll), or empty when the FMU has no co-simulation interface.</summary>
        public string CoSimulationId { get; set; } = string.Empty;

        /// <summary>True when the FMU is only for model exchange (it needs the importer's integrator).</summary>
        public bool ModelExchangeOnly { get; set; }

        /// <summary>[fmi-me] The model-exchange binary's name, or empty when the FMU has no model-exchange interface.</summary>
        public string ModelExchangeId { get; set; } = string.Empty;

        /// <summary>[fmi-me] How many continuous states and event indicators the model has.</summary>
        public int ContinuousStates { get; set; }

        public int EventIndicators { get; set; }

        /// <summary>[fmi-me] The model needs no fmi2CompletedIntegratorStep after each step.</summary>
        public bool CompletedIntegratorStepNotNeeded { get; set; }

        /// <summary>The binary this importer runs: the co-simulation one when there is one, else the model-exchange one.</summary>
        public string BinaryId => CoSimulationId.Length > 0 ? CoSimulationId : ModelExchangeId;

        /// <summary>[fmi-me] Run through model exchange: the FMU gives derivatives, our integrator solves them.</summary>
        public bool UsesModelExchange => CoSimulationId.Length == 0 && ModelExchangeId.Length > 0;

        public bool CanHandleVariableStep { get; set; }
        public double? DefaultStep { get; set; }
        public double? DefaultStop { get; set; }
        public List<FmuVariable> Variables { get; } = new List<FmuVariable>();

        public IEnumerable<FmuVariable> Inputs => Variables.Where(v => v.Causality == FmuCausality.Input);
        public IEnumerable<FmuVariable> Outputs => Variables.Where(v => v.Causality == FmuCausality.Output);
        public IEnumerable<FmuVariable> Parameters => Variables.Where(v => v.Causality == FmuCausality.Parameter);

        public FmuVariable? Find(string name) => Variables.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.Ordinal));

        public static FmuDescription Parse(string xml)
        {
            XDocument doc;
            try
            {
                doc = XDocument.Parse(xml);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new FormatException("modelDescription.xml okunamadı: " + Told.Of(ex).Turkish, ex);
            }

            // [fmu-saglam] numbers of XML's kind: "INF" and "NaN" are none to step by or to start from

            var root = doc.Root ?? throw new FormatException("modelDescription.xml boş.");
            if (root.Name.LocalName != "fmiModelDescription") throw new FormatException($"modelDescription.xml değil: kök öğe '{root.Name.LocalName}'.");
            string A(XElement e, string name) => (string?)e.Attribute(name) ?? string.Empty;
            double? N(XElement? e, string name) =>
                e != null && Finite((string?)e.Attribute(name)) is double v ? v : (double?)null;

            var d = new FmuDescription
            {
                FmiVersion = A(root, "fmiVersion"),
                ModelName = A(root, "modelName"),
                Guid = A(root, "guid"),
                Description = A(root, "description"),
                Author = A(root, "author"),
                GenerationTool = A(root, "generationTool")
            };
            if (d.IsFmi3) return ParseFmi3(root, d, A, N);
            if (!d.FmiVersion.StartsWith("2.", StringComparison.Ordinal))
                throw new NotSupportedException($"FMI {d.FmiVersion}: FMI 2.0 ve 3.0 destekleniyor.");

            var cs = root.Element("CoSimulation");
            if (cs != null)
            {
                d.CoSimulationId = Identifier(A(cs, "modelIdentifier"));
                d.CanHandleVariableStep = string.Equals(A(cs, "canHandleVariableCommunicationStepSize"), "true", StringComparison.OrdinalIgnoreCase);
            }
            else d.ModelExchangeOnly = root.Element("ModelExchange") != null;

            var me = root.Element("ModelExchange");
            if (me != null)
            {
                d.ModelExchangeId = Identifier(A(me, "modelIdentifier"));
                d.CompletedIntegratorStepNotNeeded = string.Equals(A(me, "completedIntegratorStepNotNeeded"), "true", StringComparison.OrdinalIgnoreCase);
            }

            // FMI 2.0 counts the states by their derivatives in ModelStructure (1.0's numberOfContinuousStates when there is none)
            int derivatives = root.Element("ModelStructure")?.Element("Derivatives")?.Elements("Unknown").Count() ?? 0;
            d.ContinuousStates = derivatives > 0 ? derivatives : Count(A(root, "numberOfContinuousStates"), "numberOfContinuousStates");
            d.EventIndicators = Count(A(root, "numberOfEventIndicators"), "numberOfEventIndicators");

            var experiment = root.Element("DefaultExperiment");
            d.DefaultStep = Step(N(experiment, "stepSize"));
            d.DefaultStop = N(experiment, "stopTime");

            foreach (var sv in root.Element("ModelVariables")?.Elements("ScalarVariable") ?? Enumerable.Empty<XElement>())
            {
                var typed = sv.Elements().FirstOrDefault(e => e.Name.LocalName is "Real" or "Integer" or "Boolean" or "String" or "Enumeration");
                var v = new FmuVariable
                {
                    Name = A(sv, "name"),
                    ValueReference = Reference(A(sv, "valueReference"), A(sv, "name")),
                    Variability = A(sv, "variability") is { Length: > 0 } va ? va : "continuous",
                    Description = A(sv, "description"),
                    Causality = A(sv, "causality") switch
                    {
                        "parameter" => FmuCausality.Parameter,
                        "calculatedParameter" => FmuCausality.CalculatedParameter,
                        "input" => FmuCausality.Input,
                        "output" => FmuCausality.Output,
                        "independent" => FmuCausality.Independent,
                        _ => FmuCausality.Local
                    },
                    Type = typed?.Name.LocalName switch
                    {
                        "Integer" => FmuType.Integer,
                        "Boolean" => FmuType.Boolean,
                        "String" => FmuType.String,
                        "Enumeration" => FmuType.Enumeration,
                        _ => FmuType.Real
                    }
                };
                if (typed != null)
                {
                    v.Unit = A(typed, "unit");
                    string start = A(typed, "start");
                    if (v.Type == FmuType.Boolean && start.Length > 0) v.Start = start is "true" or "1" ? 1 : 0;
                    else v.Start = Finite(start);
                }

                d.Variables.Add(v);
            }

            return d;
        }

        /// <summary>[fmu-saglam] The shortest communication step, s: one far below the clock's last digit never gets it on, and the block steps for ever.</summary>
        public const double ShortestStep = 1e-9;

        private const int MostStates = 1_000_000;

        private static double? Finite(string? text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : (double?)null;

        private static double? Step(double? s) => s >= ShortestStep ? s : null;

        /// <summary>The binary's name: it is put into a path, so it must not be one.</summary>
        private static string Identifier(string id) =>
            id.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && id != "." && id != ".." ? id
                : throw Told.BadData($"modelDescription.xml: modelIdentifier bir ad olmalı, yol değil: '{id}'.", $"modelDescription.xml: the modelIdentifier must be a name, not a path: '{id}'.");

        /// <summary>A count the file states; memory is set aside for that many numbers.</summary>
        private static int Count(string text, string name)
        {
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 0) return 0;
            return n <= MostStates ? n : throw Told.BadData($"modelDescription.xml: {name} çok büyük ({n}).", $"modelDescription.xml: {name} is too large ({n}).");
        }

        /// <summary>The number the binary knows a variable by: a missing one read another variable's value (0's).</summary>
        private static uint Reference(string text, string name) =>
            uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint vr) ? vr
                : throw Told.BadData($"modelDescription.xml: '{name}' değişkeninin valueReference değeri okunamadı: '{text}'.", $"modelDescription.xml: the valueReference of the variable '{name}' could not be read: '{text}'.");

        /// <summary>
        /// [fmi3] An FMI 3.0 description: the instantiation token in place of the GUID, the interfaces' model identifiers, the
        /// states and event indicators counted in ModelStructure, and the variables as typed elements (Float64, Int32,
        /// Boolean …) straight under ModelVariables. Arrays (a Dimension) are left out: the block exchanges scalars.
        /// </summary>
        private static FmuDescription ParseFmi3(XElement root, FmuDescription d, Func<XElement, string, string> A, Func<XElement?, string, double?> N)
        {
            d.Guid = A(root, "instantiationToken");
            var cs = root.Element("CoSimulation");
            if (cs != null)
            {
                d.CoSimulationId = Identifier(A(cs, "modelIdentifier"));
                d.CanHandleVariableStep = string.Equals(A(cs, "canHandleVariableCommunicationStepSize"), "true", StringComparison.OrdinalIgnoreCase);
            }
            else d.ModelExchangeOnly = root.Element("ModelExchange") != null;

            if (root.Element("ModelExchange") is { } me)
            {
                d.ModelExchangeId = Identifier(A(me, "modelIdentifier"));
                // FMI 3.0 turns 2.0's completedIntegratorStepNotNeeded round: needsCompletedIntegratorStep, false when absent
                d.CompletedIntegratorStepNotNeeded = !string.Equals(A(me, "needsCompletedIntegratorStep"), "true", StringComparison.OrdinalIgnoreCase);
            }

            var structure = root.Element("ModelStructure");
            d.ContinuousStates = structure?.Elements("ContinuousStateDerivative").Count() ?? 0;
            d.EventIndicators = structure?.Elements("EventIndicator").Count() ?? 0;
            var experiment = root.Element("DefaultExperiment");
            d.DefaultStep = Step(N(experiment, "stepSize"));
            d.DefaultStop = N(experiment, "stopTime");
            foreach (var e in root.Element("ModelVariables")?.Elements() ?? Enumerable.Empty<XElement>())
            {
                string kind = e.Name.LocalName;
                if (e.Element("Dimension") != null) continue;
                FmuType type;
                switch (kind)
                {
                    case "Float64":
                    case "Float32":
                        type = FmuType.Real;
                        break;
                    case "Int8":
                    case "UInt8":
                    case "Int16":
                    case "UInt16":
                    case "Int32":
                    case "UInt32":
                    case "Int64":
                    case "UInt64":
                        type = FmuType.Integer;
                        break;
                    case "Boolean":
                        type = FmuType.Boolean;
                        break;
                    case "Enumeration":
                        type = FmuType.Enumeration;
                        break;
                    case "String":
                        type = FmuType.String;
                        break;
                    default:
                        continue;   // Binary, Clock: not exchanged with the circuit
                }

                var v = new FmuVariable
                {
                    Name = A(e, "name"),
                    ValueReference = Reference(A(e, "valueReference"), A(e, "name")),
                    Variability = A(e, "variability") is { Length: > 0 } va ? va : (type == FmuType.Real ? "continuous" : "discrete"),
                    Description = A(e, "description"),
                    Causality = A(e, "causality") switch
                    {
                        "parameter" or "structuralParameter" => FmuCausality.Parameter,
                        "calculatedParameter" => FmuCausality.CalculatedParameter,
                        "input" => FmuCausality.Input,
                        "output" => FmuCausality.Output,
                        "independent" => FmuCausality.Independent,
                        _ => FmuCausality.Local
                    },
                    Type = type,
                    Fmi3Type = kind,
                    Unit = A(e, "unit")
                };
                string start = A(e, "start");
                if (type == FmuType.Boolean && start.Length > 0) v.Start = start is "true" or "1" ? 1 : 0;
                else v.Start = Finite(start);
                d.Variables.Add(v);
            }

            return d;
        }
    }
}
