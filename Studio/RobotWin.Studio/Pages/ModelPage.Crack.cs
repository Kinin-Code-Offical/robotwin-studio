using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Analysis;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [kirilma-mekanigi] A crack study in the part panel: an edge crack's mouth on the part's surface (typed in mm or taken from
    /// a selected face), the axis across its plane and the one along its front, its depth, K_IC (the material's unless typed)
    /// and, with load cycles, the force's swing and Paris's law. Its answer K_I, K_II, K_III, K_eq and J at the front with
    /// the safety K_IC/K_eq, K_eq against the crack's length and, with cycles, the length against the cycles to failure.
    /// </summary>
    public partial class ModelPage
    {
        private void CrackFields(ModelObject o, PartStudy s)
        {
            var c = s.CrackSetup ?? DefaultCrack(o);
            var mat = StructuralMaterial.For(s.Material);
            _study.Children.Add(Overline(Lang.T("Çatlak")));

            // its mouth on the surface (mm, the part's frame)
            var at = new UniformGrid { Columns = 3 };
            for (int a = 0; a < 3; a++)
            {
                int k = a;
                var box = Number(k < c.Point.Length ? c.Point[k] : 0, v => Crack("çatlağın yeri", cr =>
                {
                    if (cr.Point.Length != 3) cr.Point = new double[3];
                    cr.Point[k] = v;
                }), -1e6, 1e6, true);
                box.Margin = new Thickness(0, 0, k < 2 ? 4 : 0, 0);
                box.Padding = new Thickness(4, 4, 4, 4);   // three to a row: the digits, not the padding
                at.Children.Add(box);
            }

            _study.Children.Add(Row(Lang.T("Yer (mm)"), at, 168));
            _study.Children.Add(Row(Lang.T("Düzlemin normali"), AxisCombo(c.Normal, a => Crack("çatlağın düzlemi", cr => cr.Normal = AxisVector(a))), 110));
            _study.Children.Add(Row(Lang.T("Cephe"), AxisCombo(c.Front, a => Crack("çatlağın cephesi", cr => cr.Front = AxisVector(a))), 110));
            _study.Children.Add(Row(Lang.T("Tür"), Combo(new[] { "edge", "surface" }, c.SurfaceLengthMm is > 0 ? "surface" : "edge",
                k => Crack("çatlağın türü", cr => cr.SurfaceLengthMm = k == "surface" ? Math.Round(4 * cr.LengthMm, 2) : null),
                k => k == "surface" ? Lang.T("Yüzey çatlağı") : Lang.T("Kenar çatlağı")), 110));
            _study.Children.Add(Row(Lang.T("Derinlik (mm)"), Number(c.LengthMm, v => Crack("çatlağın derinliği", cr => cr.LengthMm = v), 0, 1e5), 110));
            if (c.SurfaceLengthMm is { } along && along > 0)   // [kirilma-mekanigi-2] a half-ellipse: its length on the surface
                _study.Children.Add(Row(Lang.T("Yüzey boyu (mm)"), Number(along, v => Crack("çatlağın yüzeydeki boyu", cr => cr.SurfaceLengthMm = v), 0, 1e5), 110));
            _study.Children.Add(Buttons(Button(Lang.T("+ Seçili yüzden"), (_, _) => CrackFromFace(o))));

            // the toughness: the material's shown until another is typed
            double matK = mat.FractureToughness / 1e6;
            _study.Children.Add(Row("K_IC (MPa√m)", OptionalNumber(c.ToughnessMpa ?? (double.IsNaN(matK) ? null : matK), "0.###",
                v => Crack("kırılma tokluğu", cr => cr.ToughnessMpa = !double.IsNaN(matK) && Math.Abs(v - matK) < 1e-9 ? null : v), 0, 1e4), 110));

            // load cycles: the force's swing (the loads are its top) and Paris's law, the material's until typed
            double loads = s.Loads.Sum(l => Math.Abs(l.Magnitude));
            var cycles = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("Yük çevrimleri"), IsChecked = c.DeltaForce != null, Margin = new Thickness(0, 6, 0, 2) };
            cycles.Click += (_, _) => Crack("yük çevrimleri", cr => cr.DeltaForce = cycles.IsChecked == true ? (loads > 0 ? loads : 1) : null);
            _study.Children.Add(cycles);
            if (c.DeltaForce is double df)
            {
                // a swing in newtons of loads that are forces; with a torque, a pressure or a bolt among them, its share of all of them
                bool forces = s.Loads.All(l => l.Kind is StudyLoad.Force or StudyLoad.Remote or StudyLoad.Point or StudyLoad.Bearing);
                double one = forces || !(loads > 0) ? 1 : loads / 100;
                _study.Children.Add(Row(forces ? "ΔF (N)" : Lang.T("Salınım (%)"), Number(Math.Round(df / one, 9), v => Crack("kuvvet salınımı", cr => cr.DeltaForce = v * one), 0, 1e9), 110));
                _study.Children.Add(Row("Paris C", OptionalNumber(c.ParisC ?? (mat.ParisC > 0 ? mat.ParisC : null), "G4", v => Crack("Paris C", cr => cr.ParisC = v), 0, 1), 110));
                _study.Children.Add(Row("Paris m", OptionalNumber(c.ParisM ?? (mat.ParisM > 0 ? mat.ParisM : null), "0.###", v => Crack("Paris m", cr => cr.ParisM = v), 0, 20), 110));
                double matTh = mat.ThresholdDeltaK / 1e6;
                _study.Children.Add(Row("ΔK_th (MPa√m)", OptionalNumber(c.ThresholdMpa ?? (double.IsNaN(matTh) ? null : matTh), "0.###", v => Crack("eşik ΔK", cr => cr.ThresholdMpa = v), 0, 1e4), 110));
            }
        }

        /// <summary>A change to the crack, the study's own copy made first.</summary>
        private void Crack(string what, Action<StudyCrack> change)
        {
            if (StudyTarget is not { } o) return;
            var first = DefaultCrack(o);
            StudyEdit(what, st => change(st.CrackSetup ??= first));
        }

        /// <summary>
        /// A first crack: on the part's top at its middle, its plane across the part's longer side, a tenth of its height deep
        /// (at least 0.1 mm), in the frame the study solves it in (its scale applied).
        /// </summary>
        private static StudyCrack DefaultCrack(ModelObject o)
        {
            var b = StudyMesh(o).Bounds;
            var size = b.Max - b.Min;
            bool alongX = size.X >= size.Y;
            return new StudyCrack
            {
                Point = new[] { Math.Round((b.Min.X + b.Max.X) / 2, 3), Math.Round((b.Min.Y + b.Max.Y) / 2, 3), Math.Round(b.Max.Z, 3) },
                Normal = alongX ? new[] { 1.0, 0, 0 } : new[] { 0, 1.0, 0 },
                Front = alongX ? new[] { 0, 1.0, 0 } : new[] { 1.0, 0, 0 },
                LengthMm = Math.Max(0.1, Math.Round(0.1 * size.Z, 1)),
            };
        }

        /// <summary>
        /// The crack's mouth at the selected face's middle; its plane kept if it crosses the face, else across the axis the
        /// face leans on least, and its front along the face, so it grows straight into the part.
        /// </summary>
        private void CrackFromFace(ModelObject o)
        {
            var faces = PickedFaces();
            if (faces.Count == 0)
            {
                _ed.Status(Lang.T("Yüz seçilmedi"));
                return;
            }

            var mesh = StudyMesh(o);
            int f = faces[0];
            if (f < 0 || f >= mesh.Faces.Count) return;
            var p = mesh.FaceCenter(f);
            var nf = mesh.FaceNormal(f);
            Crack("çatlağın yeri", cr =>
            {
                var n = cr.Normal.Length == 3 ? new Vec3(cr.Normal[0], cr.Normal[1], cr.Normal[2]) : Vec3.Zero;
                if (!(n.Length > 1e-9) || Math.Abs(n.Normalized().Dot(nf)) > 0.7)
                {
                    double ax = Math.Abs(nf.X), ay = Math.Abs(nf.Y), az = Math.Abs(nf.Z);
                    n = ax <= ay && ax <= az ? Vec3.UnitX : ay <= az ? Vec3.UnitY : Vec3.UnitZ;
                }

                n = n.Normalized();
                var front = n.Cross(nf);
                cr.Normal = new[] { Math.Round(n.X, 9), Math.Round(n.Y, 9), Math.Round(n.Z, 9) };
                if (front.Length > 1e-9)
                {
                    front = front.Normalized();
                    cr.Front = new[] { Math.Round(front.X, 9), Math.Round(front.Y, 9), Math.Round(front.Z, 9) };
                }

                cr.Point = new[] { Math.Round(p.X, 3), Math.Round(p.Y, 3), Math.Round(p.Z, 3) };
            });
        }

        /// <summary>"x", "y" or "z" for a vector along an axis (either way), "custom" otherwise.</summary>
        private static string AxisOf(double[] v)
        {
            if (v.Length != 3) return "custom";
            double len = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
            if (!(len > 1e-12)) return "custom";
            for (int a = 0; a < 3; a++)
                if (Math.Abs(v[a]) / len > 0.999999)
                    return "xyz"[a].ToString();
            return "custom";
        }

        private static double[] AxisVector(string a) => a switch { "x" => new[] { 1.0, 0, 0 }, "y" => new[] { 0, 1.0, 0 }, _ => new[] { 0, 0, 1.0 } };

        /// <summary>The axes to choose from, a direction along none of them (from a face, the API) kept as itself.</summary>
        private static ComboBox AxisCombo(double[] v, Action<string> changed)
        {
            string now = AxisOf(v);
            var items = now == "custom" ? new[] { "x", "y", "z", "custom" } : new[] { "x", "y", "z" };
            return Combo(items, now, a =>
            {
                if (a != "custom") changed(a);
            }, a => a == "custom" && v.Length == 3
                ? string.Format(CultureInfo.CurrentCulture, "({0:0.##}, {1:0.##}, {2:0.##})", v[0], v[1], v[2])
                : a.ToUpperInvariant());
        }

        /// <summary>A count written short: 2,3·10⁵; ∞ for none that ends it.</summary>
        private static string CountText(double n)
        {
            if (double.IsPositiveInfinity(n)) return "∞";
            if (double.IsNaN(n)) return "–";
            if (n < 1000) return Math.Round(n).ToString("0", CultureInfo.CurrentCulture);
            int e = (int)Math.Floor(Math.Log10(n));
            double mant = n / Math.Pow(10, e);
            if (mant >= 9.95)
            {
                mant = 1;
                e++;
            }

            const string sup = "⁰¹²³⁴⁵⁶⁷⁸⁹";
            string ex = new string(e.ToString(CultureInfo.InvariantCulture).Select(ch => sup[ch - '0']).ToArray());
            return mant.ToString("0.#", CultureInfo.CurrentCulture) + "·10" + ex;
        }

        /// <summary>
        /// The crack's answer: the stress intensities and J at its front, the toughness and the safety against it, K_eq against
        /// the crack's length and, under cycles, the cycles to failure, the critical length and the length against the cycles.
        /// </summary>
        private void CrackResults(PartStudyResult r)
        {
            string K(double pa) => double.IsNaN(pa) ? "–" : SiValue.Format(pa, "Pa√m");
            _study.Children.Add(Overline(Lang.T("Çatlak cephesi")));
            _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(
                ("K_I", K(r.KI)), ("K_II", K(r.KII)), ("K_III", K(r.KIII)), ("K_eş", K(r.KEquivalent)),
                ("J", double.IsNaN(r.J) ? "–" : SiValue.Format(r.J, "J/m²")),
                ("K_IC", K(r.Toughness)),
                ("K_IC / K_eş", double.IsNaN(r.CrackSafety) ? "–" : r.CrackSafety.ToString("0.##", CultureInfo.CurrentCulture)),
                ("Cephe", r.CrackFrontMm.ToString("0.##", CultureInfo.CurrentCulture) + " mm")));
            if (r.CrackSafety < 1) _study.Children.Add(Colored(Lang.T("K_eş, K_IC'yi aşıyor: çatlak bu yükte ilerler."), "B.Danger"));
            if (r.CrackFrontPhi.Length > 1 && r.CrackFrontK.Length == r.CrackFrontPhi.Length)
            {
                // [kirilma-mekanigi-2] a surface crack's K_I round its front, φ from one end on the surface to the other
                var round = new LinePlot { Height = 170, Margin = new Thickness(0, 6, 0, 4), Title = Lang.T("K_I, cephe boyunca"), XLabel = "φ (°)" };
                round.Series.Add(new PlotSeries { Name = "K_I", Unit = "Pa√m", Color = LinePlot.Palette[0], X = r.CrackFrontPhi, Y = r.CrackFrontK });
                _study.Children.Add(round);
            }

            if (r.CrackCurveMm.Length > 1 && r.CrackCurveK.Length == r.CrackCurveMm.Length)
            {
                var plot = new LinePlot { Height = 170, Margin = new Thickness(0, 6, 0, 4), Title = Lang.T("K_eş, çatlak boyuna göre"), XLabel = "a (mm)" };
                plot.Series.Add(new PlotSeries { Name = "K_eş", Unit = "Pa√m", Color = LinePlot.Palette[0], X = r.CrackCurveMm, Y = r.CrackCurveK });
                if (!double.IsNaN(r.Toughness))
                    plot.Series.Add(new PlotSeries { Name = "K_IC", Unit = "Pa√m", Color = LinePlot.Palette[2], Dashed = true, X = new[] { r.CrackCurveMm[0], r.CrackCurveMm[^1] }, Y = new[] { r.Toughness, r.Toughness } });
                _study.Children.Add(plot);
            }

            if (r.GrowthCycles.Length == 0) return;
            _study.Children.Add(Overline(Lang.T("Büyüme")));
            _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(
                ("Kırılmaya kadar çevrim", CountText(r.CyclesToFailure)),
                ("Kritik boy", double.IsNaN(r.CriticalLengthMm) ? "–" : r.CriticalLengthMm.ToString("0.##", CultureInfo.CurrentCulture) + " mm")));
            if (r.GrowthCycles.Length > 1 && r.GrowthMm.Length == r.GrowthCycles.Length)
            {
                var growth = new LinePlot { Height = 170, Margin = new Thickness(0, 6, 0, 4), Title = Lang.T("Çatlak boyu"), XLabel = "N", XTickLabel = CountText };
                growth.Series.Add(new PlotSeries { Name = Lang.T("Çatlak boyu"), Unit = "m", Color = LinePlot.Palette[0], X = r.GrowthCycles, Y = r.GrowthMm.Select(a => a / 1000).ToArray() });
                _study.Children.Add(growth);
            }
        }
    }
}
