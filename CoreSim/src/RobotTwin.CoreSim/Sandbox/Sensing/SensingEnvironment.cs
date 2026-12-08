using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>Surface finish of a floor tape (what an IR reflectance sensor actually sees).</summary>
    public enum TapeFinish
    {
        /// <summary>Matte black (cloth / matte vinyl): ≈6 % IR diffuse reflectance, almost no gloss.</summary>
        Matte,

        /// <summary>Worn, faded, dusty black tape: ≈15–40 % reflectance in patches, white floor showing through scuffs.</summary>
        Faded,

        /// <summary>Glossy black vinyl / lacquered tape: dark when seen diffusely, but a mirror for the emitter and for lamps at the right angle.</summary>
        Glossy,

        /// <summary>White tape on a dark floor (inverted track).</summary>
        White,

        /// <summary>Metallic (aluminium / silver) tape: strong specular reflection.</summary>
        Metallic,

        /// <summary>Uses <see cref="FloorTape.Reflectance"/> and <see cref="FloorTape.Gloss"/> as given.</summary>
        Custom
    }

    /// <summary>
    /// A piece of tape on the floor: a polyline of a given width. A track is made of several
    /// tapes so that different sections can have different finishes (matte, faded, glossy).
    /// </summary>
    public sealed class FloorTape
    {
        public string Name { get; set; } = "Bant";

        /// <summary>Centre line as [x, y] pairs in metres.</summary>
        public List<double[]> Points { get; set; } = new List<double[]>();

        public double Width { get; set; } = 0.019;

        public TapeFinish Finish { get; set; } = TapeFinish.Matte;

        /// <summary>Diffuse IR (≈950 nm) reflectance for <see cref="TapeFinish.Custom"/> (0–1).</summary>
        public double Reflectance { get; set; } = 0.06;

        /// <summary>Specular (mirror-like) reflectance at normal incidence for <see cref="TapeFinish.Custom"/> (0–1).</summary>
        public double Gloss { get; set; } = 0.01;

        /// <summary>Wear of a faded tape, 0 (new) … 1 (almost gone).</summary>
        public double Wear { get; set; } = 0.5;

        public int Seed { get; set; } = 1;

        /// <summary>
        /// [fir-serit] A tape laid along a hand-drawn stroke (the track brush): the shaky points thinned to the line they
        /// follow (none more than <paramref name="tolerance"/> off it, Douglas–Peucker), then rounded twice by corner
        /// cutting (Chaikin), so a drawn curve is a smooth curve and a drawn straight a straight; the ends stay where drawn.
        /// </summary>
        public static FloorTape FromStroke(IReadOnlyList<double[]> stroke, string name, double width = 0.019, double tolerance = 0.004)
        {
            var pts = stroke.Where(q => q.Length >= 2 && !double.IsNaN(q[0]) && !double.IsNaN(q[1])).Select(q => new[] { q[0], q[1] }).ToList();
            var tape = new FloorTape { Name = name, Width = width };
            if (pts.Count < 2) return tape;
            var kept = Simplify(pts, tolerance);
            for (int pass = 0; pass < 2 && kept.Count > 2; pass++)
            {
                var round = new List<double[]> { kept[0] };
                for (int i = 0; i + 1 < kept.Count; i++)
                {
                    double[] a0 = kept[i], b0 = kept[i + 1];
                    if (i > 0) round.Add(new[] { 0.75 * a0[0] + 0.25 * b0[0], 0.75 * a0[1] + 0.25 * b0[1] });
                    if (i + 2 < kept.Count) round.Add(new[] { 0.25 * a0[0] + 0.75 * b0[0], 0.25 * a0[1] + 0.75 * b0[1] });
                }

                round.Add(kept[kept.Count - 1]);
                kept = round;
            }

            tape.Points = kept;
            return tape;
        }

        private static List<double[]> Simplify(List<double[]> pts, double tolerance)
        {
            var keep = new bool[pts.Count];
            keep[0] = keep[pts.Count - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, pts.Count - 1));
            while (stack.Count > 0)
            {
                var (i, j) = stack.Pop();
                double ax = pts[i][0], ay = pts[i][1], bx = pts[j][0], by = pts[j][1];
                double dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
                int far = -1;
                double worst = tolerance;
                for (int k = i + 1; k < j; k++)
                {
                    double px = pts[k][0] - ax, py = pts[k][1] - ay;
                    double u = len2 > 0 ? Math.Max(0, Math.Min(1, (px * dx + py * dy) / len2)) : 0;
                    double ex = px - u * dx, ey = py - u * dy, d = Math.Sqrt(ex * ex + ey * ey);
                    if (d > worst)
                    {
                        worst = d;
                        far = k;
                    }
                }

                if (far < 0) continue;
                keep[far] = true;
                stack.Push((i, far));
                stack.Push((far, j));
            }

            return pts.Where((_, k) => keep[k]).ToList();
        }

        /// <summary>Optical properties of the finish: base diffuse reflectance, specular reflectance, patch amplitude.</summary>
        public (double Diffuse, double Specular, double Patch) Optics() => Finish switch
        {
            TapeFinish.Matte => (0.06, 0.008, 0.01),
            TapeFinish.Faded => (0.12 + 0.26 * Math.Max(0, Math.Min(1, Wear)), 0.02, 0.08 + 0.20 * Math.Max(0, Math.Min(1, Wear))),
            TapeFinish.Glossy => (0.07, 0.10, 0.01),
            TapeFinish.White => (0.88, 0.04, 0.02),
            TapeFinish.Metallic => (0.25, 0.60, 0.02),
            _ => (Clamp01(Reflectance), Clamp01(Gloss), 0.02)
        };

        /// <summary>Display colour of the finish (flat, for the 3D floor).</summary>
        public string DisplayColor() => Finish switch
        {
            TapeFinish.Faded => "#4A4A4E",
            TapeFinish.Glossy => "#0B0B0D",
            TapeFinish.White => "#EDEDED",
            TapeFinish.Metallic => "#B8BCC4",
            TapeFinish.Custom => Reflectance > 0.5 ? "#D8D8D8" : "#2A2A2E",
            _ => "#151517"
        };

        public static string FinishName(TapeFinish f) => f switch
        {
            TapeFinish.Matte => "Mat siyah",
            TapeFinish.Faded => "Solmuş / aşınmış",
            TapeFinish.Glossy => "Parlak siyah",
            TapeFinish.White => "Beyaz",
            TapeFinish.Metallic => "Metalik",
            _ => "Özel"
        };

        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }

    /// <summary>
    /// Light, floor optics and geography of a world for its sensors: ambient light level
    /// (cameras), infrared from the sun / incandescent lamps (reflectance sensors), the
    /// floor's own IR reflectance and gloss, taped tracks, and the geodetic origin and
    /// magnetic field used by GPS and compass modules.
    /// </summary>
    public sealed class SensingEnvironment
    {
        /// <summary>Visible illuminance on the floor (lux): 50 dim room, 300–500 office, 10 000+ daylight, 100 000 direct sun.</summary>
        public double AmbientLux { get; set; } = 400;

        /// <summary>
        /// Near-IR (≈950 nm) background relative to direct sunlight (0 = LED/fluorescent lighting only,
        /// 0.05 incandescent desk lamp, 0.2–0.4 beside a sunny window, 1 = direct sun).
        /// </summary>
        public double AmbientIr { get; set; } = 0.0;

        /// <summary>
        /// Direction the sun (the strongest light) comes from (degrees): elevation above the floor and azimuth from +X. The view
        /// lights the world from there too ([isik]: before, it drew a fixed light from 53° · 307° whatever was set).
        /// </summary>
        public double LightElevationDeg { get; set; } = DefaultElevationDeg;

        public double LightAzimuthDeg { get; set; } = DefaultAzimuthDeg;

        /// <summary>[isik] Where the sun stands unless set: high on the right in front of the default camera.</summary>
        public const double DefaultElevationDeg = 53, DefaultAzimuthDeg = 307;

        /// <summary>
        /// [isik] The sun's direct illuminance on a face turned to it (lx): 100 000 a clear noon, 20 000 hazy, 0 indoors (the
        /// default: the room light alone). Light sensors receive it by its cosine where nothing shades them, and off what it lights.
        /// </summary>
        public double SunLux { get; set; }

        /// <summary>[isik] The unit vector towards the sun.</summary>
        public Mechanics.Vec3 ToSun()
        {
            double el = LightElevationDeg * Math.PI / 180, az = LightAzimuthDeg * Math.PI / 180;
            return new Mechanics.Vec3(Math.Cos(el) * Math.Cos(az), Math.Cos(el) * Math.Sin(az), Math.Sin(el));
        }

        /// <summary>Floor IR diffuse reflectance (white laminate ≈ 0.85, light wood 0.6, grey concrete 0.35).</summary>
        public double FloorReflectance { get; set; } = 0.85;

        /// <summary>Floor specular reflectance (matte paper 0.01, laminate 0.04, polished tile 0.08).</summary>
        public double FloorGloss { get; set; } = 0.03;

        public List<FloorTape> Tapes { get; set; } = new List<FloorTape>();

        /// <summary>Geodetic position of the world origin (WGS-84 degrees, metres above sea level); +X = east, +Y = north.</summary>
        public double OriginLatitude { get; set; } = 41.0151;

        public double OriginLongitude { get; set; } = 28.9795;
        public double OriginAltitude { get; set; } = 40;

        /// <summary>"open" open sky (≈8–12 satellites), "urban" streets (5–8, multipath), "indoor" (weak, often no fix).</summary>
        public string Sky { get; set; } = "open";

        /// <summary>Earth field: total intensity (µT), inclination (dip, degrees down) and declination (degrees east of true north).</summary>
        public double MagneticFieldMicroTesla { get; set; } = 47.5;

        public double MagneticInclinationDeg { get; set; } = 56.5;
        public double MagneticDeclinationDeg { get; set; } = 6.0;

        /// <summary>Earth magnetic field in world coordinates (µT; +X east, +Y north, +Z up).</summary>
        public (double X, double Y, double Z) MagneticField()
        {
            double inc = MagneticInclinationDeg * Math.PI / 180, dec = MagneticDeclinationDeg * Math.PI / 180;
            double h = MagneticFieldMicroTesla * Math.Cos(inc);
            return (h * Math.Sin(dec), h * Math.Cos(dec), -MagneticFieldMicroTesla * Math.Sin(inc));
        }

        public SensingEnvironment Clone()
        {
            var c = (SensingEnvironment)MemberwiseClone();
            c.Tapes = Tapes.Select(t => new FloorTape
            {
                Name = t.Name, Points = t.Points.Select(p => (double[])p.Clone()).ToList(), Width = t.Width, Finish = t.Finish,
                Reflectance = t.Reflectance, Gloss = t.Gloss, Wear = t.Wear, Seed = t.Seed
            }).ToList();
            return c;
        }
    }
}
