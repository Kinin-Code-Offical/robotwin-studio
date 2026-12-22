using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[fem-yukler] A part turning steadily about an axis: its angular velocity (rad/s) and a point of the axis (m, the part's frame).</summary>
    public readonly struct SpinLoad
    {
        public SpinLoad(Vec3 omega, Vec3 point, double factor = 1)
        {
            Omega = omega;
            Point = point;
            Factor = factor;
        }

        public Vec3 Omega { get; }
        public Vec3 Point { get; }

        /// <summary>Its force times this (a load combination's factor; the force grows with the speed's square).</summary>
        public double Factor { get; }
    }

    /// <summary>
    /// [fem-yukler] Loads on a patch of the mesh's surface as consistent nodal forces: a force and a moment spread over it as a
    /// distributing coupling does (<see cref="SurfacePatch.Spread"/>) and a pin's cosine pressure on a round wall
    /// (<see cref="SurfacePatch.Bearing"/>); and a part turning about an axis (<see cref="AddSpin"/>).
    /// </summary>
    public sealed partial class ElasticModel
    {
        /// <summary>
        /// The body force of a steady spin, f = ρ ∫ N·(−ω × (ω × (x − p))) dV: ρ·ω²·r outward from the axis at every point.
        /// Returns its total and, in <paramref name="size"/>, the sum of the nodal forces' sizes (a balanced wheel's total is nothing).
        /// </summary>
        public Vec3 AddSpin(double[] f, SpinLoad spin, out double size)
        {
            if (_nodeMass == null || _nodeMoment == null) Assemble();
            var w = spin.Omega;
            var arm = CenterOfMass - spin.Point;
            var total = Vec3.Zero;
            size = 0;
            for (int n = 0; n < _nodeMass!.Length; n++)   // Assemble() above has made both
            {
                var fn = w.Cross(w.Cross(_nodeMoment![n] + arm * _nodeMass[n])) * -spin.Factor;
                f[3 * n] += fn.X;
                f[3 * n + 1] += fn.Y;
                f[3 * n + 2] += fn.Z;
                total += fn;
                size += fn.Length;
            }

            return total;
        }

        /// <summary>The patch of the surface triangles <paramref name="faces"/> (of <see cref="TetMesh.Surface"/>), each place weighed by <paramref name="weight"/> (its position and the outward normal; null: evenly).</summary>
        public static SurfacePatch Patch(TetMesh mesh, IEnumerable<int[]> faces, Func<Vec3, Vec3, double>? weight = null)
        {
            var patch = SurfacePatch.Take(mesh);
            foreach (var face in faces) AddFace(patch, mesh, face, weight, 1);
            return patch;
        }

        /// <summary>One triangle's places, seven in each of the <paramref name="parts"/>² it is cut into (a weight that changes within the triangle).</summary>
        private static void AddFace(SurfacePatch patch, TetMesh mesh, int[] face, Func<Vec3, Vec3, double>? weight, int parts)
        {
            Vec3 pa = mesh.Nodes[face[0]], pb = mesh.Nodes[face[1]], pc = mesh.Nodes[face[2]];
            var cross = (pb - pa).Cross(pc - pa);
            double area = cross.Length / 2 / (parts * parts);
            if (!(area > 0)) return;
            var normal = cross.Normalized();   // the faces are ordered outward
            double[] shape = patch.Shape, l = patch.L;
            for (int i = 0; i < parts; i++)
                for (int j = 0; j < 2 * (parts - i) - 1; j++)
                {
                    // the strip's triangles: upright ones at even j, turned ones between them
                    bool turned = j % 2 == 1;
                    double a0 = (double)i / parts, b0 = (double)(j / 2) / parts, step = 1.0 / parts;
                    for (int q = 0; q < Tri7.Length; q++)
                    {
                        if (parts == 1) Array.Copy(Tri7[q], l, 3);
                        else if (turned)
                        {
                            l[0] = a0 + step * (1 - Tri7[q][0]);
                            l[1] = b0 + step * (1 - Tri7[q][1]);
                            l[2] = 1 - l[0] - l[1];
                        }
                        else
                        {
                            l[0] = a0 + step * Tri7[q][0];
                            l[1] = b0 + step * Tri7[q][1];
                            l[2] = 1 - l[0] - l[1];
                        }

                        int count = FaceShape(face, l, shape);
                        var at = Vec3.Zero;
                        for (int a = 0; a < count; a++) at += mesh.Nodes[face[a]] * shape[a];
                        double w = Tri7W[q] * area * (weight?.Invoke(at, normal) ?? 1);
                        if (w > 0) patch.Add(at, normal, w, face, l);
                    }
                }
        }

        /// <summary>
        /// [fem-yukler] A force and a moment at a place on (or in) the part, over the surface within <paramref name="radius"/> of
        /// it, its weight falling to the edge; a place off the surface reaches farther by as much. The nodal forces sum to the
        /// force and their moment is the load's about its own place. A patch too narrow for the moment grows until it carries it.
        /// </summary>
        public static bool Round(TetMesh mesh, Vec3 place, double radius, double[] f, Vec3 force, Vec3 moment)
        {
            double h = mesh.ElementSize, off = double.MaxValue;
            foreach (int n in mesh.SurfaceNodes) off = Math.Min(off, (mesh.Nodes[n] - place).Length);
            double reach = Math.Max(radius, h) + (off < double.MaxValue ? off : 0);
            for (int t = 0; t < 6; t++, reach *= 1.5)
            {
                var near = mesh.Surface.Where(s => ((mesh.Nodes[s[0]] + mesh.Nodes[s[1]] + mesh.Nodes[s[2]]) * (1.0 / 3) - place).Length < reach + h);
                var patch = Patch(mesh, near, (p, _) =>
                {
                    double d = (p - place).Length / reach;
                    return d < 1 ? 1 - d * d : 0;
                });
                bool on = patch.Count > 0 && patch.Put(f, force, moment, place);
                patch.Return(mesh);
                if (on) return true;
            }

            return false;
        }

        /// <summary>[fem-yukler] Places on the surface with their weights (m²) and the mesh nodes that carry each one.</summary>
        public sealed class SurfacePatch
        {
            private readonly struct Place
            {
                public Place(Vec3 at, Vec3 normal, double weight, int[] face, double[] l)
                {
                    At = at;
                    Normal = normal;
                    Weight = weight;
                    Face = face;
                    (La, Lb, Lc) = (l[0], l[1], l[2]);
                }

                public readonly Vec3 At, Normal;
                public readonly double Weight;
                public readonly int[] Face;
                public readonly double La, Lb, Lc;   // its area coordinates in the face
            }

            private readonly List<Place> _places = new List<Place>();
            internal readonly double[] L = new double[3], Shape = new double[6];

            private double[]? _own;   // a load's own nodal forces before they are added: nothing between two of them

            /// <summary>An empty one, of the mesh's rooms where one is free; <see cref="Return"/> it.</summary>
            internal static SurfacePatch Take(TetMesh mesh) => mesh.Rooms.TryTake(out var patch) ? patch : new SurfacePatch();

            internal void Return(TetMesh mesh)
            {
                _places.Clear();
                mesh.Rooms.Add(this);
            }

            public int Count => _places.Count;

            internal void Add(Vec3 at, Vec3 normal, double weight, int[] face, double[] l) => _places.Add(new Place(at, normal, weight, face, l));

            /// <summary>The sum of the weights (the patch's area when they are even).</summary>
            public double Weight => _places.Sum(p => p.Weight);

            /// <summary>The weighted middle.</summary>
            public Vec3 Middle
            {
                get
                {
                    var c = Vec3.Zero;
                    double w = 0;
                    foreach (var p in _places)
                    {
                        c += p.At * p.Weight;
                        w += p.Weight;
                    }

                    return w > 0 ? c / w : c;
                }
            }

            private void Put(double[] f, in Place p, Vec3 force)
            {
                (L[0], L[1], L[2]) = (p.La, p.Lb, p.Lc);
                int count = FaceShape(p.Face, L, Shape);
                for (int a = 0; a < count; a++)
                {
                    int o = 3 * p.Face[a];
                    f[o] += Shape[a] * force.X;
                    f[o + 1] += Shape[a] * force.Y;
                    f[o + 2] += Shape[a] * force.Z;
                }
            }

            /// <summary>A pressure at every place along its inward normal; returns the total and its moment about the origin.</summary>
            public (Vec3 Force, Vec3 Moment) Press(double[] f, double pressure)
            {
                Vec3 total = Vec3.Zero, turn = Vec3.Zero;
                foreach (var p in _places)
                {
                    var push = p.Normal * (-pressure * p.Weight);
                    Put(f, p, push);
                    total += push;
                    turn += p.At.Cross(push);
                }

                return (total, turn);
            }

            /// <summary>Adds what <see cref="Spread"/> gives to <paramref name="f"/>, or nothing where the patch cannot carry it.</summary>
            internal bool Put(double[] f, Vec3 force, Vec3 moment, Vec3 point)
            {
                if (_own == null || _own.Length < f.Length) _own = new double[f.Length];
                var own = _own;
                bool carried = Spread(own, force, moment, point);
                foreach (var p in _places)
                    foreach (int node in p.Face)
                    {
                        if (node < 0) continue;
                        for (int o = 3 * node; o < 3 * node + 3; o++)
                        {
                            if (carried) f[o] += own[o];
                            own[o] = 0;
                        }
                    }

                return carried;
            }

            /// <summary>
            /// The force <paramref name="force"/> acting at <paramref name="point"/> and the moment <paramref name="moment"/>
            /// spread over the patch: the traction F/W + ω × r at each place, r from the patch's middle c, with I·ω = M + (p − c) × F
            /// and I = Σ w (|r|² 1 − r rᵀ). The nodal forces sum to F and their moment is exactly the load's, for every mesh; on a
            /// shaft's end a torque is the traction T·r/J of torsion itself. False when the patch is too narrow to carry the moment
            /// (its places on one line).
            /// </summary>
            public bool Spread(double[] f, Vec3 force, Vec3 moment, Vec3 point)
            {
                double sum = Weight;
                if (!(sum > 0)) return false;
                var c = Middle;
                var m = moment + (point - c).Cross(force);
                var inertia = new Mat3(0, 0, 0, 0, 0, 0, 0, 0, 0);
                foreach (var p in _places)
                {
                    var r = p.At - c;
                    inertia += (Mat3.Identity * r.Dot(r) - Mat3.Outer(r, r)) * p.Weight;
                }

                // solved in its own axes, so a patch along one line shows as an axis it cannot turn about
                var (values, axes) = inertia.SymmetricEigen();
                double top = Math.Max(values.X, Math.Max(values.Y, values.Z));
                var omega = Vec3.Zero;
                bool carried = true;
                for (int k = 0; k < 3; k++)
                {
                    var axis = new Vec3(axes[0, k], axes[1, k], axes[2, k]);
                    double value = k == 0 ? values.X : k == 1 ? values.Y : values.Z, part = m.Dot(axis);
                    if (value > 1e-9 * top) omega += axis * (part / value);
                    else if (Math.Abs(part) > 1e-9 * (m.Length + force.Length * Math.Sqrt(top / sum))) carried = false;
                }

                foreach (var p in _places) Put(f, p, (force / sum + omega.Cross(p.At - c)) * p.Weight);
                return carried;
            }

            /// <summary>
            /// A pin pushing a round wall along <paramref name="force"/>: the pressure p₀·cos θ over the half of the wall that
            /// faces it (θ from the force), p₀ = 2F/(π·R·L) on a full hole, none on the other half. What the wall's facets leave
            /// short of the asked force (and any part of it along the hole's axis) is spread evenly, so the total is the force,
            /// acting at <paramref name="centre"/> on the hole's axis.
            /// </summary>
            public bool Bearing(double[] f, Vec3 force, Vec3 axis, Vec3 centre)
            {
                // the wall's own normal at a place, away from or towards the axis, rather than its facet's
                Vec3 Wall(in Place p)
                {
                    var r = p.At - centre;
                    r = (r - axis * r.Dot(axis)).Normalized();
                    return r.Dot(p.Normal) < 0 ? -r : r;
                }

                var radial = force - axis * force.Dot(axis);
                var put = new double[f.Length];
                var total = Vec3.Zero;
                var turn = Vec3.Zero;
                if (radial.Length > 1e-12 * force.Length)
                {
                    var d = radial.Normalized();
                    double along = 0;
                    foreach (var p in _places)
                    {
                        double c = -Wall(p).Dot(d);   // the wall facing the push has its outward normal against it
                        if (c > 0) along += c * c * p.Weight;
                    }

                    if (!(along > 0)) return false;
                    double p0 = radial.Length / along;
                    foreach (var p in _places)
                    {
                        var normal = Wall(p);
                        double c = -normal.Dot(d);
                        if (c <= 0) continue;
                        var push = normal * (-p0 * c * p.Weight);
                        Put(put, p, push);
                        total += push;
                        turn += (p.At - centre).Cross(push);
                    }
                }

                for (int i = 0; i < f.Length; i++) f[i] += put[i];
                return Spread(f, force - total, -turn, centre);
            }
        }
    }
}
