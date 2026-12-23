using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [yorulma-omur] The draft board's solder joints under temperature cycles (docs/gelistirici/tasarim/test-api-0.14-kalan.md,
    /// 3): board.solder_life takes each leadless ceramic chip part (a chip resistor or capacitor: R or C, every pad surface
    /// mounted) and gives Engelmaier's cyclic shear strain and cycles to failure (IPC-SM-785): L_D the farthest joint's
    /// distance from the pads' middle, Δα the ceramic body's against the board's (alumina 6.5 ppm/K; FR-4 in its plane
    /// 16 ppm/K, the middle of its 14–17), the joint's height (0.1 mm unless given).
    /// </summary>
    public sealed partial class ApiSession
    {
        public const double AluminaAlpha = 6.5e-6, Fr4InPlaneAlpha = 16e-6;

        private void AddSolderLifeMethods()
        {
            Add("board.solder_life", "{board?, delta_t_c, mean_c, cycles_per_day, joint_mm?=0.1, board_alpha_ppm?=16} → {parts[{ref, footprint, l_d_mm, delta_alpha_ppm, strain, cycles, years}], worst{ref, cycles, years}, skipped[], notes}", p =>
            {
                var board = DraftBoard(p);
                double dt = J.Num(p, "delta_t_c", 0, 1000) ?? throw ApiException.BadParam("delta_t_c", "the cycle's temperature swing (°C)");
                double mean = J.Num(p, "mean_c", -100, 300) ?? throw ApiException.BadParam("mean_c", "the joints' mean temperature in a cycle (°C)");
                double perDay = J.Num(p, "cycles_per_day", 1e-3, 1e6) ?? throw ApiException.BadParam("cycles_per_day", "how many cycles a day");
                double h = (J.Num(p, "joint_mm", 0.01, 2) ?? 0.1) * 1e-3;
                double alphaBoard = (J.Num(p, "board_alpha_ppm", 1, 100) ?? 16) * 1e-6;
                var parts = new JsonArray();
                var skipped = new JsonArray();
                (string Ref, double Cycles)? worst = null;
                foreach (var comp in board.Components.OrderBy(c => c.RefDes, StringComparer.Ordinal))
                {
                    var fp = FootprintLibrary.Get(comp.FootprintId);
                    bool chip = fp != null && fp.Pads.Count >= 2 && fp.Pads.All(x => !x.IsThroughHole)
                                && (comp.RefDes.StartsWith("R", StringComparison.OrdinalIgnoreCase) || comp.RefDes.StartsWith("C", StringComparison.OrdinalIgnoreCase));
                    if (!chip)
                    {
                        skipped.Add(comp.RefDes);
                        continue;
                    }

                    double cx = fp!.Pads.Average(x => x.X), cy = fp.Pads.Average(x => x.Y);
                    double ld = fp.Pads.Max(x => Math.Sqrt((x.X - cx) * (x.X - cx) + (x.Y - cy) * (x.Y - cy))) * 1e-3;
                    double mismatch = Math.Abs(alphaBoard - AluminaAlpha);
                    double strain = SolderLife.ShearStrain(ld, mismatch, dt, h);
                    double cycles = SolderLife.CyclesToFailure(strain, mean, perDay);
                    parts.Add(new JsonObject
                    {
                        ["ref"] = comp.RefDes, ["footprint"] = comp.FootprintId, ["l_d_mm"] = J.N(ld * 1000), ["delta_alpha_ppm"] = J.N(mismatch * 1e6),
                        ["strain"] = J.N(strain), ["cycles"] = double.IsFinite(cycles) ? J.N(cycles) : null, ["years"] = double.IsFinite(cycles) ? J.N(cycles / perDay / 365.25) : null
                    });
                    if (double.IsFinite(cycles) && (worst == null || cycles < worst.Value.Cycles)) worst = (comp.RefDes, cycles);
                }

                var result = new JsonObject
                {
                    ["parts"] = parts, ["skipped"] = skipped,
                    ["notes"] = new JsonArray((JsonNode)"Engelmaier (IPC-SM-785) for leadless ceramic chips on FR-4; a mean of a population (50 % failed), for eutectic tin–lead's ductility.")
                };
                if (worst is { } w) result["worst"] = new JsonObject { ["ref"] = w.Ref, ["cycles"] = J.N(w.Cycles), ["years"] = J.N(w.Cycles / perDay / 365.25) };
                return result;
            });
        }
    }
}
