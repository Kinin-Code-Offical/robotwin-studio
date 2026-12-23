using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [render-kamera] The headless camera as a camera: up to 4096 pixels a side (64 MB a picture at most), a lens by its
    /// focal length and sensor as well as its angle, an orthographic projection, edges smoothed by several rays a pixel,
    /// the standard views (front, back, left, right, top, iso), objects hidden, and cameras kept by name with the world,
    /// the same list as the app's saved views, one of them following an object.
    /// </summary>
    public sealed partial class ApiSession
    {
        public static readonly string[] ViewNames = { "front", "back", "left", "right", "top", "iso" };

        /// <summary>The largest picture a request may ask for, in bytes (every sample a pixel included).</summary>
        public const long PictureBytes = 64L << 20;

        private void AddCameraMethods()
        {
            Add("camera.add", "{name, eye?[x,y,z], target?[x,y,z], follow?: object, offset?[x,y,z], turn?: bool, view?: front|back|left|right|top|iso, distance?, fov_deg?, projection?: perspective|orthographic, ortho_height_m?} → the camera; kept with the world, as the app's saved views", CameraAdd);
            Add("camera.list", "→ [{name, eye, target, distance, yaw_deg, pitch_deg, follow?, offset?, turn?, fov_deg?, projection?, ortho_height_m?}]", _ => new JsonArray(Views().Select(v => (JsonNode)CameraJson(v)).ToArray()));
            Add("camera.remove", "{name} → {removed}", p =>
            {
                var v = ViewOrThrow(J.ReqStr(p, "name"));
                var world = WorldOrThrow();
                world.CameraViews!.Remove(v);
                if (world.CameraViews.Count == 0) world.CameraViews = null;
                return new JsonObject { ["removed"] = v.Name };
            });
        }

        private WorldDocument WorldOrThrow() =>
            R is WorldRunner w ? w.World : throw new ApiException(ApiException.Unsupported, "cameras are kept with a world: world.load one", "unsupported", null);

        private IReadOnlyList<WorldCameraView> Views() => R is WorldRunner w ? (IReadOnlyList<WorldCameraView>?)w.World.CameraViews ?? Array.Empty<WorldCameraView>() : Array.Empty<WorldCameraView>();

        private WorldCameraView ViewOrThrow(string name) =>
            Views().FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.Missing("camera", name, Views().Select(v => v.Name));

        /// <summary>The direction a standard view looks along: its yaw and pitch (rad), as the app's view cube turns.</summary>
        private static (double Yaw, double Pitch) ViewTurn(string view) => view switch
        {
            "front" => (Math.PI / 2, 0),   // from −Y towards +Y
            "back" => (-Math.PI / 2, 0),
            "left" => (0, 0),   // from −X
            "right" => (Math.PI, 0),
            "top" => (Math.PI / 2, 1.5),   // the app's top view: nearly straight down, +X right
            "iso" => (Math.PI / 4, Math.Atan(1 / Math.Sqrt(2))),
            _ => throw ApiException.UnknownName("view", view, ViewNames, "view", "invalid_param"),
        };

        /// <summary>The way a camera looks for a yaw and pitch (the app's orbit camera: yaw about Z, pitch down).</summary>
        private static Vec3 Along(double yaw, double pitch) => new Vec3(Math.Cos(pitch) * Math.Cos(yaw), Math.Cos(pitch) * Math.Sin(yaw), -Math.Sin(pitch));

        private static (double Yaw, double Pitch) TurnOf(Vec3 dir)
        {
            dir = dir.Normalized();
            return (Math.Atan2(dir.Y, dir.X), -Math.Asin(Math.Max(-1, Math.Min(1, dir.Z))));
        }

        private JsonNode CameraAdd(JsonObject? p)
        {
            var world = WorldOrThrow();
            string name = J.ReqStr(p, "name").Trim();
            if (name.Length == 0) throw ApiException.BadParam("name", "must not be empty");
            string? follow = J.Str(p, "follow") is { } key ? ObjectId(key) : null;
            var eye = J.Vec(p, "eye", 1e4);
            var target = J.Vec(p, "target", 1e4);
            if (follow != null && target == null) target = R.TryGetBody(follow, out var b) ? b.Position : world.Find(follow) is { } o ? new Vec3(o.Pose.X, o.Pose.Y, o.Pose.Z) : Vec3.Zero;
            if (target == null) throw ApiException.BadParam("target", "expected [x, y, z] (or follow: an object)");
            double distance = J.Num(p, "distance", 1e-3, 1e4) ?? (eye is { } e0 ? (target.Value - e0).Length : 1);
            Vec3 dir;
            if (J.Get(p, "offset") != null && follow != null) dir = -(J.Vec(p, "offset", 1e4)!.Value);
            else if (J.Str(p, "view") is { } view) dir = Along(ViewTurn(view).Yaw, ViewTurn(view).Pitch);
            else if (eye is { } e) dir = target.Value - e;
            else throw ApiException.BadParam("eye", "expected [x, y, z] (or view: front | back | left | right | top | iso)");
            if (dir.Length < 1e-9) throw ApiException.BadParam("eye", "must not be the target");
            if (J.Get(p, "offset") != null && follow != null) distance = dir.Length;
            var (yaw, pitch) = TurnOf(dir);
            string? projection = J.Str(p, "projection");
            if (projection != null && projection != "perspective" && projection != "orthographic") throw ApiException.BadParam("projection", "perspective or orthographic");
            var v = new WorldCameraView
            {
                Name = name, Target = new[] { target.Value.X, target.Value.Y, target.Value.Z }, Distance = distance, Yaw = yaw, Pitch = pitch,
                Follow = follow, FovDeg = J.Num(p, "fov_deg", 5, 170), Projection = projection, OrthoHeight = J.Num(p, "ortho_height_m", 1e-4, 1e4),
            };
            if (follow != null)
            {
                var offset = -Along(yaw, pitch) * distance;
                v.Offset = new[] { offset.X, offset.Y, offset.Z };
                if (J.Bool(p, "turn", false))
                {
                    v.Turn = true;   // [kamera-takip] behind a car as it turns
                    v.TurnYaw = WorldCameraView.YawOf(R.TryGetBody(follow, out var body) ? body.Orientation : world.Find(follow) is { } placed ? placed.Pose.Orientation : Quat.Identity);
                }
            }
            else if (J.Bool(p, "turn", false))
            {
                throw ApiException.BadParam("turn", "goes with follow: the object the camera turns with");
            }

            world.CameraViews ??= new List<WorldCameraView>();
            world.CameraViews.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            world.CameraViews.Add(v);
            return CameraJson(v);
        }

        private JsonObject CameraJson(WorldCameraView v)
        {
            var (eye, target) = CameraPlace(R, v);
            var o = new JsonObject
            {
                ["name"] = v.Name, ["eye"] = J.V(eye), ["target"] = J.V(target), ["distance"] = J.N(v.Distance),
                ["yaw_deg"] = J.N(v.Yaw * 180 / Math.PI), ["pitch_deg"] = J.N(v.Pitch * 180 / Math.PI),
            };
            if (v.Follow != null) o["follow"] = v.Follow;
            if (v.Offset is { Length: 3 } off) o["offset"] = new JsonArray(J.N(off[0]), J.N(off[1]), J.N(off[2]));
            if (v.Turn) o["turn"] = true;
            if (v.FovDeg is { } fov) o["fov_deg"] = J.N(fov);
            if (v.Projection != null) o["projection"] = v.Projection;
            if (v.OrthoHeight is { } oh) o["ortho_height_m"] = J.N(oh);
            return o;
        }

        /// <summary>Where a kept camera is now: following its object (its offset kept), or where it was kept.</summary>
        private static (Vec3 Eye, Vec3 Target) CameraPlace(SimRunner r, WorldCameraView v)
        {
            var target = v.Target is { Length: 3 } t ? new Vec3(t[0], t[1], t[2]) : Vec3.Zero;
            if (v.Follow != null && r.TryGetBody(v.Follow, out var b))
            {
                target = b.Position;
                if (v.Offset is { Length: 3 }) return (target + v.OffsetFor(b.Orientation), target);
            }

            return (target - Along(v.Yaw, v.Pitch) * v.Distance, target);
        }

        /// <summary>The lens's angle across: fov_deg, or a focal length on a sensor (mm, 36 × 24 unless given).</summary>
        private static double? FovOf(JsonObject? p)
        {
            if (J.Num(p, "focal_mm", 0.1, 10000) is not { } focal)
            {
                if (J.Get(p, "sensor_mm") != null) throw ApiException.BadParam("sensor_mm", "what a focal length is on: goes with focal_mm");
                return J.Num(p, "fov_deg", 5, 170);
            }

            double sensor = 36;
            if (J.Get(p, "sensor_mm") is JsonArray s)
            {
                if (s.Count != 2 || !J.TryNumber(s[0], out sensor) || !J.TryNumber(s[1], out double high)) throw ApiException.BadParam("sensor_mm", "expected [width, height] (mm)");
                if (!(sensor > 0 && high > 0)) throw ApiException.BadParam("sensor_mm", "must be above 0");
            }

            return 2 * Math.Atan(sensor / (2 * focal)) * 180 / Math.PI;
        }

        /// <summary>
        /// The camera a request asks for, over the default view (eye, target): a kept camera by name, a standard view round
        /// the target, a lens and a projection.
        /// </summary>
        private (Vec3 Eye, Vec3 Target, double Fov, double OrthoHeight) CameraOf(SimRunner r, JsonObject? p, Vec3 eye, Vec3 target, double fov, double radius, bool eyeGiven)
        {
            string? projection = J.Str(p, "projection");
            double? orthoHeight = J.Num(p, "ortho_height_m", 1e-4, 1e4);
            if (J.Str(p, "camera") is { } name)
            {
                var v = ViewOrThrow(name);
                (eye, target) = CameraPlace(r, v);
                if (v.FovDeg is { } f && J.Get(p, "fov_deg") == null && J.Get(p, "focal_mm") == null) fov = f;
                projection ??= v.Projection;
                orthoHeight ??= v.OrthoHeight;
            }
            else if (J.Str(p, "view") is { } view)
            {
                var (yaw, pitch) = ViewTurn(view);
                double distance = J.Num(p, "distance", 1e-3, 1e4) ?? (eyeGiven ? (target - eye).Length : Math.Max(0.15, radius / Math.Sin(fov * Math.PI / 360) * 1.15));
                eye = target - Along(yaw, pitch) * distance;
            }

            if (projection != null && projection != "perspective" && projection != "orthographic") throw ApiException.BadParam("projection", "perspective or orthographic");
            double ortho = projection == "orthographic" ? orthoHeight ?? 2.3 * radius : 0;
            return (eye, target, fov, ortho);
        }

        /// <summary>The objects a picture leaves out, by id.</summary>
        /// <summary>
        /// [render-kamera] A picture's cut, see-through objects, clear background and crop, checked before anything is drawn:
        /// section {point, normal} (what is on the normal's side is cut away), ghost [objects] with ghost_alpha (0 … 1, 0.35),
        /// background sky | transparent, crop [x, y, width, height] in the picture's pixels.
        /// </summary>
        private ((Vec3 Point, Vec3 Normal)? Section, List<string>? Ghosts, double GhostAlpha, bool Transparent, (int X, int Y, int W, int H)? Crop) PictureOptions(JsonObject? p, CameraOutput output, int w, int h)
        {
            (Vec3, Vec3)? section = null;
            if (J.Get(p, "section") is { } s)
            {
                if (s is not JsonObject so) throw ApiException.BadParam("section", "{point: [x, y, z], normal: [x, y, z]}: what is on the normal's side is cut away");
                var pt = J.Vec(so, "point", 1e4) ?? throw ApiException.BadParam("section.point", "the plane's point [x, y, z] (m)");
                var n = J.Vec(so, "normal", 1e6) ?? throw ApiException.BadParam("section.normal", "the plane's normal [x, y, z], toward the side cut away");
                if (n.Length < 1e-9) throw ApiException.BadParam("section.normal", "a direction, not [0, 0, 0]");
                section = (pt, n.Normalized());
            }

            List<string>? ghosts = null;
            if (J.StrList(p, "ghost") is { Count: > 0 } g)
            {
                if (output != CameraOutput.Rgb) throw ApiException.BadParam("ghost", "see-through objects are drawn in a colour picture (output rgb)");
                ghosts = g.Select(x => ObjectId(x)).ToList();
            }

            double alpha = J.Num(p, "ghost_alpha", 0, 1) ?? 0.35;
            string background = J.Str(p, "background") ?? "sky";
            if (background != "sky" && background != "transparent") throw ApiException.BadParam("background", "sky | transparent");
            bool transparent = background == "transparent";
            if (transparent && output != CameraOutput.Rgb) throw ApiException.BadParam("background", "a clear background is a colour picture's (output rgb)");
            (int, int, int, int)? crop = null;
            if (J.Get(p, "crop") is { } c)
            {
                if (output == CameraOutput.Points) throw ApiException.BadParam("crop", "a point cloud has no pixels to crop");
                var v = c is JsonArray a && a.Count == 4 && a.All(x => x is JsonValue xv && xv.TryGetValue(out double _)) ? a.Select(x => (double)x!).ToArray() : null;
                if (v == null || v.Any(x => x < 0 || Math.Abs(x - Math.Round(x)) > 1e-9)) throw ApiException.BadParam("crop", "[x, y, width, height]: whole pixels of the picture");
                int cx = (int)v[0], cy = (int)v[1], cw = (int)v[2], chh = (int)v[3];
                if (cw < 1 || chh < 1 || cx + cw > w || cy + chh > h)
                    throw new ApiException(ApiException.InvalidParams, "the crop must lie inside the " + w + " × " + h + " picture", "invalid_param", "crop")
                    { Received = c.DeepClone(), Expected = new JsonObject { ["width"] = w, ["height"] = h } };
                crop = (cx, cy, cw, chh);
            }

            return (section, ghosts, alpha, transparent, crop);
        }

        /// <summary>[render-kamera] The see-through objects: the picture with them laid at <paramref name="alpha"/> over the one without them.</summary>
        private static void Blend(JsonObject front, JsonObject behind, double alpha)
        {
            var a = Convert.FromBase64String((string)front["data"]!);
            var b = Convert.FromBase64String((string)behind["data"]!);
            for (int i = 0; i < a.Length && i < b.Length; i++) a[i] = (byte)Math.Round(alpha * a[i] + (1 - alpha) * b[i]);
            front["data"] = Convert.ToBase64String(a);
        }

        /// <summary>[render-kamera] A colour picture made RGBA: clear where no object is (the id picture's 0: the sky and the floor).</summary>
        private static void WithAlpha(JsonObject reading, byte[] ids)
        {
            var rgb = Convert.FromBase64String((string)reading["data"]!);
            int n = rgb.Length / 3;
            var rgba = new byte[n * 4];
            for (int i = 0; i < n; i++)
            {
                rgba[i * 4] = rgb[i * 3];
                rgba[i * 4 + 1] = rgb[i * 3 + 1];
                rgba[i * 4 + 2] = rgb[i * 3 + 2];
                rgba[i * 4 + 3] = ids[i * 2] != 0 || ids[i * 2 + 1] != 0 ? (byte)255 : (byte)0;
            }

            reading["data"] = Convert.ToBase64String(rgba);
            reading["encoding"] = "rgba8";
            reading["step"] = (int)reading["width"]! * 4;
        }

        /// <summary>[render-kamera] A region of the picture: its pixels, its size and its principal point moved with it.</summary>
        private static void Crop(JsonObject reading, int x0, int y0, int cw, int ch)
        {
            var all = Convert.FromBase64String((string)reading["data"]!);
            int w = (int)reading["width"]!;
            int bpp = all.Length / Math.Max(1, w * (int)reading["height"]!);
            var part = new byte[cw * ch * bpp];
            for (int y = 0; y < ch; y++) Buffer.BlockCopy(all, ((y0 + y) * w + x0) * bpp, part, y * cw * bpp, cw * bpp);
            reading["data"] = Convert.ToBase64String(part);
            reading["width"] = cw;
            reading["height"] = ch;
            reading["step"] = cw * bpp;
            if (reading["cx"] is { } cxv) reading["cx"] = J.N((double)cxv - x0);
            if (reading["cy"] is { } cyv) reading["cy"] = J.N((double)cyv - y0);
            reading["crop"] = new JsonArray(x0, y0, cw, ch);
        }

        private HashSet<string>? HiddenOf(JsonObject? p)
        {
            var names = J.StrList(p, "hide");
            return names.Count == 0 ? null : new HashSet<string>(names.Select(n => ObjectId(n)), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The picture checked against the memory it would take (its pixels, its bytes a pixel, the rays a pixel), and the
        /// number of rays a pixel: 1, 4 or 16 (colour pictures only).
        /// </summary>
        private static int SamplesOf(JsonObject? p, int w, int h, CameraOutput output)
        {
            int samples = J.Int(p, "samples") ?? 1;
            if (samples != 1 && samples != 4 && samples != 16) throw ApiException.BadParam("samples", "1, 4 or 16 rays a pixel");
            if (samples > 1 && output != CameraOutput.Rgb) throw ApiException.BadParam("samples", "smoothing is for colour pictures (output: rgb)");
            int bpp = output switch { CameraOutput.Depth => 4, CameraOutput.Segmentation or CameraOutput.Instance => 2, CameraOutput.Points => 12, _ => 3 };
            long bytes = (long)w * h * bpp * samples;
            if (bytes > PictureBytes)
                throw new ApiException(ApiException.InvalidParams, "'width': " + w + " × " + h + " at " + samples + " ray(s) a pixel takes " + (bytes >> 20) + " MB, more than the 64 MB a picture may", "invalid_param", "width")
                {
                    Received = w, Expected = new JsonObject { ["type"] = "integer", ["max_bytes"] = PictureBytes, ["bytes_per_pixel"] = bpp * samples },
                };
            return samples;
        }

        /// <summary>A colour picture rendered k × k times larger brought down to its size, each pixel the mean of its k × k rays.</summary>
        private static void Downsample(JsonObject reading, int w, int h, int k)
        {
            var big = Convert.FromBase64String((string)reading["data"]!);
            int ch = (string?)reading["encoding"] == "rgba8" ? 4 : 3;   // [render-kamera] a clear background's alpha averaged too
            var small = new byte[w * h * ch];
            int bw = w * k;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < ch; c++)
                    {
                        int sum = 0;
                        for (int dy = 0; dy < k; dy++)
                            for (int dx = 0; dx < k; dx++) sum += big[((y * k + dy) * bw + x * k + dx) * ch + c];
                        small[(y * w + x) * ch + c] = (byte)((sum + k * k / 2) / (k * k));
                    }

            reading["data"] = Convert.ToBase64String(small);
            reading["width"] = w;
            reading["height"] = h;
            reading["step"] = w * ch;
            foreach (var key in new[] { "fx", "fy" })
                if (reading[key] is { } v) reading[key] = J.N((double)v / k);
            foreach (var key in new[] { "cx", "cy" })
                if (reading[key] is { } v) reading[key] = J.N(((double)v + 0.5) / k - 0.5);   // whole numbers are the pixels' centres
            if (reading["metres_per_pixel"] is { } m) reading["metres_per_pixel"] = J.N((double)m * k);
            reading["samples"] = k * k;
        }
    }
}
