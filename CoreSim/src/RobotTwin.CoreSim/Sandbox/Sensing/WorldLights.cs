using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [ambient] The light a world's LEDs and lamps send out, from their simulated current: one model for what the 3D view
    /// draws and what light sensors (an LDR) receive. Each emitter has its flux at the rated drive, its colour and its beam
    /// about the part's +Z: an indicator LED's diffused lens (60° viewing angle), an SMD, power LED or strip die's
    /// Lambertian 120°, a bulb all round.
    /// </summary>
    public static partial class WorldLights
    {
        /// <summary>One LED die or lamp of a part.</summary>
        public sealed class Emitter
        {
            public Emitter(AnalogDevice device, (double R, double G, double B) colour, double lumens, double exponent)
            {
                Device = device;
                R = colour.R;
                G = colour.G;
                B = colour.B;
                Lumens = lumens;
                Exponent = exponent;
            }

            /// <summary>
            /// [isik] A scene light (WorldLights.Scene.cs): no circuit behind it, its flux as set (lm; lux for a directional
            /// light), a spot's cone between <paramref name="innerCos"/> and <paramref name="outerCos"/>, its reach
            /// <paramref name="range"/> (m, 0: none).
            /// </summary>
            public Emitter(SceneKind kind, (double R, double G, double B) colour, double flux, double innerCos, double outerCos, double range)
            {
                Kind = kind;
                R = colour.R;
                G = colour.G;
                B = colour.B;
                Lumens = flux;
                Exponent = kind == SceneKind.Area ? 1 : kind == SceneKind.Spot ? 0 : -1;
                InnerCos = innerCos;
                OuterCos = outerCos;
                Range = range;
            }

            /// <summary>The LED or lamp behind it; null for a scene light.</summary>
            public AnalogDevice? Device { get; }

            /// <summary>[isik] What kind of light: an LED or lamp is a <see cref="SceneKind.Part"/>.</summary>
            public SceneKind Kind { get; } = SceneKind.Part;

            /// <summary>[isik] A spot's cone: full intensity inside <see cref="InnerCos"/>, none outside <see cref="OuterCos"/>.</summary>
            public double InnerCos { get; } = 1;

            public double OuterCos { get; } = -1;

            /// <summary>[isik] How far it reaches (m): its intensity fades smoothly to none there (0: no limit).</summary>
            public double Range { get; }

            /// <summary>[isik] The light's fall to none at its range: (1 − (d/r)⁴)², 1 without a range.</summary>
            public double Window(double d)
            {
                if (!(Range > 0)) return 1;
                double f = d / Range;
                if (f >= 1) return 0;
                double w = 1 - f * f * f * f;
                return w * w;
            }

            /// <summary>Colour, linear 0..1 per channel.</summary>
            public double R { get; }

            public double G { get; }
            public double B { get; }

            /// <summary>Luminous flux at the rated drive (lm).</summary>
            public double Lumens { get; }

            /// <summary>Beam: I = I0·cosᵐθ about the part's +Z (m), or all round when negative.</summary>
            public double Exponent { get; }

            /// <summary>Flux right now (lm), from the simulated current; a scene light's as set (lux for a directional one).</summary>
            public double Flux => Device == null ? Lumens : Lumens * Output(Device);

            /// <summary>Luminous intensity per lumen of flux (cd/lm) at an angle off the beam's axis (its cosine).</summary>
            public double IntensityPerLumen(double cosTheta)
            {
                if (Kind == SceneKind.Spot)
                {
                    // [isik] the flux spread over the cone's solid angle, full inside the inner cone, smoothly to none at the outer
                    if (cosTheta <= OuterCos) return 0;
                    double omega = 2 * Math.PI * (1 - OuterCos);
                    double f = InnerCos > OuterCos ? Math.Min(1, (cosTheta - OuterCos) / (InnerCos - OuterCos)) : 1;
                    return f * f * (3 - 2 * f) / Math.Max(1e-9, omega);
                }

                if (Exponent < 0) return 1 / (4 * Math.PI);
                if (cosTheta <= 0) return 0;
                return (Exponent + 1) / (2 * Math.PI) * Math.Pow(cosTheta, Exponent);
            }
        }

        /// <summary>True for parts that emit light into the world (LEDs, lamps, LED strips, power LEDs).</summary>
        public static bool IsLight(PartDefinition? def) =>
            def != null && (def.Symbol == SymbolKind.Led || def.Symbol == SymbolKind.Lamp || def.Id == "led-rgb" || def.Id == "led-strip" || def.Id == "led-power");

        /// <summary>Light output of an LED or lamp relative to its rated drive (0 when dark or failed).</summary>
        public static double Output(AnalogDevice? d) => d switch
        {
            Led led => led.IsFailed ? 0 : Math.Min(2.5, led.Brightness),
            Lamp lamp => lamp.IsFailed ? 0 : Math.Min(2.5, lamp.Brightness),
            _ => 0
        };

        /// <summary>The emitters of a light part among its devices.</summary>
        public static List<Emitter> EmittersOf(PartDefinition def, IReadOnlyDictionary<string, string> p, IEnumerable<AnalogDevice> devices)
        {
            double Num(string key, double fallback) => p.TryGetValue(key, out var v) && SiValue.TryParse(v, out var x) ? x : fallback;
            string colour = p.TryGetValue("color", out var c) ? c : "white";
            string footprint = def.ResolveFootprint(p) ?? string.Empty;
            bool smd = footprint.IndexOf("0805", StringComparison.OrdinalIgnoreCase) >= 0 || footprint.IndexOf("0603", StringComparison.OrdinalIgnoreCase) >= 0;
            var list = new List<Emitter>();
            if (!IsLight(def)) return list;
            foreach (var d in devices)
            {
                if (d is not Led && d is not Lamp) continue;
                if (def.Id == "led-rgb")
                {
                    char ch = d.Id.Length > 0 ? char.ToUpperInvariant(d.Id[d.Id.Length - 1]) : 'R';
                    var rgb = ch == 'G' ? (0.25, 1.0, 0.4) : ch == 'B' ? (0.3, 0.5, 1.0) : (1.0, 0.22, 0.15);
                    // Share of the white flux per die (green dominates luminous flux).
                    list.Add(new Emitter(d, rgb, Num("lumens", 4) * (ch == 'G' ? 0.55 : ch == 'B' ? 0.15 : 0.3), Diffused));
                }
                else if (d is Lamp lamp)
                {
                    list.Add(new Emitter(d, (1.0, 0.78, 0.52), 12.0 * lamp.RatedPower, -1));   // small incandescent bulbs ≈ 10–14 lm/W
                }
                else if (def.Id == "led-power" || def.Id == "led-strip")
                {
                    list.Add(new Emitter(d, ColourOf(colour), Num("lumens", 20), 1));
                }
                else
                {
                    list.Add(new Emitter(d, ColourOf(colour), IndicatorLumens(colour, footprint), smd ? 1 : Diffused));
                }
            }

            return list;
        }

        /// <summary>A diffused 5 mm lens: half the peak intensity 30° off its axis (60° viewing angle).</summary>
        public static readonly double Diffused = ExponentFor(30);

        /// <summary>The cosᵐ beam whose intensity halves at <paramref name="halfAngleDeg"/> off the axis.</summary>
        public static double ExponentFor(double halfAngleDeg) => Math.Log(0.5) / Math.Log(Math.Cos(halfAngleDeg * Math.PI / 180));

        /// <summary>
        /// A colour's name as the lookups compare it: lower case with Turkish's dotted and dotless i both as "i"
        /// (ToLowerInvariant leaves "İ" as it is and turns "I" into "i", so "YEŞİL" and "SARI" matched nothing).
        /// </summary>
        private static string Key(string? colour) => (colour ?? "red").Trim().Replace('İ', 'i').ToLowerInvariant().Replace('ı', 'i');

        public static (double R, double G, double B) ColourOf(string colour) => Key(colour) switch
        {
            "green" or "yeşil" => (0.27, 1.0, 0.43),
            "blue" or "mavi" => (0.31, 0.5, 1.0),
            "yellow" or "sari" => (1.0, 0.88, 0.24),
            "orange" or "turuncu" => (1.0, 0.58, 0.16),
            "white" or "beyaz" => (1.0, 1.0, 0.98),
            "warm" => (1.0, 0.84, 0.63),
            "uv" => (0.6, 0.3, 1.0),
            "ir" => (0.3, 0.05, 0.08),
            _ => (1.0, 0.2, 0.15)
        };

        /// <summary>Typical luminous flux of an indicator LED at its rated 20 mA (lm).</summary>
        public static double IndicatorLumens(string colour, string footprint)
        {
            double lm = Key(colour) switch
            {
                "green" or "yeşil" => 3.0,
                "blue" or "mavi" => 1.2,
                "white" or "beyaz" => 5.0,
                "uv" => 0.15,
                "ir" => 0.0,
                _ => 1.5
            };
            string f = (footprint ?? string.Empty).ToUpperInvariant();
            if (f.Contains("3MM")) lm *= 0.5;
            else if (f.Contains("0805") || f.Contains("0603")) lm *= 0.3;
            return lm;
        }
    }
}
