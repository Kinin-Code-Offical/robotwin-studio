using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kabuk-gerilme] A box shell meshed on its own faces: the grid's lines lie on every one of them and two cells go through each wall, however thin it is
    /// beside the part. A grid of even cells did not see a wall thinner than a seventh of a cell, and the mesh of a large thin box came out empty.
    /// </summary>
    public sealed partial class TetMesh
    {
        /// <summary>[kabuk-gerilme] The elements a shell is kept under, its cells longer along its walls where it is large and thin.</summary>
        private const int MostShellElements = 15000;

        /// <summary>[kabuk-gerilme] How long a cell is along a wall at most, in the wall's thickness.</summary>
        private const double ShellCell = 6;

        private static TetMesh BoxShell(BoxShellSolid shell, double h, int maxCells, IReadOnlyList<RefineRegion>? regions)
        {
            double size = Math.Min(h, ShellCell * shell.Wall);
            double[] xs, ys, zs;
            bool[] keep;
            while (true)
            {
                (xs, ys, zs) = (Lines(0), Lines(1), Lines(2));
                keep = Inside();
                if ((long)(xs.Length - 1) * (ys.Length - 1) * (zs.Length - 1) <= maxCells && 6 * Count(keep) <= MostShellElements || size > shell.Bounds.Size.Length) break;
                size *= 1.1;
            }

            if (regions != null && regions.Count > 0 && RefineLines(regions, ref xs, ref ys, ref zs, maxCells)) keep = Inside();
            var mesh = BuildFromCells(xs, ys, zs, keep);
            mesh.ElementSize = size;
            mesh.MinElementSize = Math.Min(Finest(xs), Math.Min(Finest(ys), Finest(zs)));
            return mesh;

            double[] Lines(int axis)
            {
                var faces = shell.Faces(axis);
                var all = new List<double> { faces[0] };
                for (int i = 0; i + 1 < faces.Count; i++)
                {
                    double a = faces[i], b = faces[i + 1];
                    int n = Math.Max(b - a < 1.5 * shell.Wall ? 2 : 1, (int)Math.Ceiling((b - a) / size - 1e-6));
                    for (int p = 1; p < n; p++) all.Add(a + (b - a) * p / n);
                    all.Add(b);
                }

                return all.ToArray();
            }

            bool[] Inside()
            {
                int nx = xs.Length - 1, ny = ys.Length - 1, nz = zs.Length - 1;
                var of = new bool[nx * ny * nz];
                for (int k = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                    of[(k * ny + j) * nx + i] = shell.Distance(new Vec3((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2)) < 0;
                return of;
            }
        }
    }
}
