using System;
using System.Globalization;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>What kind of light an emitter is: an LED or lamp of a circuit, or a scene light.</summary>
    public enum SceneKind
    {
        Part,
        Point,
        Spot,
        Directional,
        Area
    }

    /// <summary>
    /// [isik] Scene lights (docs/gelistirici/tasarim/dunya-duzenleme.md): a light component on any object, not a circuit part.
    /// Point, spot and area lights are set in lumens, a directional one in lux; the colour by its temperature (K); a spot's
    /// cone by its outer angle and the share of it at full intensity; a reach. The same light the view draws is the light
    /// the world's sensors receive (WorldSensing.Ambient.cs): its beam, its shadows and what it lights bouncing back.
    /// The light points along the object's −Z (a spot above the floor, as placed, shines down).
    /// </summary>
    public static partial class WorldLights
    {
        public const string LightKey = "light";               // point | spot | directional | area
        public const string LumenKey = "light.lm";            // point, spot, area (lm)
        public const string LuxKey = "light.lux";             // directional (lx)
        public const string KelvinKey = "light.k";            // colour temperature (K)
        public const string RangeKey = "light.range";         // m
        public const string AngleKey = "light.angle";         // a spot's outer cone, full angle (°)
        public const string InnerKey = "light.inner";         // the share of the cone at full intensity (%)

        /// <summary>A light the object carries, switched on.</summary>
        public static bool IsSceneLight(WorldObject o) => o.Parameters.ContainsKey(LightKey);

        public static SceneKind KindOf(WorldObject o) => KindOf(o.Parameters.TryGetValue(LightKey, out var k) ? k : null);

        public static SceneKind KindOf(string? kind) => (kind ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "spot" => SceneKind.Spot,
            "directional" or "sun" => SceneKind.Directional,
            "area" => SceneKind.Area,
            _ => SceneKind.Point
        };

        public static string IdOf(SceneKind kind) => kind switch
        {
            SceneKind.Spot => "spot",
            SceneKind.Directional => "directional",
            SceneKind.Area => "area",
            _ => "point"
        };

        /// <summary>A kind's light as a room has it: a 60 W bulb's 800 lm at 2700 K; a spot of 800 lm at 4000 K in 40°; a panel of 1500 lm at 5000 K; daylight of 20 000 lx at 5500 K.</summary>
        public static (double Flux, double Kelvin, double Range, double Angle, double Inner) Defaults(SceneKind kind) => kind switch
        {
            SceneKind.Spot => (800, 4000, 15, 40, 70),
            SceneKind.Area => (1500, 5000, 10, 0, 0),
            SceneKind.Directional => (20000, 5500, 0, 0, 0),
            _ => (800, 2700, 10, 0, 0)
        };

        public static double Number(WorldObject o, string key, double fallback) =>
            o.Parameters.TryGetValue(key, out var v) && SiValue.TryParse(v, out var x) && !double.IsNaN(x) && !double.IsInfinity(x) ? x : fallback;

        public static string Text(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>A light's settings, its kind's defaults where it has none.</summary>
        public static (SceneKind Kind, double Flux, double Kelvin, double Range, double Angle, double Inner) Read(WorldObject o)
        {
            var kind = KindOf(o);
            var d = Defaults(kind);
            double flux = Math.Max(0, Number(o, kind == SceneKind.Directional ? LuxKey : LumenKey, d.Flux));
            double kelvin = Math.Max(1000, Math.Min(40000, Number(o, KelvinKey, d.Kelvin)));
            double range = Math.Max(0, Number(o, RangeKey, d.Range));
            double angle = Math.Max(1, Math.Min(179, Number(o, AngleKey, d.Angle > 0 ? d.Angle : 40)));
            double inner = Math.Max(0, Math.Min(100, Number(o, InnerKey, d.Inner > 0 ? d.Inner : 70)));
            return (kind, flux, kelvin, range, angle, inner);
        }

        /// <summary>The emitter the sensors take a scene light as.</summary>
        public static Emitter SceneEmitter(WorldObject o)
        {
            var l = Read(o);
            double outer = Math.Cos(l.Angle / 2 * Math.PI / 180), inner = Math.Cos(l.Angle * l.Inner / 100 / 2 * Math.PI / 180);
            return new Emitter(l.Kind, Kelvin(l.Kelvin), l.Flux, inner, outer, l.Kind == SceneKind.Directional ? 0 : l.Range);
        }

        /// <summary>
        /// A black body's colour at <paramref name="kelvin"/> as linear RGB, its brightest channel 1 (the fit of the CIE colours
        /// of a Planckian radiator over 1000–40 000 K used for photo and film lighting: 2700 K a bulb's warm white, 6500 K daylight).
        /// </summary>
        public static (double R, double G, double B) Kelvin(double kelvin)
        {
            double t = Math.Max(1000, Math.Min(40000, kelvin)) / 100;
            double r, g, b;
            if (t <= 66)
            {
                r = 255;
                g = 99.4708025861 * Math.Log(t) - 161.1195681661;
                b = t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
            }
            else
            {
                r = 329.698727446 * Math.Pow(t - 60, -0.1332047592);
                g = 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
                b = 255;
            }

            double Lin(double c)
            {
                double s = Math.Max(0, Math.Min(255, c)) / 255;
                return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }

            double lr = Lin(r), lg = Lin(g), lb = Lin(b), top = Math.Max(lr, Math.Max(lg, lb));
            return top > 0 ? (lr / top, lg / top, lb / top) : (1, 1, 1);
        }
    }
}
