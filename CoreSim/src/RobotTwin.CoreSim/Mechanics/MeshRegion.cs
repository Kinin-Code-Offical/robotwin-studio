using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [mesh-bolge] A region of a part picked by its own faces: flexible (the rest of the part stays rigid), with its own
    /// material and thickness. In a part (Parça) document its faces are the object's polygon faces; sent to a world, they
    /// are the triangles of the world object's mesh. The physics builds the region from those faces: a thin band that
    /// splits the part into rigid pieces bends between them as a living hinge (Sandbox/WorldPhysics.MeshRegions.cs).
    /// </summary>
    public sealed class MeshRegion
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>The region's faces: polygon faces of the part's mesh (a part document), triangles of its mesh (a world).</summary>
        public List<int> Faces { get; set; } = new List<int>();

        /// <summary>[analiz-yuzey] Where those faces are on the part, so they are found again when it changes (Modeling/PickedSurface.cs).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Modeling.PickedSurface? Surface { get; set; }

        /// <summary>Bends (the default); false keeps it rigid with the rest of the part (a region only named).</summary>
        public bool Flexible { get; set; } = true;

        /// <summary>The region's own material (the structural material table's name); null for the part's.</summary>
        public string? Material { get; set; }

        /// <summary>The region's thickness (m); 0 measures it from its faces.</summary>
        public double Thickness { get; set; }

        /// <summary>The bend's damping ratio (of its swing about it).</summary>
        public double Damping { get; set; } = 0.02;

        public MeshRegion Clone()
        {
            var c = (MeshRegion)MemberwiseClone();
            c.Faces = new List<int>(Faces);
            return c;
        }

        /// <summary>
        /// The regions of a part's polygon faces as triangles of its triangulated mesh: <paramref name="triangleFace"/> maps
        /// each triangle to its polygon (<c>PolyMesh.Triangulate</c>), <paramref name="firstTriangle"/> is where the part's
        /// triangles start in the mesh they are appended to. Faces out of range (the part's shape changed since) are left out.
        /// </summary>
        public static List<MeshRegion> ToTriangles(IEnumerable<MeshRegion> regions, int[] triangleFace, int firstTriangle = 0)
        {
            var byFace = new Dictionary<int, List<int>>();
            for (int t = 0; t < triangleFace.Length; t++)
            {
                if (!byFace.TryGetValue(triangleFace[t], out var list)) byFace[triangleFace[t]] = list = new List<int>();
                list.Add(firstTriangle + t);
            }

            var result = new List<MeshRegion>();
            foreach (var r in regions)
            {
                var copy = r.Clone();
                copy.Surface = null;   // the world's mesh is the part's as it is now
                copy.Faces = r.Faces.Distinct().Where(byFace.ContainsKey).SelectMany(f => byFace[f]).OrderBy(t => t).ToList();
                if (copy.Faces.Count > 0) result.Add(copy);
            }

            return result;
        }
    }
}
