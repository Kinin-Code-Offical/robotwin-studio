using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Editor;

namespace RobotWin.Studio.Pcb
{
    /// <summary>[d7-7] What the board's heat layer shows on every part.</summary>
    public enum BoardHeatLayer
    {
        Off,
        Temperature,
        Power
    }

    /// <summary>
    /// [d7-7] The 2D board's heat layer while the circuit runs: every part's courtyard filled by the band its temperature
    /// (or the power it loses) falls in, its value written on it when it is large enough on screen, and the bands in a
    /// legend at the top right. The bands are fixed and named by what they mean for a part (cool, warm, the 85 °C a
    /// commercial part is rated to, the 125 °C an industrial one is …), not stretched to the hottest part, so two runs
    /// read alike; flat fills, no gradient.
    /// </summary>
    public sealed partial class BoardCanvas
    {
        public BoardHeatLayer HeatLayer { get; set; }

        /// <summary>A part's temperature (°C) and the power it dissipates (W) now, or null where it is not simulated.</summary>
        public Func<string, (double TempC, double Watts)?>? PartHeat { get; set; }

        // a sequential ramp, dark blue to magenta-red, each band its own flat colour
        private static readonly Color[] HeatRamp =
        {
            Color.FromRgb(0x2F, 0x5B, 0x9A), Color.FromRgb(0x2E, 0x9A, 0x8C), Color.FromRgb(0xB8, 0xB0, 0x3A),
            Color.FromRgb(0xE8, 0x8A, 0x2C), Color.FromRgb(0xD9, 0x45, 0x2B), Color.FromRgb(0xB0, 0x1E, 0x6A)
        };

        /// <summary>The bands' upper limits: °C, and W (0805's 125 mW, a ¼ W, a 1 W part).</summary>
        public static readonly double[] TempBands = { 35, 50, 70, 85, 125 };

        public static readonly double[] PowerBands = { 0.01, 0.05, 0.125, 0.25, 1.0 };

        /// <summary>The band a value falls in: 0 … 5.</summary>
        public static int BandOf(double value, IReadOnlyList<double> limits)
        {
            int k = 0;
            while (k < limits.Count && value >= limits[k]) k++;
            return k;
        }

        private static string HeatValue(BoardHeatLayer layer, double v) =>
            layer == BoardHeatLayer.Temperature
                ? v.ToString(Math.Abs(v) < 100 ? "0.0" : "0", CultureInfo.CurrentCulture) + " °C"
                : RobotTwin.CoreSim.Design.SiValue.Format(v, "W", 3);

        private void DrawHeat(DrawingContext dc, BoardDocument board)
        {
            if (HeatLayer == BoardHeatLayer.Off || PartHeat == null) return;
            var limits = HeatLayer == BoardHeatLayer.Temperature ? TempBands : PowerBands;
            foreach (var comp in board.Components)
            {
                if (PartHeat(comp.RefDes) is not { } heat) continue;
                double value = HeatLayer == BoardHeatLayer.Temperature ? heat.TempC : heat.Watts;
                if (!double.IsFinite(value)) continue;
                var fp = FootprintLibrary.Get(comp.FootprintId);
                if (fp == null) continue;
                var box = comp.Courtyard(fp);
                var r = new Rect(S(box.MinX, box.MinY), S(box.MaxX, box.MaxY));
                var color = HeatRamp[BandOf(value, limits)];
                dc.DrawRoundedRectangle(SymbolRenderer.Brush(A(color, (byte)0x78)), P(color, 1.2, false), r, 2, 2);
                if (r.Width < 44 || r.Height < 16) continue;
                var ft = Text(HeatValue(HeatLayer, value), Math.Min(13, Math.Max(10, r.Height / 3)), Colors.White, true);
                var plate = new Rect(r.Left + (r.Width - ft.Width) / 2 - 3, r.Top + (r.Height - ft.Height) / 2 - 1, ft.Width + 6, ft.Height + 2);
                dc.DrawRoundedRectangle(SymbolRenderer.Brush(Color.FromArgb(0xC8, 0x10, 0x10, 0x12)), null, plate, 2, 2);
                dc.DrawText(ft, new Point(plate.Left + 3, plate.Top + 1));
            }

            DrawHeatLegend(dc, limits);
        }

        private void DrawHeatLegend(DrawingContext dc, IReadOnlyList<double> limits)
        {
            string title = HeatLayer == BoardHeatLayer.Temperature ? "Sıcaklık" : "Güç kaybı";
            var rows = new List<(Color Color, string Label)>();
            for (int k = 0; k <= limits.Count; k++)
            {
                string label = k == 0 ? "< " + HeatValue(HeatLayer, limits[0])
                    : k == limits.Count ? "≥ " + HeatValue(HeatLayer, limits[k - 1])
                    : HeatValue(HeatLayer, limits[k - 1]) + " – " + HeatValue(HeatLayer, limits[k]);
                rows.Add((HeatRamp[k], label));
            }

            var head = Text(title, 12, Colors.White);
            var texts = rows.Select(x => Text(x.Label, 11.5, Colors.White, true)).ToList();
            double w = Math.Max(head.Width, texts.Max(t => t.Width) + 20) + 16, h = head.Height + texts.Sum(t => t.Height + 2) + 14;
            var panel = new Rect(ActualWidth - w - 12, ActualHeight - h - 34, w, h);   // bottom right: the view's tool strip holds the top
            dc.DrawRoundedRectangle(SymbolRenderer.Brush(Color.FromArgb(0xE0, 0x14, 0x15, 0x18)), P(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF), 1, false), panel, 4, 4);
            dc.DrawText(head, new Point(panel.Left + 8, panel.Top + 6));
            double y = panel.Top + 8 + head.Height;
            for (int k = 0; k < rows.Count; k++)
            {
                dc.DrawRectangle(SymbolRenderer.Brush(rows[k].Color), null, new Rect(panel.Left + 8, y + 3, 12, texts[k].Height - 6));
                dc.DrawText(texts[k], new Point(panel.Left + 26, y));
                y += texts[k].Height + 2;
            }
        }
    }
}
