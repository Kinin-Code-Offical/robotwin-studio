using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kagit-hiz] The thin film of air between a plate's face and the surface it nears, on cells over the face: −∇·(c ∇p) = t with p = 0
    /// past its edges. It is solved twice a step while a sheet comes down, each time from a new gap, so the band is factored four
    /// columns at a time in vector lanes. Working memory: all of it is written before it is read.
    /// </summary>
    internal sealed class PlateFilm
    {
        private const int AlongLonger = 24;   // cells along the longer side, as many across as keep them square
        private const int Together = 4;       // columns factored at a time
        private readonly double[] _band, _acrossA, _acrossB, _y0, _y1, _y2;
        private readonly double _ratioA, _ratioB, _cell;
        private readonly int _stride;

        public PlateFilm(double sideA, double sideB)
        {
            double size = Math.Max(sideA, sideB) / AlongLonger;
            A = Math.Max(3, (int)Math.Round(sideA / size));
            B = Math.Max(3, (int)Math.Round(sideB / size));
            Cells = A * B;
            double da = sideA / A, db = sideB / B;
            _cell = da * db;
            _ratioA = db / da;   // across A: faces db long, centres da apart
            _ratioB = da / db;   // across B: faces da long, centres db apart
            Gap = new double[Cells];
            Conductance = new double[Cells];
            T0 = new double[Cells];
            T1 = new double[Cells];
            T2 = new double[Cells];
            _acrossA = new double[Cells];
            _acrossB = new double[Cells];
            // the band by columns, _band[k·stride + d] = A[k + d, k], each followed by noughts: whole lanes may run past its end
            _stride = B + Together - 1 + Vector<double>.Count;
            _band = new double[Cells * _stride];
            _y0 = new double[Cells + _stride];
            _y1 = new double[Cells + _stride];
            _y2 = new double[Cells + _stride];
        }

        /// <summary>Cells along either side; cell (i, j) is the i·B + j'th.</summary>
        public int A { get; }
        public int B { get; }
        public int Cells { get; }

        /// <summary>Each cell's gap (m), what it lets through (c), and how fast each of the plate's three motions moves it toward the surface (t).</summary>
        public double[] Gap { get; }
        public double[] Conductance { get; }
        public double[] T0 { get; }
        public double[] T1 { get; }
        public double[] T2 { get; }

        /// <summary>
        /// <paramref name="into"/>[q, r] += fade·∫ p_r·t_q, p_r the pressure motion r makes (finite volumes, the faces' conductance harmonic, an
        /// edge half a cell away). With the matrix L·Lᵀ that is (L⁻¹·t_q)·(L⁻¹·t_r): one pass down the band, the same both ways round.
        /// </summary>
        public void Matrix(double[,] into, double fade)
        {
            int w = B;
            var c = Conductance;
            Harmonic(c, w, Cells - w, _ratioA, _acrossA);
            Harmonic(c, 1, Cells - 1, _ratioB, _acrossB);
            Array.Clear(_band, 0, _band.Length);
            for (int i = 0, k = 0; i < A; i++)
                for (int j = 0; j < B; j++, k++)
                {
                    double edgeA = 2 * c[k] * _ratioA, edgeB = 2 * c[k] * _ratioB;
                    int at = k * _stride;
                    _band[at] = (i > 0 ? _acrossA[k - w] : edgeA) + (i < A - 1 ? _acrossA[k] : edgeA) + (j > 0 ? _acrossB[k - 1] : edgeB) + (j < B - 1 ? _acrossB[k] : edgeB);
                    if (j < B - 1) _band[at + 1] = -_acrossB[k];
                    if (i < A - 1) _band[at + w] = -_acrossA[k];
                }

            Fill(_y0, T0);
            Fill(_y1, T1);
            Fill(_y2, T2);
            Eliminate();
            for (int r = 0; r < 3; r++)
                for (int q = 0; q <= r; q++)
                {
                    double sum = fade * Analysis.Numerics.Columns.Dot(Side(q).AsSpan(0, Cells), Side(r).AsSpan(0, Cells));
                    into[q, r] += sum;
                    if (q != r) into[r, q] += sum;
                }
        }

        private double[] Side(int r) => r == 0 ? _y0 : r == 1 ? _y1 : _y2;

        private void Fill(double[] y, double[] motion)
        {
            for (int k = 0; k < motion.Length; k++) y[k] = motion[k] * _cell;
            Array.Clear(y, motion.Length, y.Length - motion.Length);
        }

        /// <summary>What passes between each cell and the one <paramref name="next"/> on: twice the two conductances' product by their sum, times <paramref name="ratio"/>.</summary>
        private static void Harmonic(double[] c, int next, int count, double ratio, double[] to)
        {
            int k = 0;
            var by = new Vector<double>(2 * ratio);
            for (; k + Vector<double>.Count <= count; k += Vector<double>.Count)
            {
                Vector<double> a = new Vector<double>(c, k), b = new Vector<double>(c, k + next), sum = a + b;
                Vector.ConditionalSelect(Vector.GreaterThan(sum, Vector<double>.Zero), by * a * b / sum, Vector<double>.Zero).CopyTo(to, k);
            }

            for (; k < count; k++) to[k] = c[k] + c[k + next] > 0 ? 2 * ratio * c[k] * c[k + next] / (c[k] + c[k + next]) : 0;
        }

        /// <summary>The band's Cholesky factor in its place, and the three right sides taken through it.</summary>
        private void Eliminate()
        {
            int n = Cells, w = B, s = _stride - 1, lanes = Vector<double>.Count;   // row r of column k stands at k·s + r
            ref double l = ref _band[0];
            ref double y0 = ref _y0[0];
            ref double y1 = ref _y1[0];
            ref double y2 = ref _y2[0];
            for (int k = 0; k < n; k += Together)
            {
                int many = Math.Min(Together, n - k), end = k + many - 1 + w;   // the last row one of them reaches
                for (int b = k; b < k + many; b++)
                {
                    int own = b * s;
                    for (int e = k; e < b; e++)
                    {
                        int from = e * s;
                        double by = Unsafe.Add(ref l, from + b);
                        var v = new Vector<double>(by);
                        for (int r = b; r <= e + w; r += lanes) Put(ref l, own + r, At(ref l, own + r) - At(ref l, from + r) * v);
                        Unsafe.Add(ref y0, b) -= by * Unsafe.Add(ref y0, e);
                        Unsafe.Add(ref y1, b) -= by * Unsafe.Add(ref y1, e);
                        Unsafe.Add(ref y2, b) -= by * Unsafe.Add(ref y2, e);
                    }

                    double pivot = Math.Sqrt(Math.Max(Unsafe.Add(ref l, own + b), 1e-300));
                    var over = new Vector<double>(1 / pivot);
                    Unsafe.Add(ref l, own + b) = pivot;
                    for (int r = b + 1; r <= b + w; r += lanes) Put(ref l, own + r, At(ref l, own + r) * over);
                    Unsafe.Add(ref y0, b) /= pivot;
                    Unsafe.Add(ref y1, b) /= pivot;
                    Unsafe.Add(ref y2, b) /= pivot;
                }

                if (many < Together) break;   // the last of them: nothing is left under it
                int c0 = k * s, c1 = c0 + s, c2 = c1 + s, c3 = c2 + s;
                Down(ref l, c0, c1, c2, c3, ref y0, k, end);
                Down(ref l, c0, c1, c2, c3, ref y1, k, end);
                Down(ref l, c0, c1, c2, c3, ref y2, k, end);
                for (int j = k + Together, last = Math.Min(n - 1, end); j <= last; j++)
                {
                    int own = j * s;
                    Vector<double> v0 = new Vector<double>(Unsafe.Add(ref l, c0 + j)), v1 = new Vector<double>(Unsafe.Add(ref l, c1 + j));
                    Vector<double> v2 = new Vector<double>(Unsafe.Add(ref l, c2 + j)), v3 = new Vector<double>(Unsafe.Add(ref l, c3 + j));
                    for (int r = j; r <= end; r += lanes)
                        Put(ref l, own + r, At(ref l, own + r) - (At(ref l, c0 + r) * v0 + At(ref l, c1 + r) * v1 + (At(ref l, c2 + r) * v2 + At(ref l, c3 + r) * v3)));
                }
            }
        }

        /// <summary>A right side under four columns, less what they take of it.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Down(ref double l, int c0, int c1, int c2, int c3, ref double y, int k, int end)
        {
            Vector<double> v0 = new Vector<double>(Unsafe.Add(ref y, k)), v1 = new Vector<double>(Unsafe.Add(ref y, k + 1));
            Vector<double> v2 = new Vector<double>(Unsafe.Add(ref y, k + 2)), v3 = new Vector<double>(Unsafe.Add(ref y, k + 3));
            for (int r = k + Together; r <= end; r += Vector<double>.Count)
                Put(ref y, r, At(ref y, r) - (At(ref l, c0 + r) * v0 + At(ref l, c1 + r) * v1 + (At(ref l, c2 + r) * v2 + At(ref l, c3 + r) * v3)));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<double> At(ref double a, int i) => Unsafe.ReadUnaligned<Vector<double>>(ref Unsafe.As<double, byte>(ref Unsafe.Add(ref a, i)));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Put(ref double a, int i, Vector<double> v) => Unsafe.WriteUnaligned(ref Unsafe.As<double, byte>(ref Unsafe.Add(ref a, i)), v);
    }
}
