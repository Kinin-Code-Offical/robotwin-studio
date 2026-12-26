using System;
using RobotTwin.CoreSim.Mechanics;
using System.Collections.Generic;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[fem-buyuk] A part carried through large displacements: where it ends, and the path it took.</summary>
    public sealed class LargeSolution
    {
        /// <summary>The displacement at the end of the path (m, 3 a node).</summary>
        public double[] Displacement { get; set; } = Array.Empty<double>();

        /// <summary>Each converged point of the path: the load factor and the displacement there.</summary>
        public List<(double Factor, double[] Displacement)> Path { get; } = new List<(double, double[])>();

        public int Iterations { get; set; }

        public bool Converged { get; set; }
    }

    /// <summary>
    /// [fem-buyuk] Geometric nonlinearity by the total Lagrangian formulation: the deformation gradient F = I + ∇u, the
    /// Green–Lagrange strain E = ½(FᵀF − I), Saint Venant–Kirchhoff's second Piola–Kirchhoff stress S = λ·tr(E)·I + 2μE (the
    /// part's own elastic constants: large rotations, small strains), the internal force ∫ (F·S)·∇N dV₀ over the part as made.
    /// Each load step's equilibrium by Newton's method on the consistent tangent, its material part
    /// λ(F∇Na)(F∇Nb)ᵀ + μ[(FFᵀ)(∇Na·∇Nb) + (F∇Nb)(F∇Na)ᵀ] and its geometric part ∇Na·S·∇Nb·I; past a limit point the load is
    /// followed by Crisfield's spherical arc length, the load factor an unknown beside the displacement.
    /// </summary>
    public sealed partial class ElasticModel
    {
        /// <summary>
        /// [fem-buyuk] Takes the part to the load <paramref name="f"/> in <paramref name="steps"/> equal steps (load control).
        /// With <paramref name="arcLength"/> the steps are of equal length along the path instead (load and displacement
        /// together), so the path goes on past where the load peaks; it stops at the load factor 1 or after
        /// <paramref name="steps"/> × 4 steps.
        /// </summary>
        public LargeSolution SolveLarge(double[] f, bool[] fixedDof, int steps = 10, bool arcLength = false, Action<double, double[]>? onStep = null, CancellationToken cancel = default)
        {
            if (Stiffness == null) Assemble(cancel);
            int dofs = DofCount;
            var u = new double[dofs];
            var fint = new double[dofs];
            var r = new double[dofs];
            var du = new double[dofs];
            var dut = new double[dofs];
            var result = new LargeSolution { Converged = true };
            double fnorm = 0;
            for (int i = 0; i < dofs; i++)
                if (!fixedDof[i]) fnorm += f[i] * f[i];
            fnorm = Math.Sqrt(fnorm);
            if (fnorm == 0) return result;

            double lambda = 0, dl = 1.0 / Math.Max(1, steps), radius = double.NaN, psi2 = 1;
            var uPrev = new double[dofs];
            double lPrev = 0, lPrevStep = 0;
            var uPrevStep = Array.Empty<double>();
            int maxSteps = arcLength ? 40 * steps : steps;
            for (int step = 1; step <= maxSteps && lambda < 1 - 1e-12; step++)
            {
                cancel.ThrowIfCancellationRequested();
                Array.Copy(u, uPrev, dofs);
                lPrev = lambda;
                bool done = false;
                if (!arcLength)
                {
                    lambda = Math.Min(1, lambda + dl);
                    for (int it = 0; it < 50; it++)
                    {
                        var kt = LargeTangent(u, fint, cancel);
                        double rn = 0;
                        for (int i = 0; i < dofs; i++)
                        {
                            r[i] = fixedDof[i] ? 0 : lambda * f[i] - fint[i];
                            rn += r[i] * r[i];
                        }

                        result.Iterations++;
                        if (Math.Sqrt(rn) <= 1e-9 * fnorm)
                        {
                            done = true;
                            break;
                        }

                        Solve(kt, fixedDof, r, du, cancel);
                        for (int i = 0; i < dofs; i++)
                            if (!fixedDof[i]) u[i] += du[i];
                        if (Settled(du, u, fixedDof))
                        {
                            done = true;
                            break;
                        }
                    }
                }
                else
                {
                    // Crisfield: the predictor along the tangent, of the radius the first step set; the corrector keeps
                    // |Δu|² + (Δλ·ψ)² on the sphere about the step's start (ψ: the load's scale, set from the first step)
                    var kt = LargeTangent(u, fint, cancel);
                    Solve(kt, fixedDof, f, dut, cancel);
                    double tt = Dot(dut, dut, fixedDof);
                    if (double.IsNaN(radius))
                    {
                        // ψ² = |K⁻¹f|² at the start: a unit of load weighs in the sphere as the displacement it makes
                        psi2 = Math.Max(tt, 1e-30);
                        radius = dl * Math.Sqrt(tt + psi2);
                    }

                    double sign = step == 1 || Dot(dut, Sub(u, uPrevStep, dofs), fixedDof) + psi2 * (lambda - lPrevStep) >= 0 ? 1 : -1;
                    double dlam = sign * radius / Math.Sqrt(tt + psi2);
                    int iters = 1;
                    lambda += dlam;
                    for (int i = 0; i < dofs; i++)
                        if (!fixedDof[i]) u[i] += dlam * dut[i];
                    for (int it = 0; it < 50; it++)
                    {
                        kt = LargeTangent(u, fint, cancel);
                        double rn = 0;
                        for (int i = 0; i < dofs; i++)
                        {
                            r[i] = fixedDof[i] ? 0 : lambda * f[i] - fint[i];
                            rn += r[i] * r[i];
                        }

                        result.Iterations++;
                        if (Math.Sqrt(rn) <= 1e-9 * fnorm)
                        {
                            done = true;
                            break;
                        }

                        Solve(kt, fixedDof, new[] { r, f }, new[] { du, dut }, cancel);
                        // the constraint: |a + du + δλ·dut|² + ψ²(Δλ + δλ)² = s², a = u − u₀, Δλ = λ − λ₀
                        var a = Sub(u, uPrev, dofs);
                        double dL = lambda - lPrev;
                        var ar = Add(a, du, dofs);
                        double qa = Dot(dut, dut, fixedDof) + psi2, qb = 2 * (Dot(ar, dut, fixedDof) + psi2 * dL), qc = Dot(ar, ar, fixedDof) + psi2 * dL * dL - radius * radius;
                        double disc = qb * qb - 4 * qa * qc;
                        if (disc < 0) disc = 0;
                        double s1 = (-qb + Math.Sqrt(disc)) / (2 * qa), s2 = (-qb - Math.Sqrt(disc)) / (2 * qa);
                        // the root that keeps going the way the step went
                        double d1 = Dot(Add(ar, Scale(dut, s1, dofs), dofs), a, fixedDof) + psi2 * (dL + s1) * dL;
                        double d2 = Dot(Add(ar, Scale(dut, s2, dofs), dofs), a, fixedDof) + psi2 * (dL + s2) * dL;
                        double dlm = d1 >= d2 ? s1 : s2;
                        lambda += dlm;
                        for (int i = 0; i < dofs; i++)
                            if (!fixedDof[i]) u[i] += du[i] + dlm * dut[i];
                        if (Settled(Add(du, Scale(dut, dlm, dofs), dofs), u, fixedDof) && Math.Abs(dlm) <= 1e-10 * Math.Max(1, Math.Abs(lambda)))
                        {
                            done = true;
                            break;
                        }

                        iters = it + 1;
                    }

                    // Crisfield's own: the next radius by how hard this one was (five iterations wanted)
                    if (done) radius *= Math.Max(0.5, Math.Min(2, Math.Sqrt(5.0 / Math.Max(1, iters))));

                    if (lambda > 1)
                    {
                        // the last step overshot the full load: back to its start, and load control to 1
                        Array.Copy(uPrev, u, dofs);
                        lambda = lPrev;
                        arcLength = false;
                        dl = 1 - lambda;
                        step--;
                        maxSteps = step + 1;
                        continue;
                    }
                }

                if (!done) result.Converged = false;
                uPrevStep = (double[])uPrev.Clone();
                lPrevStep = lPrev;
                result.Path.Add((lambda, (double[])u.Clone()));
                onStep?.Invoke(lambda, u);
                if (!done) break;
            }

            result.Displacement = u;
            return result;
        }

        /// <summary>A Newton correction this small next to where it is (10⁻¹⁰): rounding, not progress.</summary>
        private static bool Settled(double[] du, double[] u, bool[] fixedDof) => Math.Sqrt(Dot(du, du, fixedDof)) <= 1e-10 * Math.Max(1e-12, Math.Sqrt(Dot(u, u, fixedDof)));

        /// <summary>
        /// [fem-buyuk] The Cauchy (true) stress of a large displacement at the nodes (6 a node, Pa): σ = F·S·Fᵀ / det F in
        /// each element at its nodes, averaged over a node's elements, the deformed part's own stress.
        /// </summary>
        public double[] LargeStress(double[] u)
        {
            int nn = Mesh.Nodes.Count;
            var s = new double[nn * 6];
            var count = new int[nn];
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var l = new double[4];
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var way = Elastic(e, out _, out double lam, out double mu);
                var six = way != null ? new double[6] : null;
                for (int a = 0; a < _npe; a++)
                {
                    Array.Clear(l, 0, 4);
                    if (a < 4) l[a] = 1;
                    else
                    {
                        l[TetMesh.Edges[a - 4, 0]] = 0.5;
                        l[TetMesh.Edges[a - 4, 1]] = 0.5;
                    }

                    Gradients(el, l, n, dn, g);
                    var f = new double[9];
                    f[0] = f[4] = f[8] = 1;
                    for (int b = 0; b < _npe; b++)
                    {
                        int nd = el[b];
                        for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                            f[3 * i + j] += u[3 * nd + i] * g[3 * b + j];
                    }

                    // E = ½(FᵀF − I), S = λ tr(E) I + 2μ E, σ = F S Fᵀ / J
                    var c = new double[9];
                    for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        for (int k = 0; k < 3; k++) c[3 * i + j] += f[3 * k + i] * f[3 * k + j];
                    double tr = lam * 0.5 * (c[0] + c[4] + c[8] - 3);
                    var sp = new double[9];
                    for (int i = 0; i < 9; i++) sp[i] = mu * (c[i] - (i % 4 == 0 ? 1 : 0)) + (i % 4 == 0 ? tr : 0);
                    if (way != null)
                    {
                        Array.Clear(six!, 0, 6);
                        way.AddStress(0.5 * (c[0] - 1), 0.5 * (c[4] - 1), 0.5 * (c[8] - 1), c[1], c[5], c[2], six!, 0);
                        for (int i = 0; i < 9; i++) sp[i] += six![i % 4 == 0 ? i / 4 : i is 1 or 3 ? 3 : i is 5 or 7 ? 4 : 5];
                    }

                    double det = f[0] * (f[4] * f[8] - f[5] * f[7]) - f[1] * (f[3] * f[8] - f[5] * f[6]) + f[2] * (f[3] * f[7] - f[4] * f[6]);
                    var sig = new double[9];
                    for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        double v = 0;
                        for (int p = 0; p < 3; p++)
                        for (int q = 0; q < 3; q++) v += f[3 * i + p] * sp[3 * p + q] * f[3 * j + q];
                        sig[3 * i + j] = v / Math.Max(1e-12, det);
                    }

                    int o = el[a] * 6;
                    s[o] += sig[0];
                    s[o + 1] += sig[4];
                    s[o + 2] += sig[8];
                    s[o + 3] += sig[1];
                    s[o + 4] += sig[5];
                    s[o + 5] += sig[2];
                    count[el[a]]++;
                }
            }

            for (int i = 0; i < nn; i++)
                if (count[i] > 0)
                    for (int k = 0; k < 6; k++) s[i * 6 + k] /= count[i];
            return s;
        }

        private static double Dot(double[] a, double[] b, bool[] fixedDof)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++)
                if (!fixedDof[i]) s += a[i] * b[i];
            return s;
        }

        private static double[] Sub(double[] a, double[] b, int n)
        {
            var c = new double[n];
            if (b.Length < n) Array.Copy(a, c, n);
            else
                for (int i = 0; i < n; i++) c[i] = a[i] - b[i];
            return c;
        }

        private static double[] Add(double[] a, double[] b, int n)
        {
            var c = new double[n];
            for (int i = 0; i < n; i++) c[i] = a[i] + b[i];
            return c;
        }

        private static double[] Scale(double[] a, double s, int n)
        {
            var c = new double[n];
            for (int i = 0; i < n; i++) c[i] = a[i] * s;
            return c;
        }

        private void Solve(SparseMatrix k, bool[] fixedDof, double[] b, double[] x, CancellationToken cancel) => Solve(k, fixedDof, new[] { b }, new[] { x }, cancel);

        /// <summary>Solves K·x = b on the free components for each right side: by one factor, or by conjugate gradients when it is too wide.</summary>
        private void Solve(SparseMatrix k, bool[] fixedDof, double[][] b, double[][] x, CancellationToken cancel)
        {
            var factor = FactorOf(k, fixedDof, cancel);
            for (int s = 0; s < b.Length; s++)
            {
                var rhs = (double[])b[s].Clone();
                for (int i = 0; i < rhs.Length; i++)
                    if (fixedDof[i]) rhs[i] = 0;
                Array.Clear(x[s], 0, x[s].Length);
                if (factor != null) factor.Solve(rhs, x[s]);
                else ConjugateGradient.Solve(k, rhs, x[s], fixedDof, Math.Min(Tolerance, 1e-10), 0, cancel);
            }
        }

        /// <summary>[fem-buyuk] The internal force of the displacement <paramref name="u"/> (into <paramref name="fint"/>) and its consistent tangent.</summary>
        private SparseMatrix LargeTangent(double[] u, double[] fint, CancellationToken cancel)
        {
            var k = Pattern();
            Array.Clear(fint, 0, fint.Length);
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var fg = new double[30];   // F·∇Na for each node
            var ke = new double[_npe * 3 * _npe * 3];
            var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            int m3 = _npe * 3;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                if ((e & 1023) == 0) cancel.ThrowIfCancellationRequested();
                var el = Mesh.Elements[e];
                var way = Elastic(e, out _, out double lam, out double mu);
                var six = way != null ? new double[6] : null;
                Array.Clear(ke, 0, ke.Length);
                for (int q = 0; q < rules.Length; q++)
                {
                    double det = Gradients(el, rules[q], n, dn, g);
                    double w = weights[q] * Math.Abs(det);
                    // F = I + Σ u_a ⊗ ∇Na
                    double f00 = 1, f01 = 0, f02 = 0, f10 = 0, f11 = 1, f12 = 0, f20 = 0, f21 = 0, f22 = 1;
                    for (int a = 0; a < _npe; a++)
                    {
                        int nd = el[a];
                        double ux = u[3 * nd], uy = u[3 * nd + 1], uz = u[3 * nd + 2], gx = g[3 * a], gy = g[3 * a + 1], gz = g[3 * a + 2];
                        f00 += ux * gx; f01 += ux * gy; f02 += ux * gz;
                        f10 += uy * gx; f11 += uy * gy; f12 += uy * gz;
                        f20 += uz * gx; f21 += uz * gy; f22 += uz * gz;
                    }

                    // E = ½(FᵀF − I), S = λ tr(E) I + 2μ E
                    double c00 = f00 * f00 + f10 * f10 + f20 * f20, c11 = f01 * f01 + f11 * f11 + f21 * f21, c22 = f02 * f02 + f12 * f12 + f22 * f22;
                    double c01 = f00 * f01 + f10 * f11 + f20 * f21, c12 = f01 * f02 + f11 * f12 + f21 * f22, c02 = f00 * f02 + f10 * f12 + f20 * f22;
                    double e00 = 0.5 * (c00 - 1), e11 = 0.5 * (c11 - 1), e22 = 0.5 * (c22 - 1), e01 = 0.5 * c01, e12 = 0.5 * c12, e02 = 0.5 * c02;
                    double tr = lam * (e00 + e11 + e22);
                    double s00 = tr + 2 * mu * e00, s11 = tr + 2 * mu * e11, s22 = tr + 2 * mu * e22, s01 = 2 * mu * e01, s12 = 2 * mu * e12, s02 = 2 * mu * e02;
                    Vec3 fp = Vec3.Zero, fSide = Vec3.Zero, fOther = Vec3.Zero;
                    if (way != null)
                    {
                        (six![0], six[1], six[2], six[3], six[4], six[5]) = (s00, s11, s22, s01, s12, s02);
                        way.AddStress(e00, e11, e22, c01, c12, c02, six, 0);
                        (s00, s11, s22, s01, s12, s02) = (six[0], six[1], six[2], six[3], six[4], six[5]);
                        Vec3 Gone(Vec3 y) => new Vec3(f00 * y.X + f01 * y.Y + f02 * y.Z, f10 * y.X + f11 * y.Y + f12 * y.Z, f20 * y.X + f21 * y.Y + f22 * y.Z);
                        (fp, fSide, fOther) = (Gone(way.Way), Gone(way.Side), Gone(way.Other));
                    }

                    // P = F·S, internal force Σ P·∇Na
                    double p00 = f00 * s00 + f01 * s01 + f02 * s02, p01 = f00 * s01 + f01 * s11 + f02 * s12, p02 = f00 * s02 + f01 * s12 + f02 * s22;
                    double p10 = f10 * s00 + f11 * s01 + f12 * s02, p11 = f10 * s01 + f11 * s11 + f12 * s12, p12 = f10 * s02 + f11 * s12 + f12 * s22;
                    double p20 = f20 * s00 + f21 * s01 + f22 * s02, p21 = f20 * s01 + f21 * s11 + f22 * s12, p22 = f20 * s02 + f21 * s12 + f22 * s22;
                    // FFᵀ
                    double b00 = f00 * f00 + f01 * f01 + f02 * f02, b11 = f10 * f10 + f11 * f11 + f12 * f12, b22 = f20 * f20 + f21 * f21 + f22 * f22;
                    double b01 = f00 * f10 + f01 * f11 + f02 * f12, b02 = f00 * f20 + f01 * f21 + f02 * f22, b12 = f10 * f20 + f11 * f21 + f12 * f22;
                    for (int a = 0; a < _npe; a++)
                    {
                        double gx = g[3 * a], gy = g[3 * a + 1], gz = g[3 * a + 2];
                        int nd = el[a];
                        fint[3 * nd] += w * (p00 * gx + p01 * gy + p02 * gz);
                        fint[3 * nd + 1] += w * (p10 * gx + p11 * gy + p12 * gz);
                        fint[3 * nd + 2] += w * (p20 * gx + p21 * gy + p22 * gz);
                        fg[3 * a] = f00 * gx + f01 * gy + f02 * gz;
                        fg[3 * a + 1] = f10 * gx + f11 * gy + f12 * gz;
                        fg[3 * a + 2] = f20 * gx + f21 * gy + f22 * gz;
                    }

                    for (int a = 0; a < _npe; a++)
                    {
                        double ax = g[3 * a], ay = g[3 * a + 1], az = g[3 * a + 2];
                        // S·∇Na
                        double sa0 = s00 * ax + s01 * ay + s02 * az, sa1 = s01 * ax + s11 * ay + s12 * az, sa2 = s02 * ax + s12 * ay + s22 * az;
                        for (int b = 0; b < _npe; b++)
                        {
                            double bx = g[3 * b], by = g[3 * b + 1], bz = g[3 * b + 2];
                            double dot = ax * bx + ay * by + az * bz, geo = sa0 * bx + sa1 * by + sa2 * bz;
                            int r0 = 3 * a * m3 + 3 * b;
                            way?.AddTangent(ke, r0, m3, w, new Vec3(ax, ay, az), new Vec3(bx, by, bz), new Vec3(fg[3 * a], fg[3 * a + 1], fg[3 * a + 2]),
                                new Vec3(fg[3 * b], fg[3 * b + 1], fg[3 * b + 2]), fp, fSide, fOther, b00, b01, b02, b11, b12, b22);
                            for (int i = 0; i < 3; i++)
                            {
                                double fai = fg[3 * a + i], fbi = fg[3 * b + i];
                                for (int kk = 0; kk < 3; kk++)
                                {
                                    double bik = i == 0 ? (kk == 0 ? b00 : kk == 1 ? b01 : b02) : i == 1 ? (kk == 0 ? b01 : kk == 1 ? b11 : b12) : (kk == 0 ? b02 : kk == 1 ? b12 : b22);
                                    double v = lam * fai * fg[3 * b + kk] + mu * (bik * dot + fbi * fg[3 * a + kk]);
                                    if (i == kk) v += geo;
                                    ke[r0 + i * m3 + kk] += w * v;
                                }
                            }
                        }
                    }
                }

                for (int a = 0; a < _npe; a++)
                    for (int i = 0; i < 3; i++)
                    {
                        int row = 3 * el[a] + i;
                        for (int b = 0; b < _npe; b++)
                        {
                            int pos = k.Find(row, 3 * el[b]);
                            int src = (3 * a + i) * m3 + 3 * b;
                            k.Values[pos] += ke[src];
                            k.Values[pos + 1] += ke[src + 1];
                            k.Values[pos + 2] += ke[src + 2];
                        }
                    }
            }

            return k;
        }
    }
}
