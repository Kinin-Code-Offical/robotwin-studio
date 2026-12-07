using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>[yorulma-omur] One point of a base acceleration's PSD: frequency (Hz) and density (g²/Hz).</summary>
    public sealed class StudyPsdPoint
    {
        public double Hz { get; set; }
        public double G2 { get; set; }

        public StudyPsdPoint() { }

        public StudyPsdPoint(double hz, double g2)
        {
            Hz = hz;
            G2 = g2;
        }
    }

    /// <summary>
    /// [yorulma-omur] A random vibration study's shaking (<see cref="PartStudy.RandomVibration"/>): the base acceleration's PSD
    /// at the held faces along an axis, and how many of the part's modes answer it (the damping is the study's
    /// <see cref="PartStudy.Damping"/>). Solved by <see cref="RandomVibration.Run"/>; the loads of the study are not used, the
    /// shaking is the load.
    /// </summary>
    public sealed class StudyRandom
    {
        /// <summary>The PSD (g²/Hz), frequencies rising, log–log between its points; zero outside them.</summary>
        public List<StudyPsdPoint> Psd { get; set; } = new List<StudyPsdPoint>();

        /// <summary>"x", "y", "z", or "custom" for the direction in <see cref="X"/>, <see cref="Y"/>, <see cref="Z"/>.</summary>
        public string Axis { get; set; } = "z";

        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; } = 1;

        /// <summary>The part's lowest modes used (1 … 100).</summary>
        public int Modes { get; set; } = 20;

        /// <summary>The shaking's direction, unit length.</summary>
        public Vec3 Direction() => (Axis ?? "z").Trim().ToLowerInvariant() switch
        {
            "x" => Vec3.UnitX,
            "y" => Vec3.UnitY,
            "z" => Vec3.UnitZ,
            _ => new Vec3(X, Y, Z).Length > 1e-12 ? new Vec3(X, Y, Z).Normalized() : Vec3.UnitZ,
        };

        /// <summary>The PSD as the solver takes it.</summary>
        public IReadOnlyList<(double Hz, double G2)> Points() => Psd.Select(p => (p.Hz, p.G2)).ToList();

        /// <summary>
        /// A first PSD to start from: NASA GEVS's qualification level for a component (GSFC-STD-7000B, table 2.4-3):
        /// 20 Hz 0.026, 50–800 Hz 0.16, 2000 Hz 0.026 g²/Hz, 14.1 g rms.
        /// </summary>
        public static StudyRandom Default() => new StudyRandom
        {
            Psd = { new StudyPsdPoint(20, 0.026), new StudyPsdPoint(50, 0.16), new StudyPsdPoint(800, 0.16), new StudyPsdPoint(2000, 0.026) },
        };

        /// <summary>The shaking's faults, as the pre-check says them (empty when it can run).</summary>
        public static string[] Faults(StudyRandom? r)
        {
            if (r == null || r.Psd.Count < 2) return new[] { "Titreşim yoğunluğu (PSD) tablosunda en az iki satır olmalı." };
            var list = new List<string>();
            for (int i = 0; i < r.Psd.Count; i++)
            {
                var p = r.Psd[i];
                if (!(p.Hz > 0) || !double.IsFinite(p.Hz) || !(p.G2 >= 0) || !double.IsFinite(p.G2))
                {
                    list.Add("PSD tablosunda geçersiz bir satır var.");
                    break;
                }

                if (i > 0 && !(p.Hz > r.Psd[i - 1].Hz))
                {
                    list.Add("PSD tablosunun frekansları artarak gitmeli.");
                    break;
                }
            }

            if (r.Psd.All(p => !(p.G2 > 0))) list.Add("PSD tablosunun bütün yoğunlukları sıfır.");
            if (r.Modes < 1 || r.Modes > 100) list.Add("Mod sayısı 1 ile 100 arasında olmalı.");
            string a = (r.Axis ?? "").Trim().ToLowerInvariant();
            if (a != "x" && a != "y" && a != "z" && !(new Vec3(r.X, r.Y, r.Z).Length > 1e-12)) list.Add("Titreşim yönü yok.");
            return list.ToArray();
        }

        public StudyRandom Clone() => new StudyRandom
        {
            Psd = Psd.Select(p => new StudyPsdPoint(p.Hz, p.G2)).ToList(), Axis = Axis, X = X, Y = Y, Z = Z, Modes = Modes,
        };
    }

    /// <summary>[sunme] One row of a creep study's load table: the load's factor from this hour on, held until the next row.</summary>
    public sealed class StudyLoadStep
    {
        public double Hours { get; set; }
        public double Factor { get; set; } = 1;

        public StudyLoadStep() { }

        public StudyLoadStep(double hours, double factor)
        {
            Hours = hours;
            Factor = factor;
        }
    }
}
