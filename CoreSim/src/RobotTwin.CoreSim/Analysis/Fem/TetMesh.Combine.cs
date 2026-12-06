using System;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    public sealed partial class TetMesh
    {
        /// <summary>
        /// [fem-temas] Two meshes of the same order as one, side by side and unjoined (each its own part: they meet only
        /// through contact, <see cref="ElasticModel.SolveContact"/>); <paramref name="offset"/> is where the second's nodes
        /// start.
        /// </summary>
        public static TetMesh Combine(TetMesh a, TetMesh b, out int offset)
        {
            if (a.Order != b.Order) throw new ArgumentException("both meshes must be of the same order");
            var m = new TetMesh { Order = a.Order };
            m.Nodes.AddRange(a.Nodes);
            m.Nodes.AddRange(b.Nodes);
            offset = a.Nodes.Count;
            int o = offset;
            m.Elements.AddRange(a.Elements.Select(e => (int[])e.Clone()));
            m.Elements.AddRange(b.Elements.Select(e => e.Select(i => i + o).ToArray()));
            m.Surface.AddRange(a.Surface.Select(s => (int[])s.Clone()));
            m.Surface.AddRange(b.Surface.Select(s => s.Select(i => i + o).ToArray()));
            foreach (int n in a.SurfaceNodes) m.SurfaceNodes.Add(n);
            foreach (int n in b.SurfaceNodes) m.SurfaceNodes.Add(n + o);
            m.ElementSize = Math.Min(a.ElementSize, b.ElementSize);
            m.MinElementSize = Math.Min(a.MinElementSize, b.MinElementSize);
            return m;
        }
    }
}
