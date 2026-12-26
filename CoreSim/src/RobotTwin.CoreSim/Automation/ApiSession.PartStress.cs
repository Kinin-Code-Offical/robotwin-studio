using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [fem-yukler] A part's static strength through the API, the same study the Part page runs: part.stress holds the part draft
    /// (model.new / model.open) by its faces or supports, puts any number of loads of any kind on it (a force, a pressure, a
    /// torque, a remote, a point or a bearing load, an acceleration, a spin) and gives its stress, displacement and safety, with
    /// what each load put on the mesh beside it (its nodal forces' total and moment). part.transient and
    /// part.frequency_response take the same loads.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartStressMethods()
        {
            Add("part.stress", "{object?, fixed?: string or array (a side: \"-x\", \"+y\" …; or its faces' numbers), fixtures?: [{faces: string or array, axes?=xyz, move?[x,y,z] mm (how far it takes them, in the small-displacement static study)}], supports?: [{faces: string or array, stiffness N/mm³, axis?}], loads?: [{kind: force|pressure|torque|remote|point|bearing|acceleration|spin, faces?: string or array, force?[x,y,z] N, pressure? MPa, torque?[x,y,z] N·m, acceleration?[x,y,z] m/s², rpm?, axis?: x|y|z|[x,y,z], at?[x,y,z] mm, radius? mm, case?} | {kind: bolt, faces: string or array, preload N | tightening N·m, head? mm, case?} | {kind: world, object, time? s, from? s, to? s, moments?=12}], gravity?=false, gravity_case?, combinations?: [{name?, factors: {<case>: number}}], material?: name, element_size?, large_displacement?=false, limits?=false, probe?[x,y,z] mm, field?=stress|displacement} → {max_stress MPa, stress_p98 MPa, safety_factor, max_displacement mm, yield MPa, split? (of a print or a wood: the largest share of what its layers or its grain bear; of glass, ceramic, concrete, acrylic: of what it bears pulled or pressed), along? (layers | grain: what gives first), brittle, worst mm, applied[{kind, force N, moment N·m, nodes, unbalanced?}], mesh{elements, nodes, element_size mm}, probe?{point mm, displacement mm, stress MPa}, cases?[{name, time? s, max_stress MPa, stress_p98 MPa, safety_factor, max_displacement mm, worst mm}], worst_case?, limits?{all, loads[{load, kind, factor, size}]}, notes, field?{name, nodes mm, values}}", p =>
            {
                var (mesh, study) = StressStudy(p);
                study.LargeDisplacement = J.Bool(p, "large_displacement", false);
                study.LoadLimits = J.Bool(p, "limits", false);
                CasesOf(p, study);
                var r = RunStudy(mesh, study);
                return StressJson(p, r);
            });
        }

        /// <summary>The part and the study the parameters describe: its material, mesh, holds and loads.</summary>
        private (PolyMesh Mesh, PartStudy Study) StressStudy(JsonObject? p)
        {
            var doc = ModelDraft;
            var o = J.Str(p, "object") is { } key ? FindModelObject(doc, key)
                : doc.Objects.FirstOrDefault(x => !x.IsReference) ?? throw ApiException.BadParam("object", "the draft has no part");
            var mesh = doc.WorldMesh(o);
            if (mesh.IsEmpty) throw ApiException.BadParam("object", "the part has no solid");
            var study = new PartStudy
            {
                Material = MaterialOf(p) ?? (string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material),
                ElementSize = J.Num(p, "element_size", 0, 1e5) ?? 0,
                Gravity = J.Bool(p, "gravity", false)
            };
            study.Of(o, axis => PartGrain.Turned(doc, o, axis));   // [katman-calisma] its infill, its layers
            HoldsOf(p, mesh, study);
            study.Loads.AddRange(LoadsOf(p, mesh, "case"));
            return (mesh, study);
        }

        /// <summary>What holds the part: <c>fixed</c> faces, <c>fixtures</c> and <c>supports</c>.</summary>
        private static void HoldsOf(JsonObject? p, PolyMesh mesh, PartStudy study)
        {
            if (J.Get(p, "fixed") is { } held) study.Fixtures.Add(new StudyFixture { Faces = Faces(mesh, held, "fixed") });
            foreach (var (item, name) in Items(p, "fixtures"))
            {
                ApiException.OnlyFields(item, name, "faces", "axes", "move");
                string axes = (J.Str(item, "axes") ?? "xyz").Trim().ToLowerInvariant();
                if (axes.Length == 0 || axes.Any(c => "xyz".IndexOf(c) < 0)) throw ApiException.BadParam(name + ".axes", "the axes held: xyz, x, yz …");
                study.Fixtures.Add(new StudyFixture { Faces = Faces(mesh, J.Get(item, "faces"), name + ".faces"), X = axes.Contains('x'), Y = axes.Contains('y'), Z = axes.Contains('z') });
                if (J.Get(item, "move") == null) continue;   // [fem-yer-degistirme]
                var move = Point(item, "move") ?? throw ApiException.BadParam(name + ".move", "how far it takes the faces: [x, y, z] mm");
                if (move.X != 0 && !axes.Contains('x') || move.Y != 0 && !axes.Contains('y') || move.Z != 0 && !axes.Contains('z')) throw ApiException.BadParam(name + ".move", "only along the axes it holds (" + axes + ")");
                (study.Fixtures[^1].MoveX, study.Fixtures[^1].MoveY, study.Fixtures[^1].MoveZ) = (move.X, move.Y, move.Z);
                study.Fixtures[^1].Displaces = true;
            }

            foreach (var (item, name) in Items(p, "supports"))
            {
                ApiException.OnlyFields(item, name, "faces", "stiffness", "axis");
                string axis = (J.Str(item, "axis") ?? string.Empty).Trim().ToLowerInvariant();
                if (axis.Length > 0 && axis != "x" && axis != "y" && axis != "z") throw ApiException.BadParam(name + ".axis", "x, y or z (left out: every way)");
                study.Supports.Add(new StudySupport { Faces = Faces(mesh, J.Get(item, "faces"), name + ".faces"), Stiffness = J.Num(item, "stiffness") ?? throw ApiException.BadParam(name + ".stiffness", "N/mm³"), Axis = axis });
            }
        }

        /// <summary>A study's loads: the list <c>loads</c>, and before them the single force given as <c>load</c> (its faces) and <c>force</c> (required when there is no list).</summary>
        private void PutLoads(JsonObject? p, PolyMesh mesh, PartStudy study, params string[] also)
        {
            study.Loads.AddRange(LoadsOf(p, mesh, also));
            if (study.Loads.Count > 0 && J.Get(p, "load") == null && J.Get(p, "force") == null) return;
            var faces = Faces(mesh, J.Get(p, "load"), "load");
            var force = Point(p!, "force") ?? throw ApiException.BadParam("force", "the load: [x, y, z] N");
            if (force.Length <= 0) throw ApiException.BadParam("force", "a load that is not zero");
            var dir = force.Normalized();
            study.Loads.Insert(0, new StudyLoad { Faces = faces, Kind = StudyLoad.Force, Magnitude = force.Length, X = dir.X, Y = dir.Y, Z = dir.Z });
        }

        /// <summary>The node a long study reads: the one nearest <c>probe</c>, else the first loaded faces' middle, else the one that moved most.</summary>
        private static int ReadNode(JsonObject? p, PolyMesh mesh, PartStudy study, PartStudyResult r)
        {
            var faces = study.Loads.Select(l => l.Faces).FirstOrDefault(f => f.Count > 0);
            var probe = Point(p ?? new JsonObject(), "probe") ?? (faces != null ? faces.Select(mesh.FaceCenter).Aggregate(Vec3.Zero, (a, b) => a + b) / faces.Count : (Vec3?)null);
            return probe is { } at ? Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - at * 0.001).Length).First() : Enumerable.Range(0, r.Nodes.Length).OrderByDescending(r.DisplacementAt).First();
        }

        /// <summary>The load cases and their combinations: on where a load names its case or a combination is given.</summary>
        private static void CasesOf(JsonObject? p, PartStudy study)
        {
            if (J.Str(p, "gravity_case") is { } weight) study.GravityCase = weight;
            foreach (var (item, name) in Items(p, "combinations"))
            {
                ApiException.OnlyFields(item, name, "name", "factors");
                if (!(J.Get(item, "factors") is JsonObject factors) || factors.Count == 0) throw ApiException.BadParam(name + ".factors", "{case: factor, …}");
                var c = new StudyCombination();
                foreach (var kv in factors)
                {
                    if (!study.Cases().Contains(kv.Key)) throw ApiException.BadParam(name + ".factors." + kv.Key, "a load case of the study: " + string.Join(", ", study.Cases()));
                    if (!(kv.Value is JsonValue v && v.TryGetValue(out double k)) || !J.IsFinite(k)) throw ApiException.BadParam(name + ".factors." + kv.Key, "a number");
                    c.Factors.Add(new StudyCaseFactor { Case = kv.Key, Factor = k });
                }

                c.Name = J.Str(item, "name") ?? string.Join(" + ", c.Factors.Select(f => f.Factor.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + "·" + f.Case));
                study.Combinations.Add(c);
            }

            study.LoadCases = study.Combinations.Count > 0 || study.Cases().Count > 1;
        }

        private static IEnumerable<(JsonObject Item, string Name)> Items(JsonObject? p, string name)
        {
            if (J.Get(p, name) is not { } node) yield break;
            if (!(node is JsonArray list)) throw ApiException.BadParam(name, "a list of objects");
            for (int i = 0; i < list.Count; i++) yield return (list[i] as JsonObject ?? throw ApiException.BadParam(name + "[" + i + "]", "an object"), name + "[" + i + "]");
        }

        /// <summary>The loads of a strength study given as <c>loads</c>: each by its kind and that kind's own fields.</summary>
        private List<StudyLoad> LoadsOf(JsonObject? p, PolyMesh mesh, params string[] also) => Items(p, "loads").Select(x => LoadOf(x.Item, x.Name, mesh, also)).ToList();

        /// <summary>The loads a part carried in the last analysis.run: {kind: world, object, time? | from?, to?, moments?}.</summary>
        private StudyLoad WorldLoadOf(JsonObject item, string name, PolyMesh mesh, string[] also)
        {
            ApiException.OnlyFields(item, name, new[] { "kind", "object", "time", "from", "to", "moments" }.Concat(also).ToArray());
            var run = AnalysisOrThrow();
            string key = J.Str(item, "object") ?? throw ApiException.BadParam(name + ".object", "the part's object in the world (an id or a name)");
            var parts = StudyWorldLoad.Parts(run);
            var found = parts.Where(x => string.Equals(x.Id, key, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0)
                throw ApiException.BadParam(name + ".object", "a part whose loads the last analysis.run recorded (its stress: [id]): " + (parts.Count > 0 ? string.Join(", ", parts.Select(x => x.Id)) : "none"));
            var o = (R as WorldRunner)?.World.Find(found[0].Id) ?? throw ApiException.Missing("object", key);
            var origin = StudyWorldLoad.Origin(((WorldRunner)R!).Geometry.GeometryOf(o), mesh) ?? throw ApiException.BadParam(name + ".object", "its size in the world is not the part's");
            double? time = J.Num(item, "time"), from = J.Num(item, "from"), to = J.Num(item, "to");
            var load = StudyWorldLoad.Of(run, o.Id, origin, time, from ?? double.NegativeInfinity, to ?? double.PositiveInfinity, (int)(J.Num(item, "moments", 1, 200) ?? 12))
                       ?? throw ApiException.BadParam(name + (from != null ? ".from" : ".to"), "no recorded moment there");
            if (also.Contains("case") && J.Str(item, "case") is { } loadCase) load.Case = loadCase;
            return load;
        }

        private StudyLoad LoadOf(JsonObject item, string name, PolyMesh mesh, string[] also)
        {
            string kind = (J.Str(item, "kind") ?? "force").Trim().ToLowerInvariant();
            if (kind == "world") return WorldLoadOf(item, name, mesh, also);
            string[] own = kind switch
            {
                "force" or "bearing" => new[] { "faces", "force" },
                "pressure" => new[] { "faces", "pressure" },
                "torque" => new[] { "faces", "torque" },
                "remote" => new[] { "faces", "force", "at" },
                "point" => new[] { "faces", "force", "at", "radius" },
                "acceleration" => new[] { "acceleration" },
                "spin" => new[] { "rpm", "axis", "at" },
                "bolt" => new[] { "faces", "preload", "tightening", "head" },
                _ => throw ApiException.BadParam(name + ".kind", "force, pressure, torque, remote, point, bearing, bolt, acceleration, spin or world")
            };
            ApiException.OnlyFields(item, name, own.Append("kind").Concat(also).ToArray());
            var load = new StudyLoad
            {
                Kind = kind switch
                {
                    "pressure" => StudyLoad.Pressure, "torque" => StudyLoad.Torque, "remote" => StudyLoad.Remote, "point" => StudyLoad.Point, "bearing" => StudyLoad.Bearing,
                    "acceleration" => StudyLoad.Acceleration, "spin" => StudyLoad.Spin, "bolt" => StudyLoad.Bolt, _ => StudyLoad.Force
                }
            };
            if (own.Contains("faces") && (kind != "point" || J.Get(item, "faces") != null)) load.Faces = Faces(mesh, J.Get(item, "faces"), name + ".faces");
            if (own.Contains("at") && J.Vec(item, "at") is { } at) load.At = new[] { at.X, at.Y, at.Z };
            else if (kind is "remote" or "point") throw ApiException.BadParam(name + ".at", "where it acts: [x, y, z] mm, in the part's frame");
            if (also.Contains("case") && J.Str(item, "case") is { } loadCase) load.Case = loadCase;
            if (own.Contains("radius")) load.Radius = J.Num(item, "radius", 0, 1e6) ?? 0;
            if (kind == "pressure")
            {
                load.Magnitude = (J.Num(item, "pressure") ?? throw ApiException.BadParam(name + ".pressure", "MPa, positive pushing on the faces")) * 1e6;
                return load;
            }

            if (kind == "bolt")
            {
                // [civata-onyuk] its clamping force, or the torque it is tightened with: F = T/(K·d)
                double? preload = J.Num(item, "preload"), torque = J.Num(item, "tightening");
                if (preload == null == (torque == null)) throw ApiException.BadParam(name + ".preload", "the bolt's clamping force (N), or tightening (N·m), one of them");
                load.Radius = (J.Num(item, "head", 0, 1e6) ?? 0) / 2;
                var hole = RoundWall.Of(mesh, load.Faces) ?? throw ApiException.BadParam(name + ".faces", "the round wall of the bolt's hole");
                load.Magnitude = preload ?? torque!.Value / (StudyLoad.NutFactor * StudyLoad.BoltDiameter(hole.Radius));
                if (!(load.Magnitude > 0)) throw ApiException.BadParam(name + (preload != null ? ".preload" : ".tightening"), "positive");
                return load;
            }

            Vec3 along;
            if (kind == "spin")
            {
                load.Magnitude = J.Num(item, "rpm") ?? throw ApiException.BadParam(name + ".rpm", "rev/min");
                along = J.Get(item, "axis") switch
                {
                    null => Vec3.UnitZ,
                    JsonArray _ => J.Vec(item, "axis")!.Value,
                    JsonValue v when v.TryGetValue(out string? s) => (s ?? "").Trim().ToLowerInvariant() switch
                    {
                        "x" => Vec3.UnitX, "y" => Vec3.UnitY, "z" => Vec3.UnitZ, _ => throw ApiException.BadParam(name + ".axis", "x, y, z or [x, y, z]")
                    },
                    _ => throw ApiException.BadParam(name + ".axis", "x, y, z or [x, y, z]")
                };
                if (along.Length < 1e-12) throw ApiException.BadParam(name + ".axis", "a direction, not zero");
            }
            else
            {
                string field = kind is "torque" or "acceleration" ? kind : "force";
                along = J.Vec(item, field) ?? throw ApiException.BadParam(name + "." + field, kind == "torque" ? "[x, y, z] N·m" : kind == "acceleration" ? "[x, y, z] m/s²" : "[x, y, z] N");
                if (along.Length <= 0) throw ApiException.BadParam(name + "." + field, "a load that is not zero");
                load.Magnitude = along.Length;
            }

            var dir = along.Normalized();
            (load.X, load.Y, load.Z) = (dir.X, dir.Y, dir.Z);
            return load;
        }

        private static string LoadKindName(string kind) => kind switch
        {
            StudyLoad.Pressure => "pressure", StudyLoad.Torque => "torque", StudyLoad.Remote => "remote", StudyLoad.Point => "point", StudyLoad.Bearing => "bearing",
            StudyLoad.Acceleration => "acceleration", StudyLoad.Spin => "spin", StudyLoad.World => "world", StudyLoad.Bolt => "bolt", _ => "force"
        };

        /// <summary>Runs a study, its refusals as the API's.</summary>
        private static PartStudyResult RunStudy(PolyMesh mesh, PartStudy study)
        {
            var check = PartStudyRunner.Check(mesh, study);
            if (!check.Ready) throw ApiException.BadParam(study.Loads.Count == 0 && !study.Gravity ? "loads" : "fixed", CatalogueEnglish.Say(check.Errors[0]));
            try
            {
                return PartStudyRunner.Run(mesh, study);
            }
            catch (InvalidOperationException ex)
            {
                throw ApiException.BadParam("element_size", Told.Of(ex).English);
            }
        }

        private static JsonArray Mm(Vec3 v) => J.Arr(new[] { v.X * 1000, v.Y * 1000, v.Z * 1000 });

        private static JsonObject StressJson(JsonObject? p, PartStudyResult r)
        {
            int worst = Array.IndexOf(r.VonMises, r.MaxVonMises);
            var result = new JsonObject
            {
                ["max_stress"] = r.MaxVonMises / 1e6, ["stress_p98"] = r.P98 / 1e6, ["safety_factor"] = J.N(r.MinSafetyFactor), ["max_displacement"] = r.MaxDisplacement * 1000,
                ["yield"] = r.Yield / 1e6, ["material"] = r.Material, ["split"] = r.Split > 0 ? J.N(r.Split) : null, ["along"] = r.SplitsFirst && !r.Brittle ? r.Layered ? "layers" : "grain" : null, ["brittle"] = r.Brittle, ["worst"] = Mm(r.Nodes[Math.Max(0, worst)]),
                ["applied"] = new JsonArray(r.Applied.Select(a => (JsonNode?)new JsonObject
                {
                    ["kind"] = LoadKindName(a.Kind), ["force"] = J.Arr(new[] { a.Force.X, a.Force.Y, a.Force.Z }), ["moment"] = J.Arr(new[] { a.Moment.X, a.Moment.Y, a.Moment.Z }), ["nodes"] = a.Nodes
                }).ToArray()),
                ["holds"] = new JsonArray(r.Holds.Select(f => (JsonNode?)J.Arr(new[] { f.X, f.Y, f.Z })).ToArray()),   // [fem-yer-degistirme]
                ["mesh"] = new JsonObject { ["elements"] = r.Elements, ["nodes"] = r.Nodes.Length, ["element_size"] = r.ElementSize * 1000 },
                ["notes"] = J.Said(r.Notes)
            };
            if (r.Cases.Count > 0)
            {
                result["cases"] = new JsonArray(r.Cases.Select(c => (JsonNode?)new JsonObject
                {
                    ["name"] = c.Name, ["max_stress"] = c.MaxVonMises / 1e6, ["stress_p98"] = c.P98 / 1e6, ["safety_factor"] = J.N(c.MinSafetyFactor), ["max_displacement"] = c.MaxDisplacement * 1000,
                    ["worst"] = Mm(r.Nodes[Math.Max(0, Array.IndexOf(c.VonMises, c.MaxVonMises))])
                }).ToArray());
                result["worst_case"] = r.Cases[r.WorstCase].Name;
            }

            for (int i = 0; i < r.Applied.Count; i++)
                if (!double.IsNaN(r.Applied[i].Unbalanced)) result["applied"]![i]!["unbalanced"] = r.Applied[i].Unbalanced;
            for (int i = 0; i < r.Cases.Count; i++)
                if (!double.IsNaN(r.Cases[i].Time)) result["cases"]![i]!["time"] = r.Cases[i].Time;
            if (!double.IsNaN(r.LimitFactor))
                result["limits"] = new JsonObject
                {
                    ["all"] = J.N(r.LimitFactor),
                    ["loads"] = new JsonArray(r.Limits.Select(l => (JsonNode?)new JsonObject
                    {
                        ["load"] = l.Load, ["kind"] = LoadKindName(l.Kind), ["factor"] = J.N(l.Factor), ["size"] = J.N(l.Kind == StudyLoad.Pressure ? l.Magnitude / 1e6 : l.Magnitude)
                    }).ToArray())
                };
            if (Point(p ?? new JsonObject(), "probe") is { } probe)
            {
                int node = Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - probe * 0.001).Length).First();
                result["probe"] = new JsonObject
                {
                    ["point"] = Mm(r.Nodes[node]), ["displacement"] = J.Arr(new[] { r.Displacement[3 * node] * 1000, r.Displacement[3 * node + 1] * 1000, r.Displacement[3 * node + 2] * 1000 }),
                    ["stress"] = r.VonMises[node] / 1e6
                };
            }

            if (J.Str(p, "field") is { } field)
            {
                double[] values = field switch
                {
                    "stress" => r.VonMises.Select(s => s / 1e6).ToArray(),
                    "displacement" => Enumerable.Range(0, r.Nodes.Length).Select(i => r.DisplacementAt(i) * 1000).ToArray(),
                    _ => throw ApiException.BadParam("field", "stress or displacement")
                };
                result["field"] = new JsonObject { ["name"] = field, ["nodes"] = new JsonArray(r.Nodes.Select(n => (JsonNode?)Mm(n)).ToArray()), ["values"] = J.Arr(values) };
            }

            return result;
        }
    }
}
