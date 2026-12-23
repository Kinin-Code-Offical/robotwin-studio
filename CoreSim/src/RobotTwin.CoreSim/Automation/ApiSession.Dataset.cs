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
    /// YOLO (PNG and a text file a picture) or NumPy arrays (.npy); HDF5 (the arrays and the labels in one file), Parquet
    /// (a row a box, the pictures as PNG) or a ROS 2 bag (the pictures and the camera's calibration as topics). Beyond the
    /// boxes: each object's 6D pose in the camera, a parallel gripper's grasps and where physics takes it
    /// (ApiSession.DatasetLabels.cs).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddDatasetMethods()
        {
            Add("dataset.generate", "{path (a folder), frames=10, width=320, height=240, eye?[x,y,z], target?[x,y,z] | object?: id, view?: name, fov_deg?: number, randomize?: {camera_m=0.05, light=true, colours=true, noise=0.02}, outputs?: [rgb, depth, instance, pose6d, grasp, physics] (rgb and instance by default), format: coco|yolo|numpy|hdf5|parquet|rosbag = coco, grasp_max_m=0.085, predict_s=1, seed=1, min_area_px=20} → {path, frames, images[], categories[], boxes, objects[], files[]} — labelled pictures of the world for training (the world is not changed)", DatasetGenerate);
        }

        private JsonNode DatasetGenerate(JsonObject? p)
        {
            var r = R;
            string folder = SafePath(J.ReqStr(p, "path"));
            int frames = (int)(J.Num(p, "frames", 1, 100_000) ?? 10);
            int w = (int)(J.Num(p, "width", 8, 4096) ?? 320), h = (int)(J.Num(p, "height", 8, 4096) ?? 240);
            string format = (J.Str(p, "format") ?? "coco").ToLowerInvariant();
            if (format is not ("coco" or "yolo" or "numpy" or "hdf5" or "parquet" or "rosbag")) throw ApiException.BadParam("format", "one of coco | yolo | numpy | hdf5 | parquet | rosbag");
            bool arrays = format is "numpy" or "hdf5" or "rosbag";   // the pictures as arrays, not PNG files
            var outputs = J.StrList(p, "outputs");
            if (outputs.Count == 0) outputs = new List<string> { "rgb", "instance" };
            foreach (var o in outputs)
                if (o is not ("rgb" or "depth" or "instance" or "pose6d" or "grasp" or "physics")) throw ApiException.BadParam("outputs", "rgb, depth, instance, pose6d, grasp, physics");
            double graspMax = J.Num(p, "grasp_max_m", 0.001, 10) ?? 0.085, predictS = J.Num(p, "predict_s", 0.01, 60) ?? 1;
            var rnd = J.Get(p, "randomize") as JsonObject;
            double jitter = J.Num(rnd, "camera_m", 0, 100) ?? 0.05, noise = J.Num(rnd, "noise", 0, 1) ?? 0.02;
            bool light = J.Bool(rnd, "light", true), colours = J.Bool(rnd, "colours", true);
            int minArea = (int)(J.Num(p, "min_area_px", 0, 1e7) ?? 20);
            var random = new Random((int)(J.Num(p, "seed", int.MinValue, int.MaxValue) ?? 1));
            Directory.CreateDirectory(folder);
            if (!arrays) Directory.CreateDirectory(Path.Combine(folder, "images"));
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
            var cameras = new List<PinholeCamera>();
            int boxId = 0;
            // [sentetik-veri] the objects: their pose, grasps and what physics does with them (the world is the same in every picture)
            var world = r as WorldRunner;
            var predicted = outputs.Contains("physics") && world != null ? Predict(world, predictS) : new Dictionary<string, JsonObject>();
            var objects = new JsonArray();
            var graspsOf = new Dictionary<string, JsonArray>(StringComparer.OrdinalIgnoreCase);
            if (world?.Physics != null && (outputs.Contains("pose6d") || outputs.Contains("grasp") || outputs.Contains("physics")))
                foreach (var o in world.World.Objects)
                {
                    if (!Observations.TryGetBody(world.Physics, o.Id, out var s)) continue;
                    var entry = new JsonObject { ["object"] = o.Id, ["name"] = o.Name, ["position"] = J.V(s.Position), ["quaternion_wxyz"] = Wxyz(s.Orientation) };
                    var body = world.Physics.Scene.FindBody(o.Id);
                    if (body != null) entry["shape"] = ShapeIn(body, s.Position, s.Orientation);
                    if (outputs.Contains("grasp") && body != null) entry["grasps"] = graspsOf[o.Id] = Grasps(body, graspMax);
                    if (predicted.TryGetValue(o.Id, out var future)) entry["physics"] = future;
                    objects.Add(entry);
                }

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
                var objectOf = new Dictionary<int, string>();
                foreach (var n in inst["instances"] as JsonArray ?? new JsonArray())
                {
                    names[(int)n!["id"]!] = (string?)n["name"] is { Length: > 0 } nm ? nm : (string)n["object"]!;
                    objectOf[(int)n["id"]!] = (string)n["object"]!;
                }

                var cam = new PinholeCamera(eye, target0, (double?)inst["fov_deg"] ?? 60, w, h);
                cameras.Add(cam);
                string stem = "frame_" + f.ToString("D5", CultureInfo.InvariantCulture);

                byte[]? rgb = null;
                if (outputs.Contains("rgb"))
                {
                    var rq = Req("rgb");
                    if (light) rq["light"] = J.V(new Vec3(Gauss(), Gauss(), 0.5 + random.NextDouble()));
                    if (colours) rq["colour_seed"] = random.Next(1, int.MaxValue);
                    rq["shadows"] = true;
                    rq["style"] = "flat";
                    var picture = (JsonObject)RenderFrame(rq);
                    rgb = Convert.FromBase64String((string)picture["data"]!);
                    if (noise > 0)
                        for (int i = 0; i < rgb.Length; i++) rgb[i] = (byte)Math.Max(0, Math.Min(255, Math.Round(rgb[i] + Gauss() * noise * 255)));
                    if (arrays) rgbAll.Add(rgb);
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
                    if (arrays) depthAll.Add(depth);
                    else
                    {
                        // 16-bit PNG would need its own writer: depth in millimetres as a .npy beside the picture
                        string npy = Path.Combine(folder, "images", stem + "_depth.npy");
                        File.WriteAllBytes(npy, Npy(depth, new[] { h, w }));
                        files.Add(npy);
                    }
                }

                if (arrays) instAll.Add(ids);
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

                images.Add(new JsonObject { ["id"] = f + 1, ["file_name"] = "images/" + stem + ".png", ["width"] = w, ["height"] = h, ["eye"] = J.V(eye), ["K"] = cam.K, ["camera_pose"] = cam.Pose });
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
                    var annotation = new JsonObject
                    {
                        ["id"] = ++boxId, ["image_id"] = f + 1, ["category_id"] = c + 1, ["bbox"] = new JsonArray(x0, y0, bw, bh), ["area"] = area, ["iscrowd"] = 0,
                        ["instance_id"] = kv.Key
                    };
                    if (objectOf.TryGetValue(kv.Key, out var objectId))
                    {
                        annotation["object"] = objectId;
                        if (outputs.Contains("pose6d") && world?.Physics != null && Observations.TryGetBody(world.Physics, objectId, out var s)) annotation["pose"] = Pose6d(cam, s.Position, s.Orientation);
                        if (graspsOf.TryGetValue(objectId, out var grasps))
                            annotation["grasps"] = new JsonArray(grasps.Select(g => (JsonNode)new JsonObject
                            {
                                ["center"] = J.V(cam.ToCamera(J.Vec(g!.AsObject(), "center", 1e9)!.Value)), ["closing_axis"] = J.V(cam.DirectionToCamera(J.Vec(g!.AsObject(), "closing_axis", 2)!.Value)),
                                ["approach"] = J.V(cam.DirectionToCamera(J.Vec(g!.AsObject(), "approach", 2)!.Value)), ["width_m"] = g!["width_m"]!.DeepClone()
                            }).ToArray());
                        if (predicted.TryGetValue(objectId, out var future)) annotation["physics"] = future.DeepClone();
                    }

                    annotations.Add(annotation);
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
                File.WriteAllText(json, new JsonObject { ["images"] = images.DeepClone(), ["annotations"] = annotations.DeepClone(), ["categories"] = cats.DeepClone(), ["objects"] = objects.DeepClone() }.ToJsonString());
                files.Add(json);
            }
            else if (format == "yolo")
            {
                string names = Path.Combine(folder, "classes.txt");
                File.WriteAllText(names, string.Join("\n", categories) + "\n");
                files.Add(names);
            }
            else if (format == "parquet")
            {
                // a row a box: its picture, its class, the box, and the pose where asked
                var rows = annotations.Select(a => a!.AsObject()).ToList();
                double Col(JsonObject a, Func<JsonObject, double?> get) => get(a) ?? double.NaN;
                var columns = new List<(string, double[])>
                {
                    ("image_id", rows.Select(a => (double)(int)a["image_id"]!).ToArray()), ("category_id", rows.Select(a => (double)(int)a["category_id"]!).ToArray()),
                    ("instance_id", rows.Select(a => (double)(int)a["instance_id"]!).ToArray()),
                    ("x", rows.Select(a => (double)(int)a["bbox"]![0]!).ToArray()), ("y", rows.Select(a => (double)(int)a["bbox"]![1]!).ToArray()),
                    ("w", rows.Select(a => (double)(int)a["bbox"]![2]!).ToArray()), ("h", rows.Select(a => (double)(int)a["bbox"]![3]!).ToArray()),
                    ("area", rows.Select(a => (double)(int)a["area"]!).ToArray())
                };
                if (outputs.Contains("pose6d"))
                    for (int k = 0; k < 3; k++)
                    {
                        int axis = k;
                        columns.Add(("t" + "xyz"[k], rows.Select(a => Col(a, x => (double?)x["pose"]?["t"]?[axis])).ToArray()));
                    }

                if (outputs.Contains("pose6d"))
                    for (int k = 0; k < 4; k++)
                    {
                        int part = k;
                        columns.Add(("q" + "wxyz"[k], rows.Select(a => Col(a, x => (double?)x["pose"]?["quaternion_wxyz"]?[part])).ToArray()));
                    }

                var meta = new Dictionary<string, string> { ["categories"] = string.Join("\n", categories), ["made_with"] = BuildInfo.Line };
                string table = Path.Combine(folder, "labels.parquet");
                File.WriteAllBytes(table, Formats.ScienceFiles.Parquet(columns, meta));
                files.Add(table);
                string labels = Path.Combine(folder, "labels.json");
                File.WriteAllText(labels, new JsonObject { ["images"] = images.DeepClone(), ["annotations"] = annotations.DeepClone(), ["categories"] = cats.DeepClone(), ["objects"] = objects.DeepClone() }.ToJsonString());
                files.Add(labels);
            }
            else if (format == "hdf5")
            {
                var list = new List<(string, Array, int[])>();
                if (rgbAll.Count > 0) list.Add(("rgb", rgbAll.SelectMany(x => x).ToArray(), new[] { frames, h, w, 3 }));
                if (depthAll.Count > 0) list.Add(("depth", depthAll.SelectMany(x => x).ToArray(), new[] { frames, h, w }));
                list.Add(("instance", instAll.SelectMany(x => x).ToArray(), new[] { frames, h, w }));
                list.Add(("K", cameras.SelectMany(cm => cm.KValues).ToArray(), new[] { frames, 3, 3 }));
                list.Add(("boxes", annotations.SelectMany(a => new double[] { (int)a!["image_id"]!, (int)a["category_id"]!, (int)a["bbox"]![0]!, (int)a["bbox"]![1]!, (int)a["bbox"]![2]!, (int)a["bbox"]![3]! }).ToArray(), new[] { annotations.Count, 6 }));
                var meta = new Dictionary<string, string>
                {
                    ["labels"] = new JsonObject { ["images"] = images.DeepClone(), ["annotations"] = annotations.DeepClone(), ["categories"] = cats.DeepClone(), ["objects"] = objects.DeepClone() }.ToJsonString(),
                    ["boxes_columns"] = "image_id, category_id, x, y, w, h", ["made_with"] = BuildInfo.Line
                };
                string h5 = Path.Combine(folder, "dataset.h5");
                File.WriteAllBytes(h5, Formats.ScienceFiles.Hdf5Arrays(list, meta));
                files.Add(h5);
            }
            else if (format == "rosbag")
            {
                // a picture each tenth of a second: the colour, the depth, the instances and the camera's calibration
                var bag = new Formats.RosBag2();
                for (int f = 0; f < frames; f++)
                {
                    long ns = 100_000_000L * f;
                    var k = cameras[f].KValues;
                    bag.CameraInfo("/camera/camera_info", ns, "camera", w, h, k);
                    if (f < rgbAll.Count) bag.Image("/camera/image_raw", ns, "camera", w, h, "rgb8", rgbAll[f]);
                    if (f < depthAll.Count)
                    {
                        var db = new byte[depthAll[f].Length * 4];
                        Buffer.BlockCopy(depthAll[f], 0, db, 0, db.Length);
                        bag.Image("/camera/depth", ns, "camera", w, h, "32FC1", db);
                    }

                    var ib = new byte[instAll[f].Length * 2];
                    Buffer.BlockCopy(instAll[f], 0, ib, 0, ib.Length);
                    bag.Image("/camera/instance", ns, "camera", w, h, "16UC1", ib);
                }

                files.AddRange(bag.Save(Path.Combine(folder, "bag")));
                string labels = Path.Combine(folder, "labels.json");
                File.WriteAllText(labels, new JsonObject { ["images"] = images.DeepClone(), ["annotations"] = annotations.DeepClone(), ["categories"] = cats.DeepClone(), ["objects"] = objects.DeepClone() }.ToJsonString());
                files.Add(labels);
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
                File.WriteAllText(labels, new JsonObject { ["images"] = images.DeepClone(), ["annotations"] = annotations.DeepClone(), ["categories"] = cats.DeepClone(), ["objects"] = objects.DeepClone() }.ToJsonString());
                files.Add(labels);
            }

            return new JsonObject
            {
                ["path"] = folder, ["frames"] = frames, ["format"] = format, ["boxes"] = annotations.Count,
                ["categories"] = cats.DeepClone(), ["images"] = images.DeepClone(), ["objects"] = objects.DeepClone(), ["files"] = new JsonArray(files.Select(x => (JsonNode)x).ToArray())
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
