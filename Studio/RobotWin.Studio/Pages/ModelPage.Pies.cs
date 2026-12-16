using System.Windows;
using System.Windows.Input;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;

namespace RobotWin.Studio.Pages
{
    public partial class ModelPage
    {
        // ================================================================ [parca-pasta] the pies round the pointer

        private Shell.PieMenu? _pie;
        private Key _pieKey;

        /// <summary>Opens a pie held on a key; one that is open goes first.</summary>
        private void OpenPie(Shell.PieMenu pie, Key key, Point? at = null)
        {
            _pie?.Close(false);
            (_pie, _pieKey) = (pie, key);
            pie.Open(at ?? (_vp.IsMouseOver ? Mouse.GetPosition(_vp) : new Point(_vp.ActualWidth / 2, _vp.ActualHeight / 2)));
        }

        /// <summary>The views where the World's pie has them, how the parts are drawn on the other corners.</summary>
        private Shell.PieMenu ViewPie() => new Shell.PieMenu(_vp)
            .Add("Üstten", () => _vp.ViewTop(), "M.Plate", "Num 7")
            .Add("Seçiliyi sığdır", _vp.FrameSelected, "I.FitSelection", "Num .")
            .Add("Sağdan", () => _vp.ViewRight(), "I.Cube", "Num 3")
            .Add("Katı", () => SetShading(ShadingMode.Solid), "I.ShadeSolid")
            .Add("Önden", () => _vp.ViewFront(), "I.Cube", "Num 1")
            .Add("Tel kafes", () => SetShading(ShadingMode.Wireframe), "I.SpaceWorld", "Shift+Z")
            .Add("Hepsini sığdır", _vp.FrameAll, "I.ZoomFit", "Home")
            .Add("X-ray (saydam)", () => SetShading(ShadingMode.XRay), "I.ShadeXray", "Alt+Z");

        /// <summary>What is done most to a part: to its faces and edges in edit mode, to whole objects out of it. Deleting is below in both, the mode to the upper left.</summary>
        private Shell.PieMenu ToolPie() => _ed.Mode == EditorMode.Edit
            ? new Shell.PieMenu(_vp)
                .Add("Çıkar (extrude)", () => RunEditOperation("extrude", _vp), "M.Extrude", "E")
                .Add("Halka kes", () => RunEditOperation("loopcut", _vp), "M.LoopCut", "Ctrl+R")
                .Add("İçe kaydır", () => RunEditOperation("inset", _vp), "M.Inset", "I")
                .Add("Bıçak", () => RunEditOperation("knife", _vp), "M.Knife", "K")
                .Add("Sil", () => RunEditOperation("delete", _vp), "I.Delete", "X")
                .Add("Yuvarla", () => RunEditOperation("fillet", _vp), "M.Fillet")
                .Add("Pah kır", () => RunEditOperation("bevel", _vp), "M.Bevel", "Ctrl+B")
                .Add("Nesne modu", _ed.ToggleEditMode, "I.Cube", "Tab")
            : new Shell.PieMenu(_vp)
                .Add("Ekle", () => ShowAddMenu(), "I.Plus", "Shift+A")
                .Add("Çoğalt", DuplicateAndMove, "I.Copy", "Shift+D")
                .Add("Birleşim", () => _ed.Boolean(BooleanOp.Union), "M.Union")
                .Add("Kesişim", () => _ed.Boolean(BooleanOp.Intersection), "M.Intersect")
                .Add("Sil", _ed.DeleteSelected, "I.Delete", "X")
                .Add("Dilimle", () => _vp.StartModal(ModalKind.Knife), "M.Knife", "K")
                .Add("Fark", () => _ed.Boolean(BooleanOp.Difference), "M.Difference")
                .Add("Düzenleme modu", _ed.ToggleEditMode, "M.Edit", "Tab");

        private void DuplicateAndMove()
        {
            if (_ed.DuplicateSelected()) _vp.StartModalAfterDuplicate();
        }

        private void OnKeysUp(object sender, KeyEventArgs e)
        {
            if (_pie?.IsOpen != true || (e.Key == Key.System ? e.SystemKey : e.Key) != _pieKey) return;
            _pie.LetGo();
            e.Handled = true;
        }
    }
}
