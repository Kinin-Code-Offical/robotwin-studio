using System;
using System.IO;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotWin.Studio.Shell
{
    /// <summary>[teknik-resim] A part's drawing as the Part and the World page save it: the sheet as a PDF, or one view at full size as a DXF.</summary>
    internal static class PartDrawings
    {
        public const string Pdf = "PDF teknik resim (*.pdf)|*.pdf";
        public const string Svg = "SVG teknik resim (*.svg)|*.svg";
        public const string Dxf = "DXF üstten, milimetre (*.dxf)|*.dxf|DXF önden, milimetre (*.dxf)|*.dxf|DXF soldan, milimetre (*.dxf)|*.dxf";

        /// <summary>The view of the DXF kind picked: 0, 1, 2 in the order <see cref="Dxf"/> lists them.</summary>
        public static string View(int kind) => WorldDrawing.Views[Math.Clamp(kind, 0, WorldDrawing.Views.Count - 1)].Name;

        public static bool Is(string path) => Path.GetExtension(path).ToLowerInvariant() is ".pdf" or ".dxf";

        public static byte[] Bytes(string path, int kind, string name, MeshModel surface, string material, double massKg, SheetSetup? setup = null) =>
            Path.GetExtension(path).Equals(".dxf", StringComparison.OrdinalIgnoreCase)
                ? WorldDrawing.Dxf(surface, View(kind)).Bytes()
                : WorldDrawing.Part(name, surface, material, massKg, setup).Plot.Pdf();
    }
}
