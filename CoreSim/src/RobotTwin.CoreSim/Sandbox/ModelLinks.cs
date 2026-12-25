using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [l4-l5] A part modelled on the Part page lives in a Montaj or a world linked to its model: each of the model's parts
    /// (a root object with what is parented under it) is a body of its own there, keyed by the model's id and the part's
    /// (<see cref="WorldObject.ModelSource"/>), remembering the model's file and when it was taken from it. When the model
    /// changes, its parts are brought up to date where they stand: their own origin stays put (and with it the joints,
    /// bolts and cables made on them), their shape, mass, material and colour follow the model.
    /// </summary>
    public static class ModelLinks
    {
        /// <summary>One part of a model as a body: its mesh about its box (centred, resting on z = 0), where that box sits in the model, its own origin in that frame, its mass and look.</summary>
        public sealed class Part
        {
            public MeshModel Mesh { get; set; } = new MeshModel();
            public Vec3 Frame { get; set; }
            public Vec3 Origin { get; set; }
            public string Material { get; set; } = "PLA";
            public double MassKg { get; set; }
            public double Infill { get; set; }
            public string? Grain { get; set; }   // [katman-calisma] the way its layers or its fibres run, where it was given one
            public string? Color { get; set; }
        }

        /// <summary>The key a model's part is known by in a world.</summary>
        public static string KeyOf(ModelDocument doc, ModelObject root) => doc.Uid + "/" + root.Id;

        /// <summary>A model's part as a body (null when it has nothing to show).</summary>
        public static Part? PartOf(ModelDocument doc, ModelObject root)
        {
            var set = doc.WithDescendants(new[] { root }).Where(o => o.Visible || o == root).ToList();
            var mesh = ModelOps.ToMeshModel(doc, set, root.Name);
            if (mesh.Vertices.Count == 0) return null;
            var b = mesh.Bounds;
            var frame = new Vec3((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2, b.Min.Z);
            mesh.Translate(-frame);
            var stats = ModelMeasure.Total(doc, set);
            var heaviest = set.OrderByDescending(o => ModelMeasure.Of(doc, o).VolumeMm3).First();
            return new Part
            {
                Mesh = mesh, Frame = frame, Origin = doc.WorldMatrix(root).Translation * 0.001 - frame, Material = heaviest.Material,
                MassKg = Math.Round(stats.MassG / 1000, 6), Infill = heaviest.Infill, Color = heaviest.Color, Grain = PartGrain.InTheModel(doc, heaviest),
            };
        }

        /// <summary>
        /// A part laid on a world object: its shape, mass and look, its origin kept where it stood (the object moved by as much
        /// as the box moved about it), and the link to the model's file and the moment it was read.
        /// </summary>
        public static void Apply(WorldObject wo, Part part, string name, string? modelPath)
        {
            if (wo.ModelOrigin is { Length: 3 } old)
            {
                var delta = new Vec3(old[0], old[1], old[2]) - part.Origin;
                var shift = wo.Pose.Orientation.Rotate(delta);
                wo.Pose.X += shift.X;
                wo.Pose.Y += shift.Y;
                wo.Pose.Z += shift.Z;
            }

            wo.Mesh = part.Mesh.ToEmbedded();
            wo.MeshName = name;
            wo.ModelOrigin = new[] { part.Origin.X, part.Origin.Y, part.Origin.Z };
            wo.Material = part.Material;
            wo.MassKg = part.MassKg;
            wo.Infill = Modeling.ModelMaterials.Get(part.Material).Printed ? part.Infill : 1;   // [montaj-ortami] infill is a print's: a metal part is solid
            wo.Color = part.Color;
            if (part.Grain != null) wo.Parameters[WorldPhysics.GrainKey] = part.Grain;
            if (modelPath != null)
            {
                wo.ModelPath = Path.GetFullPath(modelPath);
                wo.ModelStamp = File.Exists(modelPath) ? File.GetLastWriteTimeUtc(modelPath).Ticks : 0;
            }
        }

        /// <summary>
        /// The world's parts of <paramref name="doc"/> brought up to date from it, each where it stands; the names of those whose
        /// part is gone from the model (left as they are). The number updated.
        /// </summary>
        public static int Refresh(WorldDocument world, ModelDocument doc, string? modelPath, List<string>? gone = null)
        {
            if (string.IsNullOrEmpty(doc.Uid)) return 0;
            int n = 0;
            string prefix = doc.Uid + "/";
            foreach (var wo in world.Objects.Where(o => o.ModelSource != null && o.ModelSource.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                string id = wo.ModelSource!.Substring(prefix.Length);
                var root = doc.Objects.FirstOrDefault(o => o.Id == id);
                if (root == null || PartOf(doc, root) is not { } part)
                {
                    gone?.Add(wo.Name);
                    continue;
                }

                Apply(wo, part, root.Name, modelPath);
                n++;
            }

            return n;
        }

        /// <summary>The world's parts whose model file changed since they were taken from it.</summary>
        public static List<WorldObject> Stale(WorldDocument world) =>
            world.Objects.Where(o => o.ModelSource != null && !string.IsNullOrEmpty(o.ModelPath) && File.Exists(o.ModelPath)
                                     && File.GetLastWriteTimeUtc(o.ModelPath).Ticks > o.ModelStamp).ToList();

        /// <summary>
        /// Every stale part of the world brought up to date from its model's file (each file read once); the number updated.
        /// A file that cannot be read is skipped.
        /// </summary>
        public static int RefreshStale(WorldDocument world)
        {
            int n = 0;
            foreach (var path in Stale(world).Select(o => o.ModelPath!).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                try
                {
                    n += Refresh(world, ModelDocument.Load(path), path);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
                {
                }
            }

            return n;
        }
    }
}
