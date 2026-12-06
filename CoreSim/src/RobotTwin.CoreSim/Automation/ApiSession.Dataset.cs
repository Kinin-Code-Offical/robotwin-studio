using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sentetik-veri] Training data from the world as it stands: pictures from a camera moved a little each frame, the light
    /// from another side, the objects in other colours and sensor noise on the colour, each with its labels (boxes from the
    /// instance picture, depth, the instance mask). Only the pictures vary: the world is not changed. COCO (PNG and one JSON),
    /// YOLO (PNG and a text file a picture) or NumPy arrays (.npy).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddDatasetMethods()
        {
            Add("dataset.generate", "{path (a folder), frames=10, width=320, height=240, eye?[x,y,z], target?[x,y,z] | view?, randomize?: {camera_m=0.05, light=true, colours=true, noise=0.02}, outputs?: [rgb, depth, instance] (rgb and instance by default), format: coco|yolo|numpy = coco, seed=1, min_area_px=20} → {path, frames, images[], categories[], boxes, files[]} — labelled pictures of the world for training (the world is not changed)", DatasetGenerate);
        }

        private JsonNode DatasetGenerate(JsonObject? p)
        {
            var r = R;
            string folder = SafePath(J.ReqStr(p, "path"));
            int frames = (int)(J.Num(p, "frames", 1, 100_000) ?? 10);
            int w = (int)(J.Num(p, "width", 8, 4096) ?? 320), h = (int)(J.Num(p, "height", 8, 4096) ?? 240);
            string format = (J.Str(p, "format") ?? "coco").ToLowerInvariant();
            if (format != "coco" && format != "yolo" && format != "numpy") throw ApiException.BadParam("format", "one of coco | yolo | numpy");
            var outputs = J.StrList(p, "outputs");
            if (outputs.Count == 0) outputs = new List<string> { "rgb", "instance" };
            foreach (var o in outputs)
                if (o != "rgb" && o != "depth" && o != "instance") throw ApiException.BadParam("outputs", "rgb, depth, instance");
            var rnd = J.Get(p, "randomize") as JsonObject;
            double jitter = J.Num(rnd, "camera_m", 0, 100) ?? 0.05, noise = J.Num(rnd, "noise", 0, 1) ?? 0.02;
            bool light = J.Bool(rnd, "light", true), colours = J.Bool(rnd, "colours", true);
            int minArea = (int)(J.Num(p, "min_area_px", 0, 1e7) ?? 20);
            var random = new Random((int)(J.Num(p, "seed", int.MinValue, int.MaxValue) ?? 1));
            Directory.CreateDirectory(folder);
            if (format != "numpy") Directory.CreateDirectory(Path.Combine(folder, "images"));
            if (format == "yolo") Directory.CreateDirectory(Path.Combine(folder, "labels"));

            // the base view: as given, else the render's own framing of the whole world
            var baseView = new JsonObject { ["width"] = w, ["height"] = h, ["output"] = "instance" };
            foreach (var key in new[] { "eye", "target", "view", "object", "fov_deg" })
                if (J.Get(p, key) is { } v) baseView[key] = v.DeepClone();
            var first = (JsonObject)RenderFrame(baseView);
            var eye0 = J.Vec(first, "eye", 1e6) ?? new Vec3(1, 1, 1);
            var target0 = J.Vec(first, "target", 1e6) ?? Vec3.Zero;

            var categories = new List<string>();
            var images = new JsonArray();
            var annotations = new JsonArray();
            var files = new List<string>();
            var rgbAll = new List<byte[]>();
            var depthAll = new List<float[]>();
            var instAll = new List<ushort[]>();
            int boxId = 0;
            double Gauss()
            {
                double u1 = 1 - random.NextDouble(), u2 = random.NextDouble();
                return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            }

            for (int f = 0; f < frames; f++)
            {
                var eye = eye0 + new Vec3(Gauss(), Gauss(), Gauss()) * jitter;
                var view = new JsonObject { ["width"] = w, ["height"] = h, ["eye"] = J.V(eye), ["target"] = J.V(target0) };
                if (J.Get(p, "fov_deg") is { } fov) view["fov_deg"] = fov.DeepClone();
                JsonObject Req(string output)
                {
                    var q = (JsonObject)view.DeepClone();
                    q["output"] = output;
                    return q;
                }

                var inst = (JsonObject)RenderFrame(Req("instance"));
                var ib = Convert.FromBase64String((string)inst["data"]!);
                var ids = new ushort[w * h];
                for (int i = 0; i < ids.Length; i++) ids[i] = (ushort)(ib[2 * i] | ib[2 * i + 1] << 8);
                var names = new Dictionary<int, string>();
                foreach (var n in inst["instances"] as JsonArray ?? new JsonArray()) names[(int)n!["id"]!] = (string?)n["name"] is { Length: > 0 } nm ? nm : (string)n["object"]!;
                string stem = "frame_" + f.ToString("D5", CultureInfo.InvariantCulture);

                byte[]? rgb = null;
                if (outputs.Contains("rgb"))
                {
                    var rq = Req("rgb");
                    if (light) rq["light"] = J.V(new Vec3(Gauss(), Gauss(), 0.5 + random.NextDouble()));
                    if (colours) rq["colour_seed"] = random.Next(1, int.MaxValue);
                    rq["shadows"] = true;
                    var picture = (JsonObject)RenderFrame(rq);
                    rgb = Convert.FromBase64String((string)picture["data"]!);
                    if (noise > 0)
                        for (int i = 0; i < rgb.Length; i++) rgb[i] = (byte)Math.Max(0, Math.Min(255, Math.Round(rgb[i] + Gauss() * noise * 255)));
                    if (format == "numpy") rgbAll.Add(rgb);
                    else
                    {
                        string png = Path.Combine(folder, "images", stem + ".png");
                        File.WriteAllBytes(png, Formats.PngImage.Encode(rgb, w, h));
                        files.Add(png);
                    }
                }

                if (outputs.Contains("depth"))
                {
                    var db = Convert.FromBase64String((string)((JsonObject)RenderFrame(Req("depth")))["data"]!);
                    var depth = new float[w * h];
                    Buffer.BlockCopy(db, 0, depth, 0, Math.Min(db.Length, depth.Length * 4));
                    if (format == "numpy") depthAll.Add(depth);
                    else
                    {
                        // 16-bit PNG would need its own writer: depth in millimetres as a .npy beside the picture
                        string npy = Path.Combine(folder, "images", stem + "_depth.npy");
                        File.WriteAllBytes(npy, Npy(depth, new[] { h, w }));
                        files.Add(npy);
                    }
                }

                if (format == "numpy") instAll.Add(ids);
                else if (outputs.Contains("instance"))
                {
                    string mask = Path.Combine(folder, "images", stem + "_instance.npy");
                    File.WriteAllBytes(mask, Npy(ids, new[] { h, w }));
                    files.Add(mask);
                }

                // the boxes: each instance's pixels' bounds
                var boxes = new Dictionary<int, (int X0, int Y0, int X1, int Y1, int Area)>();
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int id = ids[y * w + x];
                        if (id == 0) continue;
                        boxes[id] = boxes.TryGetValue(id, out var b) ? (Math.Min(b.X0, x), Math.Min(b.Y0, y), Math.Max(b.X1, x), Math.Max(b.Y1, y), b.Area + 1) : (x, y, x, y, 1);
                    }

                images.Add(new JsonObject { ["id"] = f + 1, ["file_name"] = "images/" + stem + ".png", ["width"] = w, ["height"] = h, ["eye"] = J.V(eye) });
                var yolo = new StringBuilder();
                foreach (var kv in boxes.OrderBy(x => x.Key))
                {
                    if (kv.Value.Area < minArea) continue;
                    string cat = names.TryGetValue(kv.Key, out var nm2) ? nm2 : "object " + kv.Key;
                    int c = categories.IndexOf(cat);
                    if (c < 0)
                    {
                        categories.Add(cat);
                        c = categories.Count - 1;
                    }

                    var (x0, y0, x1, y1, area) = kv.Value;
                    int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
                    annotations.Add(new JsonObject
                    {
                        ["id"] = ++boxId, ["image_id"] = f + 1, ["category_id"] = c + 1, ["bbox"] = new JsonArray(x0, y0, bw, bh), ["area"] = area, ["iscrowd"] = 0,
                        ["instance_id"] = kv.Key
                    });
                    yolo.Append(c.ToString(CultureInfo.InvariantCulture)).Append(' ')
                        .Append(((x0 + bw / 2.0) / w).ToString("0.######", CultureInfo.InvariantCulture)).Append(' ')
                        .Append(((y0 + bh / 2.0) / h).ToString("0.######", CultureInfo.InvariantCulture)).Append(' ')
                        .Append((bw / (double)w).ToString("0.######", CultureInfo.InvariantCulture)).Append(' ')
                        .Append((bh / (double)h).ToString("0.######", CultureInfo.InvariantCulture)).Append('\n');
                }

                if (format == "yolo")
                {
                    string label = Path.Combine(folder, "labels", stem + ".txt");
                    File.WriteAllText(label, yolo.ToString());
                    files.Add(label);
                }
            }

            var cats = new JsonArray(categories.Select((c, i) => (JsonNode)new JsonObject { ["id"] = i + 1, ["name"] = c }).ToArray());
            if (format == "coco")
            {
                string json = Path.Combine(folder, "annotations.json");
                File.WriteAllText(json, new JsonObject { ["images"] = images, ["annotations"] = annotations, ["categories"] = cats }.ToJsonString());
                files.Add(json);
            }
            else if (format == "yolo")
            {
                string names = Path.Combine(folder, "classes.txt");
                File.WriteAllText(names, string.Join("\n", categories) + "\n");
                files.Add(names);
            }
            else
            {
                if (rgbAll.Count > 0)
                {
                    string a = Path.Combine(folder, "rgb.npy");
                    File.WriteAllBytes(a, Npy(rgbAll.SelectMany(x => x).ToArray(), new[] { frames, h, w, 3 }));
                    files.Add(a);
                }

                if (depthAll.Count > 0)
                {
                    string a = Path.Combine(folder, "depth.npy");
                    File.WriteAllBytes(a, Npy(depthAll.SelectMany(x => x).ToArray(), new[] { frames, h, w }));
                    files.Add(a);
                }

                string m = Path.Combine(folder, "instance.npy");
                File.WriteAllBytes(m, Npy(instAll.SelectMany(x => x).ToArray(), new[] { frames, h, w }));
                files.Add(m);
                string labels = Path.Combine(folder, "boxes.json");
                File.WriteAllText(labels, new JsonObject { ["images"] = images.DeepClone(), ["annotations"] = annotations.DeepClone(), ["categories"] = cats.DeepClone() }.ToJsonString());
                files.Add(labels);
            }

            return new JsonObject
            {
                ["path"] = folder, ["frames"] = frames, ["format"] = format, ["boxes"] = annotations.Count,
                ["categories"] = cats.DeepClone(), ["images"] = images.DeepClone(), ["files"] = new JsonArray(files.Select(x => (JsonNode)x).ToArray())
            };
        }

        /// <summary>A NumPy .npy file (version 1.0, C order): uint8, uint16 or float32 by the array's type.</summary>
        internal static byte[] Npy(Array data, int[] shape)
        {
            string dtype = data switch { byte[] => "|u1", ushort[] => "<u2", float[] => "<f4", double[] => "<f8", _ => throw new ArgumentException("an array of bytes, ushorts, floats or doubles") };
            int size = Buffer.ByteLength(data);
            string header = "{'descr': '" + dtype + "', 'fortran_order': False, 'shape': (" + string.Join(", ", shape) + (shape.Length == 1 ? "," : "") + "), }";
            int total = 10 + header.Length + 1;
            header += new string(' ', (64 - total % 64) % 64) + "\n";
            var ms = new MemoryStream();
            ms.Write(new byte[] { 0x93, (byte)'N', (byte)'U', (byte)'M', (byte)'P', (byte)'Y', 1, 0 }, 0, 8);
            ms.WriteByte((byte)(header.Length & 0xFF));
            ms.WriteByte((byte)(header.Length >> 8));
            var hb = Encoding.ASCII.GetBytes(header);
            ms.Write(hb, 0, hb.Length);
            var raw = new byte[size];
            Buffer.BlockCopy(data, 0, raw, 0, size);
            ms.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }
    }
}
