using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kirilma-mekanigi] A crack in the part draft through the API (docs/gelistirici/tasarim/test-api-0.14-kalan.md, 1):
    /// part.crack solves the part as part.creep sets it up (its held faces, its loaded faces, its force, its material) with
    /// a crack cut into it, and gives K_I, K_II, K_III, J, the equivalent K against K_IC and, under load cycles, the crack's
    /// growth by Paris's law to K_IC.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartCrackMethods()
        {
            Add("part.crack", "{object?, fixed: string or array (a side: \"-x\", \"+y\" …; or its faces' numbers) | fixtures: [{faces: string or array, axes?=xyz, move?[x,y,z] mm}], supports?: [{faces: string or array, stiffness N/mm³, axis?}], load: string or array & force[x,y,z] N | loads: [as part.stress] (not acceleration, spin, world), material?: name, element_size?, crack: {point[x,y,z] mm (where it opens on the surface; a surface crack's middle), normal[x,y,z], front[x,y,z], length_mm (depth), surface_length_mm? (a semi-elliptical surface crack's length on the surface)}, k_ic? MPa√m, cycles?: {delta_force N | swing (0–1 of the loads), paris_c? m/cycle, paris_m?, threshold? MPa√m}} → {k_i, k_ii, k_iii, k_eq, k_ic, safety MPa√m, j J/m², front_mm, element_mm, curve[{length_mm, k}], growth?[{cycles, length_mm}], cycles_to_failure?, critical_length_mm?, notes}", p =>
            {
                var doc = ModelDraft;
                var o = J.Str(p, "object") is { } key ? FindModelObject(doc, key)
                    : doc.Objects.FirstOrDefault(x => !x.IsReference) ?? throw ApiException.BadParam("object", "the draft has no part");
                var mesh = doc.WorldMesh(o);
                if (mesh.IsEmpty) throw ApiException.BadParam("object", "the part has no solid");
                var study = new PartStudy { Kind = PartStudy.Crack, ElementSize = J.Num(p, "element_size", 0, 1e5) ?? 0 };
                HoldsOf(p, mesh, study);   // [fem-yukler] the loads part.stress takes, those that act on its surface
                PutLoads(p, mesh, study);
                double top = study.Loads.Sum(l => Math.Abs(l.Magnitude));   // what K is per, and the swing's whole
                if (!(J.Get(p, "crack") is JsonObject c)) throw ApiException.BadParam("crack", "{point [x, y, z] mm, normal, front, length_mm}");
                var crack = new CrackSpec
                {
                    Point = Point(c, "point") ?? throw ApiException.BadParam("crack.point", "where the crack opens on the surface: [x, y, z] mm"),
                    Normal = Point(c, "normal") ?? throw ApiException.BadParam("crack.normal", "the crack plane's normal [x, y, z]"),
                    Front = Point(c, "front") ?? throw ApiException.BadParam("crack.front", "the front's direction [x, y, z]"),
                    LengthMm = J.Num(c, "length_mm", 1e-3, 1e5) ?? throw ApiException.BadParam("crack.length_mm", "the crack's length (mm)"),
                    SurfaceLengthMm = J.Num(c, "surface_length_mm", 1e-3, 1e5) ?? 0,
                };
                if (crack.Normal.Length < 1e-9 || crack.Front.Length < 1e-9) throw ApiException.BadParam("crack", "a normal and a front that are not zero");
                if (Math.Abs(crack.Normal.Normalized().Dot(crack.Front.Normalized())) > 0.999) throw ApiException.BadParam("crack.front", "a front across the normal, not along it");

                string material = MaterialOf(p) ?? (string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material);
                var mat = StructuralMaterial.For(material);
                // the same study the Part page runs (PartStudy.Crack)
                var setup = new StudyCrack
                {
                    Point = new[] { crack.Point.X, crack.Point.Y, crack.Point.Z }, Normal = new[] { crack.Normal.X, crack.Normal.Y, crack.Normal.Z },
                    Front = new[] { crack.Front.X, crack.Front.Y, crack.Front.Z }, LengthMm = crack.LengthMm,
                    SurfaceLengthMm = crack.SurfaceLengthMm > 0 ? crack.SurfaceLengthMm : (double?)null, ToughnessMpa = J.Num(p, "k_ic", 1e-3, 1e4),
                };
                if (J.Get(p, "cycles") is { } cyc)
                {
                    if (!(cyc is JsonObject co)) throw ApiException.BadParam("cycles", "{delta_force N | swing, paris_c?, paris_m?, threshold?}");
                    bool forces = study.Loads.All(l => l.Kind is StudyLoad.Force or StudyLoad.Remote or StudyLoad.Point or StudyLoad.Bearing);
                    double df = J.Num(co, "swing", 1e-9, 1) * top ?? (forces ? J.Num(co, "delta_force", 1e-9, 1e12) : null)
                                ?? throw ApiException.BadParam(forces ? "cycles.delta_force" : "cycles.swing", forces ? "the force's swing in a cycle (N), or swing, its share of the loads (0–1)" : "the swing's share of the loads (0–1): they are not all forces");
                    if (df > top * (1 + 1e-9)) throw ApiException.BadParam("cycles.delta_force", "a swing no larger than the force (its top)");
                    setup.DeltaForce = df;
                    setup.ParisC = J.Num(co, "paris_c", 1e-30, 1);
                    setup.ParisM = J.Num(co, "paris_m", 0.5, 20);
                    setup.ThresholdMpa = J.Num(co, "threshold", 0, 1e4);
                    if (!((setup.ParisC ?? mat.ParisC) > 0) || !((setup.ParisM ?? mat.ParisM) > 0))
                        throw ApiException.BadParam("cycles.paris_c", "the material has no Paris law: give paris_c (m/cycle for ΔK in MPa√m) and paris_m");
                }

                (study.Material, study.CrackSetup) = (material, setup);
                var check = PartStudyRunner.Check(mesh, study);
                if (!check.Ready) throw ApiException.BadParam("fixed", check.Errors[0]);

                PartStudyResult r;
                try
                {
                    r = PartStudyRunner.Run(mesh, study);
                }
                catch (ArgumentException ex)
                {
                    throw ApiException.BadParam("crack", Told.Of(ex).English);
                }
                catch (InvalidOperationException ex)
                {
                    throw ApiException.BadParam("element_size", Told.Of(ex).English);
                }

                static JsonNode? M(double v) => double.IsFinite(v) ? JsonValue.Create(v / 1e6) : null;
                var result = new JsonObject
                {
                    ["k_i"] = M(r.KI), ["k_ii"] = M(r.KII), ["k_iii"] = M(r.KIII), ["k_eq"] = M(r.KEquivalent),
                    ["k_ic"] = M(r.Toughness), ["safety"] = double.IsFinite(r.CrackSafety) ? J.N(r.CrackSafety) : null, ["j"] = J.N(r.J),
                    ["front_mm"] = J.N(r.CrackFrontMm),
                    ["front"] = r.CrackFrontPhi.Length > 0 ? new JsonArray(r.CrackFrontPhi.Select((x, k) => (JsonNode)new JsonObject { ["phi_deg"] = J.N(x), ["k"] = J.N(r.CrackFrontK[k] / 1e6) }).ToArray()) : null, ["element_mm"] = J.N(r.ElementSize * 1000), ["material"] = mat.Name,
                    ["curve"] = new JsonArray(r.CrackCurveMm.Select((x, k) => (JsonNode)new JsonObject { ["length_mm"] = J.N(x), ["k"] = J.N(r.CrackCurveK[k] / 1e6) }).ToArray()),
                    ["notes"] = new JsonArray(r.Notes.Skip(1).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray())
                };
                if (setup.DeltaForce != null)
                {
                    result["growth"] = new JsonArray(r.GrowthCycles.Select((x, k) => (JsonNode)new JsonObject { ["cycles"] = J.N(x), ["length_mm"] = J.N(r.GrowthMm[k]) }).ToArray());
                    result["cycles_to_failure"] = double.IsFinite(r.CyclesToFailure) ? J.N(r.CyclesToFailure) : null;
                    result["critical_length_mm"] = double.IsFinite(r.CriticalLengthMm) ? J.N(r.CriticalLengthMm) : null;
                }

                return result;
            });
        }
    }
}
