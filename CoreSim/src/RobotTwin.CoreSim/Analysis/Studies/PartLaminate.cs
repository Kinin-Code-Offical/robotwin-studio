using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>[kompozit] A ply material written out (its moduli in GPa, its strengths in MPa, all positive).</summary>
    public sealed class LaminaData
    {
        public string Name { get; set; } = "ply";
        public double E1Gpa { get; set; }
        public double E2Gpa { get; set; }
        public double G12Gpa { get; set; }
        public double Nu12 { get; set; } = 0.3;
        public double XtMpa { get; set; }
        public double XcMpa { get; set; }
        public double YtMpa { get; set; }
        public double YcMpa { get; set; }
        public double SMpa { get; set; }

        public Lamina ToLamina() => new Lamina
        {
            Name = Name, E1 = E1Gpa * 1e9, E2 = E2Gpa * 1e9, G12 = G12Gpa * 1e9, Nu12 = Nu12,
            Xt = XtMpa * 1e6, Xc = XcMpa * 1e6, Yt = YtMpa * 1e6, Yc = YcMpa * 1e6, S = SMpa * 1e6,
        };

        public bool Valid => new[] { E1Gpa, E2Gpa, G12Gpa, XtMpa, XcMpa, YtMpa, YcMpa, SMpa }.All(x => x > 0 && double.IsFinite(x)) && Nu12 >= 0 && Nu12 < 0.5;

        public LaminaData Clone() => (LaminaData)MemberwiseClone();
    }

    /// <summary>
    /// [kompozit] One ply of a part's laminate: a library material by name (<see cref="Lamina.Library"/>) or one written out in
    /// <see cref="Custom"/>, its fibre angle (°, from the part's x axis) and thickness (mm; 0: the material's own).
    /// </summary>
    public sealed class LaminatePly
    {
        public string Material { get; set; } = "T300/5208";
        public LaminaData? Custom { get; set; }
        public double AngleDeg { get; set; }
        public double ThicknessMm { get; set; }

        public Lamina ToLamina() => Custom != null ? Custom.ToLamina() : Fem.Lamina.Library.TryGetValue(Material ?? "", out var m) ? m : throw new ArgumentException("unknown ply material: " + Material);

        public LaminatePly Clone() => new LaminatePly { Material = Material, Custom = Custom?.Clone(), AngleDeg = AngleDeg, ThicknessMm = ThicknessMm };
    }

    /// <summary>[kompozit] One ply's answer: its stresses in its own axes at its middle (MPa) and its failure indices.</summary>
    public sealed class LaminatePlyAnswer
    {
        public int Ply { get; set; }
        public double AngleDeg { get; set; }
        public string Material { get; set; } = "";
        public double ZMm { get; set; }
        public double S1 { get; set; }
        public double S2 { get; set; }
        public double T12 { get; set; }

        /// <summary>Tsai–Wu's index (≥ 1 fails), Hashin's (the largest of its modes) and that mode's name.</summary>
        public double TsaiWu { get; set; }

        public double Hashin { get; set; }
        public string Mode { get; set; } = "";
    }

    /// <summary>[kompozit] Classical lamination theory's answer for a laminate under in-plane forces and moments.</summary>
    public sealed class LaminateAnswer
    {
        public double ThicknessMm { get; set; }

        /// <summary>The ABD matrix's blocks, row by row: A (N/mm), B (N), D (N·mm), 9 numbers each.</summary>
        public double[] A { get; set; } = new double[9];

        public double[] B { get; set; } = new double[9];
        public double[] D { get; set; } = new double[9];

        /// <summary>The mid-plane strains (εx, εy, γxy) and curvatures (1/mm).</summary>
        public double[] Strains { get; set; } = new double[3];

        public double[] Curvatures { get; set; } = new double[3];
        public List<LaminatePlyAnswer> Plies { get; set; } = new List<LaminatePlyAnswer>();

        /// <summary>
        /// Tsai–Wu's first ply failure: the ply (−1 without loads), the factor the loads can be multiplied by until it fails,
        /// and the forces (N/mm) and moments (N·mm/mm) then.
        /// </summary>
        public int FirstPly { get; set; } = -1;

        public double FirstPlyFactor { get; set; } = double.NaN;
        public double[] FirstN { get; set; } = new double[3];
        public double[] FirstM { get; set; } = new double[3];
    }

    /// <summary>
    /// [kompozit] A part made as a laminate (<see cref="Modeling.ModelObject.Laminate"/>): its plies from the bottom up and the
    /// in-plane forces (N/mm) and moments (N·mm/mm) it carries. <see cref="Analyze"/> gives classical lamination theory's
    /// answer (ABD, the strains, each ply's stresses with Tsai–Wu and Hashin, the first ply to fail); part.laminate answers the same.
    /// </summary>
    public sealed class PartLaminate
    {
        public List<LaminatePly> Plies { get; set; } = new List<LaminatePly>();

        /// <summary>Nx, Ny, Nxy (N/mm) and Mx, My, Mxy (N·mm/mm) the laminate carries.</summary>
        public double[] N { get; set; } = new double[3];

        public double[] M { get; set; } = new double[3];

        /// <summary>The laminate's faults, as the panel says them (empty: it can be analysed).</summary>
        public static string[] Faults(PartLaminate? l)
        {
            if (l == null || l.Plies.Count == 0) return new[] { "Katman tablosu boş." };
            var list = new List<string>();
            if (l.Plies.Count > 400) list.Add("En çok 400 katman.");
            foreach (var p in l.Plies)
            {
                if (p.Custom == null && !Lamina.Library.ContainsKey(p.Material ?? "")) { list.Add("Bilinmeyen katman malzemesi: " + p.Material); break; }
                if (p.Custom != null && !p.Custom.Valid) { list.Add("Bir katmanın malzeme değerleri geçersiz."); break; }
                if (!(p.ThicknessMm >= 0) || !double.IsFinite(p.ThicknessMm) || !double.IsFinite(p.AngleDeg)) { list.Add("Bir katmanın açısı ya da kalınlığı geçersiz."); break; }
            }

            if ((l.N?.Length ?? 0) != 3 || (l.M?.Length ?? 0) != 3 || l.N!.Concat(l.M!).Any(x => !double.IsFinite(x))) list.Add("Yükler üç kuvvet ve üç moment olmalı.");
            return list.ToArray();
        }

        public Laminate ToLaminate()
        {
            var lam = new Laminate();
            foreach (var p in Plies)
            {
                var m = p.ToLamina();
                lam.Ply(m, p.AngleDeg, p.ThicknessMm > 0 ? p.ThicknessMm * 1e-3 : m.PlyThickness);
            }

            return lam;
        }

        public LaminateAnswer Analyze() => Analyze(N, M);

        /// <summary>Classical lamination theory under <paramref name="n"/> (N/mm) and <paramref name="m"/> (N·mm/mm).</summary>
        public LaminateAnswer Analyze(double[] n, double[] m)
        {
            var faults = Faults(new PartLaminate { Plies = Plies, N = n, M = m });
            if (faults.Length > 0) throw new ArgumentException(faults[0]);
            var lam = ToLaminate();
            var nSi = n.Select(x => x * 1000).ToArray();   // N/mm → N/m
            var abd = lam.Abd();
            var response = lam.Response(nSi[0], nSi[1], nSi[2], m[0], m[1], m[2]);   // N·mm/mm = N·m/m
            bool loaded = n.Any(x => x != 0) || m.Any(x => x != 0);
            var (stresses, first, reserve) = lam.PlyStresses(response);
            double[] Block(int r0, int c0, double scale) => Enumerable.Range(0, 9).Select(k => abd[r0 + k / 3, c0 + k % 3] * scale).ToArray();
            var answer = new LaminateAnswer
            {
                ThicknessMm = lam.Thickness * 1000, A = Block(0, 0, 1e-3), B = Block(0, 3, 1), D = Block(3, 3, 1e3),
                Strains = new[] { response[0], response[1], response[2] }, Curvatures = new[] { response[3] * 1e-3, response[4] * 1e-3, response[5] * 1e-3 },
            };
            foreach (var s in stresses)
            {
                var mat = lam.Plies[s.Ply].Material;
                var (h, mode) = mat.Hashin(s.S1, s.S2, s.T12);
                answer.Plies.Add(new LaminatePlyAnswer
                {
                    Ply = s.Ply, AngleDeg = lam.Plies[s.Ply].Angle, Material = mat.Name, ZMm = s.Z * 1000, S1 = s.S1 / 1e6, S2 = s.S2 / 1e6, T12 = s.T12 / 1e6,
                    TsaiWu = mat.TsaiWu(s.S1, s.S2, s.T12), Hashin = h, Mode = mode,
                });
            }

            if (loaded && double.IsFinite(reserve))
            {
                answer.FirstPly = first;
                answer.FirstPlyFactor = reserve;
                answer.FirstN = n.Select(x => x * reserve).ToArray();
                answer.FirstM = m.Select(x => x * reserve).ToArray();
            }

            return answer;
        }

        public PartLaminate Clone() => new PartLaminate { Plies = Plies.Select(p => p.Clone()).ToList(), N = (double[])N.Clone(), M = (double[])M.Clone() };
    }
}
