using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d11-12] An object detector as a sensor: what the camera sees, by object, as boxes in the picture with a class and a
    /// confidence, made as a trained detector makes them — a small or half-hidden object missed more often (miss probability
    /// grows as its visible area falls below min_px), each box's edges off by a few pixels, now and then the wrong class
    /// among those in view. The ground truth stays apart (sensor.read truth).
    /// </summary>
    public sealed class ObjectDetector : MountedSensor
    {
        public ObjectDetector(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        private int Width => (int)Spec.Num("width", 320);
        private int Height => (int)Spec.Num("height", 240);

        public override JsonObject Describe()
        {
            var d = base.Describe();
            d["width"] = Width;
            d["height"] = Height;
            d["fov_deg"] = J.N(Spec.Num("fov_deg", 60));
            d["miss"] = J.N(Spec.Num("miss", 0.05));
            d["box_noise_px"] = J.N(Spec.Num("box_noise_px", 2));
            d["confusion"] = J.N(Spec.Num("confusion", 0.02));
            d["min_px"] = J.N(Spec.Num("min_px", 64));
            return d;
        }

        public override JsonObject Read()
        {
            if (!TryPose(out var p, out var q, out _)) return new JsonObject { ["valid"] = false };
            int w = Width, h = Height;
            string? ignore = J.Bool(Spec.Params, "ignore_own", true) ? Spec.Object : null;
            var frame = RayCamera.Render(Runner, p, q, w, h, Spec.Num("fov_deg", 60), Spec.Num("range_max", 50), CameraOutput.Instance, ignore, Name);
            var ids = Convert.FromBase64String((string)frame["data"]!);
            var names = new Dictionary<int, (string Object, string Name)>();
            foreach (var n in frame["instances"] as JsonArray ?? new JsonArray()) names[(int)n!["id"]!] = ((string)n["object"]!, (string?)n["name"] ?? "");
            var boxes = new Dictionary<int, (int X0, int Y0, int X1, int Y1, int Area)>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int id = ids[2 * (y * w + x)] | ids[2 * (y * w + x) + 1] << 8;
                    if (id == 0 || !names.ContainsKey(id)) continue;
                    boxes[id] = boxes.TryGetValue(id, out var b) ? (Math.Min(b.X0, x), Math.Min(b.Y0, y), Math.Max(b.X1, x), Math.Max(b.Y1, y), b.Area + 1) : (x, y, x, y, 1);
                }

            double miss = Spec.Num("miss", 0.05), sigma = Spec.Num("box_noise_px", 2), confusion = Spec.Num("confusion", 0.02), minPx = Spec.Num("min_px", 64);
            bool truth = Noise.Muted;
            var classes = boxes.Keys.Select(k => names[k].Name.Length > 0 ? names[k].Name : names[k].Object).Distinct().ToList();
            var detections = new JsonArray();
            foreach (var kv in boxes.OrderBy(x => x.Key))
            {
                var (x0, y0, x1, y1, area) = kv.Value;
                var (obj, name) = names[kv.Key];
                string cls = name.Length > 0 ? name : obj;
                // a small object is missed more: below min_px visible pixels the miss rate climbs towards one
                double pMiss = Math.Min(1, miss + (area < minPx ? (1 - miss) * (1 - area / minPx) : 0));
                double confidence = Math.Max(0.01, 1 - pMiss);
                if (!truth)
                {
                    if (Noise.Uniform() < pMiss) continue;
                    if (classes.Count > 1 && Noise.Uniform() < confusion) cls = classes[(classes.IndexOf(cls) + 1 + (int)(Noise.Uniform() * (classes.Count - 1))) % classes.Count];
                    x0 = (int)Math.Round(x0 + Noise.Gaussian(sigma));
                    y0 = (int)Math.Round(y0 + Noise.Gaussian(sigma));
                    x1 = (int)Math.Round(x1 + Noise.Gaussian(sigma));
                    y1 = (int)Math.Round(y1 + Noise.Gaussian(sigma));
                    confidence = Math.Max(0.01, Math.Min(0.999, confidence + Noise.Gaussian(0.05)));
                }

                x0 = Math.Max(0, Math.Min(w - 1, x0));
                x1 = Math.Max(x0, Math.Min(w - 1, x1));
                y0 = Math.Max(0, Math.Min(h - 1, y0));
                y1 = Math.Max(y0, Math.Min(h - 1, y1));
                detections.Add(new JsonObject
                {
                    ["object"] = obj, ["class"] = cls, ["box"] = new JsonArray(x0, y0, x1 - x0 + 1, y1 - y0 + 1), ["confidence"] = J.N(confidence), ["visible_px"] = area
                });
            }

            return new JsonObject { ["valid"] = true, ["frame"] = Name, ["width"] = w, ["height"] = h, ["detections"] = detections };
        }
    }
}
