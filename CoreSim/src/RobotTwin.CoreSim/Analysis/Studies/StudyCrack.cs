using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>
    /// [kirilma-mekanigi] A crack study's crack (<see cref="PartStudy.Crack"/>): an edge crack with a straight front (or, with
    /// <see cref="SurfaceLengthMm"/>, a semi-elliptical surface crack centred there), opening
    /// on the part's surface at <see cref="Point"/> (mm, the part's frame), in the plane across <see cref="Normal"/>, its
    /// front along <see cref="Front"/>, <see cref="LengthMm"/> deep. The study's loads open it; with
    /// <see cref="DeltaForce"/> the loads repeat and the crack grows by Paris's law. Solved by <see cref="PartCrack.Run"/>.
    /// Vectors are three numbers each so the part's file keeps them.
    /// </summary>
    public sealed class StudyCrack
    {
        public double[] Point { get; set; } = { 0, 0, 0 };
        public double[] Normal { get; set; } = { 0, 0, 1 };
        public double[] Front { get; set; } = { 1, 0, 0 };
        public double LengthMm { get; set; } = 1;

        /// <summary>[kirilma-mekanigi-2] A surface crack's length along the surface (mm, 2c); null: an edge crack across the part.</summary>
        public double? SurfaceLengthMm { get; set; }

        /// <summary>K_IC (MPa√m); null: the material's.</summary>
        public double? ToughnessMpa { get; set; }

        /// <summary>The loads' swing in a cycle (N; the loads are its top); null: no cycles, only K.</summary>
        public double? DeltaForce { get; set; }

        /// <summary>Paris's C (m/cycle for ΔK in MPa√m) and m; null: the material's.</summary>
        public double? ParisC { get; set; }

        public double? ParisM { get; set; }

        /// <summary>The threshold ΔK_th (MPa√m); null: the material's (none: 0).</summary>
        public double? ThresholdMpa { get; set; }

        private static Vec3 V(double[]? a) => a != null && a.Length == 3 ? new Vec3(a[0], a[1], a[2]) : Vec3.Zero;

        /// <summary>The crack in the solver's form.</summary>
        public CrackSpec Spec() => new CrackSpec { Point = V(Point), Normal = V(Normal), Front = V(Front), LengthMm = LengthMm, SurfaceLengthMm = SurfaceLengthMm ?? 0 };

        /// <summary>The material's toughness unless one is given (Pa√m; NaN when neither).</summary>
        public double Toughness(StructuralMaterial m) => ToughnessMpa is { } k ? k * 1e6 : m.FractureToughness;

        /// <summary>The cycles in the solver's form, with the material's law where none is given; null without a swing.</summary>
        public CrackCycles? Cycles(StructuralMaterial m) => DeltaForce is { } df
            ? new CrackCycles
            {
                DeltaForce = df, ParisC = ParisC ?? m.ParisC, ParisM = ParisM ?? m.ParisM,
                Threshold = ThresholdMpa is { } t ? t * 1e6 : double.IsNaN(m.ThresholdDeltaK) ? 0 : m.ThresholdDeltaK,
            }
            : null;

        /// <summary>The crack's faults for a study with these loads and material, as the pre-check says them (empty: it can run).</summary>
        public static string[] Faults(StudyCrack? c, double loads, StructuralMaterial m)
        {
            if (c == null) return new[] { "Çatlak tanımlı değil." };
            var list = new List<string>();
            var n = V(c.Normal);
            var f = V(c.Front);
            if (c.Point == null || c.Point.Length != 3 || c.Point.Any(x => !double.IsFinite(x))) list.Add("Çatlağın yeri geçersiz.");
            if (!(n.Length > 1e-9) || !(f.Length > 1e-9)) list.Add("Çatlağın düzlemi ya da cephesi tanımlı değil.");
            else if (Math.Abs(n.Normalized().Dot(f.Normalized())) > 0.999) list.Add("Çatlağın cephesi düzlemin normaliyle aynı yönde olamaz.");
            if (!(c.LengthMm > 0) || !double.IsFinite(c.LengthMm)) list.Add("Çatlağın boyu sıfırdan büyük olmalı.");
            if (c.SurfaceLengthMm is { } sl && (!(sl > 0) || !double.IsFinite(sl))) list.Add("Çatlağın yüzeydeki boyu sıfırdan büyük olmalı.");
            else if (c.SurfaceLengthMm is { } sl2 && c.LengthMm > sl2 / 2 * (1 + 1e-9)) list.Add("Yüzey çatlağının derinliği yüzeydeki boyunun yarısını geçemez.");
            if (c.ToughnessMpa is { } k && !(k > 0)) list.Add("Kırılma tokluğu sıfırdan büyük olmalı.");
            if (c.DeltaForce is { } df)
            {
                if (!(df > 0)) list.Add("Çevrimdeki kuvvet salınımı sıfırdan büyük olmalı.");
                else if (df > loads * (1 + 1e-9)) list.Add("Çevrimdeki kuvvet salınımı yüklerin toplamından büyük olamaz.");
                if (!((c.ParisC ?? m.ParisC) > 0) || !((c.ParisM ?? m.ParisM) > 0)) list.Add("Malzemenin Paris yasası yok: C ve m'yi girin.");
            }

            return list.ToArray();
        }

        public StudyCrack Clone() => new StudyCrack
        {
            Point = (double[])Point.Clone(), Normal = (double[])Normal.Clone(), Front = (double[])Front.Clone(), LengthMm = LengthMm, SurfaceLengthMm = SurfaceLengthMm,
            ToughnessMpa = ToughnessMpa, DeltaForce = DeltaForce, ParisC = ParisC, ParisM = ParisM, ThresholdMpa = ThresholdMpa,
        };
    }
}
