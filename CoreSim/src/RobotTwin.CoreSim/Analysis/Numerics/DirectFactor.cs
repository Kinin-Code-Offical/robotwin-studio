using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Numerics
{
    /// <summary>
    /// [genis-carpan] A symmetric positive definite matrix factored once, A = L·Lᵀ, so that each solve after is two triangular sweeps. A small or a
    /// slender part keeps its envelope (<see cref="SkylineCholesky"/>); any other is taken apart by its places (<see cref="NestedCholesky"/>).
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
        /// <param name="most">The entries one taken apart may take (0: <see cref="NestedCholesky.MaxEntries"/>).</param>
        public static DirectFactor? TryFactor(SparseMatrix a, IReadOnlyList<Vec3> places, bool[]? fixedDof = null, CancellationToken cancel = default, int cores = 0, long most = 0) =>
            Way.Of(a, places, fixedDof, most)?.Factor(a, cancel, cores);

        /// <summary>
        /// [carpan-secimi] The multiply–adds an envelope is kept up to whatever its shape, and how many times its own the cuts may take and still be
        /// chosen: they are done in dense tiles that the cores share, the envelope's a row at a time. Measured on bars, cubes and plates of 1000 to
        /// 61 000 unknowns on 1, 4 and 24 cores: a 100 × 50 × 2 mm plate of 46 000 took 1.6 s by its envelope and 0.7, 0.12 and 0.12 by its cuts, a bar
        /// sixty times as long as it is wide (three times the envelope's work) as long by either. The same on any number of cores, so that
        /// a run's answer is one to the last bit.
        /// </summary>
        private const double SmallEnvelope = 5e7, CutsUpTo = 2;

        /// <summary>[carpan-secimi] How a matrix of one pattern is best factored: the ordering is found once, for as many matrices of that pattern as come.</summary>
        internal sealed class Way
        {
            private readonly SkylineCholesky.Layout? _envelope;
            private readonly NestedCholesky.Layout? _cuts;

            private Way(SkylineCholesky.Layout? envelope, NestedCholesky.Layout? cuts) => (_envelope, _cuts) = (envelope, cuts);

            /// <summary>By cuts, not by the envelope.</summary>
            public bool Cuts => _cuts != null;

            public double MultiplyAdds => _cuts?.MultiplyAdds ?? _envelope!.MultiplyAdds;

            /// <summary>The entries the factor will have.</summary>
            public long Entries => _cuts?.Entries ?? _envelope!.Entries;

            /// <summary>Null when neither fits the memory allowed.</summary>
            public static Way? Of(SparseMatrix a, IReadOnlyList<Vec3> places, bool[]? fixedDof, long most = 0)
            {
                var envelope = SkylineCholesky.Layout.Of(a, fixedDof);
                bool fits = envelope != null && envelope.Entries <= SkylineCholesky.MaxEntries;
                if (fits && envelope!.MultiplyAdds <= SmallEnvelope) return new Way(envelope, null);
                var cuts = NestedCholesky.Layout.Of(a, places, fixedDof);
                if (cuts != null && cuts.Fits(most) && !(fits && cuts.MultiplyAdds > CutsUpTo * envelope!.MultiplyAdds)) return new Way(null, cuts);
                return fits ? new Way(envelope, null) : null;
            }

            /// <summary>Null when the matrix is not positive definite.</summary>
            public DirectFactor? Factor(SparseMatrix a, CancellationToken cancel = default, int cores = 0) =>
                _cuts != null ? NestedCholesky.Factor(a, _cuts, cancel, cores) : SkylineCholesky.Factor(a, _envelope!, cancel, cores);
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
