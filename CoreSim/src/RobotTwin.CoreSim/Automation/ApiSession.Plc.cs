using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [plc-api] A world PLC's program without a window: read with plc.program, loaded into the running PLC with plc.load (it stays the
    /// world's, as a program saved in the editor does), started again with plc.restart; plc.blocks says what a block diagram and a
    /// ladder are made of. A program that does not build is refused with what is wrong and where, and nothing changes.
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly (string Word, string Name)[] PlcLanguages =
            { ("st", CellParts.PlcStructuredText), ("ladder", CellParts.PlcLadder), ("fbd", CellParts.PlcFbd) };

        private static readonly (string Word, LdKind Kind)[] CellWords =
        {
            ("empty", LdKind.Empty), ("wire", LdKind.Wire), ("contact", LdKind.Contact), ("contact_not", LdKind.ContactNot), ("contact_rise", LdKind.ContactRise),
            ("contact_fall", LdKind.ContactFall), ("coil", LdKind.Coil), ("coil_not", LdKind.CoilNot), ("set", LdKind.Set), ("reset", LdKind.Reset),
            ("ton", LdKind.Ton), ("tof", LdKind.Tof), ("tp", LdKind.Tp), ("ctu", LdKind.Ctu), ("compare", LdKind.Compare),
        };

        private static readonly string[] VarSections = { "VAR", "VAR_GLOBAL", "VAR_INPUT", "VAR_OUTPUT", "VAR_IN_OUT", "VAR_TEMP" };

        /// <summary>A PLC's program as its object keeps it, in the one language it runs.</summary>
        private sealed class PlcSource
        {
            public string Language = "st", Text = string.Empty;
            public LdProgram Ladder = new LdProgram();
            public FbdProgram Fbd = new FbdProgram();

            public static PlcSource Of(WorldObject plc, string? language = null)
            {
                var p = plc.Parameters;
                string Kept(string key) => p.TryGetValue(key, out var text) ? text ?? string.Empty : string.Empty;
                string name = Kept("language").Trim();
                return new PlcSource
                {
                    Language = language ?? PlcLanguages.FirstOrDefault(l => l.Name == name).Word ?? "st",
                    Text = string.IsNullOrWhiteSpace(Kept("program")) ? CellParts.PlcExample : Kept("program"),   // without one it runs the example it comes with
                    Ladder = LdProgram.Load(Kept("ladder")),
                    Fbd = FbdProgram.Load(Kept("fbd")),
                };
            }

            /// <summary>What holds the VAR blocks: the whole text, or the drawing's declarations.</summary>
            public string Declarations
            {
                get => Language == "ladder" ? Ladder.Declarations : Language == "fbd" ? Fbd.Declarations : Text;
                set
                {
                    if (Language == "ladder") Ladder.Declarations = value;
                    else if (Language == "fbd") Fbd.Declarations = value;
                    else Text = value;
                }
            }

            public Told? Unreadable => Language == "ladder" ? Ladder.Unreadable : Language == "fbd" ? Fbd.Unreadable : null;

            public StProgram? Compile(out List<StError> errors) =>
                Language == "ladder" ? Ladder.Compile(out errors) : Language == "fbd" ? Fbd.Compile(out errors) : StProgram.Compile(Text, out errors);

            public void Keep(WorldObject plc)
            {
                plc.Parameters["language"] = PlcLanguages.First(l => l.Word == Language).Name;
                if (Language == "ladder") plc.Parameters["ladder"] = Ladder.Save();
                else if (Language == "fbd") plc.Parameters["fbd"] = Fbd.Save();
                else plc.Parameters["program"] = Text;
            }

            public void Run(WorldPhysics physics, string id)
            {
                if (Language == "ladder") physics.LoadPlcLadder(id, Ladder);
                else if (Language == "fbd") physics.LoadPlcFbd(id, Fbd);
                else physics.LoadPlcProgram(id, Text);
            }
        }

        private void RegisterPlc()
        {
            const string variables = "variables?: [{name: string, type?: string = BOOL, section?: VAR|VAR_GLOBAL|VAR_INPUT|VAR_OUTPUT|VAR_IN_OUT|VAR_TEMP = VAR, qualifier?: string, location?: string, initial?: string, comment?: string}]";
            const string cells = "{kind: empty|wire|contact|contact_not|contact_rise|contact_fall|coil|coil_not|set|reset|ton|tof|tp|ctu|compare, operand?: string, param?: string, reset?: string, row?: integer = 0, col?: integer, link_down?: bool}";
            const string networks = "networks?: [{comment?: string, blocks: [{id: string, kind: string, name?: string, value?: string, x?: number, y?: number}], links?: [{from: string, output?: string, to: string, input?: string}]}]";
            Add("plc.program", "{id} → {id, name, language: st|ladder|fbd, builds, problems: [{line | rung | network, message}], variables: [{name, type, section, qualifier?, location?, initial?, comment?}], text (st) | "
                + "declarations and rungs: [{comment?, cells: [{row, col, kind, operand?, param?, reset?, link_down?}]}] (ladder) | declarations and networks: [{comment?, blocks: [{id, kind, name?, value?, x, y}], "
                + "links: [{from, output, to, input}]}] (fbd)} — the PLC's program; plc.load takes the same fields back", p =>
            {
                var plc = PlcFor(J.ReqStr(p, "id")).Object;
                var source = PlcSource.Of(plc);
                source.Compile(out var errors);
                var o = new JsonObject { ["id"] = plc.Id, ["name"] = plc.Name, ["language"] = source.Language, ["builds"] = errors.Count == 0, ["problems"] = Problems(source, errors) };
                if (source.Language == "st") o["text"] = source.Text;
                else o["declarations"] = source.Declarations;
                o["variables"] = new JsonArray(StDeclarations.Read(source.Declarations).Select(VariableJson).ToArray());
                if (source.Language == "ladder") o["rungs"] = new JsonArray(source.Ladder.Rungs.Select(RungJson).ToArray());
                if (source.Language == "fbd") o["networks"] = new JsonArray(source.Fbd.Networks.Select(NetworkJson).ToArray());
                return o;
            });
            Add("plc.load", "{id, language?: st|ladder|fbd, text?, declarations?: string, " + variables + ", rungs?: [{comment?: string, cells: [" + cells + "]}], " + networks + ", dry_run? = false} → {id, language, builds, problems, "
                + "loaded, running, warnings?} — a program into the running PLC: it starts cold, the world goes on, and the program is the world's from then on (world.save, world.reset; edit.undo takes it back). What is not given "
                + "stays: variables alone changes the table (all of it: a row left out goes) and leaves the program's lines. A coil without col goes to the coil column and the places before it become wire; another element goes "
                + "right of the one before it in its row. A block without x and y is given a place; output and input may be left out where the block has one. A program that does not build is refused and nothing changes; "
                + "dry_run tells its problems", p => LoadPlc(p!));
            Add("plc.restart", "{id} → plc.get — a fault cleared and the program started cold (STOP → RUN)", p =>
            {
                var plc = PlcFor(J.ReqStr(p, "id"));
                if (plc.Program == null) throw new ApiException(ApiException.Unsupported, "PLC '" + plc.Object.Id + "' has no program that builds", "no_program", "id");
                WorldOnly("plc.restart").Physics!.RestartPlc(plc.Object.Id);
                return Plc(plc);
            });
            Add("plc.blocks", "→ {blocks: [{kind, inputs: [{name, type, needed, default?}], outputs: [{name, type}], takes?: name|value, memory}], cells: [{kind, operand?, param?, reset?}]} — what a block diagram's networks and "
                + "a ladder's rungs are made of", p => new JsonObject
            {
                ["blocks"] = new JsonArray(FbdProgram.Kinds.Select(k => (JsonNode)new JsonObject
                {
                    ["kind"] = k.Key,
                    ["inputs"] = new JsonArray(k.Inputs.Select(i =>
                    {
                        var pin = new JsonObject { ["name"] = i.Key, ["type"] = PinType(i.Type), ["needed"] = i.Default == null };
                        if (i.Default is { } d && d != "OPTIONAL") pin["default"] = d == "VALUE" ? "value" : d;
                        return (JsonNode)pin;
                    }).ToArray()),
                    ["outputs"] = new JsonArray(k.Outputs.Select(x => (JsonNode)new JsonObject { ["name"] = x.Key, ["type"] = PinType(x.Type) }).ToArray()),
                    ["takes"] = k.Key is "in" or "out" || k.Instance ? "name" : k.Key == "const" ? "value" : null,
                    ["memory"] = k.Instance,
                }).ToArray()),
                ["cells"] = new JsonArray(CellWords.Select(c =>
                {
                    var o = new JsonObject { ["kind"] = c.Word };
                    if (c.Kind is LdKind.Empty or LdKind.Wire) return (JsonNode)o;
                    bool timer = c.Kind is LdKind.Ton or LdKind.Tof or LdKind.Tp;
                    o["operand"] = timer || c.Kind == LdKind.Ctu ? "the block's instance" : c.Kind == LdKind.Compare ? "what is compared" : "a BOOL variable or address";
                    if (timer) o["param"] = "its time (T#2s; T#1s when not given)";
                    if (c.Kind == LdKind.Ctu) (o["param"], o["reset"]) = ("its count (PV; 1 when not given)", "what sets it to 0");
                    if (c.Kind == LdKind.Compare) o["param"] = "the comparison (>= 50)";
                    return o;
                }).ToArray()),
            });
        }

        private static string PinType(FbdType t) => t switch { FbdType.Bool => "bool", FbdType.Num => "number", FbdType.Time => "time", _ => "any" };

        private static JsonArray Problems(PlcSource source, IEnumerable<StError> errors) => new JsonArray(errors.Select(e =>
        {
            var o = new JsonObject();
            if (e.Line > 0) o[!e.OnDrawing ? "line" : source.Language == "fbd" ? "network" : "rung"] = e.Line;
            o["message"] = e.English;
            return (JsonNode)o;
        }).ToArray());

        private static JsonNode VariableJson(StVariable v)
        {
            var o = new JsonObject { ["name"] = v.Name, ["type"] = v.Type, ["section"] = v.Section };
            if (v.Qualifier.Length > 0) o["qualifier"] = v.Qualifier;
            if (v.Location.Length > 0) o["location"] = v.Location;
            if (v.Initial.Length > 0) o["initial"] = v.Initial;
            if (v.Comment.Length > 0) o["comment"] = v.Comment;
            return o;
        }

        private static JsonNode RungJson(LdRung rung)
        {
            var o = new JsonObject();
            if (rung.Comment.Length > 0) o["comment"] = rung.Comment;
            o["cells"] = new JsonArray(rung.Cells.Where(c => c.Kind != LdKind.Empty || c.LinkDown).OrderBy(c => c.Row).ThenBy(c => c.Col).Select(c =>
            {
                var cell = new JsonObject { ["row"] = c.Row, ["col"] = c.Col, ["kind"] = CellWords.First(k => k.Kind == c.Kind).Word };
                if (c.Operand.Length > 0) cell["operand"] = c.Operand;
                if (c.Param.Length > 0) cell["param"] = c.Param;
                if (c.Reset.Length > 0) cell["reset"] = c.Reset;
                if (c.LinkDown) cell["link_down"] = true;
                return (JsonNode)cell;
            }).ToArray());
            return o;
        }

        private static JsonNode NetworkJson(FbdNetwork net)
        {
            var o = new JsonObject();
            if (net.Comment.Length > 0) o["comment"] = net.Comment;
            o["blocks"] = new JsonArray(net.Blocks.Select(b =>
            {
                var block = new JsonObject { ["id"] = b.Id, ["kind"] = b.Kind };
                if (b.Name.Length > 0) block["name"] = b.Name;
                if (b.Value.Length > 0) block["value"] = b.Value;
                (block["x"], block["y"]) = (J.N(b.X), J.N(b.Y));
                return (JsonNode)block;
            }).ToArray());
            o["links"] = new JsonArray(net.Links.Select(l => (JsonNode)new JsonObject { ["from"] = l.From, ["output"] = l.Output, ["to"] = l.To, ["input"] = l.Input }).ToArray());
            return o;
        }

        private JsonNode LoadPlc(JsonObject p)
        {
            var w = WorldOnly("plc.load");
            var plc = PlcFor(J.ReqStr(p, "id"));
            var source = PlcSource.Of(plc.Object, PlcLanguage(p));
            string? text = J.Str(p, "text"), declarations = J.Str(p, "declarations");
            var rungs = Listed(p, "rungs");
            var networks = Listed(p, "networks");
            if (source.Unreadable is { } broken && rungs == null && networks == null)
                throw new ApiException(ApiException.Unsupported, "PLC '" + plc.Object.Id + "': " + broken.English + ": give its " + (source.Language == "fbd" ? "networks" : "rungs"), "no_program", "id");
            if (text != null) source.Text = text.Trim().Length > 0 ? text.Replace("\r", string.Empty) : throw ApiException.BadParam("text", "expected a program (a PLC without one runs the example it comes with)");
            if (declarations != null)
            {
                if (source.Language == "st") throw ApiException.BadParam("declarations", "a drawn program's; Structured Text has its VAR blocks in its text");
                source.Declarations = declarations.Replace("\r", string.Empty);
            }

            if (Listed(p, "variables") is { } table) source.Declarations = Table(source.Declarations, table);
            if (rungs != null) source.Ladder.Rungs = rungs.Select((r, i) => At("rungs[" + i + "]", () => ReadRung(r))).ToList();
            if (networks != null)
            {
                source.Fbd.Networks = new List<FbdNetwork>();
                for (int i = 0; i < networks.Count; i++) source.Fbd.Networks.Add(At("networks[" + i + "]", () => ReadNetwork(source.Fbd, networks[i])));
            }

            bool dry = J.Bool(p, "dry_run", false);
            bool builds = source.Compile(out var errors) != null;
            var result = new JsonObject { ["id"] = plc.Object.Id, ["language"] = source.Language, ["builds"] = builds, ["problems"] = Problems(source, errors), ["loaded"] = builds && !dry };
            if (!builds && !dry)
                throw new ApiException(ApiException.InvalidParams, "the program does not build, nothing was changed: " + string.Join("; ", errors.Take(20).Select(e => e.InEnglish()))
                                                                   + (errors.Count > 20 ? "; … " + errors.Count + " in all" : string.Empty), "plc_build_failed", text != null ? "text" : rungs != null ? "rungs" : networks != null ? "networks" : "variables");
            if (builds && !dry)
            {
                var kept = w.World.Find(plc.Object.Id)!;
                var before = new EditState { Kind = "world", World = Design(w).ToBytes() };
                var said = new HashSet<string>(HmiCheck.Panel(w.World).Select(f => f.English));
                var had = new Dictionary<string, string>(kept.Parameters);
                source.Keep(kept);
                if (!ReferenceEquals(kept, plc.Object)) source.Keep(plc.Object);
                if (kept.Parameters.Count != had.Count || kept.Parameters.Any(x => !had.TryGetValue(x.Key, out var old) || old != x.Value)) Remember(before);
                source.Run(w.Physics!, plc.Object.Id);
                var warnings = HmiCheck.Panel(w.World).Where(f => !said.Contains(f.English)).Select(f => "panel: " + ElementWord(f.Element) + ": " + f.English).ToList();
                if (warnings.Count > 0) result["warnings"] = J.Strs(warnings);
            }

            result["running"] = plc.Running;
            return result;
        }

        /// <summary>The language a load is in: the one named, or the one its content is written in; null when neither says.</summary>
        private static string? PlcLanguage(JsonObject p)
        {
            string? named = J.Str(p, "language");
            if (named != null && !PlcLanguages.Any(l => l.Word == named)) throw ApiException.BadParam("language", "one of st | ladder | fbd");
            foreach (var (key, language) in new[] { ("text", "st"), ("rungs", "ladder"), ("networks", "fbd") })
            {
                if (!J.Has(p, key)) continue;
                if (named != null && named != language) throw ApiException.BadParam(key, "is " + language + "'s; the program is " + named);
                named = language;
            }

            return named;
        }

        private static T At<T>(string place, Func<T> read)
        {
            try
            {
                return read();
            }
            catch (ApiException ex)
            {
                throw ex.Prefixed(place + ": ");
            }
        }

        private static List<JsonObject>? Listed(JsonObject p, string name)
        {
            if (J.Get(p, name) is not { } n) return null;
            if (!(n is JsonArray list) || list.Any(x => !(x is JsonObject))) throw ApiException.BadParam(name, "expected a list of objects");
            if (list.Count > 5000) throw ApiException.BadParam(name, "at most 5000");
            return list.Select(x => (JsonObject)x!).ToList();
        }

        /// <summary>The text with its variable table the one given; a row that is not a declaration when written is refused.</summary>
        private static string Table(string text, List<JsonObject> given)
        {
            var rows = given.Select((g, i) => At("variables[" + i + "]", () =>
            {
                ApiException.OnlyFields(g, "a variable", "name", "type", "section", "qualifier", "location", "initial", "comment");
                var v = new StVariable
                {
                    Name = J.ReqStr(g, "name").Trim(), Type = J.Str(g, "type")?.Trim() ?? "BOOL", Section = J.Str(g, "section")?.Trim().ToUpperInvariant() ?? "VAR",
                    Qualifier = J.Str(g, "qualifier")?.Trim().ToUpperInvariant() ?? string.Empty, Location = J.Str(g, "location")?.Trim() ?? string.Empty,
                    Initial = J.Str(g, "initial")?.Trim() ?? string.Empty, Comment = J.Str(g, "comment")?.Trim() ?? string.Empty,
                };
                if (!StDeclarations.IsName(v.Name)) throw ApiException.BadParam("name", "'" + v.Name + "' is not a variable's name");
                if (!VarSections.Contains(v.Section)) throw ApiException.BadParam("section", "one of " + string.Join(" | ", VarSections));
                // what is written has to be this one row when read again: a ';' in a type would be two
                string alone = StDeclarations.Write(string.Empty, new[] { v });
                if (!(StDeclarations.Read(alone) is { Count: 1 } back) || (back[0].Name, back[0].Type, back[0].Section, back[0].Qualifier, back[0].Location, back[0].Initial) != (v.Name, v.Type, v.Section, v.Qualifier, v.Location, v.Initial))
                    throw ApiException.BadParam("name", "'" + v.ToLine() + "' is not one declaration");
                return v;
            })).ToList();
            if (rows.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) throw ApiException.BadParam("variables", "'" + twice.Key + "' is there twice");
            return StDeclarations.Write(text, rows);
        }

        private static LdRung ReadRung(JsonObject given)
        {
            ApiException.OnlyFields(given, "a rung", "comment", "cells");
            var rung = new LdRung { Comment = J.Str(given, "comment") ?? string.Empty };
            var cells = Listed(given, "cells") ?? throw ApiException.BadParam("cells", "required");
            for (int i = 0; i < cells.Count; i++)
                At("cells[" + i + "]", () =>
                {
                    var c = cells[i];
                    ApiException.OnlyFields(c, "a cell", "kind", "operand", "param", "reset", "row", "col", "link_down");
                    string word = J.ReqStr(c, "kind").Trim().ToLowerInvariant();
                    if (!CellWords.Any(k => k.Word == word)) throw ApiException.UnknownName("cell kind", word, CellWords.Select(k => k.Word), "kind", "unknown_kind");
                    var kind = CellWords.First(k => k.Word == word).Kind;
                    int row = J.Int(c, "row", 0, LdProgram.Most - 1) ?? 0;
                    int next = LdProgram.IsCoil(kind) ? LdProgram.CoilColumn : rung.Cells.Where(x => x.Row == row && x.Col < LdProgram.CoilColumn).Select(x => x.Col).DefaultIfEmpty(-1).Max() + 1;
                    int col = J.Int(c, "col", 0, LdProgram.CoilColumn) ?? next;
                    if (!J.Has(c, "col") && next == LdProgram.CoilColumn && !LdProgram.IsCoil(kind)) throw ApiException.BadParam("col", "row " + row + " is full: " + LdProgram.CoilColumn + " elements before the coil");
                    if (rung.At(row, col) != null) throw ApiException.BadParam("col", "there is an element at row " + row + ", column " + col);
                    rung.Cells.Add(new LdCell
                    {
                        Row = row, Col = col, Kind = kind, Operand = J.Str(c, "operand") ?? string.Empty, Param = J.Str(c, "param") ?? string.Empty,
                        Reset = J.Str(c, "reset") ?? string.Empty, LinkDown = J.Bool(c, "link_down", false),
                    });
                    return 0;
                });
            rung.WireCoils();
            return rung;
        }

        private static FbdNetwork ReadNetwork(FbdProgram program, JsonObject given)
        {
            ApiException.OnlyFields(given, "a network", "comment", "blocks", "links");
            var net = new FbdNetwork { Comment = J.Str(given, "comment") ?? string.Empty };
            var blocks = Listed(given, "blocks") ?? throw ApiException.BadParam("blocks", "required");
            var links = Listed(given, "links") ?? new List<JsonObject>();
            var placeless = new List<FbdBlock>();
            for (int i = 0; i < blocks.Count; i++)
                At("blocks[" + i + "]", () =>
                {
                    var b = blocks[i];
                    ApiException.OnlyFields(b, "a block", "id", "kind", "name", "value", "x", "y");
                    string typed = J.ReqStr(b, "kind").Trim();
                    var kind = FbdProgram.KindOf(typed) ?? throw ApiException.UnknownName("block kind", typed, FbdProgram.Kinds.Select(k => k.Key), "kind", "unknown_kind");
                    string id = J.ReqStr(b, "id");
                    if (id.Trim().Length == 0 || net.Block(id) != null) throw ApiException.BadParam("id", id.Trim().Length == 0 ? "a block's id" : "there is a block '" + id + "'");
                    double? x = J.Num(b, "x", -1e6, 1e6), y = J.Num(b, "y", -1e6, 1e6);
                    var block = new FbdBlock { Id = id, Kind = kind.Key, Name = J.Str(b, "name") ?? string.Empty, Value = J.Str(b, "value") ?? string.Empty, X = x ?? 0, Y = y ?? 0 };
                    if (x == null || y == null) placeless.Add(block);
                    net.Blocks.Add(block);
                    return 0;
                });
            for (int i = 0; i < links.Count; i++)
                At("links[" + i + "]", () =>
                {
                    var l = links[i];
                    ApiException.OnlyFields(l, "a link", "from", "output", "to", "input");
                    FbdBlock Block(string end) => net.Block(J.ReqStr(l, end)) ?? throw ApiException.Missing("block", J.ReqStr(l, end), net.Blocks.Select(b => b.Id));
                    var (from, to) = (Block("from"), Block("to"));
                    var (outputs, inputs) = (FbdProgram.KindOf(from.Kind)!.Outputs, FbdProgram.KindOf(to.Kind)!.Inputs);
                    var needed = inputs.Where(x => x.Default == null).ToList();
                    string output = J.Str(l, "output") ?? outputs.FirstOrDefault().Key ?? throw ApiException.BadParam("from", "'" + from.Id + "' (" + from.Kind + ") has no output");
                    string input = J.Str(l, "input") ?? (needed.Count == 1 ? needed[0].Key : throw ApiException.BadParam("input", inputs.Count == 0 ? "'" + to.Id + "' (" + to.Kind + ") has none" : "one of " + string.Join(" | ", inputs.Select(x => x.Key))));
                    if (net.Links.Any(x => x.To == to.Id && x.Input == input)) throw ApiException.BadParam("input", "'" + to.Id + "." + input + "' is fed already");
                    try
                    {
                        program.Connect(net, from.Id, output, to.Id, input);
                    }
                    catch (ToldException ex)
                    {
                        throw ApiException.BadParam(outputs.Any(x => x.Key == output) ? "input" : "output", ex.English);
                    }

                    return 0;
                });
            FbdProgram.Arrange(net, placeless);
            return net;
        }
    }
}
