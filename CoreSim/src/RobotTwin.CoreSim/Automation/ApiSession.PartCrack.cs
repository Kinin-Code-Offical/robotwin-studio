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
            Add("part.crack", "{object?, fixed, load, force[x,y,z] N, material?, element_size?, crack: {point[x,y,z] mm (where it opens on the surface), normal[x,y,z], front[x,y,z], length_mm}, k_ic? MPa√m, cycles?: {delta_force N, paris_c? m/cycle, paris_m?, threshold? MPa√m}} → {k_i, k_ii, k_iii, k_eq, k_ic, safety MPa√m, j J/m², front_mm, element_mm, curve[{length_mm, k}], growth?[{cycles, length_mm}], cycles_to_failure?, critical_length_mm?, notes}", p =>
            {
                var doc = ModelDraft;
                var o = J.Str(p, "object") is { } key ? FindModelObject(doc, key)
                    : doc.Objects.FirstOrDefault(x => !x.IsReference) ?? throw ApiException.BadParam("object", "the draft has no part");
                var mesh = doc.WorldMesh(o);
                if (mesh.IsEmpty) throw ApiException.BadParam("object", "the part has no solid");
                var fixedFaces = Faces(mesh, J.Get(p, "fixed"), "fixed");
                var loadFaces = Faces(mesh, J.Get(p, "load"), "load");
                var force = Point(p!, "force") ?? throw ApiException.BadParam("force", "the load: [x, y, z] N");
                if (force.Length <= 0) throw ApiException.BadParam("force", "a load that is not zero");
                if (!(J.Get(p, "crack") is JsonObject c)) throw ApiException.BadParam("crack", "{point [x, y, z] mm, normal, front, length_mm}");
                var crack = new CrackSpec
                {
                    Point = Point(c, "point") ?? throw ApiException.BadParam("crack.point", "where the crack opens on the surface: [x, y, z] mm"),
                    Normal = Point(c, "normal") ?? throw ApiException.BadParam("crack.normal", "the crack plane's normal [x, y, z]"),
                    Front = Point(c, "front") ?? throw ApiException.BadParam("crack.front", "the front's direction [x, y, z]"),
                    LengthMm = J.Num(c, "length_mm", 1e-3, 1e5) ?? throw ApiException.BadParam("crack.length_mm", "the crack's length (mm)")
                };
                if (crack.Normal.Length < 1e-9 || crack.Front.Length < 1e-9) throw ApiException.BadParam("crack", "a normal and a front that are not zero");
                if (Math.Abs(crack.Normal.Normalized().Dot(crack.Front.Normalized())) > 0.999) throw ApiException.BadParam("crack.front", "a front across the normal, not along it");

                string material = MaterialOf(p) ?? (string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material);
                var mat = StructuralMaterial.For(material);
                var study = new PartStudy { Material = material, ElementSize = J.Num(p, "element_size") ?? 0 };
                study.Fixtures.Add(new StudyFixture { Faces = fixedFaces });
                var dir = force.Normalized();
                study.Loads.Add(new StudyLoad { Faces = loadFaces, Kind = StudyLoad.Force, Magnitude = force.Length, X = dir.X, Y = dir.Y, Z = dir.Z });
                var check = PartStudyRunner.Check(mesh, study);
                if (!check.Ready) throw ApiException.BadParam("fixed", check.Errors[0]);

                double toughness = J.Num(p, "k_ic", 1e-3, 1e4) is { } k ? k * 1e6 : mat.FractureToughness;
                CrackCycles? cycles = null;
                if (J.Get(p, "cycles") is { } cyc)
                {
                    if (!(cyc is JsonObject co)) throw ApiException.BadParam("cycles", "{delta_force N, paris_c?, paris_m?, threshold?}");
                    double df = J.Num(co, "delta_force", 1e-9, 1e12) ?? throw ApiException.BadParam("cycles.delta_force", "the force's swing in a cycle (N)");
                    if (df > force.Length * (1 + 1e-9)) throw ApiException.BadParam("cycles.delta_force", "a swing no larger than the force (its top)");
                    double cParis = J.Num(co, "paris_c", 1e-30, 1) ?? mat.ParisC;
                    double mParis = J.Num(co, "paris_m", 0.5, 20) ?? mat.ParisM;
                    if (!(cParis > 0) || !(mParis > 0)) throw ApiException.BadParam("cycles.paris_c", "the material has no Paris law: give paris_c (m/cycle for ΔK in MPa√m) and paris_m");
                    double th = J.Num(co, "threshold", 0, 1e4) is { } t ? t * 1e6 : double.IsNaN(mat.ThresholdDeltaK) ? 0 : mat.ThresholdDeltaK;
                    cycles = new CrackCycles { DeltaForce = df, ParisC = cParis, ParisM = mParis, Threshold = th };
                }

                PartCrackResult r;
                try
                {
                    r = PartCrack.Run(mesh, study, crack, toughness, cycles);
                }
                catch (ArgumentException ex)
                {
                    throw ApiException.BadParam("crack", ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    throw ApiException.BadParam("element_size", ex.Message);
                }

                static JsonNode? M(double v) => double.IsFinite(v) ? JsonValue.Create(v / 1e6) : null;
                var result = new JsonObject
                {
                    ["k_i"] = M(r.KI), ["k_ii"] = M(r.KII), ["k_iii"] = M(r.KIII), ["k_eq"] = M(r.KEquivalent),
                    ["k_ic"] = M(r.Toughness), ["safety"] = double.IsFinite(r.Safety) ? J.N(r.Safety) : null, ["j"] = J.N(r.J),
                    ["front_mm"] = J.N(r.FrontLengthMm), ["element_mm"] = J.N(r.ElementSizeMm), ["material"] = mat.Name,
                    ["curve"] = new JsonArray(r.Curve.Select(x => (JsonNode)new JsonObject { ["length_mm"] = J.N(x.LengthMm), ["k"] = J.N(x.KPerNewton * force.Length / 1e6) }).ToArray()),
                    ["notes"] = new JsonArray(r.Notes.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray())
                };
                if (cycles != null)
                {
                    result["growth"] = new JsonArray(r.Growth.Select(x => (JsonNode)new JsonObject { ["cycles"] = J.N(x.Cycles), ["length_mm"] = J.N(x.LengthMm) }).ToArray());
                    result["cycles_to_failure"] = double.IsFinite(r.CyclesToFailure) ? J.N(r.CyclesToFailure) : null;
                    result["critical_length_mm"] = double.IsFinite(r.CriticalLengthMm) ? J.N(r.CriticalLengthMm) : null;
                }

                return result;
            });
        }
    }
}
