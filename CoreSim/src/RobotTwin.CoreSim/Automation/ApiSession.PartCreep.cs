using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sunme] A part's creep through the API (docs/gelistirici/tasarim/sunme-calismasi.md): part.creep holds the load on the
    /// part draft for a number of hours under a Norton–Bailey law given in the call (A for MPa and hours by default, or SI),
    /// set up as part.transient's (the material, the faces held, the loaded faces, the mesh), and gives the read point's
    /// displacement, stress and creep strain at each moment, the part's largest of each, and if asked one moment's field.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartCreepMethods()
        {
            Add("part.creep", "{object?, fixed, load, force[x,y,z] N, material?, element_size?, A, n, m?=0, units?=MPa-h|SI, q? kJ/mol, reference_c?, celsius?=20, hours, frames?=20, probe?[x,y,z] mm, field?=displacement|stress|creep_strain, at? h} → {times h, probe mm, displacement mm, stress MPa, creep_strain, max{displacement, stress, creep_strain}, notes, field?{name, at, nodes mm, values}}", p =>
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

                var law = CreepLawOf(p);
                var study = new PartStudy
                {
                    Kind = PartStudy.Creep,
                    Material = MaterialOf(p) ?? (string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material),
                    ElementSize = J.Num(p, "element_size") ?? 0,
                    CreepLaw = law
                };
                study.Fixtures.Add(new StudyFixture { Faces = fixedFaces });
                var dir = force.Normalized();
                study.Loads.Add(new StudyLoad { Faces = loadFaces, Kind = StudyLoad.Force, Magnitude = force.Length, X = dir.X, Y = dir.Y, Z = dir.Z });
                var check = PartStudyRunner.Check(mesh, study);
                if (!check.Ready) throw ApiException.BadParam("fixed", check.Errors[0]);
                var r = PartStudyRunner.Run(mesh, study);

                // the read point: the one given, or the loaded faces' middle
                var probe = (Point(p!, "probe") ?? loadFaces.Select(mesh.FaceCenter).Aggregate(Vec3.Zero, (a, b) => a + b) * (1.0 / loadFaces.Count)) * 0.001;
                int node = Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - probe).Length).First();
                int frames = r.CreepTimes.Length;
                var result = new JsonObject
                {
                    ["times"] = J.Arr(r.CreepTimes.Select(t => t / 3600)),
                    ["probe"] = J.Arr(new[] { r.Nodes[node].X * 1000, r.Nodes[node].Y * 1000, r.Nodes[node].Z * 1000 }),
                    ["displacement"] = J.Arr(r.DisplacementHistory(node).Select(u => u * 1000)),
                    ["stress"] = J.Arr(r.StressHistory(node).Select(s => s / 1e6)),
                    ["creep_strain"] = J.Arr(r.CreepStrainHistory(node)),
                    ["max"] = new JsonObject
                    {
                        ["displacement"] = J.Arr(Enumerable.Range(0, frames).Select(k => Enumerable.Range(0, r.Nodes.Length).Max(i => r.CreepDisplacementAt(k, i)) * 1000)),
                        ["stress"] = J.Arr(r.CreepVonMises.Select(v => v.Max() / 1e6)),
                        ["creep_strain"] = J.Arr(r.CreepStrain.Select(v => v.Max()))
                    },
                    ["material"] = r.Material,
                    ["notes"] = new JsonArray(r.Notes.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray())
                };

                if (J.Str(p, "field") is { } field)
                {
                    double at = J.Num(p, "at") ?? law.Hours;
                    int k = Enumerable.Range(0, frames).OrderBy(i => Math.Abs(r.CreepTimes[i] / 3600 - at)).First();
                    double[] values = field switch
                    {
                        "displacement" => Enumerable.Range(0, r.Nodes.Length).Select(i => r.CreepDisplacementAt(k, i) * 1000).ToArray(),
                        "stress" => r.CreepVonMises[k].Select(s => s / 1e6).ToArray(),
                        "creep_strain" => (double[])r.CreepStrain[k].Clone(),
                        _ => throw ApiException.BadParam("field", "displacement, stress or creep_strain")
                    };
                    result["field"] = new JsonObject
                    {
                        ["name"] = field,
                        ["at"] = r.CreepTimes[k] / 3600,
                        ["nodes"] = new JsonArray(r.Nodes.Select(n => (JsonNode?)J.Arr(new[] { n.X * 1000, n.Y * 1000, n.Z * 1000 })).ToArray()),
                        ["values"] = J.Arr(values)
                    };
                }

                return result;
            });
        }

        /// <summary>The call's creep law and time, each value checked with what it should be.</summary>
        private static StudyCreep CreepLawOf(JsonObject? p)
        {
            double a = J.Num(p, "A") ?? throw ApiException.BadParam("A", "the creep law's coefficient A (> 0)");
            double n = J.Num(p, "n") ?? throw ApiException.BadParam("n", "the creep law's stress exponent n (≥ 1)");
            double m = J.Num(p, "m") ?? 0;
            string units = J.Str(p, "units") ?? "MPa-h";
            if (!(a > 0) || !double.IsFinite(a)) throw ApiException.BadParam("A", "a coefficient above 0");
            if (!(n >= 1) || !double.IsFinite(n)) throw ApiException.BadParam("n", "a stress exponent of 1 or more");
            if (!(m > -1 && m <= 0)) throw ApiException.BadParam("m", "a time exponent with −1 < m ≤ 0");
            if (units != "MPa-h" && units != "SI") throw ApiException.BadParam("units", "MPa-h (A for MPa and hours) or SI (A for Pa and seconds)");
            double q = J.Num(p, "q") ?? 0;
            double? reference = J.Num(p, "reference_c");
            if (!(q >= 0) || !double.IsFinite(q)) throw ApiException.BadParam("q", "an activation energy of 0 or more (kJ/mol)");
            if (q > 0 && reference == null) throw ApiException.BadParam("reference_c", "the temperature A was measured at (°C), needed with q");
            double celsius = J.Num(p, "celsius") ?? 20;
            if (!(celsius > -StudyCreep.ZeroCelsius) || !double.IsFinite(celsius)) throw ApiException.BadParam("celsius", "a temperature above −273.15 °C");
            double hours = J.Num(p, "hours") ?? throw ApiException.BadParam("hours", "how long the load is held (h)");
            if (!(hours > 0) || !double.IsFinite(hours)) throw ApiException.BadParam("hours", "a duration above 0 (h)");
            int frames = J.Int(p, "frames") ?? 20;
            if (frames < 1 || frames > 200) throw ApiException.BadParam("frames", "1 … 200 moments");
            return new StudyCreep
            {
                A = units == "SI" ? a : StudyCreep.FromMegapascalHours(a, n, m), N = n, M = m,
                ActivationEnergy = q * 1000, ReferenceCelsius = reference, Celsius = celsius, Hours = hours, Frames = frames
            };
        }
    }
}
