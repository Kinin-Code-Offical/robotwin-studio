using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-cad] What a part can be made from, read before it is made (model.library: every shape, part and hole size with its
    /// measures, their ranges and the sizes to pick from), and parts made elsewhere brought into the draft (model.import: a mesh,
    /// or a STEP, IGES or BREP file through the Open CASCADE bridge) or taken out as a solid (model.export .step).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddModelLibraryMethods()
        {
            Add("model.library", "{search?} → {shapes[{kind, name, name_en, params[{key, name, name_en, unit, default, min, max, choices?, choices_en?}], sketch?}], parts[{template, name, category, about, name_en, category_en, about_en, material, params[]}], holes[{size, clearance, tap_drill, counterbore, countersink, insert}], relations[]} — the shapes, parts and dimensions model.edit, model.feature and model.sketch take", ModelLibrary);
            Add("model.import", "{path, name?, at? [x,y,z], units?: mm|cm|m|inch, deflection_mm?} → {id, faces, closed, size, volume_mm3, repaired} — brings a mesh (.stl, .obj, .ply, .dae) or CAD file (.step, .stp, .iges, .igs, .brep) into the draft as an object", ModelImport);
        }

        private static JsonArray ParamsJson(IEnumerable<ParamSpec> specs) => new JsonArray(specs.Select(s =>
        {
            var j = new JsonObject { ["key"] = s.Key, ["name"] = s.Label, ["name_en"] = CatalogueEnglish.Of(s.Label), ["unit"] = s.Unit, ["default"] = J.N(s.Default), ["min"] = J.N(s.Min), ["max"] = J.N(s.Max) };
            if (s.Integer) j["whole"] = true;
            if (s.Choices != null)
            {
                j["choices"] = J.Strs(s.Choices.Select(c => c.Name));
                j["choices_en"] = J.Strs(s.Choices.Select(c => CatalogueEnglish.Of(c.Name)));
            }

            return (JsonNode)j;
        }).ToArray());

        private static JsonNode ModelLibrary(JsonObject? p)
        {
            string find = (J.Str(p, "search") ?? "").Trim();
            bool Match(params string[] words) => find.Length == 0 || words.Any(w => w.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0 || CatalogueEnglish.Find(w)?.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0);
            var shapes = new JsonArray();
            foreach (var k in ApiShapes.Where(k => Match(k.ToString(), PrimitiveSchema.Name(k))))
            {
                var j = new JsonObject { ["kind"] = k.ToString().ToLowerInvariant(), ["name"] = PrimitiveSchema.Name(k), ["name_en"] = CatalogueEnglish.Of(PrimitiveSchema.Name(k)), ["params"] = ParamsJson(PrimitiveSchema.For(k)) };
                if (k is PrimitiveKind.Extrude or PrimitiveKind.Revolve or PrimitiveKind.Loft or PrimitiveKind.Sweep or PrimitiveKind.Wrap or PrimitiveKind.Boundary) j["sketch"] = true;
                shapes.Add(j);
            }

            var parts = new JsonArray();
            foreach (var t in RobotParts.All.Where(t => Match(t.Id, t.Name, t.Category, t.Description)))
                parts.Add(new JsonObject
                {
                    ["template"] = t.Id, ["name"] = t.Name, ["category"] = t.Category, ["about"] = t.Description, ["name_en"] = CatalogueEnglish.Of(t.Name), ["category_en"] = CatalogueEnglish.Of(t.Category), ["about_en"] = CatalogueEnglish.Of(t.Description), ["material"] = t.Material, ["params"] = ParamsJson(t.Params)
                });
            var holes = new JsonArray();
            foreach (var s in HoleWizard.Sizes.Where(s => Match(s.Name)))
                holes.Add(new JsonObject
                {
                    ["size"] = s.Name, ["clearance"] = J.Arr(new[] { s.Close, s.Normal, s.Loose }), ["tap_drill"] = s.TapDrill, ["counterbore"] = J.Arr(new[] { s.Counterbore, s.CounterboreDepth }),
                    ["countersink"] = s.Countersink, ["insert"] = s.InsertDia > 0 ? J.Arr(new[] { s.InsertDia, s.InsertDepth }) : null
                });
            return new JsonObject
            {
                ["shapes"] = shapes, ["parts"] = parts, ["holes"] = holes,
                ["relations"] = new JsonArray(Relations.Select(kv => (JsonNode)new JsonObject { ["kind"] = kv.Key, ["takes"] = Takes(kv.Value), ["dimension"] = IsDimension(kv.Value) }).ToArray())
            };
        }

        private JsonNode ModelImport(JsonObject? p)
        {
            string path = SafePath(J.ReqStr(p, "path"), PartModelFiles.MeshExtensions.Concat(PartModelFiles.CadExtensions).ToArray());
            if (!File.Exists(path)) throw ApiException.Missing("file", path);
            bool cad = PartModelFiles.IsCad(path);
            MeshModel mesh;
            try
            {
                if (cad)
                {
                    if (J.Has(p, "units")) throw ApiException.BadParam("units", "a CAD file carries its own");
                    if (!OcctBridge.Available) throw new ApiException(ApiException.Unsupported, "STEP, IGES and BREP files are read through Open CASCADE, which is not here: " + OcctBridge.LoadError, "unsupported");
                    mesh = OcctBridge.Read(path, J.Num(p, "deflection_mm", 0.001, 10) ?? 0);
                }
                else
                {
                    // without a unit given, the one the file names (what model.export writes), else its format's own: mm for STL, m for OBJ and PLY
                    string? unit = J.Str(p, "units")?.Trim().ToLowerInvariant();
                    double scale = unit switch { null => 1, "mm" => 0.001, "cm" => 0.01, "m" => 1, "inch" or "in" => 0.0254, _ => throw ApiException.Missing("units", unit, new[] { "mm", "cm", "m", "inch" }) };
                    mesh = unit != null && (Path.GetExtension(path).ToLowerInvariant() is ".stl" or ".obj" or ".ply") ? MeshModel.Load(path, new MeshLoadOptions { Units = MeshUnits.Meter }) : PartModelFiles.LoadMesh(path);
                    if (unit != null) mesh.Scale(scale);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is FormatException || ex is NotSupportedException || ex is IOException)
            {
                throw ApiException.BadParam("path", Path.GetFileName(path) + " could not be read: " + Told.Of(ex).English);
            }

            if (mesh.TriangleCount == 0) throw ApiException.BadParam("path", Path.GetFileName(path) + " has no surface in it");
            return ModelChange(doc =>
            {
                var poly = ModelOps.FromImported(mesh, out var repair);
                var o = ModelOps.AddMesh(doc, poly, J.Str(p, "name") ?? Path.GetFileNameWithoutExtension(path));
                if (Point(p!, "at") is { } at) o.Transform.Position = at;
                var b = poly.Bounds;
                return new JsonObject
                {
                    ["id"] = o.Id, ["name"] = o.Name, ["faces"] = poly.Faces.Count, ["closed"] = poly.IsClosed, ["size"] = J.Arr(new[] { b.Size.X, b.Size.Y, b.Size.Z }),
                    ["volume_mm3"] = J.N(Math.Abs(poly.Volume())), ["repaired"] = repair.Summary(x => x)
                };
            });
        }

        private static JsonNode ExportStep(ModelDocument doc, List<ModelObject> objects, string path)
        {
            var step = new StepWriter(string.IsNullOrWhiteSpace(doc.Title) ? "RobotWin" : doc.Title);
            foreach (var o in objects)
            {
                if (o.IsReference) continue;
                step.Add(doc.WorldMesh(o), o.Name, o.Color);
            }

            if (step.Solids == 0) throw ApiException.BadParam("objects", "nothing solid to write");
            step.Save(path);
            return new JsonObject { ["path"] = path, ["solids"] = step.Solids, ["faces"] = step.Faces, ["curved"] = step.Curved, ["open"] = J.Strs(step.Open) };
        }
    }
}
