using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [fem-yukler] The loads of a strength study in the part panel: each with its own kind's fields (its size, its direction or
    /// axis along an axis or typed as three numbers, the place it acts, its radius), and the menu that adds one to the
    /// selected faces or, for an acceleration and a spin, to the whole part.
    /// </summary>
    public partial class ModelPage
    {
        /// <summary>The loads (by their place in the list) whose direction is typed as three numbers though it lies along an axis.</summary>
        private readonly HashSet<int> _freeDirections = new HashSet<int>();

        private static string LoadName(string kind) => kind switch
        {
            StudyLoad.Pressure => "Basınç", StudyLoad.Torque => "Tork", StudyLoad.Remote => "Uzak yük", StudyLoad.Point => "Nokta yükü", StudyLoad.Bearing => "Yatak yükü",
            StudyLoad.Acceleration => "İvme", StudyLoad.Spin => "Merkezkaç", _ => "Kuvvet"
        };

        /// <summary>The size's label and what one of its unit is in the study's own.</summary>
        private static (string Label, double Factor) LoadUnit(string kind) => kind switch
        {
            StudyLoad.Pressure => ("Basınç (kPa)", 1000), StudyLoad.Torque => ("Tork (N·m)", 1), StudyLoad.Acceleration => ("İvme (g)", 9.81), StudyLoad.Spin => ("Hız (dev/dk)", 1),
            _ => ("Kuvvet (N)", 1)
        };

        /// <summary>A new load's size, in the study's own unit.</summary>
        private static double FirstSize(string kind) => kind switch { StudyLoad.Pressure => 100_000, StudyLoad.Torque => 1, StudyLoad.Acceleration => 9.81, StudyLoad.Spin => 1000, _ => 10 };

        private void LoadRows(PartStudy s)
        {
            for (int i = 0; i < s.Loads.Count; i++)
            {
                int k = i;
                var l = s.Loads[i];
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                string title = l.Faces.Count > 0 ? Lang.T($"{Lang.T(LoadName(l.Kind))} · {l.Faces.Count} yüz") : Lang.T(LoadName(l.Kind));
                row.Children.Add(ItemRow(title, () =>
                {
                    _freeDirections.Clear();
                    StudyEdit("yük kaldırıldı", st => st.Loads.RemoveAt(k));
                }, () => ShowFaces(l.Faces)));
                var (label, factor) = LoadUnit(l.Kind);
                row.Children.Add(Row(Lang.T(label), Number(Math.Round(l.Magnitude / factor, 9), v => StudyEdit("yük", st => st.Loads[k].Magnitude = v * factor), 0, 1e9), 110));
                if (l.Directed) DirectionRows(row, l, k);
                if (l.Kind is StudyLoad.Remote or StudyLoad.Point or StudyLoad.Spin) row.Children.Add(Row(Lang.T("Yer (mm)"), Three(l.At ?? new double[3], (a, v) => StudyEdit("yükün yeri", st =>
                {
                    var at = st.Loads[k].At is { Length: 3 } now ? (double[])now.Clone() : new double[3];
                    at[a] = v;
                    st.Loads[k].At = at;
                })), 168));
                if (l.Kind == StudyLoad.Point) row.Children.Add(Row(Lang.T("Yarıçap (mm)"), Number(l.Radius, v => StudyEdit("yükün yarıçapı", st => st.Loads[k].Radius = v), 0, 1e5, true), 110));
                _study.Children.Add(row);
            }
        }

        /// <summary>A load's direction (a torque's or a spin's axis): along an axis, or three numbers.</summary>
        private void DirectionRows(StackPanel row, StudyLoad l, int k)
        {
            bool axis = l.Kind is StudyLoad.Torque or StudyLoad.Spin;
            var dirs = new[] { "−Z", "+Z", "−X", "+X", "−Y", "+Y", "xyz" };
            double size = Math.Sqrt(l.X * l.X + l.Y * l.Y + l.Z * l.Z);
            string now = size <= 0 || _freeDirections.Contains(k) ? "xyz"
                : l.Z < -0.999999 * size ? "−Z" : l.Z > 0.999999 * size ? "+Z" : l.X < -0.999999 * size ? "−X" : l.X > 0.999999 * size ? "+X" : l.Y < -0.999999 * size ? "−Y" : l.Y > 0.999999 * size ? "+Y" : "xyz";
            row.Children.Add(Row(Lang.T(axis ? "Eksen" : "Yön"), Combo(dirs, now, d =>
            {
                if (d == "xyz")
                {
                    _freeDirections.Add(k);
                    BuildStudy();
                    return;
                }

                _freeDirections.Remove(k);
                StudyEdit("yük yönü", st =>
                {
                    var ld = st.Loads[k];
                    (ld.X, ld.Y, ld.Z) = d switch { "+Z" => (0.0, 0.0, 1.0), "−X" => (-1.0, 0.0, 0.0), "+X" => (1.0, 0.0, 0.0), "−Y" => (0.0, -1.0, 0.0), "+Y" => (0.0, 1.0, 0.0), _ => (0.0, 0.0, -1.0) };
                });
            }, d => d == "xyz" ? "X, Y, Z" : d), 110));
            if (now != "xyz") return;
            row.Children.Add(Row("X, Y, Z", Three(new[] { l.X, l.Y, l.Z }, (a, v) =>
            {
                _freeDirections.Add(k);
                StudyEdit("yük yönü", st =>
                {
                    var ld = st.Loads[k];
                    if (a == 0) ld.X = v;
                    else if (a == 1) ld.Y = v;
                    else ld.Z = v;
                });
            }), 168));
        }

        /// <summary>Three number boxes in a row (a place or a direction).</summary>
        private static UniformGrid Three(double[] values, Action<int, double> commit)
        {
            var grid = new UniformGrid { Columns = 3 };
            for (int a = 0; a < 3; a++)
            {
                int k = a;
                var box = Number(k < values.Length ? Math.Round(values[k], 6) : 0, v => commit(k, v), -1e6, 1e6, true);
                box.Margin = new Thickness(0, 0, k < 2 ? 4 : 0, 0);
                box.Padding = new Thickness(4, 4, 4, 4);   // three to a row: the digits, not the padding
                grid.Children.Add(box);
            }

            return grid;
        }

        /// <summary>The kinds a study of this kind takes: a crack's are forces and pressures, a topology's do not hang on the part's mass.</summary>
        private static IEnumerable<string> LoadKinds(PartStudy s) => StudyLoad.Kinds.Where(k =>
            s.Kind == PartStudy.Crack ? k is StudyLoad.Force or StudyLoad.Pressure : s.Kind != PartStudy.Topology || k is not (StudyLoad.Acceleration or StudyLoad.Spin));

        private void ShowLoadMenu(UIElement target, ModelObject o, PartStudy s)
        {
            var menu = new ContextMenu();
            foreach (string kind in LoadKinds(s)) menu.Items.Add(Item(LoadName(kind), null, () => AddStudyLoad(o, kind)));
            if (s.Kind != PartStudy.Crack)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(Item("Sıcaklık", null, () =>
                {
                    if (FacesForLoad() is { } faces) StudyEdit("sıcaklık", st => st.Temperatures.Add(new StudyTemperature { Faces = faces }));
                }));
            }

            Open(menu, target);
        }

        /// <summary>The selected faces; none: said on the status line.</summary>
        private List<int>? FacesForLoad()
        {
            var faces = PickedFaces();
            if (faces.Count > 0) return faces;
            _ed.Status(Lang.T("Yüz seçilmedi"));
            return null;
        }

        /// <summary>
        /// Adds a load of a kind to the selected faces, its direction read off them: a torque's and a spin's axis the round
        /// wall's they make (its centre too) or a flat face's normal, a pin's push across its hole, a point's into the surface.
        /// </summary>
        private void AddStudyLoad(ModelObject o, string kind)
        {
            var load = new StudyLoad { Kind = kind, Magnitude = FirstSize(kind) };
            var faces = load.Whole ? PickedFaces() : FacesForLoad();
            if (faces == null) return;
            var mesh = StudyMesh(o);
            faces = faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToList();
            if (!load.Whole) load.Faces = faces;
            var wall = RoundWall.Of(mesh, faces);
            var middle = faces.Count > 0 ? faces.Aggregate(Vec3.Zero, (v, f) => v + mesh.FaceCenter(f)) / faces.Count : (mesh.Bounds.Min + mesh.Bounds.Max) / 2;
            void Along(Vec3 v)
            {
                v = v.Normalized();
                (load.X, load.Y, load.Z) = (Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6));
            }

            if (kind is StudyLoad.Torque or StudyLoad.Spin) Along(wall?.Axis ?? (faces.Count > 0 ? mesh.FaceNormal(faces[0]) : Vec3.UnitZ));
            if (kind == StudyLoad.Point) Along(-mesh.FaceNormal(faces[0]));
            if (kind == StudyLoad.Bearing && wall is { } hole && Math.Abs(hole.Axis.Z) > 0.7) Along(Vec3.UnitX);   // −Z would be along it
            if (kind is StudyLoad.Remote or StudyLoad.Point or StudyLoad.Spin)
            {
                var at = wall?.Centre ?? middle;
                load.At = new[] { Math.Round(at.X, 3), Math.Round(at.Y, 3), Math.Round(at.Z, 3) };
            }

            StudyEdit(kind switch { StudyLoad.Pressure => "basınç", StudyLoad.Force => "kuvvet", _ => "yük" }, st => st.Loads.Add(load));
        }
    }
}
