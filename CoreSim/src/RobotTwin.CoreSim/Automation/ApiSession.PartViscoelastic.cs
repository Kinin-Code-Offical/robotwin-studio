using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sunme] A part of a linear viscoelastic material under a load held from t = 0 (docs/gelistirici/tasarim/test-api-0.14-kalan.md,
    /// 5): its relaxation modulus a Prony series given in the call, its Poisson's ratio the material's. One material, one
    /// load: the correspondence principle makes the answer exact, u(t) = u_elastic(E)·E·J(t), J the series' creep
    /// compliance (<see cref="PronySeries.CreepCompliance"/>) and the elastic answer the part study's.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartViscoelasticMethods()
        {
            Add("part.viscoelastic", "{object?, fixed, load, force[x,y,z] N, material? (its Poisson's ratio), element_size?, prony: {e_inf_mpa, arms: [[e_mpa, tau_s]…]}, seconds | hours, frames?=20, probe?[x,y,z] mm} → {times s, probe mm, displacement mm, compliance 1/MPa, relaxation MPa, instant_mpa, long_term_mpa, notes}", p =>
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
                if (!(J.Get(p, "prony") is JsonObject pr)) throw ApiException.BadParam("prony", "{e_inf_mpa, arms: [[e_mpa, tau_s]…]}");
                double eInf = J.Num(pr, "e_inf_mpa", 0, 1e7) ?? throw ApiException.BadParam("prony.e_inf_mpa", "the long-term modulus (MPa, 0 for a fluid)");
                var series = new PronySeries(eInf * 1e6);
                if (!(J.Get(pr, "arms") is JsonArray arms) || arms.Count == 0) throw ApiException.BadParam("prony.arms", "at least one arm [e_mpa, tau_s]");
                for (int i = 0; i < arms.Count; i++)
                {
                    if (!(arms[i] is JsonArray a) || a.Count != 2 || !(a[0] is JsonValue ev && ev.TryGetValue(out double e)) || !(a[1] is JsonValue tv && tv.TryGetValue(out double tau)) || !(e > 0) || !(tau > 0))
                        throw ApiException.BadParam("prony.arms[" + i + "]", "[e_mpa > 0, tau_s > 0]");
                    series.Arm(e * 1e6, tau);
                }

                double seconds = J.Num(p, "seconds", 1e-9, 1e12) ?? (J.Num(p, "hours", 1e-12, 1e9) is { } h ? h * 3600 : throw ApiException.BadParam("seconds", "how long the load is held (seconds or hours)"));
                int frames = J.Int(p, "frames") ?? 20;
                if (frames < 1 || frames > 200) throw ApiException.BadParam("frames", "1 … 200");

                string material = MaterialOf(p) ?? (string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material);
                var study = new PartStudy { Kind = PartStudy.Static, Material = material, ElementSize = J.Num(p, "element_size") ?? 0 };
                study.Fixtures.Add(new StudyFixture { Faces = fixedFaces });
                var dir = force.Normalized();
                study.Loads.Add(new StudyLoad { Faces = loadFaces, Kind = StudyLoad.Force, Magnitude = force.Length, X = dir.X, Y = dir.Y, Z = dir.Z });
                var check = PartStudyRunner.Check(mesh, study);
                if (!check.Ready) throw ApiException.BadParam("fixed", check.Errors[0]);
                var r = PartStudyRunner.Run(mesh, study);
                double eMat = StructuralMaterial.For(material).E;

                var probe = (Point(p!, "probe") ?? loadFaces.Select(mesh.FaceCenter).Aggregate(Vec3.Zero, (a, b) => a + b) * (1.0 / loadFaces.Count)) * 0.001;
                int node = Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - probe).Length).First();
                double elastic = r.DisplacementAt(node);   // m, at the material's own modulus
                // the moments: 0, then log-spaced from a thousandth of the time to all of it
                var times = new double[frames + 1];
                for (int k = 1; k <= frames; k++) times[k] = frames == 1 ? seconds : seconds / 1000 * Math.Pow(1000, (k - 1) / (double)(frames - 1));
                var j = series.CreepCompliance(times);
                return new JsonObject
                {
                    ["times"] = J.Arr(times),
                    ["probe"] = J.Arr(new[] { r.Nodes[node].X * 1000, r.Nodes[node].Y * 1000, r.Nodes[node].Z * 1000 }),
                    ["displacement"] = J.Arr(j.Select(x => elastic * eMat * x * 1000)),
                    ["compliance"] = J.Arr(j.Select(x => x * 1e6)),
                    ["relaxation"] = J.Arr(times.Select(t => series.Relaxation(t) / 1e6)),
                    ["instant_mpa"] = J.N(series.Instant / 1e6), ["long_term_mpa"] = J.N(series.LongTerm / 1e6),
                    ["notes"] = new JsonArray((JsonNode)("The material's Poisson's ratio (" + material + ") with the series' moduli; the load held from t = 0."))
                };
            });
        }
    }
}
