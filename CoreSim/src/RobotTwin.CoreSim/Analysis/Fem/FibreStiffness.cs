using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [lif-esnekligi] The elasticity of a material whose fibres run one way: stiff along them, much softer across them and in sliding along them, alike
    /// all round them. σ = λ·tr(ε)·I + 2μ·ε + α·[(p·ε·p)·I + tr(ε)·p⊗p] + 2δ·(p⊗ε·p + ε·p⊗p) + β·(p·ε·p)·p⊗p with p the fibres' way: what a material
    /// alike every way has (λ, μ) and what the fibres add to it, so every sum of the solver keeps its shape and takes the rest from here.
    /// [katman-esnekligi] Plywood and MDF are the same the other way round: alike all round in their plane, soft the one way through their layers.
    /// </summary>
    internal sealed class FibreStiffness
    {
        public readonly double Lame, Shear;
        private readonly double _al, _de, _be, _along, _across, _nu, _nuAcross, _slide;
        private readonly Vec3 _p;

        private FibreStiffness(StructuralMaterial m, Vec3 way)
        {
            _p = way.Normalized();
            (_along, _across, _nu, _nuAcross, _slide) = m.Grain == MaterialGrain.Layers
                ? (m.E * m.AcrossShare, m.E, m.NuAcross * m.AcrossShare, m.Nu, m.E * m.SlideStiffness)
                : (m.E, m.E * m.AcrossShare, m.Nu, m.NuAcross, m.E * m.SlideStiffness);
            double n = _across / _along, d = 1 - _nuAcross - 2 * n * _nu * _nu;
            double c11 = _along * (1 - _nuAcross) / d, c12 = _across * _nu / d;
            Lame = _across * (_nuAcross + n * _nu * _nu) / ((1 + _nuAcross) * d);
            Shear = _across / (2 * (1 + _nuAcross));
            _al = c12 - Lame;
            _de = _slide - Shear;
            _be = c11 - Lame - 2 * Shear - 2 * _al - 4 * _de;
        }

        /// <summary>A material's, its fibres along <paramref name="way"/> or its layers stacked along it; null for one that is as stiff every way.</summary>
        public static FibreStiffness? Of(StructuralMaterial m, Vec3 way) => m.Grain != MaterialGrain.None && m.AcrossShare < 1 && way.LengthSquared > 1e-18 ? new FibreStiffness(m, way) : null;

        /// <summary>What the fibres add to a stress (xx yy zz xy yz zx) under a strain, its last three the shear angles.</summary>
        public void AddStress(double exx, double eyy, double ezz, double gxy, double gyz, double gzx, double[] s, int o)
        {
            double x = _p.X, y = _p.Y, z = _p.Z;
            double ex = exx * x + 0.5 * (gxy * y + gzx * z), ey = eyy * y + 0.5 * (gxy * x + gyz * z), ez = ezz * z + 0.5 * (gyz * y + gzx * x);
            double pep = x * ex + y * ey + z * ez, round = _al * pep, own = _al * (exx + eyy + ezz) + _be * pep, d = 2 * _de;
            s[o] += round + own * x * x + 2 * d * x * ex;
            s[o + 1] += round + own * y * y + 2 * d * y * ey;
            s[o + 2] += round + own * z * z + 2 * d * z * ez;
            s[o + 3] += own * x * y + d * (x * ey + y * ex);
            s[o + 4] += own * y * z + d * (y * ez + z * ey);
            s[o + 5] += own * z * x + d * (z * ex + x * ez);
        }


        /// <summary>The load a free strain ε puts on a node, over ε and beyond (3λ + 2μ)·∇N.</summary>
        public Vec3 FreeLoad(Vec3 grad) => grad * _al + _p * ((3 * _al + 4 * _de + _be) * _p.Dot(grad));

        /// <summary>What they add to a 3 × 3 block of the stiffness between two nodes whose shapes' gradients are a and b.</summary>
        public void AddStiffness(double[] ke, int at, int row, double w, Vec3 a, Vec3 b)
        {
            Add(ke, at, row, w, a, b, a, b, _p, 1, 0, 0, 1, 0, 1);
        }

        /// <summary>The same bent far: what points into space goes with the part, F·a, F·b, F·p and F·Fᵀ in place of a, b, p and I.</summary>
        public void AddTangent(double[] ke, int at, int row, double w, Vec3 a, Vec3 b, Vec3 fa, Vec3 fb, Vec3 fp, double b00, double b01, double b02, double b11, double b12, double b22)
        {
            Add(ke, at, row, w, a, b, fa, fb, fp, b00, b01, b02, b11, b12, b22);
        }

        public Vec3 Way => _p;

        public (double Along, double Across, double Nu, double NuAcross, double Slide) Constants => (_along, _across, _nu, _nuAcross, _slide);

        private void Add(double[] ke, int at, int row, double w, Vec3 a, Vec3 b, Vec3 fa, Vec3 fb, Vec3 fp, double b00, double b01, double b02, double b11, double b12, double b22)
        {
            double pa = _p.Dot(a), pb = _p.Dot(b), al = w * _al, de = w * _de, own = w * _be * pa * pb + de * a.Dot(b), both = de * pa * pb;
            // the i-th row: [α·Aᵢ·pb + own·Pᵢ]·Pⱼ + δ·pb·Pᵢ·Aⱼ + [α·Pᵢ·pa]·Bⱼ + δ·pa·Bᵢ·Pⱼ + δ·pa·pb·(F·Fᵀ)ᵢⱼ
            void Row(int i, double ai, double bi, double pi, double x0, double x1, double x2)
            {
                double onP = al * ai * pb + own * pi + de * pa * bi, onA = de * pb * pi, onB = al * pi * pa;
                int o = at + i * row;
                ke[o] += onP * fp.X + onA * fa.X + onB * fb.X + both * x0;
                ke[o + 1] += onP * fp.Y + onA * fa.Y + onB * fb.Y + both * x1;
                ke[o + 2] += onP * fp.Z + onA * fa.Z + onB * fb.Z + both * x2;
            }

            Row(0, fa.X, fb.X, fp.X, b00, b01, b02);
            Row(1, fa.Y, fb.Y, fp.Y, b01, b11, b12);
            Row(2, fa.Z, fb.Z, fp.Z, b02, b12, b22);
        }

        /// <summary>The strain (its last three the shear angles) a stress gives.</summary>
        public void Strain(double[] s, int o, double[] into, int at)
        {
            double x = _p.X, y = _p.Y, z = _p.Z;
            double tx = s[o] * x + s[o + 3] * y + s[o + 5] * z, ty = s[o + 3] * x + s[o + 1] * y + s[o + 4] * z, tz = s[o + 5] * x + s[o + 4] * y + s[o + 2] * z;
            double pull = tx * x + ty * y + tz * z, round = s[o] + s[o + 1] + s[o + 2] - pull;
            (tx, ty, tz) = (tx - pull * x, ty - pull * y, tz - pull * z);   // what slides along the fibres
            // the stress of the plane across them: σ − pull·p⊗p − (p⊗t + t⊗p)
            double cross = (1 + _nuAcross) / _across, side = -_nuAcross * round / _across - _nu * pull / _along, along = (pull - _nu * round) / _along, g = 1 / (2 * _slide);
            double E(double sij, double pi, double pj, double ti, double tj, double same) =>
                cross * (sij - pull * pi * pj - pi * tj - pj * ti) + side * (same - pi * pj) + along * pi * pj + g * (pi * tj + pj * ti);
            into[at] = E(s[o], x, x, tx, tx, 1);
            into[at + 1] = E(s[o + 1], y, y, ty, ty, 1);
            into[at + 2] = E(s[o + 2], z, z, tz, tz, 1);
            into[at + 3] = 2 * E(s[o + 3], x, y, tx, ty, 0);
            into[at + 4] = 2 * E(s[o + 4], y, z, ty, tz, 0);
            into[at + 5] = 2 * E(s[o + 5], z, x, tz, tx, 0);
        }

        /// <summary>
        /// [katman-esnekligi] The modulus E' that turns a crack's stress intensity into the energy it lets go, G = K²/E', where the crack lies across
        /// <paramref name="normal"/> and grows along <paramref name="on"/> (Sih, Paris and Irwin): 1/E' = √(a₁₁·a₂₂/2)·√(√(a₂₂/a₁₁) + (2·a₁₂ + a₆₆)/(2·a₁₁)).
        /// </summary>
        public double BesideCrack(Vec3 on, Vec3 normal)
        {
            Vec3 x = on.Normalized(), y = normal.Normalized();
            double Of(double one, double two, double shear) => Compliance(
                one * x.X * x.X + two * y.X * y.X + 2 * shear * x.X * y.X, one * x.Y * x.Y + two * y.Y * y.Y + 2 * shear * x.Y * y.Y, one * x.Z * x.Z + two * y.Z * y.Z + 2 * shear * x.Z * y.Z,
                one * x.X * x.Y + two * y.X * y.Y + shear * (x.X * y.Y + x.Y * y.X), one * x.Y * x.Z + two * y.Y * y.Z + shear * (x.Y * y.Z + x.Z * y.Y), one * x.Z * x.X + two * y.Z * y.X + shear * (x.Z * y.X + x.X * y.Z));
            double a11 = Of(1, 0, 0), a22 = Of(0, 1, 0), a66 = Of(0, 0, 1), a12 = (Of(1, 1, 0) - a11 - a22) / 2;
            return 1 / (Math.Sqrt(a11 * a22 / 2) * Math.Sqrt(Math.Sqrt(a22 / a11) + (2 * a12 + a66) / (2 * a11)));
        }

        /// <summary>A sheet of it, free of stress across its face (the third axis): what its first two ways resist stretching by, each one's part in the other, and shear.</summary>
        public (double First, double Second, double Both, double Shear) InPlane()
        {
            double[] a = new double[6], b = new double[6], c = new double[6];
            Strain(new double[] { 1, 0, 0, 0, 0, 0 }, 0, a, 0);
            Strain(new double[] { 0, 1, 0, 0, 0, 0 }, 0, b, 0);
            Strain(new double[] { 0, 0, 0, 1, 0, 0 }, 0, c, 0);
            double det = a[0] * b[1] - a[1] * b[0];
            return (b[1] / det, a[0] / det, -a[1] / det, 1 / c[3]);   // (fibres askew to both ways also couple stretch and shear: left out)
        }

        /// <summary>σᵀ·C·σ.</summary>
        public double Compliance(double sxx, double syy, double szz, double txy, double tyz, double tzx)
        {
            double x = _p.X, y = _p.Y, z = _p.Z;
            double tx = sxx * x + txy * y + tzx * z, ty = txy * x + syy * y + tyz * z, tz = tzx * x + tyz * y + szz * z;
            double pull = tx * x + ty * y + tz * z, on = tx * tx + ty * ty + tz * tz, slide = on - pull * pull, round = sxx + syy + szz - pull;
            double all = sxx * sxx + syy * syy + szz * szz + 2 * (txy * txy + tyz * tyz + tzx * tzx), across = all - 2 * slide - pull * pull;
            return pull * pull / _along - 2 * _nu * pull * round / _along + ((1 + _nuAcross) * across - _nuAcross * round * round) / _across + slide / _slide;
        }
    }
}
