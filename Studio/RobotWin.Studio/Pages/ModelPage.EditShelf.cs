using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotWin.Studio.Modeling;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    public partial class ModelPage
    {
        // ================================================================ [ui-parca-islem-seridi] the mesh operations on the tool strip

        /// <summary>
        /// [ui-parca-islem-seridi] In edit mode the operations stand on the view's tool strip as icons, grouped as
        /// Blender's toolbar groups them (a held click or a right click lists a group's tools); their names and keys are
        /// in the tooltips. They were a pile of worded buttons in the properties panel.
        /// </summary>
        private readonly List<FrameworkElement> _editShelf = new List<FrameworkElement>();

        private static readonly ToolChoice[][] EditGroups =
        {
            new[] { new ToolChoice("extrude", "Çıkar", "M.Extrude", "E"), new ToolChoice("solidify", "Kalınlık ver", "M.Solidify"), new ToolChoice("shell", "Kabuk", "M.Shell") },
            new[] { new ToolChoice("inset", "İçe kaydır", "M.Inset", "I") },
            new[] { new ToolChoice("bevel", "Pah kır", "M.Bevel", "Ctrl+B"), new ToolChoice("fillet", "Yuvarla", "M.Fillet") },
            new[] { new ToolChoice("loopcut", "Halka kes", "M.LoopCut", "Ctrl+R") },
            new[] { new ToolChoice("knife", "Bıçak", "M.Knife", "K") },
            new[] { new ToolChoice("spin", "Döndürerek çoğalt", "M.Revolve") },
            new[] { new ToolChoice("subdivide", "Alt böl", "M.Subdivide"), new ToolChoice("smooth", "Yumuşat", "M.Smooth") },
            new[] { new ToolChoice("merge", "Birleştir", "M.Merge", "M"), new ToolChoice("fill", "Yüz yap", "I.Fill", "F") },
            new[] { new ToolChoice("separate", "Ayır", "I.Split", "P"), new ToolChoice("normals", "Normaller", "M.Normals", "Shift+N") },
            new[] { new ToolChoice("delete", "Sil", "I.Delete", "X") },
            null!,
            new[] { new ToolChoice("linked", "Bağlıları seç", "M.SelectLinked", "L"), new ToolChoice("grow", "Seçimi büyüt", "M.Grow", "Ctrl+Num+"), new ToolChoice("shrink", "Seçimi küçült", "M.Shrink", "Ctrl+Num−") },
        };

        private void ShowEditShelf(bool on)
        {
            foreach (var e in _editShelf) e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The operations' buttons (hidden until edit mode), for the page's tool strip to take after its own.</summary>
        private List<FrameworkElement> BuildEditShelf()
        {
            // each stands in the page's shelf while its icon is looked up (the icons are this page's resources); the
            // strip takes it from there
            void Add(FrameworkElement e)
            {
                e.Visibility = Visibility.Collapsed;
                _editShelf.Add(e);
                ToolShelfItems.Children.Add(e);
            }

            FrameworkElement Rule() => new Border { Height = 1, Width = 24, Margin = new Thickness(4, 4, 4, 4), Background = (System.Windows.Media.Brush)FindResource("B.Border") };
            Add(Rule());
            foreach (var group in EditGroups)
            {
                if (group == null)
                {
                    Add(Rule());
                    continue;
                }

                var b = new Button { Margin = new Thickness(0, 2, 0, 0) };
                b.SetResourceReference(StyleProperty, "Btn.Icon");
                b.Width = 28;
                b.Height = 28;
                Add(b);
                if (group.Length > 1)
                {
                    ToolFlyout.Attach(b, group);
                }
                else
                {
                    b.Tag = group[0].Tag;
                    b.Content = new Icon { Data = (System.Windows.Media.Geometry)FindResource(group[0].Icon), Size = 16 };
                    System.Windows.Automation.AutomationProperties.SetName(b, Shell.Lang.T(group[0].Label));
                }

                void Tip()
                {
                    var c = group.FirstOrDefault(x => x.Tag == (string)b.Tag) ?? group[0];
                    b.ToolTip = Shell.Lang.T(c.Label) + (c.Keys != null ? "  " + c.Keys : string.Empty);
                }

                Tip();
                b.Click += (_, _) =>
                {
                    Tip();
                    RunEditOperation((string)b.Tag, b);
                };
            }

            return _editShelf;
        }

        private void RunEditOperation(string tag, FrameworkElement source)
        {
            switch (tag)
            {
                case "extrude": _vp.StartModal(ModalKind.Extrude); break;
                case "solidify": _vp.StartModal(ModalKind.Solidify); break;
                case "shell": StartShell(); break;
                case "inset": _vp.StartModal(ModalKind.Inset); break;
                case "bevel": _vp.StartModal(ModalKind.Bevel); break;
                case "fillet":
                    _vp.NextBevelSegments = 8;
                    _vp.StartModal(ModalKind.Bevel);
                    break;
                case "loopcut": _vp.StartModal(ModalKind.LoopCut); break;
                case "knife": _vp.StartModal(ModalKind.Knife); break;
                case "spin":
                    // [spin] Blender's Spin, about one of the object's axes
                    var menu = new ContextMenu { PlacementTarget = source, Placement = System.Windows.Controls.Primitives.PlacementMode.Right };
                    foreach (var (axisName, axis) in SpinAxes)
                    {
                        var mi = new MenuItem { Header = Shell.Lang.T($"{axisName} ekseni çevresinde…") };
                        mi.Click += (_, _) => SpinDialog(axisName, axis);
                        menu.Items.Add(mi);
                    }

                    menu.IsOpen = true;
                    break;
                case "subdivide": _ed.Subdivide(); break;
                case "smooth": _ed.SmoothSubdivide(); break;
                case "merge": _ed.MergeAtCenter(); break;
                case "fill": _ed.Fill(); break;
                case "separate": _ed.Separate(); break;
                case "normals": _ed.RecalculateNormals(); break;
                case "delete": _ed.DeleteElements(); break;
                case "linked":
                    _ed.SelectLinked();
                    _vp.RefreshEditMesh();
                    break;
                case "grow":
                    _ed.GrowSelection(true);
                    _vp.RefreshEditMesh();
                    break;
                case "shrink":
                    _ed.GrowSelection(false);
                    _vp.RefreshEditMesh();
                    break;
            }
        }
    }
}
