using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [fem-ag-iyilestirme] Boundary conditions chosen by face: a pressure on the faces, an elastic support (a spring
    /// spread over the faces, per square metre), a symmetry plane (the faces slide in it). A force and moment at a point
    /// spread over the surface round it is <see cref="AddJointLoad"/>; fixed and sliding components are <see cref="FixNodes"/>.
    /// </summary>
    public sealed partial class ElasticModel
    {
        /// <summary>A pressure (Pa, positive pushing in) on the surface faces whose middle is <paramref name="where"/>; returns the total force.</summary>
        public Vec3 AddPressure(double[] f, Func<Vec3, bool> where, double pressure)
        {
            var fn = new double[6];
            var total = Vec3.Zero;
            foreach (var face in Mesh.Surface)
            {
                Vec3 pa = Mesh.Nodes[face[0]], pb = Mesh.Nodes[face[1]], pc = Mesh.Nodes[face[2]];
                if (!where((pa + pb + pc) / 3)) continue;
                var cross = (pb - pa).Cross(pc - pa);
                double area = cross.Length / 2;
                if (!(area > 0)) continue;
                var load = cross.Normalized() * (-pressure);   // the faces are ordered outward
                for (int q = 0; q < Tri7.Length; q++)
                {
                    int cnt = FaceShape(face, Tri7[q], fn);
                    double w = Tri7W[q] * area;
                    for (int a = 0; a < cnt; a++)
                    {
                        int o = 3 * face[a];
                        f[o] += w * fn[a] * load.X;
                        f[o + 1] += w * fn[a] * load.Y;
                        f[o + 2] += w * fn[a] * load.Z;
                    }
                }

                total += load * area;
            }

            return total;
        }

        /// <summary>
        /// An elastic support under the faces whose middle is <paramref name="where"/>: <paramref name="stiffness"/> N/m per m²
        /// (a foundation, a rubber pad), along <paramref name="direction"/> only or every way (null). Added into the assembled
        /// stiffness (∫k·N·Nᵀ dA).
        /// </summary>
        public void AddSupport(Func<Vec3, bool> where, double stiffness, Vec3? direction = null) =>
            AddSupport(Mesh.Surface.FindAll(f => where((Mesh.Nodes[f[0]] + Mesh.Nodes[f[1]] + Mesh.Nodes[f[2]]) / 3)), stiffness, direction);

        /// <summary>The same under the surface triangles given (of <see cref="TetMesh.Surface"/>).</summary>
        public void AddSupport(IReadOnlyList<int[]> faces, double stiffness, Vec3? direction = null)
        {
            if (Stiffness == null) Assemble();
            var k = Stiffness!;
            var d = direction?.Normalized();
            var fn = new double[6];
            foreach (var face in faces)
            {
                Vec3 pa = Mesh.Nodes[face[0]], pb = Mesh.Nodes[face[1]], pc = Mesh.Nodes[face[2]];
                double area = (pb - pa).Cross(pc - pa).Length / 2;
                for (int q = 0; q < Tri7.Length; q++)
                {
                    int cnt = FaceShape(face, Tri7[q], fn);
                    double w = Tri7W[q] * area * stiffness;
                    for (int a = 0; a < cnt; a++)
                    for (int b = 0; b < cnt; b++)
                    {
                        double c = w * fn[a] * fn[b];
                        for (int i = 0; i < 3; i++)
                        {
                            int row = k.Find(3 * face[a] + i, 3 * face[b]);
                            for (int j = 0; j < 3; j++)
                            {
                                double dij = d is { } dd ? (i == 0 ? dd.X : i == 1 ? dd.Y : dd.Z) * (j == 0 ? dd.X : j == 1 ? dd.Y : dd.Z) : i == j ? 1 : 0;
                                k.Values[row + j] += c * dij;
                            }
                        }
                    }
                }
            }

            _factor = null;   // the stiffness changed: factored again
            _factorOf = null;
            _seenOf = null;
        }

        /// <summary>
        /// A symmetry plane: the faces whose middle is <paramref name="where"/> slide in the plane of normal
        /// <paramref name="normal"/>. Along an axis it holds that component; askew, a stiff support along the normal.
        /// </summary>
        public void Symmetry(Func<Vec3, bool> where, Vec3 normal)
        {
            var n = normal.Normalized();
            if (Math.Abs(Math.Abs(n.X) - 1) < 1e-12) FixNodes(where, true, false, false);
            else if (Math.Abs(Math.Abs(n.Y) - 1) < 1e-12) FixNodes(where, false, true, false);
            else if (Math.Abs(Math.Abs(n.Z) - 1) < 1e-12) FixNodes(where, false, false, true);
            else
            {
                double size = Math.Max(Mesh.ElementSize, 1e-6);
                AddSupport(where, 1e4 * Material.E / size, n);
            }
        }
    }
}
