using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [govde-uretici] What a battery weighs by what it is: its chemistry, its cells and its capacity, in the format its model is
    /// drawn in (Models3D, the battery's generator). It went by the preset's name alone: a pack chosen by its parameters, a 7 Ah
    /// lead-acid battery too, weighed one AA cell's 23 g.
    /// </summary>
    internal static class BatteryWeights
    {
        private static string Text(IReadOnlyDictionary<string, string> p, string key) => p.TryGetValue(key, out var v) ? v ?? string.Empty : string.Empty;

        private static double Number(IReadOnlyDictionary<string, string> p, string key, double fallback) => SiValue.TryParse(Text(p, key), out double v) && v > 0 ? v : fallback;

        public static bool IsCoin(IReadOnlyDictionary<string, string> p) => Text(p, "chemistry") == "LithiumCoin" || Text(p, "model").ToUpperInvariant().Contains("CR2032");

        /// <summary>The battery's weight (kg) from its resolved parameters; the makers' weights of the formats the library has.</summary>
        public static double Kg(IReadOnlyDictionary<string, string> p)
        {
            string chemistry = Text(p, "chemistry"), model = Text(p, "model").ToUpperInvariant();
            int cells = Math.Max(1, (int)Math.Round(Number(p, "cells", 1)));
            double ah = Number(p, "capacity", 2.5);
            if (IsCoin(p)) return 0.003;
            if (model.StartsWith("9V", StringComparison.Ordinal)) return 0.045;
            if (chemistry == "LeadAcid") return 2.4;   // the 12 V 7 Ah block it is drawn as
            bool round = model.Contains("18650"), aa = model.Contains("AA") && !round, lithium = chemistry == "LithiumIon";
            if (lithium && !round && !aa)
            {
                // a pouch pack: a 2S 2200 mAh one 100 g, others by their energy; a micro drone's single cell 9 g
                if (ah < 1.0 && cells == 1) return 0.009;
                double k = Math.Max(0.45, Math.Min(2.0, Math.Pow(ah * cells / 4.4, 1.0 / 3)));
                return 0.1 * k * k * k;
            }

            if (chemistry == "LiFePO4") return 0.150 * cells;   // 32700 cells
            if (round) return cells == 1 ? 0.047 : 0.050 * cells;   // 18650 cells, in a pack with their wrap and board
            double cell = lithium ? 0.022 : chemistry == "NiMH" ? 0.027 : 0.023, holder = lithium || chemistry == "NiMH" ? 0.003 : 0.0045;
            return cells == 1 && !model.Contains("×") && !model.Contains("X") ? cell : (cell + holder) * cells;
        }
    }
}
