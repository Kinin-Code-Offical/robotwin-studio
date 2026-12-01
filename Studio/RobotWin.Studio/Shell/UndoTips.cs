using System.Windows.Controls;

namespace RobotWin.Studio.Shell
{
    /// <summary>[u13] The undo and redo buttons say what they would do: "Geri al: R3 yerleştirildi  (Ctrl+Z)".</summary>
    internal static class UndoTips
    {
        public static void Set(Button undo, Button redo, Workspace w)
        {
            undo.ToolTip = Lang.T(w.UndoLabel is { } u ? "Geri al: " + u : "Geri al") + "  (Ctrl+Z)";
            redo.ToolTip = Lang.T(w.RedoLabel is { } r ? "Yinele: " + r : "Yinele") + "  (Ctrl+Y)";
        }
    }
}
