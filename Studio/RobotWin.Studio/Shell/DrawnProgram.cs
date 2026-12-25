using System.Windows;
using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [cizim-okunmadi] A PLC's drawn program as an editor opens it. One that cannot be read used to open as an empty drawing, and saving
    /// that wrote over it: its fault is said first, and an empty one is begun only when asked for.
    /// </summary>
    internal static class DrawnProgram
    {
        /// <summary>The PLC's ladder; null when it cannot be read and no empty one was asked for.</summary>
        public static LdProgram? Ladder(Window? owner, WorldObject plc)
        {
            var kept = LdProgram.Load(plc.Parameters.TryGetValue("ladder", out var json) ? json : string.Empty);
            return Opens(owner, plc.Name, kept.Unreadable) ? kept : null;
        }

        /// <summary>The PLC's block diagram; null when it cannot be read and no empty one was asked for.</summary>
        public static FbdProgram? Blocks(Window? owner, WorldObject plc)
        {
            var kept = FbdProgram.Load(plc.Parameters.TryGetValue("fbd", out var json) ? json : string.Empty);
            return Opens(owner, plc.Name, kept.Unreadable) ? kept : null;
        }

        private static bool Opens(Window? owner, string plc, Told? fault) =>
            fault is not { } why || Dialog.Show(owner!, Lang.T("Çizim okunamadı"), plc + ": " + Lang.Of(why) + "\n\n" + Lang.T("Boş çizim kaydedilince okunamayanın yerine geçer."),
                Lang.T("Boş çizimle başla"), Lang.T("Vazgeç")) == 0;
    }
}
