using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [ag-hiz] What the mesher asks the solid at many places at once. Each place is asked for itself and its answer kept in its own slot, so the
    /// mesh is the same on any number of cores. A car's bumper of 14 000 triangles asked 40 s long on one of them.
    /// </summary>
    public sealed partial class TetMesh
    {
        /// <summary>The questions from which they are shared.</summary>
        private const int WorthSharing = 32;

        /// <summary><paramref name="ask"/> for 0 to <paramref name="count"/>, on the cores.</summary>
        private static void Each(int count, Action<int> ask)
        {
            if (count >= WorthSharing) Parallel.For(0, count, ask);
            else
                for (int i = 0; i < count; i++) ask(i);
        }

        /// <summary>The farthest any of these places lies from the surface, in or out.</summary>
        private static double Farthest(Solid solid, int count, Func<int, Vec3> at)
        {
            var off = new double[count];
            Each(count, i => off[i] = Math.Abs(solid.Distance(at(i))));
            double most = 0;
            foreach (double d in off) most = Math.Max(most, d);
            return most;
        }

        /// <summary>The same of the middles of the mesh's outer faces.</summary>
        private double FarthestFace(Solid solid) => Farthest(solid, Surface.Count, i => (Nodes[Surface[i][0]] + Nodes[Surface[i][1]] + Nodes[Surface[i][2]]) / 3);

        /// <summary>Where these nodes, off the surface, belong on it: on a flat face's edge if they are on one, else the nearest place on their side.</summary>
        private Vec3[] Belong(Solid solid, List<int> nodes, Dictionary<int, (List<Vec3> Out, Vec3 Side)> rims, Dictionary<int, Vec3> sides, double h)
        {
            var on = new Vec3[nodes.Count];
            Each(on.Length, i =>
            {
                int n = nodes[i];
                on[i] = rims.TryGetValue(n, out var rim) && RimAt(solid, Nodes[n], rim.Out, rim.Side, h) is { } edge ? edge : Onto(solid, n, sides, h);
            });
            return on;
        }
    }
}
