using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Libraries;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// SPICE3 netlist (.cir) of a schematic, for cross-checking our simulator with ngspice, LTspice or KiCad's simulator.
    /// [spice-aygit] It is written from the devices the circuit is simulated with (<see cref="CircuitCompiler"/>), not from
    /// the parts' symbols, so both simulators solve the same circuit: a heater is its element's V²/P, a protected pack its
    /// cells behind the board's transistors. Resistive parts, capacitors and inductors with their losses, diodes, LEDs,
    /// Gummel-Poon transistors, level-1 MOSFETs with their body diode, sources and controlled sources have SPICE's own
    /// elements; relays, regulators and op-amps are written with behavioural sources. A part with a device that has no such
    /// form (motors, boards, sensors, ...) is a "* &lt;RefDes&gt; &lt;PartId&gt; not exported" comment.
    /// Ground nets become node 0, and so does the reference of an island that has none.
    /// </summary>
    public static class SpiceExporter
    {
        public static string ExportSpice(Schematic schematic, PartLibrary library) => ExportSpice(schematic, library, out _);

        /// <summary>The netlist, and the parts (designators) it had to leave out.</summary>
        public static string ExportSpice(Schematic schematic, PartLibrary library, out IReadOnlyList<string> leftOut)
        {
            if (schematic == null) throw new ArgumentNullException(nameof(schematic));
            if (library == null) throw new ArgumentNullException(nameof(library));
            var writer = new Writer(schematic, library);
            string text = writer.Run();
            leftOut = writer.LeftOut;
            return text;
        }

        private sealed class Writer
        {
            private readonly Schematic _schematic;
            private readonly PartLibrary _library;
            private readonly CompiledCircuit _compiled;
            private readonly Dictionary<int, string> _nodeOf = new Dictionary<int, string> { [AnalogCircuit.Ground] = "0" };
            private readonly HashSet<string> _nodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "0" };
            private readonly HashSet<string> _elements = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<VoltageSource, string> _sources = new Dictionary<VoltageSource, string>();
            private readonly Dictionary<string, string> _modelBySignature = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly HashSet<string> _modelNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly List<string> _models = new List<string>();
            private readonly StringBuilder _body = new StringBuilder();
            private readonly List<double> _frequencies = new List<double>();
            private double _lastCorner;

            // Current part.
            private SchematicPart _part = null!;
            private PartDefinition _def = null!;
            private IReadOnlyDictionary<string, string> _parameters = null!;

            public List<string> LeftOut { get; } = new List<string>();

            public Writer(Schematic schematic, PartLibrary library)
            {
                _schematic = schematic;
                _library = library;
                _compiled = CircuitCompiler.Compile(schematic, library);
            }

            public string Run()
            {
                var nets = _compiled.Netlist.Nets;
                var grounds = nets.Where(n => n.IsGround).Select(n => n.Name).ToList();
                var references = nets.Where(n => !n.IsGround && _compiled.NodeByNet[n.Name] == AnalogCircuit.Ground).Select(n => n.Name).ToList();
                foreach (var net in nets)
                {
                    int node = _compiled.NodeByNet[net.Name];
                    if (!_nodeOf.ContainsKey(node)) _nodeOf[node] = UniqueNode(NodeName(net.Name));
                }

                foreach (var part in _schematic.Parts)
                {
                    var def = _library.Find(part.PartId);
                    if (def != null && (def.Symbol == SymbolKind.Ground || def.Symbol == SymbolKind.PowerRail)) continue;   // net names only
                    var devices = _compiled.DevicesOf(part.RefDes);
                    if (def == null || devices.Count == 0 || !devices.All(CanWrite))
                    {
                        _body.Append("* ").Append(part.RefDes).Append(' ').Append(part.PartId).Append(def == null ? " not exported (unknown part)\n" : " not exported\n");
                        LeftOut.Add(part.RefDes);
                        continue;
                    }

                    _part = part;
                    _def = def;
                    _parameters = _schematic.ResolveParameters(_library, part);
                    foreach (var device in devices)
                    {
                        device.Reset();
                        device.BeginStep(new StepInfo(0, 0, true, false));   // its values at power-on, at 25 °C
                        Write(device);
                    }
                }

                var sb = new StringBuilder();
                sb.Append("* ").Append(OneLine(_schematic.Title)).Append('\n');
                sb.Append("* SPICE3 netlist exported by RobotWin Studio\n");
                if (grounds.Count > 0) sb.Append("* Ground: ").Append(string.Join(", ", grounds)).Append(" -> node 0\n");
                if (references.Count > 0) sb.Append("* No ground net; reference: ").Append(string.Join(", ", references)).Append(" -> node 0\n");
                sb.Append(_body);
                foreach (string model in _models) sb.Append(model).Append('\n');

                sb.Append(".options TEMP=25 TNOM=27\n");
                sb.Append(".op\n");
                // uic: from everything at rest with the supplies switched on at t = 0, as a run here starts
                double step = _frequencies.Count > 0 ? 1.0 / (_frequencies.Max() * 100.0) : 1e-5;
                double end = Math.Max(_frequencies.Count > 0 ? 5.0 / _frequencies.Min() : 0.01, 1.2 * _lastCorner);
                sb.Append(".tran ").Append(F(step)).Append(' ').Append(F(end)).Append(" uic\n");
                sb.Append(".end\n");
                return sb.ToString();
            }

            // ------------------------------------------------------------------ devices

            private static bool CanWrite(AnalogDevice device) => device switch
            {
                Coil coil => coil.Couplings.Count == 0,
                Inductor inductor => inductor.Couplings.Count == 0,
                Resistor => true,
                CurrentSource source => CanWrite(source.Waveform),
                VoltageSource source => CanWrite(source.Waveform),
                Potentiometer or Capacitor or Switch or FaultSwitch or Fuse or Diode or Bjt or Mosfet => true,
                SpiceVcvs or SpiceVccs or SpiceCccs or SpiceCcvs => true,
                Relay or LinearRegulator or PackConverter or OpAmp => true,
                SubstrateDiode or InputPad => true,
                LithiumProtection or BreakerRelease or ResidualRelease => true,   // they only work a switch: it is written as it stands
                _ => false
            };

            private static bool CanWrite(Waveform wave) => wave switch
            {
                DcWaveform or PulseWaveform or SineWaveform or PiecewiseLinearWaveform => true,
                FunctionWaveform f => f.Shape == FunctionShape.Sine || f.PhaseDegrees == 0,
                _ => false
            };

            private void Write(AnalogDevice device)
            {
                switch (device)
                {
                    case Coil coil:
                    {
                        string mid = Internal(device, "dcr");
                        Line(Element('L', device), Node(coil.A), mid, F(coil.Inductance));
                        Line(Element('R', device, "DCR"), mid, Node(coil.B), F(coil.EffectiveResistance));
                        break;
                    }

                    case Resistor resistor:
                        Line(Element('R', device), Node(resistor.A), Node(resistor.B), F(resistor.EffectiveResistance));
                        break;

                    case Potentiometer pot:
                    {
                        var (a, b) = pot.Halves;
                        Line(Element('R', device, "A"), Node(pot.A), Node(pot.Wiper), F(a));
                        Line(Element('R', device, "B"), Node(pot.Wiper), Node(pot.B), F(b));
                        break;
                    }

                    case Fuse fuse:
                        Line(Element('R', device), Node(fuse.A), Node(fuse.B), F(fuse.ColdResistance));
                        break;

                    case Switch contact:
                        Line(Element('R', device), Node(contact.A), Node(contact.B), F(contact.Closed ? contact.OnResistance : contact.OffResistance));
                        break;

                    case FaultSwitch fault:
                        Line(Element('R', device), Node(fault.A), Node(fault.B), F(fault.InSeries != fault.Faulted ? fault.OnResistance : fault.OffResistance));
                        break;

                    case Capacitor capacitor:
                        Plates(device, "", capacitor.A, capacitor.B, capacitor.EffectiveCapacitance, capacitor.SeriesResistance, capacitor.LeakageResistance, capacitor.InitialVoltage);
                        break;

                    case Inductor inductor:
                    {
                        string mid = inductor.SeriesResistance > 0 ? Internal(device, "dcr") : Node(inductor.B);
                        if (inductor.SaturationCurrent > 0) Saturating(inductor, mid);
                        else Line(Element('L', device), Node(inductor.A), mid, F(inductor.Inductance) + (inductor.InitialCurrent != 0 ? " IC=" + F(inductor.InitialCurrent) : string.Empty));
                        if (inductor.SeriesResistance > 0) Line(Element('R', device, "DCR"), mid, Node(inductor.B), F(inductor.SeriesResistance));
                        break;
                    }

                    case Diode diode:
                        Line(Element('D', device), Node(diode.Anode), Node(diode.Cathode), Model("D", ModelName(device, DiodePrefix(diode)), DiodeBody(diode)));
                        break;

                    case Bjt bjt:
                        Transistor(bjt);
                        break;

                    case Mosfet mosfet:
                        Transistor(mosfet);
                        break;

                    case CurrentSource source:
                        // Ours pushes current out of "+"; SPICE's flows from N+ through the source to N-.
                        Line(Element('I', device), Node(source.Minus), Node(source.Plus), Spec(source.Waveform));
                        break;

                    case VoltageSource source:
                    {
                        // V source behind its series resistance: + → R → V → -.
                        string top = Node(source.Plus);
                        if (source.SeriesResistance > 0 && !(source is Ammeter))   // SPICE's own ammeter is a source of 0 V
                        {
                            string inner = Internal(device, "rs");
                            Line(Element('R', device, "RS"), top, inner, F(source.SeriesResistance));
                            top = inner;
                        }

                        Line(SourceName(source), top, Node(source.Minus), source is Battery pack ? "DC " + F(pack.OpenCircuitVoltage) : Spec(source.Waveform));
                        break;
                    }

                    case SpiceVcvs e:
                        Line(Element('E', device), Node(e.Plus), Node(e.Minus), Node(e.ControlPlus), Node(e.ControlMinus), F(e.Gain));
                        break;

                    case SubstrateDiode { Guarded: false } sub:   // [ters-besleme] a straight line above its drop
                        Line(Element('B', sub), Node(sub.Ground), Node(sub.Supply), "I=max(0,(V(" + Node(sub.Ground) + "," + Node(sub.Supply) + ")-" + F(BodyDiode.Drop) + ")/" + F(SubstrateDiode.Resistance) + ")");
                        break;

                    case InputPad pad:   // [giris-siniri] the two diodes of its pin, straight lines above their drop as well
                    {
                        string Diode(string from, string to) => "I=max(0,(V(" + from + "," + to + ")-" + F(PinProtection.Forward) + ")/" + F(PinProtection.Resistance) + ")";
                        string at = Node(pad.Pin), low = Node(pad.Ground), high = Node(pad.Supply), name = Element('B', pad);
                        Line(name, low, at, Diode(low, at));
                        if (pad.Guard.Of.ToSupply) Line(name + "_H", at, high, Diode(at, high));
                        break;
                    }

                    case SpiceVccs g:
                        Line(Element('G', device), Node(g.Plus), Node(g.Minus), Node(g.ControlPlus), Node(g.ControlMinus), F(g.Transconductance));
                        break;

                    case SpiceCccs f:
                        Line(Element('F', device), Node(f.Plus), Node(f.Minus), SourceName(f.Control), F(f.Gain));
                        break;

                    case SpiceCcvs h:
                        Line(Element('H', device), Node(h.Plus), Node(h.Minus), SourceName(h.Control), F(h.Transresistance));
                        break;

                    case Relay relay:
                        Contacts(relay);
                        break;

                    case LinearRegulator regulator:
                        Regulator(regulator);
                        break;

                    case PackConverter pack:   // [usb-sarj]
                        Pack(pack);
                        break;

                    case OpAmp amp:
                        Amplifier(amp);
                        break;
                }
            }

            private void Plates(AnalogDevice device, string suffix, int a, int b, double farads, double esr = 0, double leakage = 0, double initial = 0)
            {
                string tail = suffix.Length > 0 ? suffix + "_" : string.Empty, plate = Node(a);
                if (esr > 0)
                {
                    plate = Internal(device, tail + "esr");
                    Line(Element('R', device, tail + "ESR"), Node(a), plate, F(esr));
                }

                Line(Element('C', device, suffix), plate, Node(b), F(farads) + (initial != 0 ? " IC=" + F(initial) : string.Empty));
                if (leakage > 0) Line(Element('R', device, tail + "LEAK"), plate, Node(b), F(leakage));
            }

            private static string DiodeBody(Diode d) =>
                "IS=" + F(d.SaturationCurrent) + " N=" + F(d.Ideality) + (d.SeriesResistance > 0 ? " RS=" + F(d.SeriesResistance) : string.Empty) +
                (d.BreakdownVoltage > 0 ? " BV=" + F(d.BreakdownVoltage) + " IBV=" + F(d.BreakdownCurrent) : string.Empty) +
                (d.JunctionCapacitance > 0 ? " CJO=" + F(d.JunctionCapacitance) : string.Empty) + " EG=" + F(d.BandGap);

            private string DiodePrefix(Diode diode) => diode is Led ? "LED_" : _def.Symbol == SymbolKind.Zener ? "DZ_" : "D_";

            private void Transistor(Bjt q)
            {
                string body = "IS=" + F(q.SaturationCurrent) + " BF=" + F(q.ForwardBeta) + " BR=" + F(q.ReverseBeta) +
                              (q.EarlyVoltage > 0 ? " VAF=" + F(q.EarlyVoltage) : string.Empty) +
                              (q.BaseEmitterCapacitance > 0 ? " CJE=" + F(q.BaseEmitterCapacitance) : string.Empty) +
                              (q.BaseCollectorCapacitance > 0 ? " CJC=" + F(q.BaseCollectorCapacitance) : string.Empty) +
                              (q.KneeCurrent > 0 ? " IKF=" + F(q.KneeCurrent) : string.Empty) +
                              (q.RecombinationCurrent > 0 ? " ISE=" + F(q.RecombinationCurrent) + " NE=" + F(q.RecombinationEmission) : string.Empty) +
                              " EG=" + F(q.BandGap) + " XTI=" + F(q.SaturationTempExponent);
                Line(Element('Q', q), Node(q.Collector), Node(q.Base), Node(q.Emitter), Model(q.Polarity == Polarity.N ? "NPN" : "PNP", ModelName(q, "Q_"), body));
            }

            private void Transistor(Mosfet m)
            {
                bool p = m.Polarity == Polarity.P;
                // Level 1 with W = L = 1 m: KP is the device's K (A/V²) and CGSO/CGDO (F/m) are the gate capacitances in
                // farads; no TOX, so no extra Meyer capacitance. IS: its own bulk junction off, the body diode is written beside it. TNOM: K is at 25 °C.
                string body = "LEVEL=1 VTO=" + F(p ? -m.Threshold : m.Threshold) + " KP=" + F(m.Transconductance) + " LAMBDA=" + F(m.ChannelModulation) + " IS=1E-300 TNOM=25" +
                              (m.GateSourceCapacitance > 0 ? " CGSO=" + F(m.GateSourceCapacitance) : string.Empty) +
                              (m.GateDrainCapacitance > 0 ? " CGDO=" + F(m.GateDrainCapacitance) : string.Empty);
                Line(Element('M', m), Node(m.Drain), Node(m.Gate), Node(m.Source), Node(m.Source), Model(p ? "PMOS" : "NMOS", ModelName(m, "M_"), body), "W=1 L=1");
                if (m.BodyDiode)
                    Line(Element('D', m, "BODY"), Node(p ? m.Drain : m.Source), Node(p ? m.Source : m.Drain), Model("D", "D_BODY", DiodeBody(m.NewBodyDiode())));
                if (m.DrainSourceCapacitance > 0) Plates(m, "DS", m.Drain, m.Source, m.DrainSourceCapacitance);
            }

            private void Contacts(Relay relay)
            {
                // The coil with a sense source in it; the size of its current makes or breaks a 1 V level (pull-in and drop-out),
                // which reaches the armature through R·C = the operate time: its contacts close at 1 − 1/e of the way, and the one it
                // comes from opens as much before that as it flies between them ([role-gecis]).
                string wound = Internal(relay, "coil"), sense = Internal(relay, "sense"), pull = Internal(relay, "pull");
                string unit = Internal(relay, "unit"), want = Internal(relay, "want"), arm = Internal(relay, "arm");
                string meter = Element('V', relay, "SENSE"), name = ModelName(relay, "S_");
                Line(Element('R', relay, "COIL"), Node(relay.CoilA), wound, F(relay.CoilResistance));
                Line(Element('L', relay, "COIL"), wound, sense, F(relay.CoilInductance));
                Line(meter, sense, Node(relay.CoilB), "DC 0");
                Line(Element('B', relay, "PULL"), pull, "0", "V=abs(I(" + meter + "))");
                Line(Element('V', relay, "UNIT"), unit, "0", "DC 1");
                Line(Element('S', relay, "PULL"), unit, want, pull, "0", Model("SW", name + "_PULL",
                    "VT=" + F(0.5 * (relay.PullInCurrent + relay.DropOutCurrent)) + " VH=" + F(0.5 * (relay.PullInCurrent - relay.DropOutCurrent)) + " RON=1 ROFF=1E+10"), "OFF");
                Line(Element('R', relay, "REST"), want, "0", F(1e4));
                Line(Element('R', relay, "ARM"), want, arm, F(1e6));
                Line(Element('C', relay, "ARM"), arm, "0", F(relay.OperateTime / 1e6));
                double made = 1 - Math.Exp(-1), left = Math.Max(1 - made + 2e-3, 1 - Math.Exp(-(1 - relay.TransferTime / Math.Max(1e-9, relay.OperateTime))));
                string at = F(0.5 * (made + 1 - left)), ends = " VH=" + F(0.5 * (made - (1 - left))) + " RON=" + F(relay.ContactResistance) + " ROFF=1E+10";
                Line(Element('S', relay, "NO"), Node(relay.Common), Node(relay.NormallyOpen), arm, "0", Model("SW", name + "_NO", "VT=" + at + ends), "OFF");
                Line(Element('S', relay, "NC"), Node(relay.Common), Node(relay.NormallyClosed), "0", arm, Model("SW", name + "_NC", "VT=" + F(-0.5 * (1 - made + left)) + ends), "ON");
            }

            private void Regulator(LinearRegulator u)
            {
                string input = Node(u.Input), ground = Node(u.Ground), output = Node(u.Output), aim = Internal(u, "aim");
                Line(Element('R', u, "Q"), input, ground, F(12.0 / Math.Max(1e-12, u.QuiescentCurrent)));
                // the set point, or the input less the dropout when that is lower; never under its ground
                string low = F(u.OutputVoltage) + "-" + Soft(F(u.OutputVoltage) + "-(V(" + input + "," + ground + ")-" + F(u.Dropout) + ")", 0.03);
                Line(Element('B', u, "AIM"), aim, ground, "V=" + Soft("(" + low + ")", 0.03));
                string pass = output;
                if (u.OutputInductance > 0)
                {
                    pass = Internal(u, "loop");
                    Line(Element('L', u, "LOOP"), pass, output, F(u.OutputInductance));
                    if (u.OpenLoopResistance > 0) Line(Element('R', u, "LOOP"), pass, output, F(u.OpenLoopResistance));
                }

                Line(Element('B', u, "PASS"), input, pass, "I=max(0,min(" + F(u.CurrentLimit) + ",V(" + aim + "," + pass + ")/" + F(u.OutputResistance) + "))");
                if (u.PassesBack)   // [regulator-geri] a straight line above its drop
                    Line(Element('B', u, "BACK"), output, input, "I=max(0,(V(" + output + "," + input + ")-" + F(BodyDiode.Drop) + ")/" + F(BodyDiode.Resistance) + ")");
            }

            /// <summary>[usb-sarj] A pack's converter: its output's current, and at its input the power of that and its losses. A full pack's charger stands still.</summary>
            private void Pack(PackConverter u)
            {
                string input = Node(u.Input), ground = Node(u.Ground), output = Node(u.Output);
                Line(Element('R', u, "Q"), input, ground, F(u.RatedInput / Math.Max(1e-12, u.QuiescentCurrent)));
                if (u.IsFull || u.IsFailed) return;
                string aim = Internal(u, "aim"), give = Internal(u, "give"), sense = Element('V', u, "GIVE"), vin = "V(" + input + "," + ground + ")", vout = "V(" + output + "," + ground + ")";
                string low = F(u.OutputVoltage) + "-" + Soft(F(u.OutputVoltage) + "-" + F(u.Reach) + "*(" + vin + "-" + F(u.Dropout) + ")", 0.03);
                Line(Element('B', u, "AIM"), aim, ground, "V=" + Soft("(" + low + ")", 0.03));
                string share = "min(1,max(0,(" + vin + "-" + F(u.LeastInput) + ")/0.1))", most = F(u.CurrentLimit);
                if (u.TrickleBelow > 0) most = "(" + F(u.TrickleCurrent) + "+" + F(u.CurrentLimit - u.TrickleCurrent) + "*u(" + vout + "-" + F(u.TrickleBelow) + "))";
                Line(Element('B', u, "PASS"), ground, give, "I=" + share + "*max(0,min(" + most + ",V(" + aim + "," + output + ")/" + F(u.OutputResistance) + "))");
                Line(sense, give, output, "DC 0");
                string current = "I(" + sense + ")", power = u.OutputLoss > 0 ? "(" + vout + "+" + F(u.OutputLoss) + "*" + current + ")*" + current : vout + "*" + current;
                Line(Element('B', u, "DRAW"), input, ground, "I=" + (u.Apart > 0 ? F(u.Apart) + "*" + current
                    : u.InputLoss > 0 ? "2*" + power + "/(max(0.5," + vin + ")+sqrt(max(0.04*" + vin + "^2," + vin + "^2-" + F(4.0 * u.InputLoss) + "*" + power + ")))"
                    : power + "/max(0.5," + vin + ")"));
            }

            private void Amplifier(OpAmp u)
            {
                string plus = Node(u.NonInverting), minus = Node(u.Inverting), output = Node(u.Output), top = Node(u.PositiveRail), bottom = Node(u.NegativeRail);
                string pole = Internal(u, "pole"), aim = Internal(u, "aim");
                const double R1 = 1e5;
                double c1 = 1.0 / (2.0 * Math.PI * R1 * u.GainBandwidth / u.OpenLoopGain), most = u.SlewRate * c1;
                Line(Element('R', u, "IN"), plus, minus, F(u.InputResistance));
                Line(Element('R', u, "Q"), top, bottom, F(5.0 / Math.Max(1e-12, u.QuiescentCurrent)));
                Line(Element('B', u, "IN"), "0", pole, "I=" + F(most) + "*tanh(" + F(u.OpenLoopGain / R1 / most) + "*(V(" + plus + "," + minus + ")+" + F(u.OffsetVoltage) + "))");
                Line(Element('R', u, "POLE"), pole, "0", F(R1));
                Line(Element('C', u, "POLE"), pole, "0", F(c1));
                Line(Element('B', u, "WINDUP"), pole, "0", "I=" + Soft("V(" + pole + "," + top + ")-1", 0.05) + "-" + Soft("V(" + bottom + "," + pole + ")-1", 0.05));
                // the pole's voltage kept off the rails; rails too close together leave it half way between them
                string lo = "(V(" + bottom + ")+" + F(u.SwingLow) + ")", hi = "(V(" + top + ")-" + F(u.SwingHigh) + ")", mid = "(0.5*(" + lo + "+" + hi + "))";
                lo = "min(" + lo + "," + mid + ")";
                hi = "max(" + hi + "," + mid + ")";
                Line(Element('B', u, "AIM"), aim, "0", "V=" + lo + "+" + Soft("V(" + pole + ")-" + lo, 0.02) + "-" + Soft("V(" + pole + ")-" + hi, 0.02));
                string drive = "V(" + aim + "," + output + ")/" + F(u.OutputResistance);
                Line(Element('B', u, "UP"), top, output, "I=max(0,min(" + F(u.OutputCurrentLimit) + "," + drive + "))");
                Line(Element('B', u, "DOWN"), bottom, output, "I=min(0,max(" + F(-u.OutputCurrentLimit) + "," + drive + "))");
            }

            /// <summary>s·ln(1 + e^(x/s)), written so that a large x does not overflow.</summary>
            private static string Soft(string x, double s) => "(max(" + x + ",0)+" + F(s) + "*ln(1+exp(-abs(" + x + ")/" + F(s) + ")))";

            private string Spec(Waveform wave)
            {
                switch (wave)
                {
                    case PulseWaveform p:
                        _frequencies.Add(1.0 / p.Period);
                        // a zero width means "to the end of the run" to SPICE
                        return "PULSE(" + F(p.Low) + " " + F(p.High) + " " + F(p.Delay) + " " + F(p.Rise) + " " + F(p.Fall) + " " + F(Math.Max(p.Width, 1e-6 * p.Period)) + " " + F(p.Period) + ")";

                    case SineWaveform s:
                        return Sine(s.Offset, s.Amplitude, s.Frequency, s.Delay, s.PhaseRadians * 180.0 / Math.PI);

                    case FunctionWaveform f when f.Shape == FunctionShape.Sine:
                        return Sine(0.5 * (f.Low + f.High), 0.5 * (f.High - f.Low), f.Frequency, f.Delay, f.PhaseDegrees);

                    case FunctionWaveform f:
                    {
                        double rise = f.Edge, fall = f.Edge, width = Math.Max(0.0, f.Duty * f.Period - f.Edge);
                        if (f.Shape == FunctionShape.Triangle)
                        {
                            rise = f.Duty * f.Period;
                            fall = f.Period - rise;
                            width = 0;
                        }
                        else if (f.Shape == FunctionShape.Ramp)
                        {
                            rise = f.Period - f.Edge;
                            width = 0;
                        }

                        return Spec(new PulseWaveform(f.Low, f.High, f.Period, width, f.Delay, rise, fall));
                    }

                    case PiecewiseLinearWaveform w:
                        _lastCorner = Math.Max(_lastCorner, w.Points.Max(p => p.Time));
                        return "PWL(" + string.Join(" ", w.Points.Select(p => F(p.Time) + " " + F(p.Value))) + ")";

                    default:
                        return "DC " + F(wave.Value(0));
                }
            }

            private string Sine(double offset, double amplitude, double frequency, double delay, double phase)
            {
                if (frequency > 0) _frequencies.Add(frequency);
                return "SIN(" + F(offset) + " " + F(amplitude) + " " + F(frequency) + (delay != 0 || phase != 0 ? " " + F(delay) + " 0 " + F(phase) : string.Empty) + ")";
            }

            // ------------------------------------------------------------------ names

            /// <summary>A node: its net's name, one of its own for an unconnected pin ("NC_R4_A") and for a node inside a part ("N_BT1_cellp").</summary>
            /// <summary>
            /// [bobin-doyma] A core that saturates: its flux over L₀ stands as a voltage on a farad, whose current is then what the
            /// winding's own voltage is over L₀ (<see cref="CoreSaturation"/>'s closed form written out).
            /// </summary>
            private void Saturating(Inductor coil, string mid)
            {
                string through = Internal(coil, "i"), flux = Internal(coil, "flux"), farad = Internal(coil, "farad");
                string sense = Element('V', coil, "I"), charge = Element('V', coil, "DFLUX");
                double knee = coil.SaturationCurrent * CoreSaturation.KneeOverRated;
                string x = "(I(" + sense + ")/" + F(knee) + ")", root = F(Math.Sqrt(3));
                Line(sense, Node(coil.A), through, "0");
                Line(Element('B', coil, "FLUX"), flux, "0", "V=" + F(knee) + "*(" + F(CoreSaturation.Left) + "*" + x + "+" + F(1 - CoreSaturation.Left)
                    + "*(atan(" + x + ")/3+(atan(2*" + x + "-" + root + ")+atan(2*" + x + "+" + root + "))/6+" + F(Math.Sqrt(3) / 12) + "*ln((" + x + "*" + x + "+" + root + "*" + x + "+1)/("
                    + x + "*" + x + "-" + root + "*" + x + "+1))))");
                Line(charge, flux, farad, "0");
                Line(Element('C', coil, "FLUX"), farad, "0", "1" + (coil.InitialCurrent != 0 ? " IC=" + F(knee * CoreSaturation.Flux(coil.InitialCurrent / knee)) : string.Empty));
                Line(Element('H', coil), through, mid, charge, F(coil.Inductance));
            }

            private string Node(int node)
            {
                if (_nodeOf.TryGetValue(node, out var name)) return name;
                string own = _compiled.Circuit.NodeNames[node];
                const string Open = "#open";
                name = UniqueNode(own.EndsWith(Open, StringComparison.Ordinal) ? "NC_" + Ident(own.Substring(0, own.Length - Open.Length)) : "N_" + Ident(own.Replace('+', 'p').Replace('-', 'n')));
                _nodeOf[node] = name;
                return name;
            }

            private string Internal(AnalogDevice device, string suffix) => UniqueNode("N_" + Ident(device.Id) + "_" + suffix);

            private string UniqueNode(string name)
            {
                string unique = name;
                for (int k = 2; !_nodes.Add(unique); k++) unique = name + "_" + k.ToString(CultureInfo.InvariantCulture);
                return unique;
            }

            /// <summary>SPICE node name: letters, digits and '_'; never all digits (that would be a numbered node).</summary>
            private static string NodeName(string net)
            {
                string id = Ident(net);
                return id.All(char.IsDigit) ? "N" + id : id;
            }

            /// <summary>Element name: the type letter followed by the device's own name ("BT1" → "VBT1", "Q1.IN" → "Q1_IN").</summary>
            private string Element(char letter, AnalogDevice device, string suffix = "")
            {
                string name = Ident(device.Id);
                if (char.ToUpperInvariant(name[0]) != letter) name = letter + name;
                if (suffix.Length > 0) name += "_" + suffix;
                string unique = name;
                for (int k = 2; !_elements.Add(unique); k++) unique = name + "_" + k.ToString(CultureInfo.InvariantCulture);
                return unique;
            }

            /// <summary>A voltage source's element, named once: others are controlled by its current.</summary>
            private string SourceName(VoltageSource source)
            {
                if (!_sources.TryGetValue(source, out var name)) _sources[source] = name = Element('V', source);
                return name;
            }

            private string ModelName(AnalogDevice device, string prefix)
            {
                string Text(string key) => _parameters.TryGetValue(key, out var value) ? value : string.Empty;
                string part = prefix == "LED_" ? Text("color") : prefix == "DZ_" ? Text("voltage") : Text("model");
                if (part.Length == 0) part = prefix == "LED_" ? "generic" : _part.RefDes;
                string of = device.Id.StartsWith(_part.RefDes, StringComparison.OrdinalIgnoreCase) ? device.Id.Substring(_part.RefDes.Length) : string.Empty;   // ".IN"
                return prefix + Ident(part + of);
            }

            /// <summary>Registers a .model card, reusing an identical one.</summary>
            private string Model(string kind, string name, string body)
            {
                string signature = kind + "(" + body + ")";
                if (_modelBySignature.TryGetValue(signature, out var existing)) return existing;
                string unique = name;
                for (int k = 2; !_modelNames.Add(unique); k++) unique = name + "_" + k.ToString(CultureInfo.InvariantCulture);
                _modelBySignature[signature] = unique;
                _models.Add(".model " + unique + " " + signature);
                return unique;
            }

            private void Line(params string[] fields) => _body.Append(string.Join(" ", fields)).Append('\n');

            private static string Ident(string text)
            {
                var sb = new StringBuilder(text.Length);
                foreach (char c in text) sb.Append(c < 128 && char.IsLetterOrDigit(c) ? c : '_');
                return sb.Length == 0 ? "X" : sb.ToString();
            }

            private static string OneLine(string? text) => (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');

            /// <summary>Plain number (no SPICE suffixes, so "M" can never be misread as milli).</summary>
            private static string F(double v)
            {
                if (double.IsNaN(v) || double.IsInfinity(v)) v = 0.0;
                if (v == 0.0) return "0";
                return v.ToString("G10", CultureInfo.InvariantCulture);
            }
        }
    }
}
