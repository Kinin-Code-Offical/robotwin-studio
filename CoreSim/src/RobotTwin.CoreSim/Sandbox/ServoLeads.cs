using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [servo-kablo] A servo's own lead: the three-wire ribbon from its case to its plug. Its drawn length is the part's
    /// "lead" parameter (mm): its model draws it that long and puts the plug at its end, where its cables start. At 0 the plug
    /// sits at the case and the cables plugged into it are the whole lead: their length and their way are a cable's own.
    /// </summary>
    public static class ServoLeads
    {
        public const string Key = "lead";

        public const string PartId = "servo";

        /// <summary>The longest lead (mm).</summary>
        public const double MaxMm = 500;

        /// <summary>A standard-size servo (its lead leaves the +x end; a micro servo's leaves under its shaft, at −x).</summary>
        public static bool Big(string? model)
        {
            string m = (model ?? string.Empty).ToUpperInvariant();
            return m.Contains("996") || m.Contains("3218") || m.Contains("995") || m.Contains("STANDARD");
        }

        /// <summary>The lead of a part whose parameters name none (mm).</summary>
        public static double DefaultMm(string? model) => Big(model) ? 60 : 55;

        /// <summary>The lead of these resolved parameters (mm, 0 … <see cref="MaxMm"/>).</summary>
        public static double Of(IReadOnlyDictionary<string, string> parameters)
        {
            parameters.TryGetValue("model", out var model);
            double mm = DefaultMm(model);
            if (parameters.TryGetValue(Key, out var text) && SiValue.TryParse(text, out double set)) mm = set;
            return double.IsNaN(mm) ? 0 : Math.Max(0, Math.Min(MaxMm, mm));
        }
    }
}
