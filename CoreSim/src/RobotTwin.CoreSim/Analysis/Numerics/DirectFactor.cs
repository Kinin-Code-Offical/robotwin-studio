using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Numerics
{
    /// <summary>
    /// [genis-carpan] A symmetric positive definite matrix factored once, A = L·Lᵀ, so that each solve after is two triangular sweeps. A part whose
    /// envelope is narrow keeps it (<see cref="SkylineCholesky"/>); one as wide as it is long, whose envelope would not fit, is taken apart by its
    /// places (<see cref="NestedCholesky"/>).
    /// </summary>
    public abstract class DirectFactor
    {
        /// <summary>The unknowns factored (the free ones).</summary>
        public abstract int Count { get; }

        /// <summary>The factor's entries stored.</summary>
        public abstract long Entries { get; }

        /// <summary>The same factor for another thread: what is stored is shared, a solve's own room is not.</summary>
        public abstract DirectFactor Beside();

        /// <summary>x = A⁻¹·b over the free unknowns (held ones set to zero).</summary>
        public abstract void Solve(double[] b, double[] x);

        /// <summary>x = A⁻¹·b for many right sides, on the cores.</summary>
        public abstract void Solve(double[][] b, double[][] x);

        /// <summary>
        /// Factors <paramref name="a"/> over its unknowns not in <paramref name="fixedDof"/>; null when it does not fit the memory allowed or is not
        /// positive definite: the caller then keeps its iterative solver. <paramref name="places"/>: where each block of unknowns stands.
        /// </summary>
        /// <param name="most">The entries a wide one may take (0: <see cref="NestedCholesky.MaxEntries"/>).</param>
        public static DirectFactor? TryFactor(SparseMatrix a, IReadOnlyList<Vec3> places, bool[]? fixedDof = null, CancellationToken cancel = default, int cores = 0, long most = 0)
        {
            if (SkylineCholesky.Cost(a, fixedDof) is { } cost && cost.Entries <= SkylineCholesky.MaxEntries) return SkylineCholesky.TryFactor(a, fixedDof, cancel, cores);
            return NestedCholesky.TryFactor(a, places, fixedDof, cancel, cores, most);
        }

        /// <summary>Σ a[ia + k]·b[ib + k] over <paramref name="count"/> entries, vectorised.</summary>
        protected static double Product(double[] a, int ia, double[] b, int ib, int count)
        {
            int w = Vector<double>.Count, k = 0, end = count - count % w;
            var acc = Vector<double>.Zero;
            for (; k < end; k += w) acc += new Vector<double>(a, ia + k) * new Vector<double>(b, ib + k);
            double sum = Vector.Dot(acc, Vector<double>.One);
            for (; k < count; k++) sum += a[ia + k] * b[ib + k];
            return sum;
        }

        /// <summary>a[ia + k] −= b[ib + k]·by over <paramref name="count"/> entries, vectorised.</summary>
        protected static void Less(double[] a, int ia, double[] b, int ib, int count, double by)
        {
            int w = Vector<double>.Count, k = 0, end = count - count % w;
            var v = new Vector<double>(by);
            for (; k < end; k += w) (new Vector<double>(a, ia + k) - new Vector<double>(b, ib + k) * v).CopyTo(a, ia + k);
            for (; k < count; k++) a[ia + k] -= b[ib + k] * by;
        }
    }
}
