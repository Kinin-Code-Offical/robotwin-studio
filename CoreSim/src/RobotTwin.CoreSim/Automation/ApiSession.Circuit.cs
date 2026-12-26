using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d12-6] A circuit built through the API: a draft schematic that parts are added to and joined pin to pin
    /// (circuit.new, circuit.open, circuit.edit), read back as its netlist with the electrical-rule check (circuit.netlist),
    /// run as the session's simulation (circuit.run) and saved as a project the app opens (circuit.save). Pins are joined
    /// by net labels at their tips, the way the schematic editor's labels join them; a net named GND is the ground.
    /// </summary>
    public sealed partial class ApiSession
    {
        private ProjectPackage? _draft;

        private ProjectPackage Draft => _draft ?? throw new ApiException(ApiException.NotLoaded, "No circuit draft: call circuit.new or circuit.open first", "no_draft");

        private static Regex AutoNet => WiredEditing.AutoNet;

        private void AddCircuitMethods()
        {
            Add("circuit.new", "{title?} → draft — an empty circuit draft; circuit.edit builds it", p =>
            {
                var pkg = new ProjectPackage();
                if (J.Str(p, "title") is { } title && title.Trim().Length > 0) pkg.Schematic.Title = title.Trim();
                pkg.Schematic.EnsureProjectId();
                _draft = pkg;
                return DraftJson(pkg);
            });
            Add("circuit.open", "{path?} → draft — opens a .rwproj or a KiCad schematic (.kicad_sch, with its sub-sheets), or the loaded circuit or vehicle when no path is given, as the draft; from KiCad also kicad: {mapped, generic[], left_out[], not_fitted[], warnings[]}", p =>
            {
                ProjectPackage pkg;
                if (J.Str(p, "path") is { } path)
                {
                    path = SafePath(path, ".rwproj", ".rwpkg", ".kicad_sch");
                    if (!File.Exists(path)) throw ApiException.Missing("file", path);
                    if (path.EndsWith(".kicad_sch", StringComparison.OrdinalIgnoreCase)) return OpenKiCad(path);
                    pkg = ProjectPackage.Load(path);
                }
                else if (Runner is CircuitRunner cr)
                {
                    pkg = CopyOf((cr.Package ?? new ProjectPackage()).WithSchematic(cr.Schematic));
                }
                else if (Runner is VehicleRunner vr)
                {
                    pkg = CopyOf((vr.Package ?? new ProjectPackage()).WithSchematic(vr.Schematic));   // [montaj-kur-api] a vehicle is a circuit on a chassis
                }
                else
                {
                    throw ApiException.BadParam("path", "a .rwproj to open, or a circuit or a vehicle loaded (circuit.run, or world.load of a project)");
                }

                pkg.Schematic.EnsurePartUids();
                pkg.RegisterParts(_host.Library);   // [parca-al-api] the parts it brings: they were left out of the circuit without a word
                _draft = pkg;
                return DraftJson(pkg);
            });
            Add("circuit.edit", "{ops:[{op: add_part|set|remove|connect|net|disconnect|firmware|harness|remove_harness|rename_board|remove_board|title|variant|remove_variant|use_variant|fit|severity|accept|no_connect|source|bom|annotate|net_class|note|draw|sheet|sheet_pin|remove_sheet|vehicle|mount|link|environment, …}], dry_run?} → {results[], parts, nets, …} — all or nothing", CircuitEdit);
            Add("circuit.netlist", "→ {title, variant, parts[{ref, part, board, params, x, y, rotation, sheet, pins{pin: net}}], sheets[{name, path, sheet, x, y, width, height, parts[], pins[{name, shape, x, y, net}]}], nets[{name, ground, pins[]}], unconnected[], warnings[], erc[{severity: error|warning|info, code, message, ref, net, sheet}], firmware[], boards[{name, main, parts, laid_out}], harnesses[{name, a, b, reversed, length_mm, awg}]}", p => DraftJson(Draft));
            // [d7-8] a DC sweep of the draft, as SPICE's .DC: the running simulation is not touched
            Add("circuit.dc_sweep", "{source, from, to, points=51, nets?[], ambient?} → {source, values[], nets{name: []}, current[], failed}", p =>
            {
                double ambient = J.Celsius(p, "ambient", 25);
                var compiled = CircuitCompiler.Compile(Chosen, _host.Library, new CompileOptions { AmbientC = ambient });
                string source = J.ReqStr(p, "source");
                var sweepable = Analog.DcSweep.Sweepable(compiled).Select(d => d.Id).ToList();
                if (!sweepable.Contains(source, StringComparer.OrdinalIgnoreCase))
                    throw ApiException.Missing("source", source, sweepable);
                double from = J.ReqNum(p, "from"), to = J.ReqNum(p, "to");
                if (from == to) throw ApiException.BadParam("to", "the sweep's ends must differ");
                int points = J.Int(p, "points") ?? 51;
                if (points < 2 || points > 10001) throw ApiException.BadParam("points", "must be within 2 … 10001");
                var nets = J.StrList(p, "nets");
                foreach (var n in nets)
                    if (!compiled.NodeByNet.ContainsKey(n)) throw ApiException.Missing("node", n, compiled.NodeByNet.Keys);
                var sweep = Analog.DcSweep.Run(compiled, source, from, to, points, nets.Count > 0 ? nets : null, ambient);
                var netJson = new JsonObject();
                foreach (var kv in sweep.Nets.OrderBy(kv => kv.Key, StringComparer.Ordinal)) netJson[kv.Key] = J.Arr(kv.Value);
                return new JsonObject
                {
                    ["source"] = sweep.Source,
                    ["values"] = J.Arr(sweep.Values),
                    ["nets"] = netJson,
                    ["current"] = J.Arr(sweep.SourceCurrent),
                    ["failed"] = sweep.Failed
                };
            });
            // [gurultu-analizi] the draft's frequency response and noise about its operating point (SPICE's .AC and .NOISE), as
            // the circuit page's AC analysis takes it: the running simulation is not touched
            Add("circuit.ac", "{source, output, reference=GND, from=1, to=1e6, per_decade=20, ambient?} → {source, output, frequencies[], db[], phase_deg[], corner_hz}", p =>
            {
                var (sim, outNode, refNode, source, f) = SmallSignalDraft(p, true);
                var points = sim.AcResponse(source!, outNode, refNode, f).Where(x => !double.IsNaN(x.Gain.Real)).ToList();
                if (points.Count == 0) throw ApiException.BadParam("output", "the circuit has no solution there (it is singular)");
                return new JsonObject
                {
                    ["source"] = source,
                    ["output"] = J.ReqStr(p, "output"),
                    ["frequencies"] = J.Arr(points.Select(x => x.Frequency)),
                    ["db"] = J.Arr(points.Select(x => x.Decibels)),
                    ["phase_deg"] = J.Arr(points.Select(x => x.PhaseDegrees)),
                    ["corner_hz"] = J.N(Analog.AnalogSimulator.Corner(points))
                };
            });
            Add("circuit.noise", "{output, reference=GND, source?, from=1, to=1e6, per_decade=20, ambient?} → {output, frequencies[], output_nv[] nV/√Hz, input_nv?[], gain?[], rms_uv, input_rms_uv?, parts:[{part, rms_uv, share}], kinds:[{kind, rms_uv}]} — resistors' thermal, junctions' shot, channels' thermal, flicker and op-amps' input noise", p =>
            {
                var (sim, outNode, refNode, source, f) = SmallSignalDraft(p, false);
                var noise = sim.Noise(outNode, refNode, f, source);
                if (noise.Points.Count == 0) throw ApiException.BadParam("output", "the circuit has no solution there (it is singular)");
                double total = noise.Integrate(x => x.Output * x.Output);
                var o = new JsonObject
                {
                    ["output"] = J.ReqStr(p, "output"),
                    ["frequencies"] = J.Arr(noise.Points.Select(x => x.Frequency)),
                    ["output_nv"] = J.Arr(noise.Points.Select(x => x.Output * 1e9)),
                    ["rms_uv"] = J.N(noise.OutputRms * 1e6)
                };
                if (source != null)
                {
                    o["source"] = source;
                    o["gain"] = J.Arr(noise.Points.Select(x => x.Gain));
                    o["input_nv"] = J.Arr(noise.Points.Select(x => x.Input * 1e9));
                    o["input_rms_uv"] = J.N(noise.InputRms * 1e6);
                }

                o["parts"] = new JsonArray(noise.PartRms().Select(x => (JsonNode)new JsonObject
                {
                    ["part"] = x.Part, ["rms_uv"] = J.N(x.Rms * 1e6), ["share"] = J.N(total > 0 ? x.Rms * x.Rms / total : 0)
                }).ToArray());
                o["kinds"] = new JsonArray(noise.Points.SelectMany(x => x.Contributions.Keys.Select(k => k.Kind)).Distinct().OrderBy(k => k, StringComparer.Ordinal)
                    .Select(kind => (JsonNode)new JsonObject
                    {
                        ["kind"] = kind,
                        ["rms_uv"] = J.N(Math.Sqrt(noise.Integrate(x => x.Contributions.Where(kv => kv.Key.Kind == kind).Sum(kv => kv.Value))) * 1e6)
                    }).ToArray());
                return o;
            });
            // [d7-8] a part-value sweep of the draft (SPICE's .STEP over the operating point): a resistor, a pot's position, any number
            Add("circuit.param_sweep", "{ref, param, from, to, points=21, log?, nets?[], ambient?} → {ref, param, values[], nets{name: []}, current[], failed}", p =>
            {
                string r = J.ReqStr(p, "ref"), param = J.ReqStr(p, "param");
                var circuit = Variants.Active(CopyOf(Draft).Schematic, _host.Library);   // swept on a copy: the draft is not touched
                var part = circuit.Parts.FirstOrDefault(x => string.Equals(x.RefDes, r, StringComparison.OrdinalIgnoreCase))
                           ?? throw ApiException.Missing("part", r, circuit.Parts.Select(x => x.RefDes));
                var keys = ParameterSweep.Sweepable(part, _host.Library).Select(x => x.Key).ToList();
                if (!keys.Contains(param, StringComparer.OrdinalIgnoreCase)) throw ApiException.Missing("param", param, keys);
                double from = J.ReqNum(p, "from"), to = J.ReqNum(p, "to");
                if (from == to) throw ApiException.BadParam("to", "the sweep's ends must differ");
                bool log = J.Bool(p, "log", false);
                if (log && (from <= 0 || to <= 0)) throw ApiException.BadParam("from", "a sweep by decades needs both ends above zero");
                int points = J.Int(p, "points") ?? 21;
                if (points < 2 || points > 2001) throw ApiException.BadParam("points", "must be within 2 … 2001");
                var nets = J.StrList(p, "nets");
                var sweep = ParameterSweep.Run(circuit, _host.Library, r, param, from, to, points, log, nets.Count > 0 ? nets : null, J.Celsius(p, "ambient", 25));
                foreach (var n in nets)
                    if (!sweep.Nets.ContainsKey(n)) throw ApiException.Missing("node", n, sweep.Nets.Keys);
                var netJson = new JsonObject();
                foreach (var kv in sweep.Nets.OrderBy(kv => kv.Key, StringComparer.Ordinal)) netJson[kv.Key] = J.Arr(kv.Value);
                return new JsonObject
                {
                    ["ref"] = sweep.Part, ["param"] = sweep.Parameter, ["values"] = J.Arr(sweep.Values), ["nets"] = netJson,
                    ["current"] = J.Arr(sweep.PartCurrent), ["failed"] = sweep.Failed
                };
            });
            // [gercek-deger] the circuit page's part-tolerance setting and its Monte Carlo analysis
            Add("circuit.tolerances", "{mode?: nominal|realistic|monte_carlo, seed?: integer, runs?: integer, ambient?=25} → {mode, seed, runs, values[{ref, key, unit, nominal, actual, percent}]} — how far the parts are from their labels in a run; values: what each part really is", CircuitTolerances);
            Add("circuit.monte_carlo", "{net, metric: final|mean|max|min|peak_to_peak|rms = final, runs?: integer, seed?: integer, duration=0.01, from=0, ambient=25, max_step=1e-4} → {net, metric, nominal, mean, sigma, min, max, min_run, max_run, values[], histogram{start, width, counts[]}, failed[]} — a net's spread over parts drawn anew in each run", CircuitMonteCarlo);
            Add("circuit.run", "{seed?: integer, firmware?: bool, start?: rest|steady, ambient?: number, max_step?: number, rel_tol?: number, damage?: bool, sensors?[], language?: en|tr = en (what the built-in programs print)} → describe — loads the draft as the session's simulation", p =>
            {
                // loaded the way world.load loads a project, its bytes in the load's own settings: a snapshot taken
                // from here on restores this circuit, not the draft as it is later
                var load = p == null ? new JsonObject() : (JsonObject)p.DeepClone();
                foreach (var key in new[] { "path", "example", "world_json" }) load.Remove(key);
                load["project_data"] = Convert.ToBase64String(Draft.ToBytes());
                var bench = J.Has(_loadParams, "project_data") ? Runner?.Instruments : null;   // [alet-api] the draft run before: its probes stay on
                Load(load);
                _journal.Clear();
                _profileMark = null;
                _warnings = null;
                CarryInstruments(bench);
                var described = R.Describe();
                if (_warnings is { Count: > 0 } said) described["warnings"] = J.Strs(said);
                return described;
            });
            // [spice-api] the draft's circuit for another simulator, from the very devices solved here
            Add("circuit.export_spice", "{path?} → {netlist, left_out[]}, or {path, left_out[]} with a path — writes the circuit as a SPICE netlist (.cir); left_out: the parts it could not write", p =>
            {
                string? path = J.Str(p, "path");
                if (path != null) path = SafePath(path, ".cir");
                string netlist = SpiceExporter.ExportSpice(Chosen, _host.Library, out var leftOut);
                if (path == null) return new JsonObject { ["netlist"] = netlist, ["left_out"] = J.Strs(leftOut) };
                File.WriteAllText(path, netlist);
                return new JsonObject { ["path"] = path, ["left_out"] = J.Strs(leftOut) };
            });
            AddDesignMethods();   // [sema-api]
            Add("circuit.save", "{path} → path — saves the draft as a .rwproj (the app opens it)", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ProjectPackage.Extension);
                Draft.CarryParts(_host.Library);   // [parca-al-api]
                Draft.Save(path);
                return path;
            });
        }

        /// <summary>[kicad-api] A KiCad schematic as the draft, as the app's File ▸ Open makes a circuit of it.</summary>
        private JsonNode OpenKiCad(string path)
        {
            string? ReadBeside(string name)
            {
                string file = SafePath(Path.Combine(Path.GetDirectoryName(path)!, name));   // a sheet's file is named in the drawing: inside the workspace like any other
                return File.Exists(file) ? File.ReadAllText(file) : null;
            }

            KiCadSchematicImportResult read;
            try
            {
                read = KiCadSchematicImport.Import(File.ReadAllText(path), _host.Library, ReadBeside, ReadBeside(Path.ChangeExtension(Path.GetFileName(path), ".kicad_pro")));
            }
            catch (FormatException ex)
            {
                throw ApiException.BadParam("path", "is not a KiCad schematic: " + CatalogueEnglish.Say(ex.Message));
            }

            if (read.Design.Root.Title.Length == 0) read.Schematic.Title = Path.GetFileNameWithoutExtension(path);
            var pkg = new ProjectPackage().WithSchematic(read.Schematic);
            pkg.Schematic.EnsureProjectId();
            pkg.Schematic.EnsurePartUids();
            _draft = pkg;
            var draft = (JsonObject)DraftJson(pkg);
            draft["kicad"] = new JsonObject
            {
                ["mapped"] = read.Mapped, ["generic"] = J.Strs(read.GenericParts), ["left_out"] = J.Strs(read.Missing), ["not_fitted"] = J.Strs(read.NotFitted),
                ["warnings"] = J.Strs(read.Design.Warnings.Select(CatalogueEnglish.Say)),
            };
            return draft;
        }

        private static ProjectPackage CopyOf(ProjectPackage pkg) => ProjectPackage.FromBytes(pkg.ToBytes());

        /// <summary>[varyant-her-yerde] The draft's circuit as the chosen alternative has it: what is solved and written out.</summary>
        private Schematic Chosen => Variants.Resolve(Draft.Schematic, Variants.Find(Draft.Schematic, Draft.Schematic.ActiveVariant), _host.Library);

        /// <summary>The edits on a copy of the draft; the copy takes its place only when every one of them took.</summary>
        private JsonNode CircuitEdit(JsonObject? p)
        {
            var draft = Draft;
            if (!(J.Get(p, "ops") is JsonArray ops) || ops.Count == 0) throw ApiException.BadParam("ops", "expected a list of edits");
            if (ops.Count > 500) throw ApiException.BadParam("ops", "at most 500 edits in one request");
            var pkg = CopyOf(draft);
            var results = new JsonArray();
            for (int i = 0; i < ops.Count; i++)
            {
                if (!(ops[i] is JsonObject op)) throw ApiException.BadParam("ops[" + i + "]", "expected an edit (an object)");
                try
                {
                    results.Add(CircuitOp(pkg, op));
                }
                catch (ApiException ex)
                {
                    throw ex.Prefixed("ops[" + i + "]: ");
                }
            }

            if (J.Bool(p, "dry_run", false)) return new JsonObject { ["dry_run"] = true, ["results"] = results };   // [api-atomik] checked, not applied
            Remember(new EditState { Kind = "circuit", Package = draft.ToBytes() });
            _draft = pkg;
            var r = DraftJson(pkg);
            r["results"] = results;
            return r;
        }

        private JsonNode? CircuitOp(ProjectPackage pkg, JsonObject op)
        {
            var lib = _host.Library;
            var doc = pkg.Schematic;
            string kind = J.ReqStr(op, "op");
            if (CircuitFields.TryGetValue(kind, out var fields) && fields.Length > 0) ApiException.OnlyFields(op, "'" + kind + "'", fields);   // [api-fields]
            switch (kind)
            {
                case "add_part":
                {
                    string id = J.ReqStr(op, "part");
                    var preset = lib.FindPreset(id);
                    var def = lib.Find(preset?.PartId ?? id) ?? throw ApiException.UnknownPart(id, lib.Presets.Select(x => x.Id).Concat(lib.Parts.Select(x => x.Id)));
                    var part = new SchematicPart { Uid = Schematic.NewPartUid(), PartId = def.Id, PresetId = preset?.Id, Rotation = RotationOf(op, 0) };
                    part.RefDes = J.Str(op, "ref") is { } wanted ? FreeRef(doc, wanted, null) : NextRef(doc, def.RefPrefix);
                    SetParams(part, op);
                    SetBoard(doc, part, op);
                    part.Sheet = SheetOf(doc, op, null);   // [sayfa-api]
                    part.Position = J.Has(op, "x") || J.Has(op, "y") ? PlaceAt(op, new GridPoint(0, 0)) : FreeSpot(doc, part.Sheet, SchematicEditing.PartBounds(part, def).MinX, part);
                    CheckClear(doc, part, def);
                    doc.Parts.Add(part);
                    return part.RefDes;
                }

                case "set":
                {
                    var part = PartOf(doc, J.ReqStr(op, "ref"));
                    var def = lib.Find(part.PartId) ?? throw ApiException.Missing("part", part.PartId);
                    if (J.Str(op, "new_ref") is { } renamed)
                    {
                        string old = part.RefDes;
                        part.RefDes = FreeRef(doc, renamed, part);
                        if (old != part.RefDes) Annotator.ApplyToLinkedData(doc, new[] { new RefDesChange(part, old, part.RefDes) });
                        foreach (var f in pkg.Firmware.Where(f => string.Equals(f.BoardRefDes, old, StringComparison.OrdinalIgnoreCase))) f.BoardRefDes = part.RefDes;
                    }

                    SetParams(part, op);
                    SetBoard(doc, part, op);
                    if (SheetOf(doc, op, part.Sheet) is var sheet && !Schematic.SameSheet(sheet, part.Sheet)) MoveToSheet(doc, part, def, sheet, op);   // [sayfa-api]
                    else if (J.Has(op, "x") || J.Has(op, "y") || J.Has(op, "rotation"))
                    {
                        // [telli-sema] its wires, labels and flags go with it, so it stays on its nets
                        var to = PlaceAt(op, part.Position);
                        int rotation = RotationOf(op, part.Rotation);
                        if (!WiredEditing.Place(doc, lib, part, to, rotation))
                        {
                            (part.Position, part.Rotation) = (to, rotation);
                            CheckClear(doc, part, def);
                            throw ApiException.BadParam(J.Has(op, "x") || J.Has(op, "y") ? "x" : "rotation", part.RefDes + " would leave a net it is on, or join another, there; place it elsewhere");
                        }
                    }

                    return part.RefDes;
                }

                case "remove":
                {
                    if (J.Has(op, "notes") || J.Has(op, "drawings"))
                        return J.Has(op, "ref") ? throw ApiException.BadParam("ref", "a part or drawings, one edit each") : RemoveDrawn(doc, op);
                    var part = PartOf(doc, J.ReqStr(op, "ref"));
                    WiredEditing.Remove(doc, lib, part);   // [telli-sema] a label a wire also holds stays
                    pkg.Firmware.RemoveAll(f => string.Equals(f.BoardRefDes, part.RefDes, StringComparison.OrdinalIgnoreCase));
                    return part.RefDes;
                }

                case "connect":
                {
                    var a = JointOf(doc, J.ReqStr(op, "a"), "a");
                    var b = JointOf(doc, J.ReqStr(op, "b"), "b");
                    if (a.Text == b.Text) throw ApiException.BadParam("b", "a pin is joined to another pin, not to itself");
                    return Join(doc, new[] { a, b }, NetName(op, "net", false), "b");
                }

                case "net":
                {
                    var names = J.Get(op, "pins") is JsonArray list ? list.Select(x => x?.GetValue<string>() ?? string.Empty).ToList()
                        : J.Str(op, "pin") is { } one ? new List<string> { one } : throw ApiException.BadParam("pins", "the pins to put on the net (\"pins\": [\"R1.B\", …] or \"pin\")");
                    if (names.Count == 0 || names.Count > 500) throw ApiException.BadParam("pins", "1 … 500 pins");
                    var pins = names.Select((x, i) => JointOf(doc, x, "pins[" + i + "]")).ToList();
                    return Join(doc, pins, NetName(op, "name", true), "pins");
                }

                case "disconnect":
                {
                    var pin = JointOf(doc, J.ReqStr(op, "pin"), "pin");
                    return (pin.Part != null ? WiredEditing.Detach(doc, lib, pin.Part, pin.Pin!) : WiredEditing.Detach(doc, lib, pin.Symbol!, pin.Port!)) ?? throw ApiException.BadParam("pin", "another part's pin stands on it; move one of the two parts first");
                }

                case "firmware":
                    return SetFirmware(pkg, op);

                case "harness":
                {
                    // [kart-secimi] a cable between two connectors, pin for pin; the one there is between the same two (or of that name) is changed
                    string a = Connector(doc, op, "a"), b = Connector(doc, op, "b");
                    if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadParam("b", "another connector than a");
                    string? name = J.Str(op, "name")?.Trim();
                    var h = doc.Harnesses.FirstOrDefault(x => !string.IsNullOrEmpty(name) ? string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)
                        : string.Equals(x.A, a, StringComparison.OrdinalIgnoreCase) && string.Equals(x.B, b, StringComparison.OrdinalIgnoreCase));
                    if (h == null)
                    {
                        int n = 1;
                        while (doc.Harnesses.Any(x => string.Equals(x.Name, "W" + n.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase))) n++;
                        doc.Harnesses.Add(h = new BoardHarness { Name = string.IsNullOrEmpty(name) ? "W" + n.ToString(CultureInfo.InvariantCulture) : name! });
                    }

                    (h.A, h.B) = (a, b);
                    h.Reversed = J.Bool(op, "reversed", h.Reversed);
                    if (J.Num(op, "length_mm", 1, 100000) is { } length) h.LengthMm = length;
                    if (J.Int(op, "awg") is { } awg) h.Awg = awg >= 0 && awg <= 40 ? awg : throw ApiException.BadParam("awg", "0 … 40");
                    return h.Name;
                }

                case "remove_harness":
                {
                    string name = J.ReqStr(op, "name").Trim();
                    if (doc.Harnesses.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) == 0)
                        throw ApiException.Missing("harness", name, doc.Harnesses.Select(x => x.Name));
                    return name;
                }

                case "rename_board":
                {
                    string from = KnownBoard(doc, J.ReqStr(op, "name")), to = BoardNameOf(op, "new_name");
                    if (!MultiBoard.Rename(doc, from, to)) throw ApiException.BadParam("new_name", "'" + to + "' is another board's name");
                    return to;
                }

                case "remove_board":
                {
                    string name = KnownBoard(doc, J.ReqStr(op, "name"));
                    if (!MultiBoard.Remove(doc, name)) throw ApiException.BadParam("name", "'" + name + "' is the main board: it stays");
                    return name;
                }

                case "vehicle": return VehicleOp(doc, lib, op);   // [arac-yerlesim] ApiSession.Vehicle.cs
                case "mount": return MountOp(doc, lib, op);
                case "link": return LinkOp(doc, lib, op);   // [arac-kollari] ApiSession.VehicleLinks.cs
                case "environment": return EnvironmentOp(doc, lib, op);   // [arac-alani] ApiSession.Environment.cs
                default:
                    if (DesignOps.Contains(kind)) return DesignOp(pkg, kind, op);   // [sema-api]
                    throw ApiException.UnknownName("op", kind, CircuitFields.Keys, "op", "invalid_param");
            }
        }

        // ------------------------------------------------------------------ boards ([kart-secimi], Design/MultiBoard.cs)

        /// <summary>One of the draft's boards by its name, as it is written there.</summary>
        private static string KnownBoard(Schematic doc, string name)
        {
            var names = MultiBoard.Names(doc);
            if (name.Trim().Length > 0 && MultiBoard.IsMain(doc, name.Trim())) return MultiBoard.MainName(doc);
            return names.FirstOrDefault(n => string.Equals(n, name.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("board", name, names);
        }

        private static string BoardNameOf(JsonObject op, string param)
        {
            string name = J.ReqStr(op, param).Trim();
            return name.Length is > 0 and <= 60 ? name : throw ApiException.BadParam(param, "a name of 1 … 60 characters");
        }

        /// <summary>The board a part is put on: a board there is or a new one; the main one's name, or null, puts it back there.</summary>
        private static void SetBoard(Schematic doc, SchematicPart part, JsonObject op)
        {
            if (!op.ContainsKey("board")) return;
            string? name = op["board"] == null ? null : BoardNameOf(op, "board");
            part.BoardName = MultiBoard.IsMain(doc, name) ? null : MultiBoard.Names(doc).FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) ?? name;
        }

        private string Connector(Schematic doc, JsonObject op, string param)
        {
            var part = PartOf(doc, J.ReqStr(op, param));
            return _host.Library.Find(part.PartId)?.Symbol == SymbolKind.Connector ? part.RefDes : throw ApiException.BadParam(param, "'" + part.RefDes + "' is not a connector");
        }

        // ------------------------------------------------------------------ parts

        private static SchematicPart PartOf(Schematic doc, string refDes) =>
            doc.Parts.FirstOrDefault(x => string.Equals(x.RefDes, refDes.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("part", refDes);

        private static string NextRef(Schematic doc, string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) prefix = "U";
            int last = doc.Parts.Where(x => string.Equals(Annotator.Prefix(x.RefDes), prefix, StringComparison.OrdinalIgnoreCase))
                .Select(x => Annotator.Number(x.RefDes) ?? 0).DefaultIfEmpty(0).Max();
            return prefix + (last + 1).ToString(CultureInfo.InvariantCulture);
        }

        private static string FreeRef(Schematic doc, string wanted, SchematicPart? self)
        {
            string r = wanted.Trim();
            if (r.Length == 0 || r.Length > 32 || r.Any(c => char.IsWhiteSpace(c) || c == '.' || c == '"'))
                throw ApiException.BadParam("ref", "a designator of 1 … 32 characters without spaces or dots (\"R1\", \"U2\")");
            if (doc.Parts.Any(x => x != self && string.Equals(x.RefDes, r, StringComparison.OrdinalIgnoreCase)))
                throw ApiException.BadParam("ref", "'" + r + "' is taken");
            return r;
        }

        private static int RotationOf(JsonObject op, int current)
        {
            if (!(J.Int(op, "rotation") is int deg)) return current;
            if (deg % 90 != 0) throw ApiException.BadParam("rotation", "a multiple of 90 (degrees, counter-clockwise)");
            return ((deg % 360) + 360) % 360;
        }

        private static GridPoint PlaceAt(JsonObject op, GridPoint current) =>
            new GridPoint(Math.Round(J.Num(op, "x", -1e5, 1e5) ?? current.X), Math.Round(J.Num(op, "y", -1e5, 1e5) ?? current.Y));

        /// <summary>A part's pins land on nothing of another's: no pin tip, label or wire, or they would join by chance.</summary>
        private void CheckClear(Schematic doc, SchematicPart part, PartDefinition def)
        {
            var taken = SchematicEditing.PinTips(doc, _host.Library, doc.Parts.Where(x => x != part && Schematic.SameSheet(x.Sheet, part.Sheet)));
            foreach (var pin in def.Pins)
            {
                var tip = Tip(part, pin);
                if (StandsAt(doc, part.Sheet, tip, part, null, taken) is { } what)
                    throw ApiException.BadParam("x", part.RefDes + "." + pin.Name + " would sit on " + what + " at (" + J.N(tip.X) + ", " + J.N(tip.Y) + "); place it elsewhere or leave x and y out");
            }
        }

        /// <summary>[api-fields] The fields each circuit edit reads; any other is refused (a typo was quietly left out).</summary>
        private static readonly Dictionary<string, string[]> CircuitFields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["add_part"] = new[] { "op", "part", "ref", "x", "y", "rotation", "params", "board", "sheet" },
            ["set"] = new[] { "op", "ref", "new_ref", "x", "y", "rotation", "params", "board", "sheet" },
            ["remove"] = new[] { "op", "ref", "notes", "drawings" },
            ["connect"] = new[] { "op", "a", "b", "net" },
            ["net"] = new[] { "op", "pins", "pin", "name" },
            ["disconnect"] = new[] { "op", "pin" },
            ["firmware"] = new[] { "op", "board", "hex", "source", "file_name", "path" },
            ["harness"] = new[] { "op", "a", "b", "name", "reversed", "length_mm", "awg" },
            ["remove_harness"] = new[] { "op", "name" },
            ["rename_board"] = new[] { "op", "name", "new_name" },
            ["remove_board"] = new[] { "op", "name" },
            // [sema-api] ApiSession.Design.cs
            ["title"] = new[] { "op", "title" },
            ["variant"] = new[] { "op", "name", "new_name", "note", "copy_of" },
            ["remove_variant"] = new[] { "op", "name" },
            ["use_variant"] = new[] { "op", "name" },
            ["fit"] = new[] { "op", "variant", "ref", "refs", "fitted", "part", "params", "reset" },
            ["severity"] = new[] { "op", "rule", "severity" },
            ["accept"] = new[] { "op", "rule", "ref", "net", "comment", "remove" },
            ["no_connect"] = new[] { "op", "pin", "pins", "on", "x", "y", "sheet" },
            ["source"] = new[] { "op", "ref", "manufacturer", "mpn", "supplier", "supplier_pn", "unit_price", "minimum_order", "remove" },
            ["bom"] = new[] { "op", "currency", "boards" },
            ["annotate"] = new[] { "op", "order", "reset", "power_symbols" },
            ["net_class"] = new[] { "op", "net", "class" },
            ["note"] = new[] { "op", "index", "text", "x", "y", "size", "boxed", "bold", "sheet" },
            ["draw"] = new[] { "op", "index", "shape", "points", "width", "filled", "dashed", "net_class", "cells", "column_widths", "row_heights", "text_size", "sheet" },
            ["vehicle"] = new[] { "op", "kind", "arena", "length", "width", "wheel_radius", "wheel_width", "axle_x", "axle2_x", "tyre", "arm_length", "prop_diameter", "material", "infill", "mass_g", "breakable", "start" },
            ["mount"] = new[] { "op", "ref", "x", "y", "z", "yaw_deg", "pitch_deg", "range", "mass_g", "break_force", "role", "reverse", "efficiency", "backlash", "reset" },
            ["link"] = new[] { "op", "name", "new_name", "parent", "joint", "x", "y", "z", "axis", "length", "width", "thickness", "material", "mass_g", "lower", "upper", "servo", "servo_zero_deg", "servo_scale", "friction", "break_force", "break_torque", "remove" },
            ["environment"] = Array.Empty<string>(),   // [arac-alani] its fields are the ground's own settings (SetEnvironment)
            // [sayfa-api] ApiSession.Sheets.cs
            ["sheet"] = new[] { "op", "name", "new_name", "sheet", "x", "y", "width", "height" },
            ["sheet_pin"] = new[] { "op", "sheet", "name", "new_name", "shape", "x", "y", "inside", "remove" },
            ["remove_sheet"] = new[] { "op", "name" },
        };

        private void SetParams(SchematicPart part, JsonObject op)
        {
            if (!(J.Get(op, "params") is { } raw)) return;
            if (!(raw is JsonObject ps)) throw ApiException.BadParam("params", "expected {name: value}");
            var def = _host.Library.Find(part.PartId);
            if (def != null)
                ApiException.TypoInParams(ps, part.RefDes + " (" + def.Id + ")", def.Parameters.Select(x => x.Key).ToList());   // [api-fields]
            foreach (var kv in ps)
            {
                if (kv.Value == null) part.Parameters.Remove(kv.Key);   // null takes an override off: the preset's or the part's value again
                else if (kv.Value is JsonValue v && v.TryGetValue(out double d))
                {
                    if (!double.IsFinite(d)) throw ApiException.BadParam("params." + kv.Key, "must be a finite number");
                    part.Parameters[kv.Key] = PartValue(def, kv.Key, d.ToString("R", CultureInfo.InvariantCulture));
                }
                else if (kv.Value is JsonValue b && b.TryGetValue(out bool flag)) part.Parameters[kv.Key] = PartValue(def, kv.Key, flag ? "true" : "false");
                else if (kv.Value is JsonValue s && s.TryGetValue(out string? text)) part.Parameters[kv.Key] = PartValue(def, kv.Key, text ?? string.Empty);
                else throw ApiException.BadParam("params." + kv.Key, "a number, true or false, a text (\"4k7\", \"10u\") or null");
            }
        }

        // ------------------------------------------------------------------ pins and nets

        private static GridPoint Tip(SchematicPart part, PinDefinition pin) => part.Transform(pin.X, pin.Y);

        private (SchematicPart Part, PinDefinition Pin) PinOf(Schematic doc, string text, string param)
        {
            int dot = text.IndexOf('.');
            if (dot <= 0 || dot == text.Length - 1) throw ApiException.BadParam(param, "a pin as \"REF.PIN\" (\"R1.A\", \"U1.D9\"), not '" + text + "'");
            string refDes = text.Substring(0, dot).Trim(), name = text.Substring(dot + 1).Trim();
            var part = PartOf(doc, refDes);
            var def = _host.Library.Find(part.PartId) ?? throw ApiException.Missing("part", part.PartId);
            var pin = def.Pins.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? def.Pins.FirstOrDefault(x => string.Equals(x.Pad, name, StringComparison.OrdinalIgnoreCase))
                ?? PinNamed(def, name)
                ?? throw new ApiException(ApiException.NotFound, "Pin '" + name + "' not found on " + part.RefDes + " (" + def.Id + "); its pins: "
                    + string.Join(", ", def.Pins.Select(x => x.Name)), "unknown_pin", param);
            return (part, pin);
        }

        private static string? NetName(JsonObject op, string key, bool required)
        {
            string? name = required ? J.ReqStr(op, key) : J.Str(op, key);
            if (name == null) return null;
            name = name.Trim();
            if (name.Length == 0 || name.Length > 64 || name.Any(char.IsWhiteSpace)) throw ApiException.BadParam(key, "a net name of 1 … 64 characters without spaces (\"5V\", \"GND\", \"LED_A\")");
            return name;
        }

        /// <summary>The name of the net a pin is on, a ground or power symbol's own name for its pin; null when nothing named it, or only a sheet's pin.</summary>
        private string? NameOn(Schematic doc, Netlist netlist, Joint joint)
        {
            var part = joint.Part;
            var def = part == null ? null : _host.Library.Find(part.PartId);
            if (def?.Symbol == SymbolKind.Ground) return "GND";
            if (def?.Symbol == SymbolKind.PowerRail)
                return doc.ResolveParameters(_host.Library, part!).TryGetValue("net", out var rail) && !string.IsNullOrWhiteSpace(rail) ? rail.Trim() : "VCC";
            return joint.On(netlist) is { IsAutoNamed: false, IsPortNamed: false } net ? net.Name : null;
        }

        private static string Written(string net) => WiredEditing.Written(net);

        /// <summary>
        /// Puts the pins on one net: the nets they are on join it, whether wires, labels or symbols hold them, and a pin not on it yet
        /// gets the net's label at its tip. Two named nets (5V and GND) are never joined by it: that would short them; an API-named
        /// one (N3) joins freely.
        /// </summary>
        private string Join(Schematic doc, IList<Joint> pins, string? name, string param)
        {
            var netlist = doc.BuildNetlist(_host.Library);
            var on = Joined(doc, netlist, pins);
            if (name == null && on[0].On is { } one && on.All(x => ReferenceEquals(x.On, one))) return on[0].Net is { } already ? Written(already) : one.Name;   // on one net already
            string? given = Shorts(on, name, param);
            string target = given != null ? Written(given) : name ?? on.Where(x => x.Net != null).Select(x => Written(x.Net!)).FirstOrDefault() ?? WiredEditing.FreeName(doc);
            var back = WiredEditing.Mark(doc);
            foreach (string by in name == null ? new[] { target, WiredEditing.FreeName(doc) } : new[] { target })
            {
                Label(doc, netlist, on, by);
                if (Together() && WiredEditing.Nets(doc, _host.Library, names: false).SequenceEqual(Merged(netlist, on, name == null ? null : by), StringComparer.Ordinal))
                {
                    // [sema-api] a pin joined to something is not left open any more: its flag goes
                    foreach (var x in on) doc.NoConnects.RemoveAll(f => Schematic.SameSheet(f.Sheet, x.Pin.Sheet) && f.Position.Equals(x.Pin.At));
                    return by;
                }

                back();
            }

            throw ApiException.BadParam(param, "joining them by the name '" + target + "' would join something else too, or not all of them; use another net name");

            // [sayfa-api] a sheet's pin that leads nowhere yet is seen in no net of pins: it is asked itself
            bool Together()
            {
                if (pins.All(p => p.Port == null)) return true;
                var now = doc.BuildNetlist(_host.Library);
                return pins.Where(p => p.Port != null || p.On(now) != null).Select(p => p.On(now)).Distinct().Count() == 1;
            }
        }

        /// <summary>Pins with the net each is on and the name something gave it.</summary>
        private List<(Joint Pin, Net? On, string? Net)> Joined(Schematic doc, Netlist netlist, IEnumerable<Joint> pins) => pins.Select(x => (x, x.On(netlist), NameOn(doc, netlist, x))).ToList();

        /// <summary>The one name among the nets of some pins (and the name asked for), null when nothing named them; two are refused: joined, they would be a short.</summary>
        private static string? Shorts(List<(Joint Pin, Net? On, string? Net)> on, string? name, string param)
        {
            var named = on.Where(x => x.Net != null && !AutoNet.IsMatch(Written(x.Net))).Select(x => (Net: x.Net!, Pin: x.Pin.Text)).ToList();
            if (name != null && !AutoNet.IsMatch(name) && !named.Any(x => string.Equals(Written(x.Net), name, StringComparison.OrdinalIgnoreCase))) named.Insert(0, (name, "the net asked for"));
            var distinct = named.GroupBy(x => x.Net, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            if (distinct.Count > 1)
                throw new ApiException(ApiException.InvalidParams, "Joining them would short " + string.Join(" and ", distinct.Select(x => x.Net + " (" + x.Pin + ")"))
                    + "; disconnect one first", "net_conflict", param);
            return distinct.Count > 0 ? distinct[0].Net : null;
        }

        /// <summary>What the pins' nets (and the net named <paramref name="by"/>) are as one, every other as it was: as <see cref="WiredEditing.Nets"/> writes them.</summary>
        private static List<string> Merged(Netlist netlist, List<(Joint Pin, Net? On, string? Net)> on, string? by)
        {
            bool In(Net n) => on.Any(x => ReferenceEquals(x.On, n) || x.Net == n.Name) || by != null && string.Equals(n.Name, by, StringComparison.OrdinalIgnoreCase);
            return netlist.Nets.Where(n => !In(n)).Select(n => n.Connections).Append(netlist.Nets.Where(In).SelectMany(n => n.Connections).ToList()).Where(c => c.Count > 0)
                .Select(c => string.Join(" ", c.Select(x => x.ToString()).OrderBy(p => p, StringComparer.Ordinal))).OrderBy(g => g, StringComparer.Ordinal).ToList();
        }

        /// <summary>The label <paramref name="target"/> on each pin whose net does not carry it yet; an API-named net takes the name whole.</summary>
        private static void Label(Schematic doc, Netlist netlist, List<(Joint Pin, Net? On, string? Net)> on, string target)
        {
            var carries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { target };
            var auto = new HashSet<string>(on.Where(x => x.Net != null && AutoNet.IsMatch(x.Net)).Select(x => x.Net!), StringComparer.OrdinalIgnoreCase);
            if (auto.Count > 0 && !AutoNet.IsMatch(target) || auto.Contains(target))
                for (int i = 0; i < doc.Labels.Count && i < netlist.LabelNets.Count; i++)
                    if (!doc.Labels[i].IsDirective && auto.Contains(doc.Labels[i].Name.Trim()) && netlist.LabelNets[i] is { } net && auto.Contains(net))
                    {
                        doc.Labels[i].Name = target;
                        carries.Add(net);
                    }

            foreach (var (pin, _, net) in on)
            {
                if (net != null && carries.Contains(net)) continue;
                // a pin on a sub-sheet joins the others by a global label: a local one joins only its own sheet
                doc.Labels.Add(new NetLabel { Name = target, Position = pin.At, Sheet = pin.Sheet, Global = pin.Sheet != null });
            }
        }

        // ------------------------------------------------------------------ firmware

        private JsonNode? SetFirmware(ProjectPackage pkg, JsonObject op)
        {
            var part = PartOf(pkg.Schematic, J.ReqStr(op, "board"));
            var def = _host.Library.Find(part.PartId);
            if (def?.Symbol != SymbolKind.Board) throw ApiException.BadParam("board", part.RefDes + " is not a board that runs code");
            bool hal = SimRunner.IsHalModelPart(def.Id);
            string? hex = J.Str(op, "hex"), source = J.Str(op, "source"), file = J.Str(op, "file_name");
            if (J.Str(op, "path") is { } path)
            {
                path = SafePath(path, ".hex", ".ihex", ".ino");
                if (!File.Exists(path)) throw ApiException.Missing("file", path);
                if (path.EndsWith(".ino", StringComparison.OrdinalIgnoreCase)) source = File.ReadAllText(path);
                else hex = File.ReadAllText(path);
                file ??= Path.GetFileName(path);
            }

            pkg.Firmware.RemoveAll(f => string.Equals(f.BoardRefDes, part.RefDes, StringComparison.OrdinalIgnoreCase));
            if (hex == null && source == null) return null;   // no code given: the board's code taken off
            if (!hal && hex == null)
                throw ApiException.BadParam("hex", part.RefDes + " (" + def.Id + ") runs a built .hex: build the sketch (the app, or arduino-cli) and give hex or a .hex path");
            if (hex != null && !hex.TrimStart().StartsWith(":", StringComparison.Ordinal)) throw ApiException.BadParam("hex", "Intel HEX text (lines starting with ':')");
            pkg.Firmware.Add(new FirmwareSource
            {
                BoardRefDes = part.RefDes,
                BoardUid = part.Uid,
                Target = def.Id == "arduino-nano" ? "arduino:avr:nano" : hal ? (SimRunner.IsEsp32Part(def.Id) ? "esp32:esp32:esp32" : def.Id) : "arduino:avr:uno",
                FileName = file ?? (hex != null ? "sketch.hex" : "sketch.ino"),
                Source = source ?? string.Empty,
                Hex = hal ? null : hex,
            });
            return part.RefDes;
        }

        // ------------------------------------------------------------------ the draft as JSON

        private static readonly string[] ToleranceModes = { "nominal", "realistic", "monte_carlo" };
        private static readonly string[] MonteCarloMetrics = { "final", "mean", "max", "min", "peak_to_peak", "rms" };   // MonteCarloMetric's order

        /// <summary>The number of <paramref name="name"/> among <paramref name="of"/>, or refused with the list.</summary>
        private static int Named(JsonObject p, string name, string[] of, int fallback)
        {
            if (J.Str(p, name) is not { } said) return fallback;
            int at = Array.FindIndex(of, x => string.Equals(x, said, StringComparison.OrdinalIgnoreCase));
            return at >= 0 ? at : throw ApiException.BadParam(name, "one of " + string.Join(", ", of));
        }

        private JsonNode CircuitTolerances(JsonObject p)
        {
            var sch = Draft.Schematic;
            var now = sch.Tolerances ?? new ToleranceSettings();
            var set = new ToleranceSettings
            {
                Mode = (ToleranceMode)Named(p, "mode", ToleranceModes, (int)now.Mode),
                Seed = J.Int(p, "seed", now.Seed),
                Runs = J.Int(p, "runs", 2, 2000) ?? now.Runs
            };
            double ambient = J.Celsius(p, "ambient", 25);
            sch.Tolerances = set.Mode == ToleranceMode.Nominal && set.Seed == 1 && set.Runs == 50 ? null : set;
            var values = new JsonArray();
            var active = Variants.Active(sch, _host.Library);
            foreach (var part in active.Parts)
                foreach (var d in ToleranceModel.Preview(active, _host.Library, part, set, 0, ambient))
                    values.Add(new JsonObject
                    {
                        ["ref"] = part.RefDes, ["key"] = d.Key, ["unit"] = d.Unit,
                        ["nominal"] = J.N(d.Nominal), ["actual"] = J.N(d.Actual), ["percent"] = J.N(d.DeviationPercent)
                    });
            return new JsonObject { ["mode"] = ToleranceModes[(int)set.Mode], ["seed"] = set.Seed, ["runs"] = set.Runs, ["values"] = values };
        }

        private JsonNode CircuitMonteCarlo(JsonObject p)
        {
            var design = CopyOf(Draft).Schematic;
            var circuit = Variants.Active(design, _host.Library);
            string net = J.ReqStr(p, "net");
            var nets = CircuitCompiler.Compile(circuit, _host.Library).NodeByNet.Keys;
            net = nets.FirstOrDefault(n => string.Equals(n, net, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("net", net, nets);
            int metric = Named(p, "metric", MonteCarloMetrics, 0);
            double duration = J.Num(p, "duration", 1e-6, 3600) ?? 0.01, from = J.Num(p, "from", 0, 3600) ?? 0;
            if (from >= duration) throw ApiException.BadParam("from", "before the run's end (duration)");
            var r = MonteCarlo.Run(circuit, _host.Library, new MonteCarloOptions
            {
                Net = net, Metric = (MonteCarloMetric)metric, Duration = duration, MeasureFrom = from,
                Runs = J.Int(p, "runs", 2, 2000) ?? design.Tolerances?.Runs ?? 50, Seed = J.Int(p, "seed", design.Tolerances?.Seed ?? 1),
                MaxStep = J.Num(p, "max_step", 1e-9, 1) ?? 1e-4, AmbientC = J.Celsius(p, "ambient", 25)
            });
            return new JsonObject
            {
                ["net"] = net, ["metric"] = MonteCarloMetrics[metric], ["nominal"] = J.N(r.Nominal), ["mean"] = J.N(r.Mean), ["sigma"] = J.N(r.StdDev),
                ["min"] = J.N(r.Min), ["max"] = J.N(r.Max), ["min_run"] = r.MinRun, ["max_run"] = r.MaxRun, ["values"] = J.Arr(r.Values),
                ["histogram"] = new JsonObject { ["start"] = J.N(r.BinStart), ["width"] = J.N(r.BinWidth), ["counts"] = new JsonArray(r.Histogram.Select(n => (JsonNode)n).ToArray()) },
                ["failed"] = new JsonArray(Enumerable.Range(1, r.Values.Count).Where(i => double.IsNaN(r.Values[i - 1])).Select(i => (JsonNode)i).ToArray())
            };
        }

        /// <summary>[gurultu-analizi] The draft compiled and at its operating point, the output and reference nodes, the source, the frequencies.</summary>
        private (Analog.AnalogSimulator Sim, int Output, int Reference, string? Source, List<double> Frequencies) SmallSignalDraft(JsonObject p, bool needSource)
        {
            double ambient = J.Celsius(p, "ambient", 25);
            var compiled = CircuitCompiler.Compile(Chosen, _host.Library, new CompileOptions { AmbientC = ambient });
            string output = J.ReqStr(p, "output"), reference = J.Str(p, "reference") ?? "GND";
            if (!compiled.NodeByNet.TryGetValue(output, out int outNode)) throw ApiException.Missing("output", output, compiled.NodeByNet.Keys);
            int refNode = 0;
            if (!string.Equals(reference, "GND", StringComparison.OrdinalIgnoreCase) && !compiled.NodeByNet.TryGetValue(reference, out refNode))
                throw ApiException.Missing("reference", reference, compiled.NodeByNet.Keys);
            var sources = compiled.Circuit.Devices.OfType<Analog.Devices.VoltageSource>().Select(d => d.Id).ToList();
            string? source = J.Str(p, "source");
            if (source == null && needSource) throw ApiException.BadParam("source", "a voltage source of the circuit: " + string.Join(", ", sources));
            if (source != null)
                source = sources.FirstOrDefault(x => string.Equals(x, source, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("source", source, sources);
            double from = J.Num(p, "from", 1), to = J.Num(p, "to", 1e6);
            if (!(from > 0) || !(to > from)) throw ApiException.BadParam("to", "0 < from < to");
            int perDecade = J.Int(p, "per_decade") ?? 20;
            if (perDecade < 1 || perDecade > 1000) throw ApiException.BadParam("per_decade", "must be within 1 … 1000");
            var f = Analog.AnalogSimulator.Decades(from, to, perDecade).ToList();
            if (f.Count > 20001) throw ApiException.BadParam("per_decade", "at most 20001 frequencies");
            var sim = new Analog.AnalogSimulator(compiled.Circuit, new Analog.AnalogOptions { AmbientTempC = ambient });
            sim.Initialize(Analog.InitialState.OperatingPoint);
            return (sim, outNode, refNode, source, f);
        }

        private JsonObject DraftJson(ProjectPackage pkg)
        {
            var lib = _host.Library;
            var doc = pkg.Schematic;
            var netlist = doc.BuildNetlist(lib);
            var checkedNow = ErcPolicy.Apply(doc, ElectricalRulesChecker.Check(doc, lib));   // [sema-api] with the severities and the accepted markers of its owner
            var parts = new JsonArray();
            foreach (var part in doc.Parts)
            {
                var def = lib.Find(part.PartId);
                var pins = new JsonObject();
                foreach (var pin in def?.Pins ?? Enumerable.Empty<PinDefinition>())
                {
                    var n = netlist.NetOf(part.RefDes, pin.Name);
                    pins[pin.Name] = n != null && (n.Connections.Count > 1 || n.IsGround || !n.IsAutoNamed) ? n.Name : null;
                }

                var row = new JsonObject { ["ref"] = part.RefDes, ["part"] = part.PartId };
                if (part.PresetId != null) row["preset"] = part.PresetId;
                row["board"] = MultiBoard.BoardOf(doc, part);
                var prm = new JsonObject();
                foreach (var kv in part.Parameters.OrderBy(x => x.Key, StringComparer.Ordinal)) prm[kv.Key] = kv.Value;
                row["params"] = prm;
                row["x"] = J.N(part.Position.X);   // [sayfa-api] where it stands: add_part and set take it
                row["y"] = J.N(part.Position.Y);
                row["rotation"] = part.Rotation;
                if (part.Sheet != null) row["sheet"] = SheetName(doc, part.Sheet);
                row["pins"] = pins;
                parts.Add(row);
            }

            var nets = new JsonArray();
            var unconnected = new List<string>();
            foreach (var n in netlist.Nets.OrderBy(x => x.Name, Annotator.NaturalComparer))
            {
                bool joins = n.Connections.Count > 1 || n.IsGround || !n.IsAutoNamed;
                if (!joins)
                {
                    unconnected.AddRange(n.Connections.Select(c => c.ToString()));
                    continue;
                }

                nets.Add(new JsonObject { ["name"] = n.Name, ["ground"] = n.IsGround, ["pins"] = J.Strs(n.Connections.Select(c => c.ToString())) });
            }

            var erc = new JsonArray();
            foreach (var v in checkedNow.Shown) erc.Add(Marker(doc, v, "code"));

            var firmware = new JsonArray(pkg.Firmware.Select(f => (JsonNode)new JsonObject
            {
                ["board"] = f.BoardRefDes, ["file"] = f.FileName, ["target"] = f.Target, ["hex"] = f.Hex != null, ["source"] = f.Source.Length > 0,
            }).ToArray());

            return new JsonObject
            {
                ["title"] = doc.Title,
                ["variant"] = Variants.Find(doc, doc.ActiveVariant)?.Name,
                ["parts"] = parts,
                ["sheets"] = SheetsJson(doc, netlist),
                ["nets"] = nets,
                ["unconnected"] = J.Strs(unconnected),
                ["warnings"] = J.Strs(netlist.WarningsTold.Select(w => w.English)),
                ["erc"] = erc,
                ["firmware"] = firmware,
                ["boards"] = new JsonArray(MultiBoard.Names(doc).Select(n => (JsonNode)new JsonObject
                {
                    ["name"] = n, ["main"] = MultiBoard.IsMain(doc, n), ["parts"] = doc.Parts.Count(x => MultiBoard.IsOn(doc, x, n)), ["laid_out"] = MultiBoard.Existing(doc, n) != null
                }).ToArray()),
                ["harnesses"] = new JsonArray(doc.Harnesses.Select(h => (JsonNode)new JsonObject
                {
                    ["name"] = h.Name, ["a"] = h.A, ["b"] = h.B, ["reversed"] = h.Reversed, ["length_mm"] = J.N(h.LengthMm), ["awg"] = h.Awg
                }).ToArray()),
            };
        }
    }
}
