using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [mesh-bolge] A model's regions through the API: the faces picked as a flexible band (triangles of the model's mesh),
    /// its material, thickness and damping (region.set), and how the physics builds them: the rigid pieces, each band
    /// measured from its faces with its stiffness, and the regions it could not use (region.list).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddRegionMethods()
        {
            Add("region.list", "{id} → {id, name, triangles, regions:[{name, faces[], flexible, material, thickness_m, damping}], pieces:[{triangles, volume_m3}], bands:[{region, triangles, thickness_m, length_m, width_m, axis, pivot_m, material, stiffness_nm_per_rad, yield_fold_deg, tear_fold_deg}], problems[]} — bir modelin bölgeleri ve fiziğin onları nasıl kurduğu", p =>
            {
                var w = WorldOnly("region.list");
                var (o, mesh) = RegionModel(w.World, J.ReqStr(p, "id"));
                return Regions(o, mesh);
            });
            Add("region.set", "{id, regions:[{name?, faces:[triangle], flexible?, material?, thickness_m?, damping?}]} → region.list'in yanıtı — modelin bölgelerini değiştirir (boş liste siler); dünya baştan kurulur", p =>
            {
                if (!(R is WorldRunner)) throw new ApiException(ApiException.Unsupported, "region.set needs a world (load one first)", "unsupported", null);
                var w = (WorldRunner)R;
                string key = J.ReqStr(p, "id");
                var doc = WorldDocument.FromJsonStrict(w.World.ToJson());   // a copy: a request that fails leaves the world as it was
                var (o, mesh) = RegionModel(doc, key);
                if (!(J.Get(p, "regions") is JsonArray list)) throw ApiException.BadParam("regions", "expected a list of regions (empty to remove them)");
                if (list.Count > 256) throw ApiException.BadParam("regions", "at most 256 regions");
                var regions = new List<MeshRegion>();
                for (int i = 0; i < list.Count; i++)
                {
                    string at = "regions[" + i + "]";
                    if (!(list[i] is JsonObject r)) throw ApiException.BadParam(at, "expected a region (an object)");
                    if (!(J.Get(r, "faces") is JsonArray faces) || faces.Count == 0) throw ApiException.BadParam(at + ".faces", "expected the region's triangles (indices into the model's mesh)");
                    var picked = new List<int>();
                    for (int k = 0; k < faces.Count; k++)
                    {
                        double f = J.Item(faces, k, at + ".faces");
                        if (f != Math.Floor(f) || f < 0 || f >= mesh.TriangleCount)
                            throw ApiException.BadParam(at + ".faces[" + k + "]", "a triangle of the model, 0 … " + (mesh.TriangleCount - 1));
                        picked.Add((int)f);
                    }

                    string? material = J.Str(r, "material");
                    if (material != null && !StructuralMaterial.IsKnown(material)) throw ApiException.BadParam(at + ".material", "not a known material");
                    regions.Add(new MeshRegion
                    {
                        Name = J.Str(r, "name") ?? "bölge " + (i + 1),
                        Faces = picked.Distinct().OrderBy(f => f).ToList(),
                        Flexible = J.Bool(r, "flexible", true),
                        Material = material,
                        Thickness = J.Num(r, "thickness_m", 0, 1) ?? 0,
                        Damping = J.Num(r, "damping", 0, 1) ?? 0.02,
                    });
                }

                o.Regions = regions.Count > 0 ? regions : null;
                // built again from its start with the load's own settings, as world.edit does
                var load = (JsonObject)(_loadParams?.DeepClone() ?? new JsonObject());
                foreach (var name in new[] { "path", "example", "geometry", "sensors" }) load.Remove(name);
                load["world_json"] = doc.ToJson();
                Load(load);
                var again = (WorldRunner)R;
                var (now, nowMesh) = RegionModel(again.World, o.Id);
                return Regions(now, nowMesh);
            });
        }

        /// <summary>A model of the world with its mesh, by id or name.</summary>
        private (WorldObject Object, MeshModel Mesh) RegionModel(WorldDocument world, string key)
        {
            var o = world.Find(key) ?? world.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
            if (o == null || o.Kind != WorldObjectKind.Model || o.Mesh == null) throw ApiException.Missing("model", key);
            try
            {
                return (o, MeshModel.FromEmbedded(o.Mesh));
            }
            catch (FormatException)
            {
                throw ApiException.BadParam("id", "the model's mesh cannot be read");
            }
        }

        /// <summary>A model's regions and the pieces and bands the physics builds from them (the model's own frame, m).</summary>
        private static JsonObject Regions(WorldObject o, MeshModel mesh)
        {
            var layout = WorldPhysics.RegionLayout(o, mesh);
            const double deg = 180 / Math.PI;
            return new JsonObject
            {
                ["id"] = o.Id, ["name"] = o.Name, ["triangles"] = mesh.TriangleCount,
                ["regions"] = new JsonArray((o.Regions ?? new List<MeshRegion>()).Select(r => (JsonNode)new JsonObject
                {
                    ["name"] = r.Name, ["faces"] = new JsonArray(r.Faces.Select(f => (JsonNode)f).ToArray()), ["flexible"] = r.Flexible,
                    ["material"] = r.Material, ["thickness_m"] = J.N(r.Thickness), ["damping"] = J.N(r.Damping),
                }).ToArray()),
                ["pieces"] = new JsonArray(layout.Pieces.Select(x => (JsonNode)new JsonObject { ["triangles"] = x.Triangles.Length, ["volume_m3"] = J.N(x.Volume) }).ToArray()),
                ["bands"] = new JsonArray(layout.Bands.Select(b =>
                {
                    var m = StructuralMaterial.For(string.IsNullOrWhiteSpace(b.Region.Material) ? WorldPhysics.PhysicsMaterialOf(o) : b.Region.Material);
                    double k = m.E * b.Width * Math.Pow(b.Thickness, 3) / (12 * b.Length);
                    return (JsonNode)new JsonObject
                    {
                        ["region"] = b.Region.Name, ["triangles"] = b.Triangles.Length, ["pieces"] = new JsonArray(b.A, b.B),
                        ["thickness_m"] = J.N(b.Thickness), ["length_m"] = J.N(b.Length), ["width_m"] = J.N(b.Width),
                        ["axis"] = J.V(b.Axis), ["pivot_m"] = J.V(b.Pivot), ["material"] = m.Name, ["stiffness_nm_per_rad"] = J.N(k),
                        ["yield_fold_deg"] = J.N(2 * b.Length * (m.Yield / m.E) / b.Thickness * deg), ["tear_fold_deg"] = J.N(2 * b.Length * m.Elongation / b.Thickness * deg),
                    };
                }).ToArray()),
                ["problems"] = J.Strs(layout.Problems.Select(x => x.English)),
            };
        }
    }
}
