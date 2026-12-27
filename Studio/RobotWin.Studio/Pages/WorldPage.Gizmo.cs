using System.Windows;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [gizmo] The handle buttons of the Montaj and Dünya toolbar (Unity's W / E / R / Y, Q for none) and their two
    /// settings: where the handles sit (Pivot / Merkez) and along which axes (Yerel / Dünya).
    /// </summary>
    public partial class WorldPage
    {
        private void InitGizmo()
        {
            Scene.GizmoChanged += SyncGizmo;
            SyncGizmo();
        }

        private void OnGizmo(object sender, RoutedEventArgs e)
        {
            var mode = ((FrameworkElement)sender).Tag switch
            {
                "Rotate" => GizmoMode.Rotate,
                "Scale" => GizmoMode.Scale,
                "All" => GizmoMode.All,
                "Rect" => GizmoMode.Rect,
                _ => GizmoMode.Move
            };
            // a second click on the one in use puts the handles away (Unity's Q)
            PickGizmo(Scene.Gizmo == mode ? GizmoMode.None : mode);
        }

        private void PickGizmo(GizmoMode mode)
        {
            if (Scene.Tool != WorldTool.Select) SetTool(WorldTool.Select);
            Scene.SetGizmo(mode);
            W.Status = mode switch
            {
                GizmoMode.Move => "Taşı tutamacı (W)",
                GizmoMode.Rotate => "Döndür tutamacı (E)",
                GizmoMode.Scale => "Ölçekle tutamacı (R)",
                GizmoMode.All => "Hepsi bir arada (Y)",
                GizmoMode.Rect => "Dikdörtgen (T)",
                _ => "Tutamaç yok (Q)"
            };
        }

        private void SyncGizmo()
        {
            GizmoMove.IsChecked = Scene.Gizmo == GizmoMode.Move;
            GizmoRotate.IsChecked = Scene.Gizmo == GizmoMode.Rotate;
            GizmoScale.IsChecked = Scene.Gizmo == GizmoMode.Scale;
            GizmoAll.IsChecked = Scene.Gizmo is GizmoMode.All or GizmoMode.Rect;   // [rect]
            Theme.ToolFlyout.Select(GizmoAll, Scene.Gizmo.ToString());
        }

        /// <summary>The handles at the middle of the part's shape, or at its pivot.</summary>
        internal void SetHandleCentre(bool centre)
        {
            Scene.GizmoCenter = centre;
            Scene.SetGizmo(Scene.Gizmo);
            W.Status = centre ? "Tutamaç parçanın şeklinin ortasında" : "Tutamaç parçanın pivotunda";
        }

        /// <summary>The handles along the part's own axes, or the world's.</summary>
        internal void SetHandleLocal(bool local)
        {
            Scene.GizmoLocal = local;
            Scene.SetGizmo(Scene.Gizmo);
            W.Status = local ? "Tutamaç eksenleri parçanın kendi eksenleri (ölçek her zaman yereldir)" : "Tutamaç eksenleri dünyanın eksenleri";
        }

        internal bool HandleCentre => Scene.GizmoCenter;

        internal bool HandleLocal => Scene.GizmoLocal;
    }
}
