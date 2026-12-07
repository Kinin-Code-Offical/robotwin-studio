using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [yorulma-omur] A random vibration study in the part panel: the base acceleration's PSD as a table (Hz, g²/Hz) with its
    /// RMS, the axis it shakes along and the modes used (the damping is the study's ζ); its answer the modes with their share of
    /// the mass along the axis, the RMS von Mises stress (1σ) and its 3σ peak, and the life by Dirlik in hours.
    /// </summary>
    public partial class ModelPage
    {
        private void RandomFields(PartStudy s)
        {
            var spec = s.Random ?? StudyRandom.Default();
            _study.Children.Add(Overline(Lang.T("Titreşim yoğunluğu (PSD)")));

            // the table: frequency and density a row, a row removed by its ×
            var head = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(28) })
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            void Head(string text, int col)
            {
                var t = new TextBlock { Text = text, Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 0, 6, 0) };
                Grid.SetColumn(t, col);
                head.Children.Add(t);
            }

            Head("f (Hz)", 0);
            Head("g²/Hz", 1);
            _study.Children.Add(head);
            for (int i = 0; i < spec.Psd.Count; i++)
            {
                int k = i;
                var p = spec.Psd[i];
                var row = new Grid { Margin = new Thickness(0, 0, 0, 3) };
                foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(28) })
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
                var hz = Number(p.Hz, v => Psd("PSD frekansı", r => r.Psd[k].Hz = v), 0, 100_000);
                hz.Margin = new Thickness(0, 0, 6, 0);
                var g2 = OptionalNumber(p.G2, "G4", v => Psd("PSD yoğunluğu", r => r.Psd[k].G2 = v), 0, 1e6);
                g2.Margin = new Thickness(0, 0, 6, 0);
                var del = new Button { Content = "×", Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(6, 0, 6, 0), ToolTip = Lang.T("Kaldır"), IsEnabled = spec.Psd.Count > 2 };
                del.Click += (_, _) => Psd("PSD satırı kaldırıldı", r => r.Psd.RemoveAt(k));
                Grid.SetColumn(g2, 1);
                Grid.SetColumn(del, 2);
                row.Children.Add(hz);
                row.Children.Add(g2);
                row.Children.Add(del);
                _study.Children.Add(row);
            }

            // a new row an octave above the last, at its density
            _study.Children.Add(Buttons(Button(Lang.T("+ Satır"), (_, _) => Psd("PSD satırı", r =>
            {
                var last = r.Psd.Count > 0 ? r.Psd[^1] : new StudyPsdPoint(10, 0.01);
                r.Psd.Add(new StudyPsdPoint(Math.Round(last.Hz * 2, 3), last.G2));
            }))));
            if (StudyRandom.Faults(spec).Length == 0)
                _study.Children.Add(Pcb.PcbForms.Caption(Math.Sqrt(RandomVibration.MeanSquare(spec.Points())).ToString("0.##", CultureInfo.CurrentCulture) + " g rms", 2));

            // the axis it shakes along; a direction given through the API kept as it is
            var axes = spec.Axis is "x" or "y" or "z" ? new[] { "x", "y", "z" } : new[] { "x", "y", "z", spec.Axis ?? "custom" };
            _study.Children.Add(Row(Lang.T("Yön"), Combo(axes, spec.Axis ?? "z", a => Psd("titreşim yönü", r => r.Axis = a),
                a => a is "x" or "y" or "z" ? a.ToUpperInvariant() : string.Format(CultureInfo.CurrentCulture, "({0:0.##}, {1:0.##}, {2:0.##})", spec.X, spec.Y, spec.Z)), 110));
            _study.Children.Add(Row(Lang.T("Mod sayısı"), Number(spec.Modes, v => Psd("mod sayısı", r => r.Modes = (int)Math.Round(v)), 1, 100, true), 110));
        }

        /// <summary>A change to the shaking, the study's own copy made first (a study from before had none).</summary>
        private void Psd(string what, Action<StudyRandom> change) => StudyEdit(what, st => change(st.Random ??= StudyRandom.Default()));

        /// <summary>A life in hours from its log₁₀ (the map's top: ≥ 10⁹ h); under an hour in seconds.</summary>
        private static string LifeHours(double log)
        {
            if (log >= LifeTop - 1e-9) return "≥ 10⁹ h";
            double h = Math.Pow(10, log);
            return h < 1 ? (h * 3600).ToString(h * 3600 < 10 ? "0.#" : "0", CultureInfo.CurrentCulture) + " s" : Cycles(log) + " h";
        }

        /// <summary>The life map's value at a node: cycles from the loads repeated, or a random vibration's hours (both as log₁₀).</summary>
        private double[] LifeValues(PartStudyResult r) => r.Kind == PartStudy.RandomVibration
            ? r.LifeHours.Select(h => double.IsInfinity(h) || double.IsNaN(h) ? LifeTop : Math.Min(LifeTop, Math.Log10(Math.Max(1e-4, h)))).ToArray()
            : (_lifeCycle == "reversed" ? r.LifeReversed : r.LifePulsating).Select(n => Math.Min(LifeTop, Math.Log10(Math.Max(1, n)))).ToArray();

        /// <summary>A life from its log₁₀ as the study counts it: cycles, or a random vibration's hours.</summary>
        private static string LifeText(PartStudyResult r, double log) => r.Kind == PartStudy.RandomVibration ? LifeHours(log) : Cycles(log);

        /// <summary>The modes used, each one's frequency and share of the mass moving along the axis, and their sum.</summary>
        private void RandomModes(PartStudyResult r)
        {
            if (r.Modes.Length == 0) return;
            _study.Children.Add(Overline(Lang.T("Modlar")));
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 6) };
            foreach (var w in new[] { new GridLength(30), new GridLength(1, GridUnitType.Star), new GridLength(64) })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            int row = 0;
            void Cell(string text, int col, bool head = false)
            {
                var t = new TextBlock
                {
                    Text = text, Style = (Style)FindResource(head ? "Text.Caption" : "Text.Body"), VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = col == 2 ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(0, 1, 4, 1),
                };
                Grid.SetRow(t, row);
                Grid.SetColumn(t, col);
                grid.Children.Add(t);
            }

            grid.RowDefinitions.Add(new RowDefinition());
            Cell("f", 1, true);
            Cell(Lang.T("Kütle") + " %", 2, true);
            for (int m = 0; m < r.Modes.Length; m++)
            {
                // the modes the shaking moves (a percent of the mass or more); the sum is every mode's
                if (m < r.MassShares.Length && r.MassShares[m] < 0.01) continue;
                row++;
                grid.RowDefinitions.Add(new RowDefinition());
                Cell((m + 1).ToString(CultureInfo.CurrentCulture), 0);
                Cell(ModeHz(r.Modes[m]), 1);
                Cell(m < r.MassShares.Length ? (100 * r.MassShares[m]).ToString("0.#", CultureInfo.CurrentCulture) : "–", 2);
            }

            row++;
            grid.RowDefinitions.Add(new RowDefinition());
            Cell("Σ", 0, true);
            Cell((100 * r.MassShares.Sum()).ToString("0.#", CultureInfo.CurrentCulture), 2, true);
            _study.Children.Add(grid);
        }

        /// <summary>The shaking's answer: the input's RMS, the highest RMS stress and its 3σ peak, the safety against that peak and the shortest life.</summary>
        private void RandomTable(PartStudyResult r)
        {
            string Stress(double pa) => (pa / 1e6).ToString(pa < 1e6 ? "0.###" : "0.#", CultureInfo.CurrentCulture) + " MPa";
            double shortest = LifeValues(r).DefaultIfEmpty(LifeTop).Min();
            _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(
                ("Giriş", r.Grms.ToString("0.##", CultureInfo.CurrentCulture) + " g rms"),
                ("En yüksek RMS von Mises", Stress(r.MaxVonMises)),
                ("3σ tepe", Stress(3 * r.MaxVonMises)),
                ("En düşük emniyet katsayısı (3σ)", r.MinSafetyFactor.ToString("0.##", CultureInfo.CurrentCulture)),
                ("En kısa ömür", LifeHours(shortest))));
        }
    }
}
