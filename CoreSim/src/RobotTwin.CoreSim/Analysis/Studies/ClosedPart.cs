using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>
    /// [acik-yuzey] A part's surface made one that closes, for the strength analyses: a file's mesh may leave out a few triangles or
    /// give every face its own corners, and then has no inside to fill with elements. The gaps (<see cref="MeshRepair"/>)
    /// are filled in a copy; the part keeps its own faces, the loads and the fixtures stay on them.
    /// </summary>
    internal sealed class ClosedPart
    {
        private ClosedPart(PolyMesh mesh, int holes, List<int> added)
        {
            Mesh = mesh;
            Holes = holes;
            Added = added;
        }

        /// <summary>The part itself where it closes already, else the mended copy.</summary>
        public PolyMesh Mesh { get; }

        /// <summary>How many gaps were filled.</summary>
        public int Holes { get; }

        /// <summary>The faces of <see cref="Mesh"/> that fill them: on none of the part's own.</summary>
        public List<int> Added { get; }

        /// <summary>The part closed; null when it cannot be (an opening too large, a face three others share). [ortak-kenar] Bodies may touch along an edge.</summary>
        public static ClosedPart? Of(PolyMesh part)
        {
            if (part.IsClosed) return new ClosedPart(part, 0, new List<int>());
            // a sheet's two sides lie back to back as a fin's do: a part drawn of such sheets is closed by one side of each
            return Mended(part, fins: true) ?? Mended(part, fins: false);
        }

        private static ClosedPart? Mended(PolyMesh part, bool fins)
        {
            var m = part.Clone();
            double tolerance = 1e-5 * Math.Max(1e-9, m.Bounds.Size.Length);
            m.Weld(tolerance);
            m.RemoveDegenerateFaces(tolerance * tolerance * 1e-3);
            if (fins) MeshRepair.RemoveFins(m);
            MeshRepair.RemoveDuplicateFaces(m);
            m.FixTJunctions(tolerance);
            if (m.Faces.Count == 0) return null;
            int own = m.Faces.Count, holes = MeshRepair.FillHoles(m);
            var topology = m.Topology();
            if (topology.IsClosed || !topology.Encloses) MeshEdit.RecalculateNormals(m);   // (it walks from face to face, which four round an edge mislead)
            if (!m.Encloses || !(m.Volume() > 0)) return null;
            var added = new List<int>();
            for (int f = own; f < m.Faces.Count; f++) added.Add(f);
            return new ClosedPart(m, holes, added);
        }
    }
}
