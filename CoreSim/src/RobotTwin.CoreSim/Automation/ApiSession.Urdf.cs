using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[urdf-yaz] A robot of the loaded world written as a robot description (Formats/UrdfExport.cs).</summary>
    public sealed partial class ApiSession
    {
        private void AddUrdfExportMethods()
        {
            Add("world.export_urdf", "{path? (.urdf), object?, name?, root_link?, package?} → {path?, urdf?, object, root_link, links, joints, parts[{id, link}], files[], notes[]} — the parts joined to an object (without one: to what stands on the ground, or to the part most is joined to) as a ROS robot description, as they stand at the start: shapes, masses, inertias, joints with their limits, damping, friction and motors. With a path the file and its meshes/ are written; without one the text comes back, its shapes boxes, cylinders and balls", p =>
            {
                var w = WorldOnly("world.export_urdf");
                string? path = J.Str(p, "path") is { } given ? SafePath(given, ".urdf") : null;
                var options = new UrdfExportOptions
                {
                    Root = J.Str(p, "object") is { } root ? w.ResolveObject(root) : null, Name = J.Str(p, "name") ?? string.Empty, RootLink = J.Str(p, "root_link") ?? string.Empty,
                    Package = J.Str(p, "package") ?? string.Empty, Meshes = path != null
                };
                UrdfExportResult made;
                try
                {
                    made = UrdfExport.Export(w.World, w.Geometry.GeometryOf, options);
                }
                catch (InvalidDataException ex)
                {
                    throw new ApiException(ApiException.Unsupported, Told.Of(ex).English, "no_robot", "object");
                }

                var result = new JsonObject();
                if (path != null)
                {
                    string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
                    if (made.Meshes.Count > 0) Directory.CreateDirectory(Path.Combine(folder, "meshes"));
                    foreach (var (file, bytes) in made.Meshes.Select(kv => (kv.Key, kv.Value))) File.WriteAllBytes(Path.Combine(folder, file.Replace('/', Path.DirectorySeparatorChar)), bytes);
                    File.WriteAllText(path, made.Xml);
                    result["path"] = path;
                }
                else
                {
                    result["urdf"] = made.Xml;
                }

                result["object"] = made.RootPart.Id;
                result["root_link"] = made.Root;
                result["links"] = made.Links;
                result["joints"] = made.Joints;
                result["parts"] = new JsonArray(made.LinkOf.Select(kv => (JsonNode)new JsonObject { ["id"] = kv.Key, ["link"] = kv.Value }).ToArray());
                result["files"] = new JsonArray(made.Meshes.Keys.Select(x => (JsonNode)x).ToArray());
                result["notes"] = new JsonArray(made.Notes.Select(x => (JsonNode)CatalogueEnglish.Say(x)).ToArray());
                return result;
            });
        }
    }
}
