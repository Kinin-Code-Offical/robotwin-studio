using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [malzeme-editor] A material of the project's own: a library material copied and edited, saved with the world
    /// (<see cref="Sandbox.WorldDocument.Materials"/>). An object made of it names it in its material; every solver that
    /// asks for a material by name gets it (<see cref="StructuralMaterial.For"/>, the density, the heat), and what the
    /// editor does not cover (contact and friction, wetting, optics, electrical conduction, damping) comes from
    /// <see cref="Base"/>, the library material it was made from.
    /// </summary>
    public sealed class ProjectMaterial
    {
        /// <summary>Its name, which objects name it by; never one of the library's names or spellings.</summary>
        public string Name { get; set; } = "Malzeme";

        /// <summary>The library material it was made from (its key, as <see cref="StructuralMaterial.Names"/> gives them).</summary>
        public string Base { get; set; } = "PLA";

        public double E { get; set; }
        public double Nu { get; set; }
        public double Yield { get; set; }
        public double Ultimate { get; set; }
        public double Elongation { get; set; }
        public double FatigueStrength { get; set; }
        public bool EnduranceLimit { get; set; }
        public double Density { get; set; }
        public double Conductivity { get; set; }
        public double SpecificHeat { get; set; }
        public double Alpha { get; set; }
        public double Emissivity { get; set; }

        /// <summary>A measured engineering stress–strain curve, [strain, stress in Pa] from the start to the break; null: none.</summary>
        public List<double[]>? StressStrain { get; set; }

        /// <summary>A measured S-N curve, [cycles to failure, fully reversed stress amplitude in Pa]; null: none.</summary>
        public List<double[]>? SN { get; set; }

        /// <summary>Properties against temperature, [°C, E as a share of <see cref="E"/>, yield as a share of <see cref="Yield"/>]; null: the base's.</summary>
        public List<double[]>? Temperature { get; set; }

        /// <summary>A project material copied from a library one, all its values.</summary>
        public static ProjectMaterial From(string libraryKey, string name)
        {
            var s = StructuralMaterial.Library(libraryKey);
            return new ProjectMaterial
            {
                Name = name, Base = libraryKey, E = s.E, Nu = s.Nu, Yield = s.Yield, Ultimate = s.Ultimate, Elongation = s.Elongation,
                FatigueStrength = s.FatigueStrength, EnduranceLimit = s.EnduranceLimit, Density = Mechanics.MechatronicSystem.DensityOf(libraryKey),
                Conductivity = s.Conductivity, SpecificHeat = s.SpecificHeat, Alpha = s.Alpha, Emissivity = s.Emissivity,
            };
        }

        public ProjectMaterial Copy()
        {
            var c = (ProjectMaterial)MemberwiseClone();
            c.StressStrain = StressStrain?.Select(p => (double[])p.Clone()).ToList();
            c.SN = SN?.Select(p => (double[])p.Clone()).ToList();
            c.Temperature = Temperature?.Select(p => (double[])p.Clone()).ToList();
            return c;
        }

        /// <summary>The solvers' material: the base's, with this one's values, its S-N fit and its temperature table.</summary>
        public StructuralMaterial ToStructural()
        {
            var s = StructuralMaterial.Library(Base);
            s.Name = Name;
            if (E > 0) s.E = E;
            if (Nu > 0 && Nu < 0.5) s.Nu = Nu;
            if (Yield > 0) s.Yield = Yield;
            if (Ultimate > 0) s.Ultimate = Math.Max(Ultimate, s.Yield);
            if (Elongation > 0) s.Elongation = Elongation;
            if (FatigueStrength > 0) s.FatigueStrength = FatigueStrength;
            s.EnduranceLimit = EnduranceLimit;
            if (Density > 0) s.Density = Density;   // [malzeme-yogunluk] a vibration, a warm-up and a blow were its base's in weight, the body its own
            if (Conductivity > 0) s.Conductivity = Conductivity;
            if (SpecificHeat > 0) s.SpecificHeat = SpecificHeat;
            if (Alpha > 0) s.Alpha = Alpha;
            if (Emissivity > 0) s.Emissivity = Math.Min(1, Emissivity);
            if (StressStrain is { Count: > 1 }) s.StressStrain = StressStrain.Where(p => p.Length >= 2).Select(p => (p[0], p[1])).OrderBy(p => p.Item1).ToList();
            if (SN is { Count: > 1 } && MaterialFit.Basquin(SN.Where(p => p.Length >= 2).Select(p => (p[0], p[1])).ToList()) is { } b)
            {
                s.BasquinCoefficient = b.Coefficient;
                s.BasquinExponent = b.Exponent;
            }

            var rows = Temperature?.Where(r => r.Length >= 3 && !double.IsNaN(r[0])).OrderBy(r => r[0]).ToList();
            if (rows is { Count: > 0 })
            {
                s.ECurve = new PropertyCurve(Name, rows.Select(r => (r[0], Math.Max(0, r[1]))).ToArray());
                s.YieldCurve = new PropertyCurve(Name, rows.Select(r => (r[0], Math.Max(0, r[2]))).ToArray());
                s.UltimateCurve = null;   // it follows the yield
            }

            return s;
        }
    }

    /// <summary>
    /// [malzeme-editor] The project materials the solvers know now, by name. The worlds' (each one's own as it is opened or
    /// run) are added and kept; one of the same name is replaced, so a world run again with an edited material runs with
    /// the edit. Two open worlds may give one name different values: what runs for one of them runs within
    /// <see cref="Own"/> and is given that world's, on every thread it starts; anything else is given the last one's opened.
    /// </summary>
    public static class UserMaterials
    {
        internal sealed class Entry
        {
            public Entry(ProjectMaterial m)
            {
                Material = m;
                Structural = m.ToStructural();
            }

            public ProjectMaterial Material { get; }
            public StructuralMaterial Structural { get; }
        }

        private static Dictionary<string, Entry> _byName = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Gate = new object();

        /// <summary>[malzeme-oturum] One world's materials, for what runs for it.</summary>
        public sealed class Table
        {
            internal Dictionary<string, Entry> ByName;

            internal Table(IEnumerable<ProjectMaterial>? materials) => ByName = With(null, materials);

            /// <summary>These are the ones asked by name from here to the end of the using, in this call and in the work it starts.</summary>
            public Within Enter()
            {
                var before = Current.Value;
                Current.Value = this;
                return new Within(before);
            }
        }

        public readonly struct Within : IDisposable
        {
            private readonly Table? _before;
            private readonly bool _entered;   // a default one (a world without materials of its own) leaves things as they are

            internal Within(Table? before) => (_before, _entered) = (before, true);

            public void Dispose()
            {
                if (_entered) Current.Value = _before;
            }
        }

        private static readonly System.Threading.AsyncLocal<Table?> Current = new System.Threading.AsyncLocal<Table?>();

        /// <summary>[malzeme-oturum] A world's own materials as they are now (copies), to be asked within <see cref="Table.Enter"/>.</summary>
        public static Table Own(IEnumerable<ProjectMaterial>? materials) => new Table(materials);

        private static Dictionary<string, Entry> With(Dictionary<string, Entry>? known, IEnumerable<ProjectMaterial>? materials)
        {
            var next = known == null ? new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, Entry>(known, StringComparer.OrdinalIgnoreCase);
            if (materials != null)
                foreach (var m in materials)
                    if (!string.IsNullOrWhiteSpace(m?.Name) && !StructuralMaterial.IsLibrary(m!.Name) && StructuralMaterial.IsLibrary(m.Base))
                        next[m.Name.Trim()] = new Entry(m.Copy());
            return next;
        }

        private static Entry? Of(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string key = name!.Trim();
            return Current.Value is { } own && own.ByName.TryGetValue(key, out var e) || _byName.TryGetValue(key, out e) ? e : null;
        }

        /// <summary>Makes these materials known (copies: a later change takes another call).</summary>
        public static void Use(IEnumerable<ProjectMaterial>? materials)
        {
            if (materials == null) return;
            var list = materials as IReadOnlyCollection<ProjectMaterial> ?? materials.ToList();
            if (list.Count == 0) return;
            if (Current.Value is { } own) own.ByName = With(own.ByName, list);
            lock (Gate) _byName = With(_byName, list);   // a reader sees the old table or the new one, never half of it
        }

        public static bool IsProjectMaterial(string? name) => Find(name) != null;

        /// <summary>The project material of that name, or null.</summary>
        public static ProjectMaterial? Find(string? name) => Of(name)?.Material;

        /// <summary>Its solvers' material (a copy), or null when the name is not a project material's.</summary>
        public static StructuralMaterial? Structural(string? name) => Of(name)?.Structural.Clone();

        /// <summary>The library material a name stands for: a project material's base, any other name itself.</summary>
        public static string? BaseOf(string? name) => Find(name)?.Base ?? name;
    }

    /// <summary>[malzeme-editor] Fits of measured material curves and their CSV reading.</summary>
    public static class MaterialFit
    {
        /// <summary>What an engineering stress–strain curve gives.</summary>
        public sealed record StressStrainFit(double E, double Yield, double Ultimate, double Elongation, double Rms, int LinearPoints)
        {
            /// <summary>The linear hardening between yield and ultimate, as <see cref="StructuralMaterial.Hardening"/> uses it.</summary>
            public double Hardening => Math.Max(0, (Ultimate - Yield) / Math.Max(1e-6, Elongation - Yield / E));

            /// <summary>The model's stress at a strain: linear to yield, linear hardening to ultimate at the elongation.</summary>
            public double ModelAt(double strain) =>
                strain <= Yield / E ? E * strain : Math.Min(Ultimate, Yield + Hardening * (strain - Yield / E));
        }

        /// <summary>
        /// E from the least-squares slope through the origin of the curve's first, straight part (the longest run from the
        /// start that stays within 2 % of the line and under 90 % of the top); the yield by the 0.2 % offset (where the curve
        /// crosses E·(ε − 0.002), straight between points; the top when it never does: a brittle one); the ultimate the
        /// highest stress, the elongation the last strain; <see cref="StressStrainFit.Rms"/> the model's root-mean-square
        /// distance from the points (Pa). Null under three usable points.
        /// </summary>
        public static StressStrainFit? StressStrain(IReadOnlyList<(double Strain, double Stress)> raw)
        {
            var p = raw.Where(q => double.IsFinite(q.Strain) && double.IsFinite(q.Stress) && q.Strain >= 0).OrderBy(q => q.Strain).ToList();
            var live = p.Where(q => q.Strain > 0 && q.Stress > 0).ToList();
            if (live.Count < 3) return null;
            double top = live.Max(q => q.Stress);

            double Slope(int k)
            {
                double sxy = 0, sxx = 0;
                for (int i = 0; i < k; i++)
                {
                    sxy += live[i].Strain * live[i].Stress;
                    sxx += live[i].Strain * live[i].Strain;
                }

                return sxy / sxx;
            }

            int linear = 1;
            double e = live[0].Stress / live[0].Strain;
            for (int k = 2; k <= live.Count; k++)
            {
                if (live[k - 1].Stress > 0.9 * top) break;
                double s = Slope(k);
                bool straight = true;
                for (int i = 0; i < k && straight; i++) straight = Math.Abs(live[i].Stress - s * live[i].Strain) <= 0.02 * live[i].Stress;
                if (!straight) break;
                linear = k;
                e = s;
            }

            // the 0.2 % offset: the first crossing of the curve under the offset line
            double yield = top;
            double G(int i) => live[i].Stress - e * (live[i].Strain - 0.002);
            for (int i = 1; i < live.Count; i++)
                if (G(i - 1) > 0 && G(i) <= 0)
                {
                    double t = G(i - 1) / (G(i - 1) - G(i));
                    yield = live[i - 1].Stress + t * (live[i].Stress - live[i - 1].Stress);
                    break;
                }

            double elongation = p[p.Count - 1].Strain;
            var fit = new StressStrainFit(e, Math.Min(yield, top), top, elongation, 0, linear);
            double sum = live.Sum(q => Math.Pow(fit.ModelAt(q.Strain) - q.Stress, 2));
            return fit with { Rms = Math.Sqrt(sum / live.Count) };
        }

        /// <summary>The Basquin fit σa = σ'f·(2N)^b of S-N points (cycles, amplitude in Pa), least squares in logs; null under two.</summary>
        public static (double Coefficient, double Exponent, double RmsLog)? Basquin(IReadOnlyList<(double Cycles, double Amplitude)> raw)
        {
            var p = raw.Where(q => q.Cycles > 0 && q.Amplitude > 0 && double.IsFinite(q.Cycles) && double.IsFinite(q.Amplitude))
                .Select(q => (X: Math.Log10(2 * q.Cycles), Y: Math.Log10(q.Amplitude))).ToList();
            if (p.Count < 2) return null;
            double mx = p.Average(q => q.X), my = p.Average(q => q.Y);
            double sxx = p.Sum(q => (q.X - mx) * (q.X - mx));
            if (sxx <= 0) return null;
            double b = p.Sum(q => (q.X - mx) * (q.Y - my)) / sxx;
            if (b >= 0) return null;   // a fatigue curve falls
            double a = my - b * mx;
            double rms = Math.Sqrt(p.Average(q => Math.Pow(a + b * q.X - q.Y, 2)));
            return (Math.Pow(10, a), b, rms);
        }

        /// <summary>The Basquin amplitude at a number of cycles.</summary>
        public static double BasquinAt(double coefficient, double exponent, double cycles) => coefficient * Math.Pow(2 * cycles, exponent);

        /// <summary>
        /// Numbers from CSV text: rows of at least <paramref name="columns"/> numbers (separated by ';', a tab or ',', with ','
        /// as the decimal mark under ';' or a tab), lines of words skipped and the first kept as the header.
        /// </summary>
        public static (List<double[]> Rows, string Header) ReadCsv(string text, int columns)
        {
            var rows = new List<double[]>();
            string header = string.Empty;
            foreach (var raw in (text ?? string.Empty).Split('\n'))
            {
                string line = raw.Trim().TrimEnd('\r');
                if (line.Length == 0) continue;
                char sep = line.Contains(';') ? ';' : line.Contains('\t') ? '\t' : ',';
                var cells = line.Split(sep).Select(c => c.Trim().Trim('"')).ToArray();
                var nums = new List<double>();
                foreach (var c in cells)
                {
                    string s = sep == ',' ? c : c.Replace(',', '.');
                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) nums.Add(v);
                    else
                    {
                        nums.Clear();
                        break;
                    }
                }

                if (nums.Count >= columns) rows.Add(nums.Take(columns).ToArray());
                else if (rows.Count == 0 && header.Length == 0) header = line;
            }

            return (rows, header);
        }

        /// <summary>A stress column's unit from its header (<paramref name="fallback"/>, MPa, when it names none): the factor to pascals.</summary>
        public static double StressUnit(string header, double fallback = 1e6)
        {
            string h = (header ?? string.Empty).ToLowerInvariant();
            if (h.Contains("gpa")) return 1e9;
            if (h.Contains("mpa") || h.Contains("n/mm")) return 1e6;
            if (h.Contains("kpa")) return 1e3;
            if (h.Contains("ksi")) return 6.894757e6;
            if (h.Contains("psi")) return 6894.757;
            if (System.Text.RegularExpressions.Regex.IsMatch(h, @"(^|[^a-z])pa([^a-z]|$)")) return 1;
            return fallback;
        }

        /// <summary>
        /// A measured stress–strain curve from CSV (strain, stress): the strain in percent when the header says so (or, with
        /// no header, when it goes past 1.5), the stress in the header's unit (MPa by default). [strain, Pa] rows.
        /// </summary>
        public static List<double[]> StressStrainCsv(string text)
        {
            var (rows, header) = ReadCsv(text, 2);
            double unit = StressUnit(header.Split(new[] { ';', '\t', ',' }).Skip(1).FirstOrDefault() ?? header);
            bool percent = header.Length > 0 ? header.Split(new[] { ';', '\t', ',' })[0].Contains('%') : rows.Count > 0 && rows.Max(r => r[0]) > 1.5;
            return rows.Select(r => new[] { percent ? r[0] / 100 : r[0], r[1] * unit }).ToList();
        }

        /// <summary>A measured S-N curve from CSV (cycles, amplitude in the header's unit, MPa by default): [cycles, Pa] rows.</summary>
        public static List<double[]> SnCsv(string text)
        {
            var (rows, header) = ReadCsv(text, 2);
            double unit = StressUnit(header.Split(new[] { ';', '\t', ',' }).Skip(1).FirstOrDefault() ?? header);
            return rows.Where(r => r[0] > 0 && r[1] > 0).Select(r => new[] { r[0], r[1] * unit }).ToList();
        }

        /// <summary>
        /// A temperature table from CSV (°C, E, yield; E in GPa and the yield in MPa unless the header names units) as shares
        /// of the room values <paramref name="e"/> and <paramref name="yield"/>: [°C, E share, yield share] rows.
        /// </summary>
        public static List<double[]> TemperatureCsv(string text, double e, double yield)
        {
            var (rows, header) = ReadCsv(text, 3);
            var heads = header.Split(new[] { ';', '\t', ',' });
            double eUnit = StressUnit(heads.Length > 1 ? heads[1] : string.Empty, 1e9);
            double yUnit = StressUnit(heads.Length > 2 ? heads[2] : string.Empty, 1e6);
            return rows.OrderBy(r => r[0]).Select(r => new[] { r[0], e > 0 ? r[1] * eUnit / e : 1, yield > 0 ? r[2] * yUnit / yield : 1 }).ToList();
        }
    }
}
