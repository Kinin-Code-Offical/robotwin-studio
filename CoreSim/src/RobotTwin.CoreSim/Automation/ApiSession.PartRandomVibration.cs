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
    /// [yorulma-omur] A part shaken randomly at its held faces through the API (docs/gelistirici/tasarim/test-api-0.14-kalan.md,
    /// 3): part.random_vibration takes the base acceleration's PSD (g²/Hz) along an axis and gives the input's g_rms, the modes
    /// used, the RMS von Mises stress (1σ and 3σ) and the fatigue life by Dirlik at the worst point, and if asked a field.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartRandomVibrationMethods()
        {
            Add("part.random_vibration", "{object?, fixed: string or array (a side: \"-x\", \"+y\" …; or its faces' numbers), psd: [[hz, g2_per_hz]…], axis: x|y|z|[x,y,z], material?: name, modes?=20, damping?=0.02, element_size?, field?: rms|life} → {grms, frequencies Hz, mass_shares, rms_mpa, sigma3_mpa, life_h, worst{point mm, life_h, rms_mpa}, highest{point mm, rms_mpa}, material, notes, field?{name, nodes mm, values}}", p =>
            {
                var doc = ModelDraft;
                var o = J.Str(p, "object") is { } key ? FindModelObject(doc, key)
                    : doc.Objects.FirstOrDefault(x => !x.IsReference) ?? throw ApiException.BadParam("object", "the draft has no part");
                var mesh = doc.WorldMesh(o);
                if (mesh.IsEmpty) throw ApiException.BadParam("object", "the part has no solid");
                var fixedFaces = Faces(mesh, J.Get(p, "fixed"), "fixed");
                if (!(J.Get(p, "psd") is JsonArray rows) || rows.Count < 2) throw ApiException.BadParam("psd", "at least two points [hz, g²/Hz]");
                var psd = new List<(double, double)>();
                for (int i = 0; i < rows.Count; i++)
                {
                    if (!(rows[i] is JsonArray row) || row.Count != 2 || !(row[0] is JsonValue fv && fv.TryGetValue(out double f)) || !(row[1] is JsonValue gv && gv.TryGetValue(out double g)))
                        throw ApiException.BadParam("psd[" + i + "]", "[hz, g²/Hz]");
                    if (!(f > 0) || !(g >= 0) || !double.IsFinite(f) || !double.IsFinite(g)) throw ApiException.BadParam("psd[" + i + "]", "a frequency above 0 and a density of 0 or more");
                    if (i > 0 && f <= psd[i - 1].Item1) throw ApiException.BadParam("psd[" + i + "]", "frequencies rising");
                    psd.Add((f, g));
                }

                Vec3 axis = J.Get(p, "axis") switch
                {
                    JsonValue v when v.TryGetValue(out string? s) => (s ?? "").Trim().ToLowerInvariant() switch
                    {
                        "x" => Vec3.UnitX, "y" => Vec3.UnitY, "z" => Vec3.UnitZ, _ => throw ApiException.BadParam("axis", "x, y, z or [x, y, z]")
                    },
                    JsonArray _ => Point(p!, "axis") ?? Vec3.UnitZ,
                    null => Vec3.UnitZ,
                    _ => throw ApiException.BadParam("axis", "x, y, z or [x, y, z]")
                };
                if (axis.Length < 1e-9) throw ApiException.BadParam("axis", "a direction, not zero");
                int modes = J.Int(p, "modes") ?? 20;
                if (modes < 1 || modes > 100) throw ApiException.BadParam("modes", "1 … 100");
                double damping = J.Num(p, "damping", 1e-4, 0.5) ?? 0.02;

                // the same study the Part page runs (PartStudy.RandomVibration)
                var dir = axis.Normalized();
                var study = new PartStudy
                {
                    Kind = PartStudy.RandomVibration, Material = MaterialOf(p) ?? (string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material),
                    ElementSize = J.Num(p, "element_size", 0, 1e5) ?? 0, Damping = damping,
                    Random = new StudyRandom { Psd = psd.Select(x => new StudyPsdPoint(x.Item1, x.Item2)).ToList(), Axis = "custom", X = dir.X, Y = dir.Y, Z = dir.Z, Modes = modes },
                };
                study.Of(o, axis => PartGrain.Turned(doc, o, axis));   // [katman-calisma] its infill, its layers
                study.Fixtures.Add(new StudyFixture { Faces = fixedFaces });
                var check = PartStudyRunner.Check(mesh, study);
                if (!check.Ready) throw ApiException.BadParam("fixed", CatalogueEnglish.Say(check.Errors[0]));
                var r = PartStudyRunner.Run(mesh, study);

                JsonArray Mm(Vec3 v) => J.Arr(new[] { v.X * 1000, v.Y * 1000, v.Z * 1000 });
                double worst = r.LifeHours[r.WorstNode];
                var result = new JsonObject
                {
                    ["grms"] = J.N(r.Grms), ["frequencies"] = J.Arr(r.Modes), ["mass_shares"] = J.Arr(r.MassShares),
                    ["rms_mpa"] = J.N(r.RmsStress[r.HighestNode] / 1e6), ["sigma3_mpa"] = J.N(3 * r.RmsStress[r.HighestNode] / 1e6),
                    ["life_h"] = double.IsFinite(worst) ? J.N(worst) : null,
                    ["worst"] = new JsonObject { ["point"] = Mm(r.Nodes[r.WorstNode]), ["life_h"] = double.IsFinite(worst) ? J.N(worst) : null, ["rms_mpa"] = J.N(r.RmsStress[r.WorstNode] / 1e6) },
                    ["highest"] = new JsonObject { ["point"] = Mm(r.Nodes[r.HighestNode]), ["rms_mpa"] = J.N(r.RmsStress[r.HighestNode] / 1e6) },
                    ["material"] = r.Material,
                    ["notes"] = J.Said(r.Notes.Skip(1))
                };
                if (J.Str(p, "field") is { } field)
                {
                    double[] values = field switch
                    {
                        "rms" => r.RmsStress.Select(s => s / 1e6).ToArray(),
                        "life" => r.LifeHours.Select(h => double.IsFinite(h) ? h : -1).ToArray(),
                        _ => throw ApiException.BadParam("field", "rms or life")
                    };
                    result["field"] = new JsonObject { ["name"] = field, ["nodes"] = new JsonArray(r.Nodes.Select(n => (JsonNode)Mm(n)).ToArray()), ["values"] = J.Arr(values) };
                }

                return result;
            });
        }
    }
}
