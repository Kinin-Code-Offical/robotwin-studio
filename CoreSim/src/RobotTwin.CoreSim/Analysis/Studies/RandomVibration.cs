using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    public sealed class RandomVibrationResult
    {
        /// <summary>The part's modes used (Hz) and each's share of the moving mass along the axis.</summary>
        public double[] Frequencies { get; set; } = Array.Empty<double>();

        public double[] MassShares { get; set; } = Array.Empty<double>();

        /// <summary>The input's RMS acceleration (g).</summary>
        public double Grms { get; set; }

        /// <summary>The mesh's nodes (m) and, at each, the RMS von Mises stress (Pa, Preumont's equivalent), its rate of zero up-crossings (Hz) and its fatigue life by Dirlik (h; ∞ where none).</summary>
        public Vec3[] Nodes { get; set; } = Array.Empty<Vec3>();

        public double[] RmsStress { get; set; } = Array.Empty<double>();
        public double[] CrossingRate { get; set; } = Array.Empty<double>();
        public double[] LifeHours { get; set; } = Array.Empty<double>();
        public int WorstNode { get; set; }
        public int HighestNode { get; set; }
        public string Material { get; set; } = "";
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>
    /// [yorulma-omur] A part shaken at its held faces by a random base acceleration (a PSD in g²/Hz along an axis), by modal
    /// superposition: each mode a damped oscillator q̈ + 2ζωq̇ + ω²q = −Γ·a with Γ = φᵀM·r its participation along the axis;
    /// the modes' cross-spectral moments ∫ fⁿ·Re(HᵢHⱼ*)·G_a df (n = 0, 1, 2, 4) are integrated once over the frequencies, and at
    /// each node the von Mises stress's spectral moments are Σᵢⱼ (SᵢᵀQSⱼ)·Mⁿᵢⱼ, Sᵢ the mode's stress there and Q von Mises's
    /// quadratic form (Preumont and Piéfort's equivalent stress PSD). Its RMS is √m₀; its fatigue damage per second Dirlik's
    /// over the material's S-N line, the life its reciprocal.
    /// </summary>
    public static class RandomVibration
    {
        public const double G0 = 9.80665;

        /// <summary>The input PSD at a frequency (g²/Hz): log–log between its points, 0 outside them.</summary>
        public static double Psd(IReadOnlyList<(double Hz, double G2)> psd, double f)
        {
            if (f < psd[0].Hz || f > psd[psd.Count - 1].Hz) return 0;
            for (int i = 1; i < psd.Count; i++)
            {
                if (f > psd[i].Hz) continue;
                var (f0, g0) = psd[i - 1];
                var (f1, g1) = psd[i];
                if (f1 <= f0) return g1;
                if (g0 <= 0 || g1 <= 0) return g0 + (g1 - g0) * (f - f0) / (f1 - f0);
                double t = Math.Log(f / f0) / Math.Log(f1 / f0);
                return Math.Exp(Math.Log(g0) + t * Math.Log(g1 / g0));
            }

            return psd[psd.Count - 1].G2;
        }

        /// <summary>The input's mean square (g²): its PSD integrated over its band, piece by piece as a power law.</summary>
        public static double MeanSquare(IReadOnlyList<(double Hz, double G2)> psd)
        {
            double s = 0;
            for (int i = 1; i < psd.Count; i++)
            {
                var (f0, g0) = psd[i - 1];
                var (f1, g1) = psd[i];
                if (f1 <= f0) continue;
                if (g0 <= 0 || g1 <= 0 || Math.Abs(g1 - g0) < 1e-15 * g0)
                {
                    s += 0.5 * (g0 + g1) * (f1 - f0);
                    continue;
                }

                double b = Math.Log(g1 / g0) / Math.Log(f1 / f0);
                s += Math.Abs(b + 1) < 1e-9 ? g0 * f0 * Math.Log(f1 / f0) : g0 / Math.Pow(f0, b) * (Math.Pow(f1, b + 1) - Math.Pow(f0, b + 1)) / (b + 1);
            }

            return s;
        }

        public static RandomVibrationResult Run(PolyMesh part, PartStudy study, IReadOnlyList<(double Hz, double G2)> psd, Vec3 axis, int modeCount = 20, double damping = 0.02,
            CancellationToken cancel = default)
        {
            if (psd.Count < 2) throw new ArgumentException("the PSD needs at least two points");
            var st = new PartStudy { Material = study.Material, ElementSize = study.ElementSize, Gravity = true };   // the load is the shaking; gravity only lets the study be made
            foreach (var f in study.Fixtures) st.Fixtures.Add(f);
            var (model, _, mesh) = PartStudyRunner.PrepareWith(part, st, (s, h) => TetMesh.FromSolid(s, h, 2), study.ElementSize * 0.001, cancel);
            var modes = model.NaturalFrequencies(Math.Max(1, modeCount), model.Fixed, false, cancel);
            int m = modes.Frequencies.Count, n = model.DofCount, nodes = mesh.Nodes.Count;
            var dir = axis.Normalized();
            var mass = model.AssembleMass(cancel);
            var r = new double[n];
            var mr = new double[n];
            for (int i = 0; i < nodes; i++)
            {
                r[3 * i] = dir.X;
                r[3 * i + 1] = dir.Y;
                r[3 * i + 2] = dir.Z;
            }

            mass.Multiply(r, mr);
            double total = 0;
            for (int i = 0; i < n; i++)
                if (!model.Fixed[i]) total += r[i] * mr[i];
            var gamma = new double[m];
            var w = new double[m];
            var result = new RandomVibrationResult
            {
                Frequencies = modes.Frequencies.ToArray(), MassShares = new double[m], Material = model.Material.Name,
                Grms = Math.Sqrt(MeanSquare(psd)), Nodes = mesh.Nodes.ToArray()
            };
            for (int i = 0; i < m; i++)
            {
                var phi = modes.Shapes[i];
                double g = 0;
                for (int k = 0; k < n && k < phi.Length; k++) g += phi[k] * mr[k];
                gamma[i] = g;
                w[i] = 2 * Math.PI * modes.Frequencies[i];
                result.MassShares[i] = total > 0 ? g * g / total : 0;
            }

            if (result.MassShares.Sum() < 0.8)
                result.Notes.Add($"The modes used move {result.MassShares.Sum():P0} of the part's mass along the axis: more modes would follow the shaking better.");
            if (modes.Frequencies.Count > 0 && modes.Frequencies[m - 1] < psd[psd.Count - 1].Hz)
                result.Notes.Add($"The highest mode used ({modes.Frequencies[m - 1]:0} Hz) is below the PSD's top ({psd[psd.Count - 1].Hz:0} Hz).");

            // the frequencies: a log grid over the band, and close round each mode within the band
            var fs = new SortedSet<double>();
            double lo = psd[0].Hz, hi = psd[psd.Count - 1].Hz;
            for (int i = 0; i <= 3000; i++) fs.Add(lo * Math.Pow(hi / lo, i / 3000.0));
            foreach (double fn in modes.Frequencies)
                for (int k = -60; k <= 60; k++)
                {
                    double f = fn * (1 + damping * k / 10.0);
                    if (f > lo && f < hi) fs.Add(f);
                }

            foreach (var (hz, _) in psd) fs.Add(hz);
            var freq = fs.ToArray();

            // the modes' cross-spectral moments (relative displacement per unit, base acceleration in m/s²)
            var moments = new double[4][,];
            for (int p = 0; p < 4; p++) moments[p] = new double[m, m];
            int[] power = { 0, 1, 2, 4 };
            var hRe = new double[m];
            var hIm = new double[m];
            double[] prev = new double[4 * m * m], cur = new double[4 * m * m];
            for (int q = 0; q < freq.Length; q++)
            {
                double f = freq[q], big = 2 * Math.PI * f, ga = Psd(psd, f) * G0 * G0;
                for (int i = 0; i < m; i++)
                {
                    // H = −Γ / (ω² − Ω² + 2iζωΩ)
                    double re = w[i] * w[i] - big * big, im = 2 * damping * w[i] * big, d = re * re + im * im;
                    hRe[i] = -gamma[i] * re / d;
                    hIm[i] = gamma[i] * im / d;
                }

                for (int p = 0; p < 4; p++)
                {
                    double fp = Math.Pow(f, power[p]) * ga;
                    for (int i = 0; i < m; i++)
                    for (int j = 0; j < m; j++)
                        cur[(p * m + i) * m + j] = fp * (hRe[i] * hRe[j] + hIm[i] * hIm[j]);
                }

                if (q > 0)
                {
                    double df = f - freq[q - 1];
                    for (int p = 0; p < 4; p++)
                    for (int i = 0; i < m; i++)
                    for (int j = 0; j < m; j++)
                    {
                        int o = (p * m + i) * m + j;
                        moments[p][i, j] += 0.5 * df * (prev[o] + cur[o]);
                    }
                }

                (prev, cur) = (cur, prev);
            }

            // each mode's stress at the nodes (Pa per unit of its coordinate)
            var shapeStress = new double[m][];
            for (int i = 0; i < m; i++) shapeStress[i] = NodeStress(model, mesh, modes.Shapes[i]);

            var (kSn, cSn) = SpectralFatigue.SnLine(model.Material);
            result.RmsStress = new double[nodes];
            result.CrossingRate = new double[nodes];
            result.LifeHours = new double[nodes];
            var a = new double[m, m];
            double worst = double.PositiveInfinity, highest = -1;
            for (int nd = 0; nd < nodes; nd++)
            {
                for (int i = 0; i < m; i++)
                for (int j = i; j < m; j++)
                    a[i, j] = a[j, i] = Quadratic(shapeStress[i], shapeStress[j], nd);
                double m0 = 0, m1 = 0, m2 = 0, m4 = 0;
                for (int i = 0; i < m; i++)
                for (int j = 0; j < m; j++)
                {
                    m0 += a[i, j] * moments[0][i, j];
                    m1 += a[i, j] * moments[1][i, j];
                    m2 += a[i, j] * moments[2][i, j];
                    m4 += a[i, j] * moments[3][i, j];
                }

                result.RmsStress[nd] = Math.Sqrt(Math.Max(0, m0));
                result.CrossingRate[nd] = m0 > 0 ? Math.Sqrt(Math.Max(0, m2) / m0) : 0;
                double rate = SpectralFatigue.DirlikFromMoments(m0, m1, m2, m4, kSn, cSn);
                result.LifeHours[nd] = rate > 0 ? 1 / rate / 3600 : double.PositiveInfinity;
                if (result.LifeHours[nd] < worst)
                {
                    worst = result.LifeHours[nd];
                    result.WorstNode = nd;
                }

                if (result.RmsStress[nd] > highest)
                {
                    highest = result.RmsStress[nd];
                    result.HighestNode = nd;
                }
            }

            return result;
        }

        /// <summary>σᵢᵀ·Q·σⱼ at a node, Q von Mises's quadratic form (σ_vm² = σᵀQσ).</summary>
        private static double Quadratic(double[] si, double[] sj, int node)
        {
            int o = 6 * node;
            double xi = si[o], yi = si[o + 1], zi = si[o + 2], xj = sj[o], yj = sj[o + 1], zj = sj[o + 2];
            return xi * xj + yi * yj + zi * zj - 0.5 * (xi * yj + yi * xj + yi * zj + zi * yj + zi * xj + xi * zj)
                   + 3 * (si[o + 3] * sj[o + 3] + si[o + 4] * sj[o + 4] + si[o + 5] * sj[o + 5]);
        }

        /// <summary>A displacement field's stress at each node (6 a node: xx, yy, zz, xy, yz, zx), the elements' values at it averaged.</summary>
        public static double[] NodeStress(ElasticModel model, TetMesh mesh, IReadOnlyList<float> shape)
        {
            int nodes = mesh.Nodes.Count;
            var u = new double[3 * nodes];
            for (int i = 0; i < u.Length && i < shape.Count; i++) u[i] = shape[i];
            var s = new double[6 * nodes];
            var count = new int[nodes];
            var l = new double[4];
            var grad = new double[9];
            var strain = new double[6];
            var stress = new double[6];
            int npe = mesh.NodesPerElement;
            for (int e = 0; e < mesh.Elements.Count; e++)
            {
                var el = mesh.Elements[e];
                for (int k = 0; k < npe; k++)
                {
                    Array.Clear(l, 0, 4);
                    if (k < 4) l[k] = 1;
                    else
                    {
                        l[TetMesh.Edges[k - 4, 0]] = 0.5;
                        l[TetMesh.Edges[k - 4, 1]] = 0.5;
                    }

                    model.ElementFields(e, l, u, grad, strain, stress);
                    int o = 6 * el[k];
                    for (int c = 0; c < 6; c++) s[o + c] += stress[c];
                    count[el[k]]++;
                }
            }

            for (int i = 0; i < nodes; i++)
                if (count[i] > 0)
                    for (int c = 0; c < 6; c++)
                        s[6 * i + c] /= count[i];
            return s;
        }
    }
}
