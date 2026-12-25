using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sema-api] What a circuit's draft holds beside its parts and nets: its alternatives, the electrical rules' severities and accepted
    /// markers, the parts list with its sources, the numbering, net classes, notes and drawings on the sheet.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddDesignMethods()
        {
            Add("circuit.erc", "{variant?: string|null} → {variant, errors, warnings, infos, violations[{severity: error|warning|info, rule, message, ref, net, sheet, x, y}], accepted[{severity, rule, message, ref, net, comment}], ignored{rule: count}, checks[{rule, about, default, severity}]} — the electrical-rule check with the draft's own severities and accepted markers; variant: an alternative as it is built (left out: the design as drawn)", Erc);
            Add("circuit.bom", "{variant?: string|null, boards?: integer, format: json|csv|jlcpcb|digikey|mouser = json, path?} → {variant, boards, currency, total, per_board, unpriced, lines[{refs[], quantity, value, name, part, footprint, manufacturer, mpn, supplier, supplier_pn, unit_price, minimum_order, order, cost}]}, or {text | path, lines, left_out[]} of a file's format — the parts to buy; variant: left out the chosen alternative, null the design as drawn", Bom);
            Add("circuit.variants", "→ {active, variants[{name, note, parts[{ref, fitted, part, params}]}]} — the design's alternatives and what each changes; active: null for the design as drawn", p => VariantsJson(Draft.Schematic));
            Add("circuit.compare_variants", "{seconds=1, net?, ambient=25, firmware=false} → {seconds, results[{name, parts, supply_w, peak_supply_w, charge_mah, hottest, hottest_c, net_v, failures[], notes[], serial{board: text}, error}]} — every alternative and the design as drawn (name null) run alike", CompareVariants);
            Add("circuit.drawings", "→ {title, notes[{index, text, x, y, size, boxed, bold, sheet}], drawings[{index, shape, points, width, filled, dashed, net_class, cells, column_widths, row_heights, text_size, sheet}], no_connects[{pin, x, y}], net_classes{net: class}} — what the sheet says beside its circuit", p => DrawingsJson(Draft.Schematic));
        }

        /// <summary>One edit of these (<see cref="DesignOps"/>).</summary>
        private JsonNode? DesignOp(ProjectPackage pkg, string kind, JsonObject op)
        {
            var doc = pkg.Schematic;
            return kind switch
            {
                "title" => doc.Title = Words(op, "title", 200) is { Length: > 0 } title ? title : throw ApiException.BadParam("title", "1 … 200 characters"),
                "variant" => SetVariant(doc, op),
                "remove_variant" => RemoveVariant(doc, op),
                "use_variant" => doc.ActiveVariant = J.Has(op, "name") ? VariantNamed(doc, J.ReqStr(op, "name"), "name").Name : null,
                "fit" => Fit(doc, op),
                "severity" => SetSeverity(doc, op),
                "accept" => Accept(doc, op),
                "no_connect" => NoConnect(doc, op),
                "source" => Source(doc, op),
                "bom" => BomSettings(doc, op),
                "annotate" => Annotate(pkg, op),
                "net_class" => SetNetClass(doc, op),
                "note" => Note(doc, op),
                "draw" => Draw(doc, op),
                _ => throw ApiException.BadParam("op", kind)
            };
        }

        private static readonly HashSet<string> DesignOps = new HashSet<string>(StringComparer.Ordinal)
        {
            "title", "variant", "remove_variant", "use_variant", "fit", "severity", "accept", "no_connect", "source", "bom", "annotate", "net_class", "note", "draw"
        };

        /// <summary>A text of the draft, trimmed; null takes it off.</summary>
        private static string Words(JsonObject op, string key, int most)
        {
            if (J.Get(op, key) is JsonArray or JsonObject) throw ApiException.BadParam(key, "a text");
            string text = (J.Str(op, key) ?? string.Empty).Trim();
            if (text.Length > most) throw ApiException.BadParam(key, "at most " + most.ToString(CultureInfo.InvariantCulture) + " characters");
            return text;
        }

        // ------------------------------------------------------------------ alternatives

        private static DesignVariant VariantNamed(Schematic doc, string name, string param) =>
            Variants.Find(doc, name.Trim()) ?? throw (doc.Variants.Count == 0 ? ApiException.BadParam(param, "the design has no alternative yet (the op variant makes one)")
                : ApiException.UnknownName("variant", name, doc.Variants.Select(v => v.Name), param, "unknown_variant"));

        /// <summary>The draft's circuit as the alternative asked for has it (null: as drawn); none asked for: as the chosen one, or as drawn.</summary>
        private Schematic AsVariant(JsonObject? p, bool chosen, out string? name)
        {
            var doc = Draft.Schematic;
            var v = J.Str(p, "variant") is { } asked ? VariantNamed(doc, asked, "variant") : chosen && p?.ContainsKey("variant") != true ? Variants.Find(doc, doc.ActiveVariant) : null;
            name = v?.Name;
            return Variants.Resolve(doc, v, _host.Library);
        }

        private static string SetVariant(Schematic doc, JsonObject op)
        {
            string Name(string key) => Words(op, key, 64) is { Length: > 0 } n ? n : throw ApiException.BadParam(key, "a name of 1 … 64 characters");
            string name = Name("name");
            var v = Variants.Find(doc, name);
            if (v == null)
            {
                if (J.Has(op, "new_name")) VariantNamed(doc, name, "name");   // refused: there is none of that name
                v = new DesignVariant { Name = name };
                if (J.Str(op, "copy_of") is { } source)
                {
                    var from = VariantNamed(doc, source, "copy_of");
                    v.Note = from.Note;
                    foreach (var kv in from.Parts)
                        v.Parts[kv.Key] = new PartOverride
                        {
                            NotFitted = kv.Value.NotFitted, PartId = kv.Value.PartId, PresetId = kv.Value.PresetId,
                            Parameters = new Dictionary<string, string>(kv.Value.Parameters, StringComparer.OrdinalIgnoreCase)
                        };
                }

                doc.Variants.Add(v);
            }
            else
            {
                if (J.Has(op, "copy_of")) throw ApiException.BadParam("copy_of", "'" + v.Name + "' is there already; copy_of makes a new one");
                if (J.Has(op, "new_name"))
                {
                    string now = Name("new_name");
                    if (Variants.Find(doc, now) is { } other && other != v) throw ApiException.BadParam("new_name", "'" + other.Name + "' is taken");
                    bool active = Variants.Find(doc, doc.ActiveVariant) == v;
                    v.Name = now;
                    if (active) doc.ActiveVariant = now;
                }
            }

            if (op.ContainsKey("note")) v.Note = Words(op, "note", 1000) is { Length: > 0 } note ? note : null;
            return v.Name;
        }

        private static string RemoveVariant(Schematic doc, JsonObject op)
        {
            var v = VariantNamed(doc, J.ReqStr(op, "name"), "name");
            if (Variants.Find(doc, doc.ActiveVariant) == v) doc.ActiveVariant = null;
            doc.Variants.Remove(v);
            return v.Name;
        }

        /// <summary>What an alternative changes about some parts: left off, another part or ready part in its place, other values.</summary>
        private JsonNode Fit(Schematic doc, JsonObject op)
        {
            var v = J.Str(op, "variant") is { } name ? VariantNamed(doc, name, "variant")
                : Variants.Find(doc, doc.ActiveVariant) ?? throw ApiException.BadParam("variant", doc.Variants.Count == 0 ? "the design has no alternative yet (the op variant makes one)"
                    : "the alternative to change (none is chosen): " + string.Join(", ", doc.Variants.Select(x => x.Name)));
            var refs = J.StrList(op, "refs");
            if (J.Str(op, "ref") is { } one) refs.Insert(0, one);
            if (refs.Count == 0) throw ApiException.BadParam("ref", "the part to change in it (\"ref\", or \"refs\" for several)");
            doc.EnsurePartUids();
            foreach (string r in refs)
            {
                var part = PartOf(doc, r);
                var def = _host.Library.Find(part.PartId) ?? throw ApiException.Missing("part", part.PartId);
                if (def.Symbol is SymbolKind.Ground or SymbolKind.PowerRail) throw ApiException.BadParam("ref", part.RefDes + " is a net's symbol, not a part to fit");
                if (J.Bool(op, "reset", false)) v.Parts.Remove(part.Uid);
                var o = v.Edit(part);
                if (J.Has(op, "fitted")) o.NotFitted = !J.Bool(op, "fitted", true);
                if (op.ContainsKey("part")) Swap(part, def, o, J.Str(op, "part"));
                SetParams(new SchematicPart { RefDes = part.RefDes, PartId = o.PartId ?? part.PartId, Parameters = o.Parameters }, op);
            }

            v.Tidy(doc);
            return VariantJson(doc, v);
        }

        /// <summary>Another part in a part's place: its pins stand where the drawn one's do, under the same names.</summary>
        private void Swap(SchematicPart part, PartDefinition drawn, PartOverride o, string? id)
        {
            (o.PartId, o.PresetId) = (null, null);
            if (id == null) return;
            var lib = _host.Library;
            var preset = lib.FindPreset(id);
            var def = lib.Find(preset?.PartId ?? id) ?? throw ApiException.UnknownPart(id, lib.Presets.Select(x => x.Id).Concat(lib.Parts.Select(x => x.Id)));
            bool Fits(PartDefinition d) => d.Pins.Count == drawn.Pins.Count && drawn.Pins.All(a => d.Pins.Any(b => b.Name == a.Name && b.X == a.X && b.Y == a.Y));
            if (!Fits(def))
                throw new ApiException(ApiException.InvalidParams, "'part': " + id + " has not " + part.RefDes + "'s pins (" + string.Join(", ", drawn.Pins.Select(x => x.Name)) + ") in their places; with them: "
                    + string.Join(", ", lib.Parts.Where(d => d.Symbol == drawn.Symbol && Fits(d)).Take(12).Select(d => d.Id)) + " and their ready parts", "pins_differ", "part") { Received = id };
            if (def.Id == part.PartId && preset?.Id == part.PresetId) return;   // the drawn part itself
            if (preset == null || def.Id != part.PartId) o.PartId = def.Id;
            o.PresetId = preset?.Id;
        }

        private static JsonObject VariantsJson(Schematic doc) => new JsonObject
        {
            ["active"] = Variants.Find(doc, doc.ActiveVariant)?.Name,
            ["variants"] = new JsonArray(doc.Variants.Select(v => (JsonNode)VariantJson(doc, v)).ToArray())
        };

        private static JsonObject VariantJson(Schematic doc, DesignVariant v)
        {
            var parts = new JsonArray();
            foreach (var part in doc.Parts.OrderBy(x => x.RefDes, Annotator.NaturalComparer))
            {
                if (v.For(part) is not { } o) continue;
                var row = new JsonObject { ["ref"] = part.RefDes, ["fitted"] = !o.NotFitted };
                if ((o.PresetId ?? o.PartId) is { } other) row["part"] = other;
                if (o.Parameters.Count > 0) row["params"] = new JsonObject(o.Parameters.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new KeyValuePair<string, JsonNode?>(x.Key, x.Value)));
                parts.Add(row);
            }

            return new JsonObject { ["name"] = v.Name, ["note"] = v.Note, ["parts"] = parts };
        }

        private JsonNode CompareVariants(JsonObject? p)
        {
            var pkg = CopyOf(Draft);
            var doc = pkg.Schematic;
            double seconds = J.Num(p, "seconds", 1e-3, 600) ?? 1;
            string? net = J.Str(p, "net");
            if (net != null)
            {
                var known = new[] { (DesignVariant?)null }.Concat(doc.Variants).SelectMany(v => Variants.Resolve(doc, v, _host.Library).BuildNetlist(_host.Library).Nets.Select(n => n.Name)).ToList();
                net = known.FirstOrDefault(n => string.Equals(n, net, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("net", net, known);
            }

            RunnerOptions? code = null;
            if (J.Bool(p, "firmware", false))
            {
                code = new RunnerOptions { Library = _host.Library, Esp32Builder = _host.Esp32Builder, Rp2040Builder = _host.Rp2040Builder, AvrBuilder = _host.AvrBuilder, Workspace = _host.Workspace };
                code.FirmwareSearchPath.AddRange(_host.FirmwareSearchPath);
            }

            double ambient = J.Celsius(p, "ambient", 25);
            List<VariantResult> results;
            try
            {
                results = Cancellable(token => VariantComparison.Run(doc, _host.Library, seconds, net, ambient, token, code, pkg));
            }
            catch (OperationCanceledException)
            {
                return new JsonObject { ["cancelled"] = true };
            }

            var rows = new JsonArray();
            foreach (var r in results)
                rows.Add(new JsonObject
                {
                    ["name"] = r.Name.Length == 0 ? null : r.Name, ["parts"] = r.Parts, ["supply_w"] = J.N(r.SupplyW), ["peak_supply_w"] = J.N(r.PeakSupplyW), ["charge_mah"] = J.N(r.ChargeMah),
                    ["hottest"] = r.Hottest, ["hottest_c"] = J.N(r.HottestC), ["net_v"] = J.N(r.NetV), ["failures"] = J.Strs(r.Failures.Select(x => x.English)), ["notes"] = J.Strs(r.Notes.Select(x => x.English)),
                    ["serial"] = new JsonObject(r.Serial.Select(x => new KeyValuePair<string, JsonNode?>(x.Key, x.Value))), ["error"] = r.Error?.English
                });
            return new JsonObject { ["seconds"] = J.N(seconds), ["results"] = rows };
        }

        // ------------------------------------------------------------------ the electrical rules

        private static string Level(ErcSeverity s) => s switch { ErcSeverity.Error => "error", ErcSeverity.Warning => "warning", _ => "info" };

        /// <summary>A marker as the API tells it, in English.</summary>
        private static JsonObject Marker(Schematic doc, ErcViolation v, string rule)
        {
            var row = new JsonObject { ["severity"] = Level(v.Severity), [rule] = v.Code, ["message"] = CatalogueEnglish.Say(v.Message) };
            if (v.RefDes != null) row["ref"] = v.RefDes;
            if (v.Net != null) row["net"] = v.Net;
            if (v.Sheet != null) row["sheet"] = SheetName(doc, v.Sheet);
            return row;
        }

        /// <summary>A sheet as the API names it: by its name, or by its identity when two sheets share the name.</summary>
        private static string SheetName(Schematic doc, string uid) => doc.Sheets.FirstOrDefault(s => s.Uid == uid)?.Name is { } name && doc.Sheets.Count(s => s.Name == name) == 1 ? name : uid;

        /// <summary>The sheet an edit names (null: the root sheet); what it says nothing of stays where it is.</summary>
        private static string? SheetOf(Schematic doc, JsonObject op, string? now)
        {
            if (!op.ContainsKey("sheet")) return now;
            if (!(J.Str(op, "sheet") is { } asked)) return null;
            return doc.Sheets.FirstOrDefault(s => SheetName(doc, s.Uid) == asked)?.Uid ?? doc.Sheets.FirstOrDefault(s => s.Uid == asked)?.Uid
                ?? throw (doc.Sheets.Count == 0 ? ApiException.BadParam("sheet", "the design has one sheet, the root (null)") : ApiException.UnknownName("sheet", asked, doc.Sheets.Select(s => SheetName(doc, s.Uid)), "sheet", "unknown_sheet"));
        }

        private JsonNode Erc(JsonObject? p)
        {
            var doc = AsVariant(p, false, out string? name);
            var now = ErcPolicy.Apply(doc, ElectricalRulesChecker.Check(doc, _host.Library));
            return new JsonObject
            {
                ["variant"] = name, ["errors"] = now.Errors, ["warnings"] = now.Warnings, ["infos"] = now.Infos,
                ["violations"] = new JsonArray(now.Shown.Select(v =>
                {
                    var row = Marker(doc, v, "rule");
                    (row["x"], row["y"]) = (J.N(v.Location.X), J.N(v.Location.Y));
                    return (JsonNode)row;
                }).ToArray()),
                ["accepted"] = new JsonArray(now.Excluded.Select(x =>
                {
                    var row = Marker(doc, x.Violation, "rule");
                    row["comment"] = x.Exclusion.Comment;
                    return (JsonNode)row;
                }).ToArray()),
                ["ignored"] = new JsonObject(now.Ignored.Select(x => new KeyValuePair<string, JsonNode?>(x.Key, x.Value))),
                ["checks"] = new JsonArray(ErcRuleCatalog.Rules.Select(r => (JsonNode)new JsonObject
                {
                    ["rule"] = r.Code, ["about"] = CatalogueEnglish.Say(r.Description), ["default"] = r.Default is { } level ? Level(level) : "by_case",
                    ["severity"] = ErcPolicy.SeverityOf(doc, r.Code).ToString().ToLowerInvariant()
                }).ToArray())
            };
        }

        private static string ErcRule(JsonObject op)
        {
            string rule = J.ReqStr(op, "rule").Trim();
            return ErcRuleCatalog.Rules.FirstOrDefault(r => string.Equals(r.Code, rule, StringComparison.OrdinalIgnoreCase))?.Code
                ?? throw ApiException.UnknownName("rule", rule, ErcRuleCatalog.Rules.Select(r => r.Code), "rule", "invalid_param");
        }

        private static string SetSeverity(Schematic doc, JsonObject op)
        {
            string rule = ErcRule(op), level = J.ReqStr(op, "severity").Trim();
            var levels = Enum.GetNames(typeof(ErcRuleSeverity)).Select(n => n.ToLowerInvariant()).ToList();
            int i = levels.FindIndex(n => string.Equals(n, level, StringComparison.OrdinalIgnoreCase));
            if (i < 0) throw ApiException.UnknownName("severity", level, levels, "severity", "invalid_param");
            ErcPolicy.SetSeverity(doc, rule, (ErcRuleSeverity)i);
            return rule + ": " + levels[i];
        }

        /// <summary>The check's markers of a rule, on a part or a net when one is named, accepted or taken back.</summary>
        private JsonNode Accept(Schematic doc, JsonObject op)
        {
            string rule = ErcRule(op);
            string? r = J.Str(op, "ref"), net = J.Str(op, "net");
            bool About(string code, string? of, string? on) => code == rule && (r == null || string.Equals(of, r.Trim(), StringComparison.OrdinalIgnoreCase)) && (net == null || string.Equals(on, net.Trim(), StringComparison.OrdinalIgnoreCase));
            if (J.Bool(op, "remove", false))
            {
                ErcPolicy.Follow(doc);
                int gone = doc.ErcExclusions.RemoveAll(e => About(e.Code, e.RefDes, e.Net));
                return gone > 0 ? gone : throw ApiException.BadParam("rule", "no marker of it is accepted there (circuit.erc lists them)");
            }

            var hits = ElectricalRulesChecker.Check(doc, _host.Library).Where(v => About(v.Code, v.RefDes, v.Net)).ToList();
            if (hits.Count == 0) throw ApiException.BadParam("rule", "the check gives no such marker there (circuit.erc lists them)");
            foreach (var v in hits) ErcPolicy.Exclude(doc, v, Words(op, "comment", 1000));
            return hits.Count;
        }

        /// <summary>The flag that says a pin is left open on purpose, set on pins or taken off.</summary>
        private JsonNode NoConnect(Schematic doc, JsonObject op)
        {
            var names = J.StrList(op, "pins");
            if (J.Str(op, "pin") is { } one) names.Insert(0, one);
            bool on = J.Bool(op, "on", true);
            if (names.Count == 0 && !on && J.Num(op, "x") is { } x && J.Num(op, "y") is { } y)
            {
                string? sheet = SheetOf(doc, op, null);   // a flag no pin is under any more
                int off = doc.NoConnects.RemoveAll(f => Schematic.SameSheet(f.Sheet, sheet) && f.Position.Equals(new GridPoint(x, y)));
                return off > 0 ? off : throw ApiException.BadParam("x", "there is no flag there (circuit.drawings lists them)");
            }

            if (names.Count == 0) throw ApiException.BadParam("pin", "a pin left open (\"U1.NC\"), or \"pins\" for several");
            int changed = 0;
            foreach (string text in names)
            {
                var (part, pin) = PinOf(doc, text, J.Has(op, "pins") ? "pins" : "pin");
                var at = Tip(part, pin);
                bool Here(NoConnectFlag f) => Schematic.SameSheet(f.Sheet, part.Sheet) && f.Position.Equals(at);
                if (!on)
                {
                    changed += doc.NoConnects.RemoveAll(Here);
                    continue;
                }

                if (NetOn(doc, part, pin) is { } net) throw ApiException.BadParam("pin", part.RefDes + "." + pin.Name + " is on " + net + "; disconnect it first");
                if (doc.NoConnects.Any(Here)) continue;
                doc.NoConnects.Add(new NoConnectFlag { Position = at, Sheet = part.Sheet });
                changed++;
            }

            return changed;
        }

        /// <summary>The net that joins a pin to something, or names it; null for a pin left open.</summary>
        private string? NetOn(Schematic doc, SchematicPart part, PinDefinition pin) =>
            doc.BuildNetlist(_host.Library).NetOf(part.RefDes, pin.Name) is { } n && (n.Connections.Count > 1 || n.IsGround || !n.IsAutoNamed) ? n.Name : null;

        // ------------------------------------------------------------------ the parts list

        private static readonly string[] BomFormats = { "json", "csv", "jlcpcb", "digikey", "mouser" };

        private JsonNode Bom(JsonObject? p)
        {
            var doc = AsVariant(p, true, out string? name);
            var cost = BomSourcing.Cost(doc, _host.Library, BomBuilder.Build(doc, _host.Library), J.Int(p, "boards", 1, 1000000) ?? doc.BomBoards);
            int format = Named(p, "format", BomFormats, 0);
            string? path = J.Str(p, "path");
            if (format == 0 && path != null) throw ApiException.BadParam("format", "a file is one of csv, jlcpcb, digikey, mouser");
            if (format == 0)
                return new JsonObject
                {
                    ["variant"] = name, ["boards"] = cost.Boards, ["currency"] = cost.Currency, ["total"] = J.N(cost.Total), ["per_board"] = J.N(cost.PerBoard), ["unpriced"] = cost.Unpriced,
                    ["lines"] = new JsonArray(cost.Lines.Select(l => (JsonNode)new JsonObject
                    {
                        ["refs"] = J.Strs(l.Line.References), ["quantity"] = l.Line.Quantity, ["value"] = CatalogueEnglish.Say(l.Line.Value), ["name"] = CatalogueEnglish.Say(l.Line.Name),
                        ["part"] = l.Line.PresetId ?? l.Line.PartId, ["footprint"] = l.Line.Footprint, ["manufacturer"] = l.Source.Manufacturer, ["mpn"] = l.Source.Mpn, ["supplier"] = l.Source.Supplier,
                        ["supplier_pn"] = l.Source.SupplierPn, ["unit_price"] = l.Priced ? J.N(l.Source.UnitPrice) : null, ["minimum_order"] = l.Source.MinimumOrder, ["order"] = l.Order, ["cost"] = l.Priced ? J.N(l.Cost) : null
                    }).ToArray())
                };

            string text = format switch
            {
                1 => BomSourcing.ToCsv(cost, CatalogueEnglish.Say), 2 => BomSourcing.ToJlcpcb(cost), 3 => BomSourcing.ToDigiKey(cost), _ => BomSourcing.ToMouser(cost)
            };
            var left = cost.Lines.Where(l => !BomSourcing.IsIn(BomFormats[format], l.Source)).SelectMany(l => l.Line.References).ToList();
            var r = new JsonObject { ["lines"] = cost.Lines.Count(l => BomSourcing.IsIn(BomFormats[format], l.Source)), ["left_out"] = J.Strs(left) };
            if (path == null) r["text"] = text;
            else
            {
                path = SafePath(path, ".csv");
                File.WriteAllText(path, text, new System.Text.UTF8Encoding(true));   // a spreadsheet reads its letters by the mark
                r["path"] = path;
            }

            return r;
        }

        /// <summary>Where the line a part is on is bought; what is left out stays.</summary>
        private JsonNode Source(Schematic doc, JsonObject op)
        {
            var active = Variants.Resolve(doc, Variants.Find(doc, doc.ActiveVariant), _host.Library);
            var part = PartOf(doc, J.ReqStr(op, "ref"));
            var line = BomBuilder.Build(active, _host.Library).FirstOrDefault(l => l.References.Contains(part.RefDes))
                ?? throw ApiException.BadParam("ref", part.RefDes + " is not on the parts list: " + (Variants.LeftOff(doc).Contains(part.RefDes) ? "the chosen alternative leaves it off" : "it is not bought for the board"));
            if (J.Bool(op, "remove", false))
            {
                BomSourcing.Keep(doc, line, new BomSource());
                return J.Strs(line.References);
            }

            var was = BomSourcing.SourceOf(active, _host.Library, line);
            string Text(string key, string now) => op.ContainsKey(key) ? Words(op, key, 200) : now;
            BomSourcing.Keep(doc, line, new BomSource
            {
                Manufacturer = Text("manufacturer", was.Manufacturer), Mpn = Text("mpn", was.Mpn), Supplier = Text("supplier", was.Supplier), SupplierPn = Text("supplier_pn", was.SupplierPn),
                UnitPrice = J.Num(op, "unit_price", 0, 1e9) ?? was.UnitPrice, MinimumOrder = J.Int(op, "minimum_order", 1, 1000000000) ?? was.MinimumOrder
            });
            return J.Strs(line.References);
        }

        private static JsonNode BomSettings(Schematic doc, JsonObject op)
        {
            if (J.Has(op, "currency"))
            {
                string c = Words(op, "currency", 8);
                doc.BomCurrency = c.Length > 0 && c.All(x => !char.IsWhiteSpace(x) && x != ',' && x != '"') ? c : throw ApiException.BadParam("currency", "1 … 8 letters (\"USD\", \"EUR\", \"TRY\")");
            }

            if (J.Int(op, "boards", 1, 1000000) is { } n) doc.BomBoards = n;
            return new JsonObject { ["currency"] = doc.BomCurrency, ["boards"] = doc.BomBoards };
        }

        // ------------------------------------------------------------------ numbering and net classes

        /// <summary>The parts numbered as they lie on the sheet; the boards, the harnesses, the assembly and the code follow.</summary>
        private JsonNode Annotate(ProjectPackage pkg, JsonObject op)
        {
            var changes = Annotator.Annotate(pkg.Schematic, _host.Library, new AnnotationOptions
            {
                Order = Named(op, "order", new[] { "rows", "columns" }, 0) == 1 ? AnnotationOrder.Columns : AnnotationOrder.Rows,
                ResetExisting = J.Bool(op, "reset", false), IncludePowerSymbols = J.Bool(op, "power_symbols", true)
            });
            Annotator.ApplyToLinkedData(pkg.Schematic, changes, pkg.Firmware);
            return new JsonArray(changes.Select(c => (JsonNode)new JsonObject { ["ref"] = c.OldRefDes, ["new_ref"] = c.NewRefDes }).ToArray());
        }

        /// <summary>The net class a net has on the sheet: the flag on one of its pins, which the board follows; null takes it off.</summary>
        private string SetNetClass(Schematic doc, JsonObject op)
        {
            string asked = J.ReqStr(op, "net").Trim();
            if (!op.ContainsKey("class")) throw ApiException.BadParam("class", "the net class's name, or null to take it off");
            string name = Words(op, "class", 64);
            var netlist = doc.BuildNetlist(_host.Library);
            var net = netlist.Nets.FirstOrDefault(n => string.Equals(n.Name, asked, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("net", asked, netlist.Nets.Select(n => n.Name));
            var flags = doc.Labels.Where((l, i) => l.IsDirective && i < netlist.LabelNets.Count && netlist.LabelNets[i] == net.Name).ToList();
            if (name.Length == 0)
            {
                foreach (var l in flags) doc.Labels.Remove(l);
                return net.Name;
            }

            foreach (var l in flags) l.NetClass = name;
            if (flags.Count > 0) return net.Name;
            var place = net.Connections.Select(c => doc.FindPart(c.RefDes) is { } part && _host.Library.Find(part.PartId)?.FindPin(c.Pin) is { } pin ? (part.Sheet, At: Tip(part, pin)) : ((string? Sheet, GridPoint At)?)null)
                .Concat(doc.Labels.Where((l, i) => i < netlist.LabelNets.Count && netlist.LabelNets[i] == net.Name).Select(l => ((string?, GridPoint)?)(l.Sheet, l.Position)))
                .Concat(doc.Wires.Where((w, i) => i < netlist.WireNets.Count && netlist.WireNets[i] == net.Name).Select(w => ((string?, GridPoint)?)(w.Sheet, w.Points[0])))
                .FirstOrDefault(x => x != null) ?? throw ApiException.BadParam("net", net.Name + " has no pin, label or wire on the sheet");
            doc.Labels.Add(new NetLabel { NetClass = name, Position = place.Item2, Sheet = place.Item1 });
            return net.Name;
        }

        // ------------------------------------------------------------------ notes and drawings

        private static T Taken<T>(JsonObject op, List<T> list, string what, Func<T> make, out int at)
        {
            at = J.Int(op, "index") ?? list.Count;
            if (J.Has(op, "index")) return at >= 0 && at < list.Count ? list[at] : throw ApiException.BadParam("index", list.Count == 0 ? "the sheet has no " + what : "the sheet's " + what + " are 0 to " + (list.Count - 1));
            var made = make();
            list.Add(made);
            return made;
        }

        private static JsonNode Note(Schematic doc, JsonObject op)
        {
            bool fresh = !J.Has(op, "index");
            if (fresh && !(J.Has(op, "text") && J.Has(op, "x") && J.Has(op, "y"))) throw ApiException.BadParam("text", "a new note takes its text, x and y (index changes one there)");
            var n = Taken(op, doc.Notes, "notes", () => new SchematicNote(), out int at);
            if (J.Has(op, "text"))
            {
                string text = J.Get(op, "text") is JsonArray or JsonObject ? string.Empty : J.ReqStr(op, "text").Replace("\r", string.Empty);
                n.Text = text.Trim().Length > 0 && text.Length <= 10000 ? text : throw ApiException.BadParam("text", "a text of 1 … 10000 characters");
            }

            n.Position = new GridPoint(J.Num(op, "x", -1e5, 1e5) ?? n.Position.X, J.Num(op, "y", -1e5, 1e5) ?? n.Position.Y);
            if (J.Num(op, "size", 0.2, 50) is { } size) n.Size = size;
            n.Sheet = SheetOf(doc, op, n.Sheet);
            n.Boxed = J.Bool(op, "boxed", n.Boxed);
            n.Bold = J.Bool(op, "bold", n.Bold);
            return at;
        }

        /// <summary>A drawing's shapes: their name, kind and how many points each takes (0: two or more; a table's second corner follows from its cells).</summary>
        private static readonly (string Name, SheetShapeKind Kind, int Points)[] SheetShapes =
        {
            ("line", SheetShapeKind.Line, 0), ("rectangle", SheetShapeKind.Rectangle, 2), ("circle", SheetShapeKind.Circle, 2), ("arc", SheetShapeKind.Arc, 3), ("curve", SheetShapeKind.Bezier, 4),
            ("table", SheetShapeKind.Table, 1), ("rule_area", SheetShapeKind.RuleArea, 2), ("image", SheetShapeKind.Image, 2)
        };

        private static JsonNode Draw(Schematic doc, JsonObject op)
        {
            bool fresh = !J.Has(op, "index");
            var known = SheetShapes.Where(x => x.Kind != SheetShapeKind.Image).Select(x => x.Name).ToList();
            SheetShapeKind Shape(string name) => SheetShapes.Where(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase) && (!fresh || known.Contains(x.Name))).Select(x => (SheetShapeKind?)x.Kind).FirstOrDefault()
                ?? throw ApiException.UnknownName("shape", name, known, "shape", "invalid_param");
            var made = fresh ? Shape(J.ReqStr(op, "shape")) : default;
            var g = Taken(op, doc.Shapes, "drawings", () => new SchematicShape { Kind = made, Dashed = made == SheetShapeKind.RuleArea }, out int at);
            if (!fresh && J.Str(op, "shape") is { } other && Shape(other) != g.Kind) throw ApiException.BadParam("shape", "a drawing keeps its shape: remove it and draw another");
            var (name, kind, count) = SheetShapes.First(s => s.Kind == g.Kind);
            if (J.Get(op, "points") is { } raw)
            {
                if (!(raw is JsonArray a) || a.Count > 10000) throw ApiException.BadParam("points", "a list of [x, y] in grid steps");
                var pts = a.Select((n, i) => n is JsonArray { Count: 2 } xy && J.TryNumber(xy[0], out double x) && J.TryNumber(xy[1], out double y) && Math.Abs(x) <= 1e5 && Math.Abs(y) <= 1e5
                    ? new GridPoint(x, y) : throw ApiException.BadParam("points[" + i + "]", "[x, y] in grid steps, within 100000")).ToList();
                if (count == 0 ? pts.Count < 2 : pts.Count != count && !(kind == SheetShapeKind.Table && pts.Count == 2)) throw ApiException.BadParam("points", "a " + name + " takes " + (count == 0 ? "two or more" : count.ToString(CultureInfo.InvariantCulture)));
                if (count == 2 && pts[0].Equals(pts[1])) throw ApiException.BadParam("points", "two different points");
                g.Points = pts;
            }
            else if (fresh) throw ApiException.BadParam("points", "where it lies, [[x, y], …] in grid steps");

            g.Sheet = SheetOf(doc, op, g.Sheet);
            if (J.Num(op, "width", 0.01, 10) is { } width) g.Width = width;
            g.Dashed = J.Bool(op, "dashed", g.Dashed);
            g.Filled = J.Bool(op, "filled", g.Filled);
            if (g.Filled && J.Has(op, "filled") && !(kind is SheetShapeKind.Rectangle or SheetShapeKind.Circle)) throw ApiException.BadParam("filled", "a rectangle or a circle can be filled");
            if (kind == SheetShapeKind.RuleArea)
            {
                if (J.Has(op, "net_class") || fresh) g.NetClass = Words(op, "net_class", 64) is { Length: > 0 } c ? c : throw ApiException.BadParam("net_class", "the net class a rule area gives the nets in it");
            }
            else if (J.Has(op, "net_class")) throw ApiException.BadParam("net_class", "only a rule_area has it (the op net_class gives one net's)");

            if (kind == SheetShapeKind.Table) Table(g, op, fresh);
            else if (new[] { "cells", "column_widths", "row_heights", "text_size" }.FirstOrDefault(k => J.Has(op, k)) is { } stray) throw ApiException.BadParam(stray, "only a table has it");
            return at;
        }

        private static void Table(SchematicShape g, JsonObject op, bool fresh)
        {
            if (J.Num(op, "text_size", 0, 20) is { } size) g.TextSize = size;
            if (J.Get(op, "cells") is { } raw)
            {
                if (!(raw is JsonArray rows) || rows.Count == 0 || rows.Count > 200 || rows.Any(r => !(r is JsonArray))) throw ApiException.BadParam("cells", "the rows, each a list of texts, 1 to 200 rows");
                int columns = rows.Max(r => ((JsonArray)r!).Count);
                if (columns < 1 || columns > 50) throw ApiException.BadParam("cells", "1 to 50 columns");
                if (g.ColumnWidths == null || g.RowHeights == null)
                {
                    var made = SchematicShape.Table(g.Points[0], rows.Count, columns);
                    (g.ColumnWidths, g.RowHeights, g.Cells) = (made.ColumnWidths, made.RowHeights, made.Cells);
                }
                else g.ResizeTable(rows.Count, columns);
                for (int r = 0; r < rows.Count; r++)
                    for (int c = 0; c < columns; c++)
                    {
                        var cell = c < ((JsonArray)rows[r]!).Count ? ((JsonArray)rows[r]!)[c] : null;
                        g.SetCell(r, c, cell is JsonValue v && v.TryGetValue(out string? s) ? s! : cell == null ? string.Empty : cell.ToJsonString());
                    }
            }
            else if (fresh) throw ApiException.BadParam("cells", "a table's rows, each a list of texts");

            Widths("column_widths", g.ColumnWidths!);
            Widths("row_heights", g.RowHeights!);
            g.FitTable();

            void Widths(string name, List<double> into)
            {
                if (!J.Has(op, name)) return;
                if (!(J.Get(op, name) is JsonArray a) || a.Count != into.Count) throw ApiException.BadParam(name, "one for each, " + into.Count + " in all, in grid steps");
                for (int i = 0; i < a.Count; i++)
                {
                    double v = J.Item(a, i, name);
                    into[i] = v >= 0.5 && v <= 500 ? v : throw ApiException.BadParam(name + "[" + i + "]", "0.5 to 500 grid steps");
                }
            }
        }

        /// <summary>Notes and drawings taken off by their indices (circuit.drawings lists them).</summary>
        private static JsonNode RemoveDrawn(Schematic doc, JsonObject op)
        {
            var gone = new JsonObject();
            Take("notes", doc.Notes);
            Take("drawings", doc.Shapes);
            return gone;

            void Take<T>(string name, List<T> list)
            {
                if (!J.Has(op, name)) return;
                if (!(J.Get(op, name) is JsonArray a)) throw ApiException.BadParam(name, "a list of indices as circuit.drawings gives them");
                var at = new SortedSet<int>();
                for (int i = 0; i < a.Count; i++)
                {
                    double v = J.Item(a, i, name);
                    at.Add(v == Math.Floor(v) && v >= 0 && v < list.Count ? (int)v : throw ApiException.BadParam(name + "[" + i + "]", list.Count == 0 ? "the sheet has none" : "the sheet has them from 0 to " + (list.Count - 1)));
                }

                foreach (int i in at.Reverse()) list.RemoveAt(i);
                gone[name] = at.Count;
            }
        }

        private JsonObject DrawingsJson(Schematic doc)
        {
            JsonObject On(JsonObject row, string? sheet)
            {
                if (sheet != null) row["sheet"] = SheetName(doc, sheet);
                return row;
            }

            var pins = new Dictionary<(string, double, double), string>();
            foreach (var (part, pin, at) in doc.PinPositions(_host.Library)) pins[(part.Sheet ?? string.Empty, at.X, at.Y)] = part.RefDes + "." + pin.Name;
            var netlist = doc.BuildNetlist(_host.Library);
            return new JsonObject
            {
                ["title"] = doc.Title,
                ["notes"] = new JsonArray(doc.Notes.Select((n, i) => (JsonNode)On(new JsonObject
                {
                    ["index"] = i, ["text"] = n.Text, ["x"] = J.N(n.Position.X), ["y"] = J.N(n.Position.Y), ["size"] = J.N(n.Size), ["boxed"] = n.Boxed, ["bold"] = n.Bold
                }, n.Sheet)).ToArray()),
                ["drawings"] = new JsonArray(doc.Shapes.Select((g, i) =>
                {
                    var row = new JsonObject
                    {
                        ["index"] = i, ["shape"] = SheetShapes.First(s => s.Kind == g.Kind).Name, ["points"] = new JsonArray(g.Points.Select(q => (JsonNode)new JsonArray(J.N(q.X), J.N(q.Y))).ToArray()),
                        ["width"] = J.N(g.Width), ["filled"] = g.Filled, ["dashed"] = g.Dashed
                    };
                    if (g.NetClass != null) row["net_class"] = g.NetClass;
                    if (g.Kind == SheetShapeKind.Table)
                    {
                        row["cells"] = new JsonArray(Enumerable.Range(0, g.Rows).Select(r => (JsonNode)J.Strs(Enumerable.Range(0, g.Columns).Select(c => g.Cell(r, c)))).ToArray());
                        row["column_widths"] = new JsonArray(g.ColumnWidths!.Select(x => (JsonNode)J.N(x)!).ToArray());
                        row["row_heights"] = new JsonArray(g.RowHeights!.Select(x => (JsonNode)J.N(x)!).ToArray());
                        row["text_size"] = J.N(g.TextSize);
                    }

                    return (JsonNode)On(row, g.Sheet);
                }).ToArray()),
                ["no_connects"] = new JsonArray(doc.NoConnects.Select(f => (JsonNode)On(new JsonObject
                {
                    ["pin"] = pins.TryGetValue((f.Sheet ?? string.Empty, f.Position.X, f.Position.Y), out var pin) ? pin : null, ["x"] = J.N(f.Position.X), ["y"] = J.N(f.Position.Y)
                }, f.Sheet)).ToArray()),
                ["net_classes"] = new JsonObject(doc.NetClassDirectives(netlist, _host.Library).OrderBy(x => x.Key, Annotator.NaturalComparer).Select(x => new KeyValuePair<string, JsonNode?>(x.Key, x.Value)))
            };
        }
    }
}
