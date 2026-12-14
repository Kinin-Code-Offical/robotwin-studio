using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [bas-isik] What a surface finish looks like, in numbers: its roughness and metalness, the real size of its pattern and the
    /// pattern itself (wood's growth rings, a print's layers, brushed scratches, carbon twill, rust), computed at a point and not
    /// drawn into a picture, so the app's viewport and the headless camera show the same surface from one table.
    /// </summary>
    public static class SurfacePattern
    {
        /// <summary>Real size of one pattern tile (m) for a finish.</summary>
        public static double TileSize(string id) => id switch
        {
            "ahsap" => 0.06,
            "kontrplak-kenar" => 0.06,
            "karbon" => 0.012,
            "fircalanmis" => 0.02,
            "kraft" => 0.03,
            "baski" => 0.002,
            "baski-ust" => 0.0016,
            "oksitli" => 0.04,
            _ => 0.05
        };

        /// <summary>
        /// [pbr] A finish as measured: its roughness (GGX, α = r²), its metalness, how deep its relief reads and how much
        /// its roughness follows the relief (a print's layer grooves are rougher than their crests, a rusty pit rougher still).
        /// A roughness of 0 and a negative metalness: the finish says nothing of its own.
        /// </summary>
        public static (double Roughness, double Metallic, double Relief, double Spread) Physical(string id) => id switch
        {
            "mat-boya" => (0.85, 0, 0, 0),
            "parlak-boya" => (0.22, 0, 0, 0),
            "parlatilmis" => (0.1, 1, 0, 0),
            "fircalanmis" => (0.38, 1, 0.35, 0.25),
            "eloksal" => (0.45, 0.8, 0, 0),
            "oksitli" => (0.9, 0, 0.8, 0.1),
            "ahsap" => (0.68, 0, 0.35, 0.2),
            "kontrplak-kenar" => (0.75, 0, 0.6, 0.15),
            "karbon" => (0.28, 0, 0.25, 0.2),
            "kraft" => (0.95, 0, 0.5, 0.05),
            "kaucuk" => (0.82, 0, 0, 0),
            "baski" or "baski-ust" => (0.5, 0, 1.0, 0.3),
            _ => (0, -1, 0, 0)
        };

        /// <summary>A material's own colour (sRGB, 0–1), where a part has none of its own: as the world and the Part page draw it.</summary>
        public static (double R, double G, double B) MaterialColour(string? material)
        {
            string canonical = Mechanics.Materials.Canonical(material);
            uint rgb = (material ?? string.Empty).ToUpperInvariant() switch
            {
                "BALSA" => 0xE6CFA0,
                "MDF" => 0xB89468,
                "KARTON" => 0xB08A5A,
                _ => canonical switch
                {
                    "wood" or "plywood" => 0xC8A06E,
                    "mdf" => 0xB89468,
                    "paper" => 0xEDE8DC,
                    "rubber" => 0x242427,
                    "carbon" => 0x2B2C30,
                    "steel" => 0xA6ABB3,
                    "aluminium" => 0xC8CCD2,
                    "brass" => 0xC9A548,
                    "copper" => 0xC97A45,
                    "lead" => 0x7A7F88,
                    "zinc" => 0xA8ADB4,
                    "glass" or "acrylic" or "pet" => 0xCFE8EE,
                    "ice" => 0xD8EEF6,
                    "fr4" => 0x1E5631,
                    "petg" => 0x2E7DB8,
                    "abs" => 0x3A3A40,
                    "pla" => 0xE87A2C,
                    "nylon" => 0xE8E4D8,
                    "pom" or "pp" => 0xEDEDE6,
                    "concrete" => 0x9A9890,
                    "asphalt" => 0x3C3D40,
                    "tile" => 0xC9C4B8,
                    _ => 0xB9BFC9
                }
            };
            return ((rgb >> 16 & 255) / 255.0, (rgb >> 8 & 255) / 255.0, (rgb & 255) / 255.0);
        }

        /// <summary>The size of a pattern's finest lines (m): seen from where a pixel is wider, they are one tone.</summary>
        public static double Finest(string id) => id switch
        {
            "ahsap" => 0.0025,
            "kontrplak-kenar" => 0.0014,
            "karbon" => 0.0015,
            "fircalanmis" => 0.00012,
            "kraft" => 0.0004,
            "baski" => 0.0002,
            "baski-ust" => 0.0004,
            "oksitli" => 0.0012,
            _ => 1
        };

        /// <summary>The surface a material shows when the part has no finish of its own ("" for a plain one).</summary>
        public static string ByMaterial(string? material) => Mechanics.Materials.Canonical(material) switch
        {
            "wood" => "ahsap",
            "paper" => "kraft",
            "pla" or "petg" or "abs" or "nylon" => "baski",
            "carbon" => "karbon",
            "aluminium" or "steel" => "fircalanmis",
            "rubber" => "kaucuk",
            _ => string.Empty
        };

        /// <summary>
        /// The finishes an object's faces show, the ones its own Z faces (top and bottom) and its sides: its own finish, or its
        /// material's; plywood shows its grain on top and its veneers on the edges, a print its layers on the sides and its 45° skin.
        /// </summary>
        public static (string Top, string Side) Faces(WorldObject o)
        {
            string id = SurfaceFinish.For(o.Parameters.TryGetValue("surface", out var s) ? s : null)?.Id ?? string.Empty;
            if (id.Length == 0) id = ByMaterial(o.Material);
            string name = o.Name + " " + o.PresetId + " " + o.Material;
            bool plywood = id == "ahsap" && (name.IndexOf("kontrplak", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("plywood", StringComparison.OrdinalIgnoreCase) >= 0);
            return (id == "baski" ? "baski-ust" : id, plywood ? "kontrplak-kenar" : id);
        }

        /// <summary>Whether a finish has a pattern (the others are one colour).</summary>
        public static bool Has(string id) => id is "ahsap" or "kontrplak-kenar" or "karbon" or "fircalanmis" or "kraft" or "baski" or "baski-ust" or "oksitli";

        /// <summary>The colour a finish gives a part's own: an anodised film darker, a polish paler, rubber near black.</summary>
        public static (double R, double G, double B) Tone(string id, (double R, double G, double B) c) => id switch
        {
            "eloksal" => Scale(c, 0.55),
            "parlatilmis" => Mix(c, (1, 1, 1), 0.25),
            "kaucuk" => Mix(c, (0x22 / 255.0, 0x22 / 255.0, 0x24 / 255.0), 0.7),
            _ => c
        };

        private static (double R, double G, double B) Scale((double R, double G, double B) c, double k) => (Clamp(c.R * k), Clamp(c.G * k), Clamp(c.B * k));

        private static (double R, double G, double B) Mix((double R, double G, double B) a, (double R, double G, double B) b, double t) =>
            (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

        private static double Clamp(double v) => Math.Max(0, Math.Min(1, v));

        // ------------------------------------------------------------------ tileable noise

        public static double Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 982451653);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215.0;
            }
        }

        /// <summary>Value noise on a lattice of <paramref name="px"/> × <paramref name="py"/> cells that wraps (tiles).</summary>
        public static double Noise(double x, double y, int px, int py, int seed)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            int Wx(int v) => ((v % px) + px) % px;
            int Wy(int v) => ((v % py) + py) % py;
            double a = Hash(Wx(x0), Wy(y0), seed), b = Hash(Wx(x0 + 1), Wy(y0), seed);
            double c = Hash(Wx(x0), Wy(y0 + 1), seed), d = Hash(Wx(x0 + 1), Wy(y0 + 1), seed);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        /// <summary>Fractal noise (0–1) over the tile, <paramref name="cx"/> × <paramref name="cy"/> cells at the coarsest octave.</summary>
        public static double Fbm(double u, double v, int cx, int cy, int seed, int octaves = 4)
        {
            double sum = 0, amp = 0.5, norm = 0;
            for (int o = 0; o < octaves; o++)
            {
                int f = 1 << o;
                sum += amp * Noise(u * cx * f, v * cy * f, cx * f, cy * f, seed + o * 17);
                norm += amp;
                amp *= 0.5;
            }

            return sum / norm;
        }

        /// <summary>The part's colour <paramref name="c"/> (sRGB, 0–1) as the finish's pattern shows it at a point of its tile (0–1, it repeats); marks finer than <paramref name="pixel"/> (m) left out.</summary>
        public static (double R, double G, double B) Colour(string id, double u, double v, (double R, double G, double B) c, double pixel = 0)
        {
            u -= Math.Floor(u);
            v -= Math.Floor(v);
            switch (id)
            {
                case "ahsap":
                {
                    // Growth rings across v, gently bent by slow noise along the board (a sliced face: long, nearly parallel
                    // lines); each ring ends in a thin band of darker late wood. Fibres run along u.
                    double d = v * 6 + 0.55 * (Fbm(u, v, 1, 2, 11) - 0.5) + 0.12 * (Fbm(u, v, 2, 8, 13) - 0.5);
                    double late = Math.Pow(d - Math.Floor(d), 7);
                    double k = 1.03 - 0.17 * late + (pixel < 4e-4 ? 0.06 * (Noise(u * 3, v * 200, 3, 200, 7) - 0.5) : 0) + 0.06 * (Fbm(u, v, 2, 3, 21) - 0.5);
                    if (pixel < 1.5e-4 && Hash((int)(u * 512) / 3, (int)(v * 512), 5) > 0.9985) k *= 0.7;   // pores, drawn out along the grain
                    return Scale(c, k);
                }
                case "kontrplak-kenar":
                {
                    // Veneers of 1.4 mm stacked along v (a 6 cm tile holds 43), alternate tones, a thin glue line.
                    double t = v * (0.06 / 0.0014);
                    int ply = (int)Math.Floor(t);
                    if (t - ply < 0.06) return Scale(c, 0.62);
                    return Scale(c, (ply % 2 == 0 ? 1.0 : 0.9) + 0.06 * (Hash(ply, 3, 9) - 0.5) + 0.05 * (Noise(u * 4, v * 300, 4, 300, 3) - 0.5));
                }
                case "baski":
                {
                    // Ten 0.2 mm layers across v: each a rounded bead, brighter on its crown, seams darker.
                    double t = v * 10 - Math.Floor(v * 10);
                    return Scale(c, 0.90 + 0.12 * Math.Pow(Math.Sin(Math.PI * t), 0.6) + 0.03 * (Noise(u * 8, v * 10, 8, 10, 4) - 0.5));
                }
                case "baski-ust":
                {
                    // The top skin: 0.4 mm extrusion lines at 45° (four across a 1.6 mm tile).
                    double t = (u + v) * 4;
                    return Scale(c, 0.92 + 0.09 * Math.Pow(Math.Sin(Math.PI * (t - Math.Floor(t))), 0.6));
                }
                case "fircalanmis":
                    // Fine scratches along u: each row its own brightness, drifting slowly along it.
                    return Scale(c, 0.86 + 0.16 * Noise(u * 2, v * 256, 2, 256, 8) + 0.08 * Noise(u * 6, v * 512, 6, 512, 9));
                case "karbon":
                {
                    // 2×2 twill of 8 tows a side: fibres along each tow, resin in the gaps, sheen across the tow.
                    int tx = (int)(u * 8), ty = (int)(v * 8);
                    bool warp = ((tx + ty) / 2) % 2 == 0;
                    double across = warp ? v * 8 - ty : u * 8 - tx;
                    if (Math.Min(across, 1 - across) < 0.06) return Scale(c, 0.45);
                    double fibres = (warp ? Noise(u * 40, v * 400, 40, 400, 6) : Noise(u * 400, v * 40, 400, 40, 6)) - 0.5;
                    return Scale(c, (warp ? 1.1 : 0.85) * (0.8 + 0.35 * Math.Sin(Math.PI * across)) + 0.08 * fibres);
                }
                case "kraft":
                    return Scale(c, 1.0 + 0.12 * (Noise(u * 40, v * 160, 40, 160, 12) - 0.5) + 0.12 * (Fbm(u, v, 6, 6, 14) - 0.5));
                case "oksitli":
                {
                    double r = Math.Max(0, Math.Min(1, (Fbm(u, v, 4, 4, 15, 5) - 0.42) * 4));
                    return Scale(Mix(c, (0x8B / 255.0, 0x4A / 255.0, 0x22 / 255.0), r * 0.85), 0.9 + 0.2 * Noise(u * 64, v * 64, 64, 64, 16));
                }
                default:
                    return Tone(id, c);
            }
        }

        private static readonly Dictionary<string, (double Low, double Span)> Heights = new Dictionary<string, (double, double)>(StringComparer.Ordinal);

        /// <summary>The finish's relief at a point, 0 (its deepest) to 1: the pattern's lightness is its height (a print's dark lines are grooves).</summary>
        public static double Height(string id, double u, double v)
        {
            if (!Has(id)) return 1;
            static double Light((double R, double G, double B) c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
            (double Low, double Span) range;
            lock (Heights)
            {
                if (!Heights.TryGetValue(id, out range))
                {
                    double lo = 1, hi = 0;
                    for (int i = 0; i < 64; i++)
                    for (int j = 0; j < 64; j++)
                    {
                        double h = Light(Colour(id, (i + 0.5) / 64, (j + 0.5) / 64, (1, 1, 1)));
                        lo = Math.Min(lo, h);
                        hi = Math.Max(hi, h);
                    }

                    Heights[id] = range = (lo, Math.Max(1e-6, hi - lo));
                }
            }

            return Clamp((Light(Colour(id, u, v, (1, 1, 1))) - range.Low) / range.Span);
        }
    }
}
