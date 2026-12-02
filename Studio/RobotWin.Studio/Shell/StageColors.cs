using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [d14-1] The editors' own colours, in one place: the rail's stage pads, the World scene tree's kinds (a board as the
    /// PCB, a part as the circuit, a model as the Montaj), the World and Montaj pages' accents. They name an editor, so they
    /// are the same in every theme (the theme's tokens are for the chrome); a light theme reads them through
    /// Themes.Readable where they are text.
    /// </summary>
    public static class StageColors
    {
        public static readonly Color Schematic = Color.FromRgb(0x5B, 0x8D, 0xFF);
        public static readonly Color Pcb = Color.FromRgb(0x4C, 0xC0, 0x7E);
        public static readonly Color Code = Color.FromRgb(0xA7, 0x7B, 0xFF);
        public static readonly Color Model = Color.FromRgb(0xE0, 0xB0, 0x4A);
        public static readonly Color Assembly = Color.FromRgb(0xF0, 0x8A, 0x3C);
        public static readonly Color World = Color.FromRgb(0x2F, 0xC2, 0xB0);

        /// <summary>[kapak] Text on a stage colour (a template card's kind chip): dark on every one of them, in every theme.</summary>
        public static readonly Color OnStage = Color.FromRgb(0x10, 0x10, 0x14);
    }
}
