using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Design
{
    public enum ErcSeverity
    {
        Error,
        Warning,

        /// <summary>Normal but worth knowing (e.g. unused pins of a development board).</summary>
        Info
    }

    /// <summary>Electrical role of a pin, inferred from the part kind and pin name (KiCad's pin types).</summary>
    public enum PinRole
    {
        Passive,
        Input,
        Output,
        Bidirectional,
        PowerIn,
        PowerOut
    }

    public sealed class ErcViolation
    {
        public ErcViolation(ErcSeverity severity, string code, string message, GridPoint location, string? refDes = null, string? net = null)
        {
            Severity = severity;
            Code = code;
            Message = message;
            Location = location;
            RefDes = refDes;
            Net = net;
        }

        public ErcSeverity Severity { get; }

        /// <summary>Stable rule id ("pin-unconnected", "output-conflict", ...).</summary>
        public string Code { get; }

        public string Message { get; }

        /// <summary>[api-metin] The message in English.</summary>
        public string English => InEnglish ?? CatalogueEnglish.Say(Message);

        /// <summary>The English a rule gives beside its message, where the pack takes a word of its own for a name; null: the pack's.</summary>
        internal string? InEnglish { get; set; }

        public GridPoint Location { get; }
        public string? RefDes { get; }
        public string? Net { get; }

        /// <summary>[sheets] The sheet it is on (null: the root), so the editor can go there.</summary>
        public string? Sheet { get; set; }

        public string SeverityText => Severity switch
        {
            ErcSeverity.Error => "Hata",
            ErcSeverity.Warning => "Uyarı",
            _ => "Bilgi"
        };

        public override string ToString() => $"[{SeverityText}] {Message} @ {Location}";
    }

    /// <summary>
    /// Electrical rules check of a schematic: designators, unconnected and dangling items,
    /// single-pin nets, outputs driving each other or a supply, power inputs without a source.
    /// Pin types are inferred (<see cref="RoleOf"/>) because the part library has none.
    /// </summary>
    public static class ElectricalRulesChecker
    {
        public static PinRole RoleOf(PartDefinition def, string pin)
        {
            string p = pin.ToUpperInvariant();
            bool IsGnd() => p.StartsWith("GND", StringComparison.Ordinal) || p == "COM" || p == "V-" || p == "VSS";
            switch (def.Symbol)
            {
                case SymbolKind.Battery:
                case SymbolKind.VoltageSource:
                    return p == "+" ? PinRole.PowerOut : PinRole.Passive;
                case SymbolKind.SignalSource:
                    return p == "+" ? PinRole.Output : PinRole.Passive;
                case SymbolKind.Regulator:
                    return p == "OUT" ? PinRole.PowerOut : p == "IN" ? PinRole.PowerIn : PinRole.Passive;
                case SymbolKind.OpAmp:
                    return p == "OUT" ? PinRole.Output : p.StartsWith("IN", StringComparison.Ordinal) ? PinRole.Input : p == "V+" ? PinRole.PowerIn : PinRole.Passive;
                case SymbolKind.Gate:
                    return p == "Y" || p == "OUT" ? PinRole.Output : p == "VCC" || p == "VDD" ? PinRole.PowerIn : IsGnd() ? PinRole.Passive : PinRole.Input;
                case SymbolKind.Board:
                    if (p == "5V" || p == "3V3" || p == "3.3V") return PinRole.PowerOut;
                    if (p == "VBAT") return PinRole.PowerIn;
                    if (IsGnd() || p == "VIN" || p == "AREF" || p == "EN" || p == "RST") return PinRole.Passive;
                    if (p.Length >= 2 && p[0] == 'M' && char.IsDigit(p[1])) return PinRole.Output;
                    return PinRole.Bidirectional;
                case SymbolKind.Module:
                    if (p == "VCC" || p == "VDD" || p == "VM" || p == "VIN" || p == "VBAT" || p == "5V" || p == "3V3") return PinRole.PowerIn;
                    if (IsGnd()) return PinRole.Passive;
                    if (p == "OUT" || p == "ECHO" || p == "Y" || p == "DOUT" || p == "TX" || p.StartsWith("OUT", StringComparison.Ordinal)) return PinRole.Output;
                    if (p == "TRIG" || p == "PWM" || p == "IN" || p == "DIN" || p == "RX" || p == "EN" || p.StartsWith("IN", StringComparison.Ordinal)) return PinRole.Input;
                    if (p == "SDA" || p == "SCL") return PinRole.Bidirectional;
                    return PinRole.Passive;
                default:
                    return PinRole.Passive;
            }
        }

        /// <summary>Two-terminal parts through which a supply reaches the other side (for "power input not driven").</summary>
        private static bool Conducts(PartDefinition def) => def.Pins.Count == 2 && def.Symbol is
            SymbolKind.Resistor or SymbolKind.Fuse or SymbolKind.Inductor or SymbolKind.Diode or SymbolKind.Schottky or
            SymbolKind.PushButton or SymbolKind.Switch or SymbolKind.Ammeter or SymbolKind.Thermistor or SymbolKind.Photoresistor;

        /// <summary>
        /// A board pin that carries the USB supply while the board is plugged in, as the simulation powers it: an ESP32
        /// DevKit's VIN (USB 5 V through the board's diode). A part fed from it is powered, yet the pin is an input too
        /// (a battery on VIN is the designed use), so it is no conflicting supply.
        /// </summary>
        private static bool UsbSupply(PartDefinition def, string pin) =>
            def.Symbol == SymbolKind.Board && pin.Equals("VIN", StringComparison.OrdinalIgnoreCase) &&
            def.Id.StartsWith("esp32", StringComparison.OrdinalIgnoreCase);

        public static List<ErcViolation> Check(Schematic doc, PartLibrary library)
        {
            var result = new List<ErcViolation>();
            var netlist = doc.BuildNetlist(library);

            foreach (var u in library.Unknown(doc.Parts))   // [kayip-parca] a ready part too, and those inside a module
                result.Add(new ErcViolation(ErcSeverity.Error, "unknown-part", $"{u.Ref}: kütüphanede olmayan parça '{u.Id}'.", u.Part.Position, u.Part.RefDes));

            // Designators.
            foreach (var part in doc.Parts)
            {
                var def = library.Find(part.PartId);
                if (def == null) continue;

                if (!Annotator.IsAnnotated(part.RefDes))
                {
                    result.Add(new ErcViolation(ErcSeverity.Error, "not-annotated", $"{part.RefDes}: numaralandırılmamış parça (Numaralandır komutunu çalıştırın).", part.Position, part.RefDes));
                }

                // [k10-k14] a quantity the circuit cannot read ("abc" for a resistance, from an older file or a script): the
                // simulation would quietly take its own default instead
                var values = doc.ResolveParameters(library, part);
                foreach (var p in def.Parameters)
                {
                    if (p.Choices != null || p.Unit.Trim().Length == 0 || !values.TryGetValue(p.Key, out var raw) || !NumberInput.Read(p.DefaultValue, p.Unit).Ok) continue;
                    if (SiValue.TryParse(raw, out _) || NumberInput.Read(raw, p.Unit).Ok) continue;
                    result.Add(new ErcViolation(ErcSeverity.Warning, "value-unreadable",
                        $"{part.RefDes}: {p.Label} '{raw}' bir değer olarak okunamıyor; benzetim onun yerine varsayılan bir değer kullanır.", part.Position, part.RefDes)
                    {
                        InEnglish = $"{part.RefDes}: {CatalogueEnglish.Of(p.Label)} '{raw}' does not read as a value; the simulation uses a default value in its place."
                    });
                }
            }

            foreach (var group in Annotator.Duplicates(doc))
            {
                foreach (var part in group.Skip(1))
                {
                    result.Add(new ErcViolation(ErcSeverity.Error, "duplicate-refdes", $"{part.RefDes} tanımlayıcısı birden fazla parçada kullanılıyor.", part.Position, part.RefDes));
                }
            }

            // Pin geometry: refdes.pin -> (part, def, pin, tip).
            var pinInfo = new Dictionary<string, (SchematicPart Part, PartDefinition Def, PinDefinition Pin, GridPoint Tip)>(StringComparer.OrdinalIgnoreCase);
            foreach (var (part, pin, pos) in doc.PinPositions(library))
            {
                pinInfo[part.RefDes + "." + pin.Name] = (part, library.Get(part.PartId), pin, pos);
            }

            var flags = new SchematicEditing.PointsAt(doc.NoConnects.Select(n => n.Position));
            bool Flagged(GridPoint p) => flags.Any(p);
            var wireNets = new HashSet<string>(netlist.WireNets.Where(n => n != null)!, StringComparer.OrdinalIgnoreCase);
            var labelNets = new HashSet<string>(netlist.LabelNets.Where(n => n != null)!, StringComparer.OrdinalIgnoreCase);

            // Nets.
            var driven = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var roles = new Dictionary<Net, List<(NetConnection C, PinRole Role, GridPoint Tip, PartDefinition Def)>>();
            foreach (var net in netlist.Nets)
            {
                var list = new List<(NetConnection, PinRole, GridPoint, PartDefinition)>();
                foreach (var c in net.Connections)
                {
                    if (!pinInfo.TryGetValue(c.RefDes + "." + c.Pin, out var info)) continue;
                    list.Add((c, RoleOf(info.Def, info.Pin.Name), info.Tip, info.Def));
                }

                roles[net] = list;
                if (net.IsGround || list.Any(x => x.Item2 == PinRole.PowerOut || UsbSupply(x.Item4, x.Item1.Pin))) driven.Add(net.Name);
            }

            // Propagate "driven" through switches, fuses, resistors and diodes.
            var netOfPin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var net in netlist.Nets) foreach (var c in net.Connections) netOfPin[c.RefDes + "." + c.Pin] = net.Name;
            var beyond = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);   // [erc-hiz] what each net reaches through one part
            void Reaches(string from, string to)
            {
                if (!beyond.TryGetValue(from, out var l)) beyond[from] = l = new List<string>();
                l.Add(to);
            }

            foreach (var part in doc.Parts)
            {
                var def = library.Find(part.PartId);
                if (def == null || !Conducts(def)) continue;
                netOfPin.TryGetValue(part.RefDes + "." + def.Pins[0].Name, out var a);
                netOfPin.TryGetValue(part.RefDes + "." + def.Pins[1].Name, out var b);
                if (a == null || b == null) continue;
                Reaches(a, b);
                Reaches(b, a);
            }

            var supplied = new Queue<string>(driven);
            while (supplied.Count > 0)
                if (beyond.TryGetValue(supplied.Dequeue(), out var next))
                    foreach (var net in next)
                        if (driven.Add(net)) supplied.Enqueue(net);

            foreach (var net in netlist.Nets)
            {
                var list = roles[net];
                if (list.Count == 0) continue;
                var at = list[0].Tip;

                if (list.Count == 1 && !net.IsGround)
                {
                    var (c, _, tip, def) = list[0];
                    if (Flagged(tip)) continue;
                    bool hasWiring = wireNets.Contains(net.Name) || labelNets.Contains(net.Name) || !net.IsAutoNamed;
                    if (hasWiring)
                    {
                        result.Add(new ErcViolation(ErcSeverity.Warning, "single-pin-net", $"{net.Name} hattında yalnızca bir pin var ({c}): kablo/etiket başka hiçbir yere gitmiyor.", tip, c.RefDes, net.Name));
                    }
                    else
                    {
                        bool bigPart = def.Symbol is SymbolKind.Board or SymbolKind.Module or SymbolKind.Connector;
                        result.Add(new ErcViolation(bigPart ? ErcSeverity.Info : ErcSeverity.Warning, "pin-unconnected",
                            $"{c} bağlı değil" + (bigPart ? " (kullanılmayan kart/modül pini; istenirse NC işareti koyun)." : "."), tip, c.RefDes, net.Name));
                    }

                    continue;
                }

                foreach (var x in list.Where(x => Flagged(x.Tip)))
                {
                    result.Add(new ErcViolation(ErcSeverity.Warning, "nc-connected", $"{x.C} 'bağlantı yok' (NC) işaretli ama {net.Name} hattına bağlı.", x.Tip, x.C.RefDes, net.Name));
                }

                var outputs = list.Where(x => x.Role == PinRole.Output).ToList();
                var supplies = list.Where(x => x.Role == PinRole.PowerOut).ToList();
                if (outputs.Count >= 2)
                {
                    result.Add(new ErcViolation(ErcSeverity.Error, "output-conflict",
                        $"{net.Name}: çıkışlar birbirine bağlı ({string.Join(", ", outputs.Select(o => o.C.ToString()))}) — kısa devre riski.", outputs[1].Tip, outputs[1].C.RefDes, net.Name));
                }

                if (outputs.Count >= 1 && (supplies.Count >= 1 || net.IsGround))
                {
                    string what = net.IsGround ? "toprağa" : "besleme çıkışına (" + supplies[0].C + ")";
                    result.Add(new ErcViolation(ErcSeverity.Error, "output-to-power",
                        $"{outputs[0].C} çıkışı doğrudan {what} bağlı — çıkış kısa devre.", outputs[0].Tip, outputs[0].C.RefDes, net.Name));
                }

                if (supplies.Count >= 2 && !net.IsGround)
                {
                    result.Add(new ErcViolation(ErcSeverity.Warning, "supply-conflict",
                        $"{net.Name}: birden fazla besleme kaynağı aynı hatta ({string.Join(", ", supplies.Select(o => o.C.ToString()))}).", supplies[1].Tip, supplies[1].C.RefDes, net.Name));
                }

                var powerIns = list.Where(x => x.Role == PinRole.PowerIn).ToList();
                if (powerIns.Count > 0 && !driven.Contains(net.Name))
                {
                    result.Add(new ErcViolation(ErcSeverity.Error, "power-not-driven",
                        $"{net.Name}: besleme girişi ({string.Join(", ", powerIns.Select(o => o.C.ToString()))}) hiçbir kaynaktan beslenmiyor.", powerIns[0].Tip, powerIns[0].C.RefDes, net.Name));
                }

                if (list.All(x => x.Role == PinRole.Input))
                {
                    result.Add(new ErcViolation(ErcSeverity.Warning, "input-not-driven",
                        $"{net.Name}: yalnızca girişler bağlı ({string.Join(", ", list.Select(o => o.C.ToString()))}); hattı süren bir çıkış yok.", at, list[0].C.RefDes, net.Name));
                }
            }

            // Wiring, sheet by sheet ([sheets]: a point on one sheet is nowhere on another).
            // [erc-hiz] asked once for all the labels: the names they share, those of the supply symbols, the nets by name and each label's place
            var named = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in doc.Labels.Where(l => !l.Hierarchical)) named[l.Name.Trim()] = named.TryGetValue(l.Name.Trim(), out int times) ? times + 1 : 1;
            var rails = new HashSet<string>(doc.Parts.Where(p => library.Find(p.PartId)?.Symbol == SymbolKind.PowerRail)
                .Select(p => doc.ResolveParameters(library, p).TryGetValue("net", out var n) ? n.Trim() : ""), StringComparer.OrdinalIgnoreCase);
            var nets = new Dictionary<string, Net>(StringComparer.OrdinalIgnoreCase);
            foreach (var net in netlist.Nets)
                if (!nets.ContainsKey(net.Name)) nets[net.Name] = net;
            var places = new Dictionary<NetLabel, int>();
            for (int i = 0; i < doc.Labels.Count; i++)
                if (!places.ContainsKey(doc.Labels[i])) places[doc.Labels[i]] = i;

            var sheetIds = new List<string?> { null };
            sheetIds.AddRange(doc.Sheets.Select(x => (string?)x.Uid));
            foreach (var sheetId in sheetIds)
            {
                foreach (var (wire, end) in SchematicEditing.DanglingEnds(doc, library, sheetId))
                {
                    result.Add(new ErcViolation(ErcSeverity.Warning, "wire-dangling", "Kablo ucu boşta (hiçbir pine veya kabloya bağlı değil).", end) { Sheet = sheetId });
                }

                var tips = SchematicEditing.PinTips(doc, library, null, sheetId);
                var wires = new SchematicEditing.WiresAt(doc.Wires.Where(w => Schematic.SameSheet(w.Sheet, sheetId)));
                foreach (var label in doc.Labels.Where(l => Schematic.SameSheet(l.Sheet, sheetId)))
                {
                    bool onSomething = tips.Contains(label.Position) || wires.Touch(label.Position);
                    if (label.IsDirective)
                    {
                        // [directive] a class flag names nothing: it only has to touch the net it gives the class to
                        if (!onSomething)
                            result.Add(new ErcViolation(ErcSeverity.Warning, "label-unconnected", $"'{{{label.NetClass}}}' net sınıfı yönergesi hiçbir kabloya veya pine değmiyor.", label.Position, null, label.NetClass) { Sheet = sheetId });
                        continue;
                    }

                    if (!onSomething)
                    {
                        result.Add(new ErcViolation(ErcSeverity.Warning, "label-unconnected", $"'{label.Name}' etiketi hiçbir kabloya veya pine değmiyor.", label.Position, null, label.Name) { Sheet = sheetId });
                    }
                    else if (!label.Hierarchical && Formats.KiCadBusNames.Members(label.Name.Trim()) == null &&   // [bus] a bus's label names its members
                             named[label.Name.Trim()] == 1 && !rails.Contains(label.Name.Trim()))
                    {
                        int li = places[label];
                        string? labelNet = label.Sheet != null && li >= 0 && li < netlist.LabelNets.Count ? netlist.LabelNets[li] : null;   // a sub-sheet's net is /Sheet/name
                        nets.TryGetValue(labelNet ?? label.Name.Trim(), out var net);
                        if (net != null && net.Connections.Count <= 1 && !net.IsGround)
                        {
                            result.Add(new ErcViolation(ErcSeverity.Warning, "label-single", $"'{label.Name}' etiketi tek başına: aynı adda başka etiket yok ve hatta tek pin var.", label.Position, null, label.Name) { Sheet = sheetId });
                        }
                    }
                }

                foreach (var nc in doc.NoConnects.Where(x => Schematic.SameSheet(x.Sheet, sheetId)))
                {
                    if (!tips.Contains(nc.Position))
                    {
                        result.Add(new ErcViolation(ErcSeverity.Warning, "nc-floating", "NC işareti bir pinin üzerinde değil.", nc.Position) { Sheet = sheetId });
                    }
                }
            }

            // [sheets] The hierarchy: every hierarchical label needs its pin on the sheet symbol, every pin its label inside.
            foreach (var label in doc.Labels.Where(l => l.Hierarchical && !string.IsNullOrWhiteSpace(l.Name)))
            {
                var symbol = doc.FindSheet(label.Sheet);
                if (symbol == null || !symbol.Pins.Any(pn => string.Equals(pn.Name.Trim(), label.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    result.Add(new ErcViolation(ErcSeverity.Warning, "hier-label-no-pin",
                        symbol == null ? $"'{label.Name}' hiyerarşik etiketi kök sayfada: bağlanacağı bir sayfa sembolü yok."
                                       : $"'{label.Name}' hiyerarşik etiketinin '{symbol.Name}' sayfa sembolünde pini yok.", label.Position, null, label.Name) { Sheet = label.Sheet });
                }
            }

            foreach (var symbol in doc.Sheets)
            {
                foreach (var pin in symbol.Pins)
                {
                    if (doc.Labels.Any(l => l.Hierarchical && Schematic.SameSheet(l.Sheet, symbol.Uid) && string.Equals(l.Name.Trim(), pin.Name.Trim(), StringComparison.OrdinalIgnoreCase))) continue;
                    result.Add(new ErcViolation(ErcSeverity.Warning, "sheet-pin-no-label",
                        $"'{symbol.Name}' sayfasının '{pin.Name}' pininin alt sayfada hiyerarşik etiketi yok.", pin.Position, null, pin.Name) { Sheet = symbol.Sheet });
                }
            }

            // [cok-kart] more than one board: the nets that cross between them, and the harnesses they cross by
            if (MultiBoard.IsMulti(doc) || doc.Harnesses.Count > 0) result.AddRange(MultiBoard.Check(doc, library, netlist));

            var partOf = new Dictionary<string, SchematicPart>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in doc.Parts)
                if (!partOf.ContainsKey(part.RefDes)) partOf[part.RefDes] = part;
            foreach (var v in result)
                if (v.Sheet == null && v.RefDes != null)
                    v.Sheet = partOf.TryGetValue(v.RefDes, out var on) ? on.Sheet : null;   // [sheets] a part's violation is on its sheet

            return result
                .OrderBy(v => v.Severity)
                .ThenBy(v => v.RefDes ?? "~", Annotator.NaturalComparer)
                .ToList();
        }
    }
}
