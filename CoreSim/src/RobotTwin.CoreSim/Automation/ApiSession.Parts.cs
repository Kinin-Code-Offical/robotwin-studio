using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [parca-al-api] Parts from other programs' libraries (KiCad, SPICE, Fritzing) and from RobotWin's own part files, brought to the
    /// catalogue circuit.edit and world.edit place parts from. What the app's import window lets one choose is chosen by "options".
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartsMethods() =>
            Add("parts.import", "{paths: string or array, names?: string or array, options?: {<name>: {footprint?, own_pins?, pads?, pin_names?}}, dry_run?, out?} → {files, parts[{id, name, kind, file, state: added|same|replaced|refused, category, pins[], footprint, pads, model, model_3d}], left_out[{name, kind, file, reason}], footprints[], errors, warnings, issues[{severity, message, file, line, item}], path?} — brings the parts of KiCad (.kicad_sym, .kicad_mod, .pretty), SPICE (.lib, .mod, .sub, .cir …), Fritzing (.fzpz, .fzp) and RobotWin (.rwpart, .rwlib, .rwfp) files, a named .fmu, or of every one in a folder to the catalogue parts.list shows; out writes them to a .rwlib", ImportParts);

        private JsonNode ImportParts(JsonObject? p)
        {
            var asked = J.StrList(p, "paths");
            if (asked.Count == 0) throw ApiException.BadParam("paths", "a file or a folder, or a list of them");
            var paths = asked.Select(x =>
            {
                string full = SafePath(x);
                if (Directory.Exists(full)) return full;
                SafePath(x, PartImport.Extensions.ToArray());
                return File.Exists(full) ? full : throw ApiException.Missing("file", x);
            }).ToList();
            string? to = J.Str(p, "out") is { } o ? SafePath(o, RobotWinFormats.LibraryExtension) : null;
            bool dry = J.Bool(p, "dry_run", false);
            var library = _host.Library;

            PartImport import;
            try
            {
                import = PartImport.Open(paths, library, MayRead, models: !dry);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw ApiException.BadParam("paths", "could not be read: " + Told.Of(ex).English);
            }

            if (import.Files == 0) throw ApiException.BadParam("paths", "no part files there (" + string.Join(" ", PartImport.Extensions) + ")");
            List<PartImportItem> Named(string name, string param)
            {
                var found = import.Items.Where(i => i.Is(name)).ToList();
                return found.Count > 0 ? found : throw ApiException.UnknownName("part", name, import.Items.Select(i => i.Name).Take(200), param, "unknown_part");
            }

            var names = J.StrList(p, "names");
            if (names.Count > 0)
            {
                var wanted = new HashSet<PartImportItem>(names.SelectMany(n => Named(n, "names")));
                foreach (var item in import.Items) item.Selected = wanted.Contains(item);
            }

            if (J.Get(p, "options") is { } given)
            {
                if (given is not JsonObject options) throw ApiException.BadParam("options", "expected {<part's name>: {…}}");
                foreach (var kv in options)
                    foreach (var item in Named(kv.Key, "options"))
                        Choose(item, kv.Value as JsonObject ?? throw ApiException.BadParam("options." + kv.Key, "expected an object"), "options." + kv.Key, import);
            }

            var log = new ImportLog();
            log.AddRange(import.Log.Issues);
            var leftOut = new JsonArray();
            void LeaveOut(PartImportItem item, string reason) => leftOut.Add(new JsonObject { ["name"] = item.Name, ["kind"] = item.Kind, ["file"] = Shown(item.File), ["reason"] = CatalogueEnglish.Say(reason) });
            if (names.Count == 0)
                foreach (var item in import.Items.Where(i => !i.Selected)) LeaveOut(item, WhyNot(item));

            var built = import.Build(log, (item, own) => LeaveOut(item, own.Issues.LastOrDefault(i => i.Severity == IssueSeverity.Error)?.Message ?? WhyNot(item)));
            var parts = new JsonArray();
            var kept = new List<CustomPart>();
            foreach (var (item, part) in built)
            {
                PartImportState state;
                try
                {
                    state = dry ? PartImport.StateOf(part, library) : PartImport.Bring(part, library);
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
                {
                    LeaveOut(item, Told.Of(ex).Turkish);
                    continue;
                }

                if (state != PartImportState.Refused) kept.Add(part);
                parts.Add(PartJson(item, part, dry ? null : library.FindPreset(part.Id), state));
            }

            // a footprint's name keeps its meaning: another one of that name comes under a name of its own
            var footprints = import.Footprints.Select(f => dry ? f.Id : ProjectFootprints.Bring(f)).ToList();
            var result = new JsonObject
            {
                ["files"] = import.Files, ["parts"] = parts, ["left_out"] = leftOut, ["footprints"] = J.Strs(footprints),
                ["errors"] = log.ErrorCount, ["warnings"] = log.WarningCount,
                ["issues"] = new JsonArray(log.Issues.Where(i => i.Severity != IssueSeverity.Info).Select(i => (JsonNode)new JsonObject
                {
                    ["severity"] = i.Severity == IssueSeverity.Error ? "error" : "warning", ["message"] = CatalogueEnglish.Say(i.Message),
                    ["file"] = i.File == null ? null : Shown(i.File), ["line"] = i.Line > 0 ? i.Line : null, ["item"] = i.Item
                }).ToArray())
            };
            if (dry) result["dry_run"] = true;
            if (to != null && !dry)
            {
                if (kept.Count == 0) throw ApiException.BadParam("out", "no part to write");
                var file = new PartLibraryFile { Name = Path.GetFileNameWithoutExtension(to), Author = "RobotWin", Parts = kept };
                file.Save(to);
                result["path"] = to;
            }

            return result;

            // a file as the client would name it: from the workspace
            string Shown(string file) => _host.Workspace is { } w && file.Length > 0 && Path.GetFullPath(file).StartsWith(Path.GetFullPath(w), StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(file).Substring(Path.GetFullPath(w).Length).TrimStart('/', '\\').Replace('\\', '/') : file;
        }

        /// <summary>A file another one names: inside the workspace like any other, or one of the 3D models KiCad installs.</summary>
        private bool MayRead(string file)
        {
            try
            {
                SafePath(file);
                return true;
            }
            catch (ApiException)
            {
                return PartModelFiles.KiCadModelFolders().Any(d => Path.GetFullPath(file).StartsWith(Path.GetFullPath(d).TrimEnd('/', '\\') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            }
        }

        private static string WhyNot(PartImportItem item) => item.Source switch
        {
            SpiceImportItem s => s.Log.Issues.LastOrDefault(i => i.Severity == IssueSeverity.Error)?.Message ?? s.StatusText,
            KiCadImportItem k => k.Symbol.Pins.Count == 0 ? "sembolün bacağı yok." : k.StatusText,
            FritzingPart f => f.Log.Issues.LastOrDefault(i => i.Severity == IssueSeverity.Error)?.Message ?? "parçada bağlantı noktası yok.",
            _ => "okunamadı"
        };

        /// <summary>What the import window lets one choose for a part.</summary>
        private static void Choose(PartImportItem item, JsonObject o, string at, PartImport import)
        {
            Dictionary<string, string> Pairs(string name)
            {
                if (J.Get(o, name) is not { } n) return new Dictionary<string, string>();
                if (n is not JsonObject map) throw ApiException.BadParam(at + "." + name, "expected {<pin>: name}");
                return map.ToDictionary(kv => kv.Key, kv => J.ReqStr(map, kv.Key));
            }

            switch (item.Source)
            {
                case KiCadImportItem k:
                {
                    ApiException.OnlyFields(o, at, "footprint", "own_pins", "pads");
                    if (J.Str(o, "footprint") is { } id)
                    {
                        k.Footprint = import.Footprints.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase)) ?? SpiceImportSession.ResolveFootprint(id)
                                      ?? throw ApiException.Missing("footprint", id, import.Footprints.Select(f => f.Id).Concat(FootprintLibrary.AllIds));
                        k.FootprintEmbedded = !FootprintLibrary.IsBuiltIn(k.Footprint.Id);
                        k.AutoPart?.Parameters.Remove("footprint");
                    }

                    if (J.Has(o, "own_pins"))
                    {
                        bool own = J.Bool(o, "own_pins", true);
                        if (!own && k.AutoPart == null) throw ApiException.BadParam(at + ".own_pins", "no model of the program's own fits this symbol; it comes with its own pins");
                        k.Mode = own ? KiCadPartMode.OwnPins : KiCadPartMode.Automatic;
                    }

                    foreach (var kv in Pairs("pads"))
                    {
                        if (k.Symbol.Pins.All(x => x.Number != kv.Key)) throw ApiException.Missing("pin", kv.Key, k.Symbol.Pins.Select(x => x.Number));
                        k.PadOverrides[kv.Key] = kv.Value;
                    }

                    break;
                }

                case SpiceImportItem s:
                {
                    ApiException.OnlyFields(o, at, "footprint", "pin_names");
                    if (J.Str(o, "footprint") is { } id)
                        s.FootprintId = SpiceImportSession.ResolveFootprint(id)?.Id ?? throw ApiException.Missing("footprint", id, FootprintLibrary.AllIds);
                    var names = Pairs("pin_names");
                    if (names.Count > 0 && s.Subcircuit == null) throw ApiException.BadParam(at + ".pin_names", "a .model has the pins of the part it is; a .subckt's can be named");
                    foreach (var kv in names)
                    {
                        string node = s.Subcircuit!.Pins.FirstOrDefault(x => string.Equals(x, kv.Key, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("pin", kv.Key, s.Subcircuit.Pins);
                        s.PinNames[node] = kv.Value;
                    }

                    break;
                }

                default:
                    throw ApiException.BadParam(at, "a " + item.Kind + " part comes as it is; KiCad symbols and SPICE models have options");
            }
        }

        private JsonNode PartJson(PartImportItem item, CustomPart part, PartPreset? preset, PartImportState state)
        {
            var model = part.Definition?.Model;
            // the footprint by the name the catalogue has it: another one may have had its name first
            string? known = state != PartImportState.Refused && preset != null && preset.Parameters.TryGetValue("footprint", out var k) && k.Length > 0 ? k : null;
            var fp = part.Footprint?.ToFootprint() ?? (part.Parameters.TryGetValue("footprint", out var id) ? SpiceImportSession.ResolveFootprint(id) : null);
            return new JsonObject
            {
                ["id"] = part.Id, ["name"] = part.Name, ["kind"] = item.Kind, ["file"] = item.File.Length > 0 ? Path.GetFileName(item.File) : null, ["state"] = state.ToString().ToLowerInvariant(),
                ["category"] = part.Category,
                ["pins"] = J.Strs(part.Definition?.Pins.Select(x => x.Name) ?? part.Module?.Ports.Select(x => x.Name) ?? _host.Library.Find(part.BasePartId)?.Pins.Select(x => x.Name) ?? Enumerable.Empty<string>()),
                ["footprint"] = known ?? fp?.Id ?? (part.Parameters.TryGetValue("footprint", out var named) ? named : null), ["pads"] = fp?.Pads.Count,
                // what the simulation knows of it: a part of the program's own, a subcircuit, a design, an FMU; null: its pins only carry nets
                ["model"] = part.Module != null ? "module" : model == null ? part.BasePartId : model.Kind switch
                {
                    UserModelKind.None => null, UserModelKind.BuiltIn => model.BuiltInPartId, var kind => kind.ToString().ToLowerInvariant()
                },
                ["model_3d"] = part.Model3D != null
            };
        }
    }
}
