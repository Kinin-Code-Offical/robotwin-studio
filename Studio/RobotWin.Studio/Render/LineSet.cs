using System;
using System.Collections.Generic;
using System.Numerics;
using System.Windows;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [gpu-cizgi] The edges of a mesh as the GPU draws them: each a strip as many pixels wide wherever the eye stands, laid out by the vertex shader
    /// (Shaders.cs, EdgeVertex). Made once for a shape, it costs nothing while the view turns; laid out on the processor, a part of 291 thousand edges
    /// took longer each frame than the rest of the picture.
    /// </summary>
    internal sealed class LineSet
    {
        public enum Which
        {
            All,

            /// <summary>Only where the surface turns away from the eye, and open edges: the part's outline from where it is seen.</summary>
            Outline
        }

        /// <summary>The set a mesh stands for (the mesh itself is empty: WPF, drawing without the GPU, shows nothing of it).</summary>
        public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached("Of", typeof(LineSet), typeof(LineSet), new PropertyMetadata(null));

        public float[] Vertices { get; private init; } = Array.Empty<float>();
        public int[] Indices { get; private init; } = Array.Empty<int>();
        public Vector3 Min { get; private init; }
        public Vector3 Max { get; private init; }
        public float WidthPx { get; private init; }
        public Which Draws { get; private init; }

        /// <summary>The edges' data, for any number of looks at it. Faces: the normals beside each edge (two NaN: open, or shared by more than two).</summary>
        public static LineSet From(IReadOnlyList<(Vector3 A, Vector3 B, Vector3 One, Vector3 Two)> edges)
        {
            var data = new float[edges.Count * 4 * 8];
            var indices = new int[edges.Count * 6];
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            for (int e = 0; e < edges.Count; e++)
            {
                var (a, b, one, two) = edges[e];
                min = Vector3.Min(min, Vector3.Min(a, b));
                max = Vector3.Max(max, Vector3.Max(a, b));
                float n1 = Packed(one), n2 = float.IsNaN(two.X) ? Open : Packed(two);
                for (int k = 0; k < 4; k++)   // both sides of A, then of B: each knows its place and the way to the other end
                {
                    int at = (e * 4 + k) * 8;
                    var (p, way) = k < 2 ? (a, b - a) : (b, a - b);
                    (data[at], data[at + 1], data[at + 2]) = (p.X, p.Y, p.Z);
                    (data[at + 3], data[at + 4], data[at + 5]) = (way.X, way.Y, way.Z);
                    (data[at + 6], data[at + 7]) = (n1, n2);
                }

                int v = e * 4, i = e * 6;
                (indices[i], indices[i + 1], indices[i + 2], indices[i + 3], indices[i + 4], indices[i + 5]) = (v, v + 1, v + 2, v, v + 2, v + 3);
            }

            return new LineSet { Vertices = data, Indices = indices, Min = min, Max = max };
        }

        /// <summary>Points as squares as many pixels wide; one nearer to its next (in the mesh's units) than two of them on the screen is left out.</summary>
        public static LineSet Dots(IReadOnlyList<(Vector3 At, float Near)> points)
        {
            var data = new float[points.Count * 4 * 8];
            var indices = new int[points.Count * 6];
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            for (int e = 0; e < points.Count; e++)
            {
                var (p, near) = points[e];
                (min, max) = (Vector3.Min(min, p), Vector3.Max(max, p));
                for (int k = 0; k < 4; k++)
                {
                    int at = (e * 4 + k) * 8;
                    (data[at], data[at + 1], data[at + 2], data[at + 6]) = (p.X, p.Y, p.Z, near);   // (no way to another end: a point)
                }

                int v = e * 4, i = e * 6;
                (indices[i], indices[i + 1], indices[i + 2], indices[i + 3], indices[i + 4], indices[i + 5]) = (v, v + 1, v + 2, v, v + 2, v + 3);
            }

            return new LineSet { Vertices = data, Indices = indices, Min = min, Max = max };
        }

        /// <summary>A model of these edges in a colour; it belongs in a group that places it as the shape is.</summary>
        public Model3D Draw(System.Windows.Media.Color colour, double widthPx, Which which)
        {
            // [bos-cizgi] (a set without a line is nowhere: its corners were the largest numbers there are, and the light's shadow was laid over all that)
            var mesh = Indices.Length == 0 ? new MeshGeometry3D() : new MeshGeometry3D { Positions = new Point3DCollection { new Point3D(Min.X, Min.Y, Min.Z), new Point3D(Max.X, Max.Y, Max.Z) }, TriangleIndices = new System.Windows.Media.Int32Collection { 0, 0, 0 } };
            mesh.SetValue(OfProperty, new LineSet { Vertices = Vertices, Indices = Indices, Min = Min, Max = Max, WidthPx = (float)widthPx, Draws = which });
            mesh.Freeze();
            var material = Modeling.ModelGeometry.Unlit(colour);
            var model = new GeometryModel3D(mesh, material) { BackMaterial = material };
            model.Freeze();
            return model;
        }

        private const float Open = 2e6f;

        /// <summary>A direction in one number, 1024 steps either way on an octahedron unfolded: under a tenth of a degree off.</summary>
        internal static float Packed(Vector3 n)
        {
            float sum = Math.Abs(n.X) + Math.Abs(n.Y) + Math.Abs(n.Z);
            if (!(sum > 0)) return 0;
            float x = n.X / sum, y = n.Y / sum;
            if (n.Z < 0) (x, y) = ((1 - Math.Abs(y)) * (x >= 0 ? 1 : -1), (1 - Math.Abs(x)) * (y >= 0 ? 1 : -1));
            return (float)(Math.Round((x * 0.5 + 0.5) * 1023) * 1024 + Math.Round((y * 0.5 + 0.5) * 1023));
        }
    }
}
