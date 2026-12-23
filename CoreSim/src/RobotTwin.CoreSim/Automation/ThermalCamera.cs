using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [termal-kamera] A thermal camera: the ray camera finds what each pixel sees, and the pixel reads that object's
    /// temperature there (its own field's, where the heat runs through it) as a radiometer does: εT⁴ + (1 − ε)T_reflected⁴ (the material's emissivity, the room reflected), the
    /// ground at the ambient temperature and the sky colder. NETD noise per pixel (50 mK unless given). The reading has the
    /// temperatures as float32 °C (row-major) and a palette picture (iron, rainbow or gray) between the scale's ends.
    /// </summary>
    public sealed class ThermalCamera : MountedSensor
    {
        private const double Sigma = 5.670374419e-8;

        public ThermalCamera(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        private int Width => (int)Spec.Num("width", 160);
        private int Height => (int)Spec.Num("height", 120);

        public override JsonObject Describe()
        {
            var d = base.Describe();
            d["width"] = Width;
            d["height"] = Height;
            d["fov_deg"] = J.N(Spec.Num("fov_deg", 45));
            d["netd_k"] = J.N(Spec.Num("netd_k", 0.05));
            d["palette"] = J.Str(Spec.Params, "palette") ?? "iron";
            d["encoding"] = "32FC1";
            return d;
        }

        public override JsonObject Read()
        {
            if (!TryPose(out var p, out var q, out _)) return new JsonObject { ["valid"] = false };
            int w = Width, h = Height;
            string? ignore = J.Bool(Spec.Params, "ignore_own", true) ? Spec.Object : null;
            var frame = RayCamera.Render(Runner, p, q, w, h, Spec.Num("fov_deg", 45), Spec.Num("range_max", 50), CameraOutput.Instance, ignore, Name);
            var ids = Convert.FromBase64String((string)frame["data"]!);
            // the ground and the sky are both "no object" in the instance picture: the depth picture tells them apart
            var depthFrame = RayCamera.Render(Runner, p, q, w, h, Spec.Num("fov_deg", 45), Spec.Num("range_max", 50), CameraOutput.Depth, ignore, Name);
            var depthBytes = Convert.FromBase64String((string)depthFrame["data"]!);
            var depth = new float[w * h];
            Buffer.BlockCopy(depthBytes, 0, depth, 0, Math.Min(depthBytes.Length, depth.Length * 4));
            var byId = new Dictionary<int, string>();
            foreach (var n in frame["instances"] as JsonArray ?? new JsonArray()) byId[(int)n!["id"]!] = (string)n["object"]!;
            var physics = (Runner as WorldRunner)?.Physics;
            double ambient = (Runner as WorldRunner)?.World.Environment.AmbientC ?? 20;
            double sky = Spec.Num("sky_c", ambient - 20);
            double netd = Spec.Num("netd_k", 0.05);
            var apparent = new Dictionary<int, (double Mean, string? Object, double Emissivity, bool There)>();
            double fx = (double)depthFrame["fx"]!, fy = (double)depthFrame["fy"]!, cx = (double)depthFrame["cx"]!, cy = (double)depthFrame["cy"]!;
            Vec3 Seen(int i) => p + q.Rotate(new Vec3(1, -(i % w - cx) / fx, -(i / w - cy) / fy) * depth[i]);
            double Apparent(double tc, double eps)
            {
                double t = tc + 273.15, tr = ambient + 273.15;
                return Math.Pow(eps * t * t * t * t + (1 - eps) * tr * tr * tr * tr, 0.25) - 273.15;
            }

            var temps = new float[w * h];
            var seen = new JsonObject();
            for (int i = 0; i < w * h; i++)
            {
                int id = ids[2 * i] | ids[2 * i + 1] << 8;
                if (id == 0)
                {
                    bool ground = float.IsFinite(depth[i]) && depth[i] > 0;
                    temps[i] = (float)((ground ? Apparent(ambient, 0.95) : sky) + Noise.Gaussian(netd));
                    continue;
                }

                if (!apparent.TryGetValue(id, out var what))
                {
                    if (!byId.TryGetValue(id, out var obj)) what = (ambient, null, 1, false);
                    else
                    {
                        double surface = physics?.ThermalDetail(obj)?.SurfaceMean ?? physics?.TemperatureOf(obj) ?? ambient;
                        double eps = Math.Max(0.01, Math.Min(1, physics?.MaterialOf(obj)?.Emissivity ?? 0.95));
                        // [termal-alan] the heat through a part, not one temperature for all of it; a clear one is opaque to heat
                        // and the depth picture looks through it
                        bool there = physics?.ThermalDetail(obj) is { Lumped: false } && !physics.BodiesOf(obj).Any(b => Optics.Of(b) > 0);
                        what = (Apparent(surface, eps), obj, eps, there);
                        seen[obj] = J.N(what.Mean);
                    }

                    apparent[id] = what;
                }

                double tc = what.There && float.IsFinite(depth[i]) ? Apparent(physics!.TemperatureAt(what.Object!, Seen(i)), what.Emissivity) : what.Mean;
                temps[i] = (float)(tc + Noise.Gaussian(netd));
            }

            double lo = Spec.Num("scale_min", double.NaN), hi = Spec.Num("scale_max", double.NaN);
            if (double.IsNaN(lo)) lo = temps.Min();
            if (double.IsNaN(hi)) hi = temps.Max();
            if (hi - lo < 0.5) hi = lo + 0.5;
            string palette = (J.Str(Spec.Params, "palette") ?? "iron").ToLowerInvariant();
            var rgb = new byte[w * h * 3];
            for (int i = 0; i < w * h; i++)
            {
                var (r, g, b) = Colour(palette, (temps[i] - lo) / (hi - lo));
                rgb[3 * i] = r;
                rgb[3 * i + 1] = g;
                rgb[3 * i + 2] = b;
            }

            var bytes = new byte[temps.Length * 4];
            Buffer.BlockCopy(temps, 0, bytes, 0, bytes.Length);
            return new JsonObject
            {
                ["valid"] = true,
                ["frame"] = Name,
                ["width"] = w,
                ["height"] = h,
                ["encoding"] = "32FC1",
                ["unit"] = "°C",
                ["data"] = Convert.ToBase64String(bytes),
                ["min_c"] = J.N(temps.Min()),
                ["max_c"] = J.N(temps.Max()),
                ["scale"] = new JsonObject { ["min_c"] = J.N(lo), ["max_c"] = J.N(hi), ["palette"] = palette },
                ["objects"] = seen,
                ["png"] = Convert.ToBase64String(Formats.PngImage.Encode(rgb, w, h))
            };
        }

        /// <summary>A palette's colour for 0…1: iron (black, purple, red, orange, yellow, white), rainbow, gray.</summary>
        public static (byte R, byte G, byte B) Colour(string palette, double x)
        {
            x = Math.Max(0, Math.Min(1, double.IsNaN(x) ? 0 : x));
            (double, double, double)[] stops = palette switch
            {
                "gray" or "grey" => new[] { (0.0, 0.0, 0.0), (1.0, 1.0, 1.0) },
                "rainbow" => new[] { (0.0, 0.0, 0.5), (0.0, 0.0, 1.0), (0.0, 1.0, 1.0), (0.0, 1.0, 0.0), (1.0, 1.0, 0.0), (1.0, 0.0, 0.0) },
                _ => new[] { (0.0, 0.0, 0.0), (0.33, 0.0, 0.5), (0.8, 0.0, 0.4), (1.0, 0.45, 0.0), (1.0, 0.85, 0.1), (1.0, 1.0, 1.0) }
            };
            double f = x * (stops.Length - 1);
            int k = Math.Min(stops.Length - 2, (int)Math.Floor(f));
            double u = f - k;
            var (r0, g0, b0) = stops[k];
            var (r1, g1, b1) = stops[k + 1];
            byte B(double a, double c) => (byte)Math.Round(255 * (a + (c - a) * u));
            return (B(r0, r1), B(g0, g1), B(b0, b1));
        }
    }
}
