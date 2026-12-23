using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Analysis;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [topoloji] A topology study on the part's own mesh (the core: Analysis/Studies/PartStudy.cs, Optimise): the share of its
    /// volume to keep and the faces kept solid beside the held and loaded ones; the result's densities as a layer, the
    /// compliance over the iterations and the part the densities leave, added as a part of its own beside this one.
    /// </summary>
    public partial class ModelPage
    {
        private void TopologyFields(PartStudy s)
        {
            _study.Children.Add(Overline(Lang.T("Topoloji")));
            var fraction = new Slider { Minimum = 5, Maximum = 95, Value = Math.Round(s.VolumeFraction * 100), IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
            void Commit()
            {
                double v = Math.Round(fraction.Value) / 100;
                if (Math.Abs(v - s.VolumeFraction) > 1e-9) StudyEdit("hacim oranı", st => st.VolumeFraction = v);
            }

            fraction.PreviewMouseUp += (_, _) => Commit();
            var box = RobotWin.Studio.Theme.SliderInput.Create(fraction, "0", " %", committed: Commit, width: 64);   // [slider-input]
            var bar = new DockPanel();
            DockPanel.SetDock(box, Dock.Right);
            bar.Children.Add(box);
            bar.Children.Add(fraction);
            _study.Children.Add(Row(Lang.T("Hacim oranı"), bar, 110));

            // faces kept solid (the held and loaded ones always are)
            if (s.KeepFaces.Count > 0 || s.KeepSurface != null)
                _study.Children.Add(ItemRow(Lang.T($"Korunan · {s.KeepFaces.Count} yüz"), () => StudyEdit("korunan yüzler kaldırıldı", st =>
                {
                    st.KeepFaces.Clear();
                    st.KeepSurface = null;
                }), () => ShowFaces(s.KeepFaces)));
            _study.Children.Add(Buttons(Button(Lang.T("+ Seçili yüzleri koru"), (_, _) =>
            {
                var faces = PickedFaces();
                if (faces.Count == 0)
                {
                    _ed.Status(Lang.T("Yüz seçilmedi"));
                    return;
                }

                StudyEdit("korunan yüzler", st =>
                {
                    st.KeepFaces = st.KeepFaces.Union(faces).ToList();
                    st.KeepSurface = null;   // [analiz-yuzey] picked again
                });
            })));
        }

        /// <summary>The optimisation's answer: the volume kept, the compliance from the full part to the last iteration, and the part it leaves.</summary>
        private void TopologyResults(PartStudyResult r)
        {
            if (r.Compliance.Length == 0) return;
            _study.Children.Add(Overline(Lang.T("Topoloji")));
            double first = r.Compliance[0], last = r.Compliance[^1];
            _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(
                ("Hacim oranı", Lang.Percent(r.TopologyVolume * 100)),
                ("Yineleme", r.Compliance.Length.ToString(CultureInfo.CurrentCulture)),
                ("Uyum, ilk", SiValue.Shown(first, "J")),
                ("Uyum, son", SiValue.Shown(last, "J"))));
            if (r.Compliance.Length > 2)
            {
                var plot = new LinePlot { Height = 150, Margin = new Thickness(0, 6, 0, 4), Title = Lang.T("Uyum"), XLabel = Lang.T("yineleme") };
                plot.Series.Add(new PlotSeries { Name = Lang.T("Uyum"), Unit = "J", Color = LinePlot.Palette[0], X = Enumerable.Range(1, r.Compliance.Length).Select(i => (double)i).ToArray(), Y = r.Compliance });
                _study.Children.Add(plot);
            }

            if (r.TopologyPart is { } part && part.Faces.Count > 0 && StudyTarget is { } o)
                _study.Children.Add(Buttons(Button(Lang.T("Parça olarak ekle"), (_, _) => AddTopologyPart(o, part))));
        }

        /// <summary>
        /// The part the densities leave, as a part of its own: beside the one it came from, turned as it is, of its material. It
        /// was solved at the part's scale, so it is already its true size (scale 1).
        /// </summary>
        private void AddTopologyPart(ModelObject source, PolyMesh part)
        {
            ModelObject? added = null;
            bool shown = !_studyStale && _studyResultFor == source.Id;
            _ed.Do(Lang.T("Topoloji parçası eklendi"), () =>
            {
                added = ModelOps.AddMesh(_ed.Doc, part.Clone(), Lang.T($"{source.Name} (topoloji)"));
                added.Material = source.Material;
                var t = source.Transform;
                var b = part.Bounds;
                double width = b.Max.X - b.Min.X;
                added.Transform = new ModelTransform { X = t.X + width + 10, Y = t.Y, Z = t.Z, RX = t.RX, RY = t.RY, RZ = t.RZ };
            }, RobotWin.Studio.Modeling.ModelChange.All);
            if (added == null || !shown) return;
            // the source part did not change: its result stays on it, beside the part it left (the document's change had put it out)
            _ed.Select(source.Id);
            _studyStale = false;
            _studyStatus = Lang.T("Topoloji parçası eklendi");
            ShowResult();
            BuildStudy();
        }
    }
}
