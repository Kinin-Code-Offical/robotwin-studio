using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [b19-yogunluk] The part page's grouped buttons: how the part is drawn (solid, wire, see-through, edges) in one, what looks
    /// into it (section, analysis, study) in another, and the rare commands behind "…". The booleans are work on a selection:
    /// they are in the properties, the right-click menu and the ring menu.
    /// </summary>
    public partial class ModelPage
    {
        private void InitBars() => ToolFlyout.Attach(InspectToggle, new[]
        {
            new ToolChoice("Section", "Kesit görünümü", "I.Section"), new ToolChoice("Analysis", "Analiz", "I.Analysis"), new ToolChoice("Study", "Statik analiz", "I.Stress")
        }, below: true);

        /// <summary>The buttons show what is on: the shading's icon, and the inspection on the button's face lit while it is open.</summary>
        private void SyncBars()
        {
            ShadeIcon.Data = (Geometry)FindResource(_ed.Shading switch { ShadingMode.Wireframe => "I.SpaceWorld", ShadingMode.XRay => "I.ShadeXray", _ => "I.ShadeSolid" });
            ShadeIcon.Filled = _ed.Shading == ShadingMode.Solid;
            InspectToggle.IsChecked = InspectionOn(InspectToggle.Tag as string);
        }

        private bool InspectionOn(string? which) => which switch { "Analysis" => _analysisOn, "Study" => _studyOn, _ => _vp.Section != null };

        private void OnInspect(object sender, RoutedEventArgs e) => Inspect(InspectToggle.Tag as string ?? "Section");

        /// <summary>Opens one of the inspections, or closes it when it is open.</summary>
        internal void Inspect(string which)
        {
            bool on = !InspectionOn(which);
            ToolFlyout.Select(InspectToggle, which);
            if (which == "Analysis") SetAnalysis(on);
            else if (which == "Study") SetStudy(on);
            else SetSection(on);
            SyncBars();
        }

        private void OnShadeMenu(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = ShadeButton, Placement = PlacementMode.Bottom };
            foreach (var (label, mode, keys) in new[] { ("Katı görünüm", ShadingMode.Solid, "Z"), ("Tel kafes", ShadingMode.Wireframe, "Shift+Z"), ("X-ray (saydam)", ShadingMode.XRay, "Alt+Z") })
            {
                var m = mode;
                var row = Item(Lang.T(label), keys, () => SetShading(m));
                row.IsCheckable = true;
                row.IsChecked = _ed.Shading == m;
                menu.Items.Add(row);
            }

            menu.Items.Add(new Separator());
            var edges = Item(Lang.T("Kenarlar"), null, ToggleEdges);
            edges.IsCheckable = true;
            edges.IsChecked = _ed.WireOverlay;
            menu.Items.Add(edges);
            menu.IsOpen = true;
        }

        private void OnMore(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = MoreButton, Placement = PlacementMode.Bottom };
            menu.Items.Add(Item(Lang.T("İçe aktar…"), null, Import));
            menu.Items.Add(Item(Lang.T("Dışa aktar…"), null, Export));
            menu.Items.Add(Item(Lang.T("Teknik resim…"), null, TechnicalDrawing));
            menu.IsOpen = true;
        }

        // for the command palette
        internal void Shade(ShadingMode mode) => SetShading(mode);

        internal void ToggleEdges() => SetWireOverlay(!_ed.WireOverlay);

        internal void Combine(BooleanOp op) => _ed.Boolean(op);
    }
}
