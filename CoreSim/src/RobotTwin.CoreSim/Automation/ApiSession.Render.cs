using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-render] A picture of the world without a screen, at the moment asked: from any eye, at a target, an object or the
    /// whole scene framed; colour, depth, or the parts tinted by their temperature or their stress against their yield. It
    /// comes back as a camera's reading (rgb8 or 32FC1, base64), so a client saves it as PNG and the MCP server hands it on
    /// as a picture. The same ray cast as the headless camera: flat colours, one light, no GPU.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddRenderMethods()
        {
            Add("render.frame", "{eye?[x,y,z], target?[x,y,z] | object?, camera?: name, view?: front|back|left|right|top|iso, distance?, width=320, height=240 (≤ 4096), fov_deg=60 | focal_mm: number, sensor_mm?[w,h], projection?: perspective|orthographic, ortho_height_m?, samples=1|4|16, style?: flat (one colour a body) | real (materials, sun, sky, the world's lamps and reflections: unasked, unless an overlay or colour_seed paints it; with depth, segmentation, instance, points or normal: the shapes the real picture shows, not the bodies the physics holds the parts by), hide?[objects], output?: rgb|depth|segmentation|instance|points|normal|material|motion|flow|visibility|wireframe|field:temperature|field:speed, dt=1/30 (flow: a frame's time), crease_deg=30 (wireframe), overlay?: temperature|stress, layers?: [collision|contacts|forces|com|inertia|joints], layer_objects?[objects], arrow_scale? (m/N), labels=true, range_max?, shadows?, light?[x,y,z], exposure=1, colour_seed?, seed=1 (style real: its rays), device=auto|cpu|gpu, section?: {point[x,y,z], normal[x,y,z]} (what is on the normal's side cut away), ghost?[objects] (see-through), ghost_alpha=0.35, exploded=0 (0–1 of the world's exploded view, or the automatic one), background=sky|transparent, crop?[x,y,w,h] (pixels), depth?: bool, shadow?: bool (the real robot of twin.shadow, see-through), shadow_alpha=0.45} → the camera's reading {width, height, data (base64) …}", RenderFrame);
            AddCameraMethods();   // [render-kamera] camera.add, camera.list, camera.remove (Automation/ApiSession.Camera.cs)
        }

        /// <summary>
        /// [render-kamera-kalan] The scene as it is now in a copy, each part moved out from the assembly's middle by the share of
        /// the world's own exploded view, or where it has none of the automatic one (0 none, 1 all of it); null for 0.
        /// </summary>
        private static WorldRunner? ExplodedScene(SimRunner r, double amount)
        {
            if (amount <= 0) return null;
            if (!(r is WorldRunner wr)) throw new ApiException(ApiException.Unsupported, "an exploded picture needs a world", "unsupported", "exploded");
            var copy = new WorldRunner(wr.World.Clone(), new RunnerOptions { Firmware = false, Seed = wr.Seed }, wr.Geometry);
            var steps = wr.World.Explode is { Count: > 0 } own ? own : ExplodedView.Auto(wr.World, wr.Geometry, ExplodeLayout.Radial, new Vec3(0, 0, 1));   // [montaj-api]
            var offsets = ExplodedView.Offsets(wr.World, steps, amount, wr.Geometry);
            if (wr.Physics == null || copy.Physics == null) return copy;
            foreach (var o in wr.World.Objects)
            {
                var now = wr.Physics.BodiesOf(o.Id);
                var moved = copy.Physics.BodiesOf(o.Id);
                var d = offsets.TryGetValue(o.Id, out var off) ? off : default;
                for (int i = 0; i < now.Count && i < moved.Count; i++)
                {
                    moved[i].Position = now[i].Position + d;
                    moved[i].Orientation = now[i].Orientation;
                }
            }

            return copy;
        }

        /// <summary>
        /// [ai-goruntu-kanallari] Pictures made from the others: optical flow (the motion picture times dt, pixels a frame), each
        /// object's visibility (its visible pixels over the pixels it covers alone), a wireframe (where the object or the surface's
        /// direction changes between neighbouring pixels), and a quantity per pixel (field:temperature, field:speed of the object seen).
        /// </summary>
        private JsonNode RenderDerived(JsonObject p, string kind)
        {
            JsonObject With(string output, params (string Key, JsonNode? Value)[] extra)
            {
                var q = (JsonObject)p.DeepClone();
                q["output"] = output;
                q.Remove("samples");
                foreach (var (k, v) in extra) q[k] = v;
                return q;
            }

            if (kind == "flow")
            {
                double dt = J.Num(p, "dt", 1e-6, 10) ?? 1.0 / 30;
                var m = (JsonObject)RenderFrame(With("motion"));
                var bytes = Convert.FromBase64String((string)m["data"]!);
                var f = new float[bytes.Length / 4];
                Buffer.BlockCopy(bytes, 0, f, 0, bytes.Length);
                for (int i = 0; i < f.Length; i++) f[i] = (float)(f[i] * dt);
                Buffer.BlockCopy(f, 0, bytes, 0, bytes.Length);
                m["data"] = Convert.ToBase64String(bytes);
                m["output"] = "flow";
                m["dt"] = J.N(dt);
                m["unit"] = "px";
                return m;
            }

            var inst = (JsonObject)RenderFrame(With("instance"));
            int w = (int)inst["width"]!, h = (int)inst["height"]!;
            var idBytes = Convert.FromBase64String((string)inst["data"]!);
            int Id(int i) => idBytes[2 * i] | idBytes[2 * i + 1] << 8;
            var objects = new Dictionary<int, string>();
            foreach (var n in inst["instances"] as JsonArray ?? new JsonArray()) objects[(int)n!["id"]!] = (string)n["object"]!;

            if (kind == "visibility")
            {
                if (!(R is WorldRunner wr)) throw new ApiException(ApiException.Unsupported, "visibility needs a world", "unsupported", "output");
                var counts = new Dictionary<int, int>();
                for (int i = 0; i < w * h; i++)
                {
                    int id = Id(i);
                    if (id > 0) counts[id] = counts.TryGetValue(id, out int c) ? c + 1 : 1;
                }

                var rows = new JsonArray();
                foreach (var kv in counts.OrderBy(x => x.Key))
                {
                    if (!objects.TryGetValue(kv.Key, out var objectId)) continue;
                    // the object alone: every other object hidden
                    var others = wr.World.Objects.Where(o => o.Id != objectId).Select(o => (JsonNode)o.Id).ToArray();
                    var alone = (JsonObject)RenderFrame(With("instance", ("hide", new JsonArray(others))));
                    var ab = Convert.FromBase64String((string)alone["data"]!);
                    int total = 0;
                    for (int i = 0; i < w * h; i++)
                        if ((ab[2 * i] | ab[2 * i + 1] << 8) != 0) total++;
                    rows.Add(new JsonObject
                    {
                        ["object"] = objectId, ["name"] = wr.World.Find(objectId)?.Name, ["visible_px"] = kv.Value, ["unoccluded_px"] = total,
                        ["fraction"] = J.N(total == 0 ? double.NaN : Math.Min(1, kv.Value / (double)total))
                    });
                }

                inst["output"] = "visibility";
                inst["visibility"] = rows;
                return inst;
            }

            if (kind == "wireframe")
            {
                var nm = (JsonObject)RenderFrame(With("normal"));
                var nb = Convert.FromBase64String((string)nm["data"]!);
                var n = new float[nb.Length / 4];
                Buffer.BlockCopy(nb, 0, n, 0, nb.Length);
                double cosLimit = Math.Cos((J.Num(p, "crease_deg", 1, 179) ?? 30) * Math.PI / 180);
                bool Edge(int a, int b)
                {
                    if (Id(a) != Id(b)) return true;
                    if (Id(a) == 0) return false;
                    double d = n[3 * a] * n[3 * b] + n[3 * a + 1] * n[3 * b + 1] + n[3 * a + 2] * n[3 * b + 2];
                    return double.IsFinite(d) && d < cosLimit;
                }

                var rgb = new byte[w * h * 3];
                for (int i = 0; i < rgb.Length; i++) rgb[i] = 255;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        if ((x + 1 < w && Edge(i, i + 1)) || (y + 1 < h && Edge(i, i + w))) rgb[3 * i] = rgb[3 * i + 1] = rgb[3 * i + 2] = 0;
                    }

                inst["output"] = "wireframe";
                inst["encoding"] = "rgb8";
                inst["data"] = Convert.ToBase64String(rgb);
                inst["png"] = Convert.ToBase64String(Formats.PngImage.Encode(rgb, w, h));
                return inst;
            }

            // field:<quantity> — the seen object's value at each pixel (float32, NaN where no object)
            string quantity = kind.Substring("field:".Length);
            if (quantity != "temperature" && quantity != "speed") throw ApiException.BadParam("output", "field:temperature or field:speed");
            var physics = (R as WorldRunner)?.Physics;
            var valueOf = new Dictionary<int, double>();
            foreach (var kv in objects)
            {
                double v = double.NaN;
                if (quantity == "temperature") v = physics?.ThermalDetail(kv.Value)?.SurfaceMean ?? physics?.TemperatureOf(kv.Value) ?? double.NaN;
                else if (R.TryGetBody(kv.Value, out var b)) v = b.Velocity.Length;
                valueOf[kv.Key] = v;
            }

            var values = new float[w * h];
            for (int i = 0; i < w * h; i++) values[i] = valueOf.TryGetValue(Id(i), out double v) ? (float)v : float.NaN;
            var vb = new byte[values.Length * 4];
            Buffer.BlockCopy(values, 0, vb, 0, vb.Length);
            inst["output"] = kind;
            inst["encoding"] = "32FC1";
            inst["unit"] = quantity == "temperature" ? "°C" : "m/s";
            inst["data"] = Convert.ToBase64String(vb);
            return inst;
        }

        /// <summary>
        /// [bas-isik] A picture's style: real, its materials, sun, sky and reflections (<see cref="RealLook"/>) by its seed, or
        /// flat, one colour a body under one light (null). Unasked, a colour picture is real; one whose colours are numbers
        /// (an overlay) or drawn from a seed (a dataset's) is flat, and so is every other output: [arac-resmi] asked real, a mask or
        /// a depth is of the shapes the real picture shows, where a flat one is of the bodies the physics holds the parts by.
        /// </summary>
        /// <param name="painted">Its colours tell something else than what the parts look like.</param>
        private static int? RealOf(JsonObject? p, CameraOutput output, bool painted)
        {
            if (!Lifelike(p, painted || output != CameraOutput.Rgb)) return null;
            if (output is not (CameraOutput.Rgb or CameraOutput.Depth or CameraOutput.Segmentation or CameraOutput.Instance or CameraOutput.Points or CameraOutput.Normal))
                throw ApiException.BadParam("style", "real is of rgb, depth, segmentation, instance, points and normal");
            return J.Int(p, "seed") ?? 1;
        }

        /// <summary>[bas-gpu] Where a picture's rays are followed: the card or the CPU as asked, or as the settings say (null).</summary>
        private static Compute.ComputeDevice? DeviceOf(JsonObject? p)
        {
            switch (J.Str(p, "device"))
            {
                case null or "auto":
                    return null;
                case "cpu":
                    return Compute.ComputeDevice.Cpu;
                case "gpu":
                    if (Mechanics.SceneRaysGpu.Shared(Compute.ComputeDevice.Gpu) == null) throw ApiException.BadParam("device", "no GPU: " + Compute.GpuCompute.LastProblem);
                    return Compute.ComputeDevice.Gpu;
                default:
                    throw ApiException.BadParam("device", "one of auto | cpu | gpu");
            }
        }

        /// <summary>[arac-resmi] Whether the parts are asked for as they look, or by the bodies the physics holds them by.</summary>
        /// <param name="flat">What it is unasked.</param>
        private static bool Lifelike(JsonObject? p, bool flat) => (J.Str(p, "style") ?? (flat ? "flat" : "real")) switch
        {
            "flat" => false,
            "real" => true,
            _ => throw ApiException.BadParam("style", "flat | real")
        };

        /// <summary>[ai-katman] The render queue's: the layers as they were when its pictures were asked for.</summary>
        [ThreadStatic] private static PhysicsLayers? _layersOn;

        /// <summary>[ai-katman] The layers a picture asks for, read from the world now; null for none.</summary>
        private PhysicsLayers? LayersOf(SimRunner r, JsonObject? p, CameraOutput output)
        {
            if (J.Get(p, "layers") == null)
            {
                if (J.Get(p, "layer_objects") != null) throw ApiException.BadParam("layer_objects", "whose layers are drawn: goes with layers");
                return null;
            }

            var kinds = J.StrList(p, "layers");
            foreach (string k in kinds)
                if (!PhysicsLayers.Kinds.Contains(k)) throw ApiException.BadParam("layers", "a list of " + string.Join(" | ", PhysicsLayers.Kinds));
            if (kinds.Count == 0) return null;
            if (output != CameraOutput.Rgb) throw ApiException.BadParam("layers", "drawn over a colour picture (output rgb)");
            if (!(r is WorldRunner w) || w.Physics == null) throw new ApiException(ApiException.Unsupported, "layers need a world", "unsupported", "layers");
            if ((J.Num(p, "exploded", 0, 1) ?? 0) > 0) throw ApiException.BadParam("layers", "not over an exploded picture: its parts are not where the forces are");
            var of = J.StrList(p, "layer_objects");
            return PhysicsLayers.Gather(w, kinds, of.Count > 0 ? new HashSet<string>(of.Select(x => ObjectId(x)), StringComparer.OrdinalIgnoreCase) : null);
        }

        private JsonNode RenderFrame(JsonObject? p)
        {
            SimRunner r = _renderOn ?? R;   // [kaynak-yonetimi] the render queue draws its frozen scene
            // [render-kamera-kalan] an exploded picture: a copy of the scene with the parts moved apart, the run's bodies untouched
            using var exploded = ExplodedScene(r, J.Num(p, "exploded", 0, 1) ?? 0);
            if (exploded != null) r = exploded;
            int w = J.Int(p, "width") ?? 320, h = J.Int(p, "height") ?? 240;
            if (w < 8 || w > 4096) throw ApiException.BadParam("width", "must be within 8 … 4096");
            if (h < 8 || h > 4096) throw ApiException.BadParam("height", "must be within 8 … 4096");
            double fov = FovOf(p) ?? 60;   // [render-kamera] an angle, or a focal length on a sensor
            // [d11-9][d11-3] colour, depth, the class or the object of each pixel, or the points seen ("depth": true as before)
            string kind = J.Str(p, "output") ?? (J.Bool(p, "depth", false) ? "depth" : "rgb");
            if (kind is "flow" or "visibility" or "wireframe" || kind.StartsWith("field:", StringComparison.Ordinal)) return RenderDerived(p!, kind);
            var output = kind switch
            {
                "rgb" => CameraOutput.Rgb, "depth" => CameraOutput.Depth, "segmentation" => CameraOutput.Segmentation,
                "instance" => CameraOutput.Instance, "points" => CameraOutput.Points,
                "normal" => CameraOutput.Normal, "material" => CameraOutput.Material, "motion" => CameraOutput.Motion,   // [ai-goruntu-kanallari]
                _ => throw ApiException.BadParam("output", "one of rgb | depth | segmentation | instance | points | normal | material | motion | flow | visibility | wireframe | field:temperature | field:speed")
            };
            int samples = SamplesOf(p, w, h, output);   // [render-kamera] within 64 MB, 1, 4 or 16 rays a pixel
            string overlay = J.Str(p, "overlay") ?? "none";
            if (overlay != "none" && overlay != "temperature" && overlay != "stress")   // [analiz-katmanlari] the others are read of an analysis
                throw OverlayKinds.Contains(overlay) ? new ApiException(ApiException.Unsupported, "the '" + overlay + "' overlay is read of an analysis: analysis.run, then analysis.frame {overlay: '" + overlay + "'}", "unsupported", "overlay") : UnknownOverlay(overlay, "overlay");

            // what to look at: an object, a point, or the whole scene
            var (centre, radius) = SceneBounds(r);
            Vec3 target;
            if (J.Str(p, "object") is { } key)
            {
                string id = ObjectId(key);
                if (!r.TryGetBody(id, out var s)) throw ApiException.Missing("body", key);
                target = s.Position;
                if (r is not VehicleRunner || id != VehicleRunner.VehicleId) radius = Math.Max(0.05, radius * 0.35);
            }
            else target = J.Vec(p, "target", 1e4) ?? centre;

            double distance = Math.Max(0.15, radius / Math.Sin(fov * Math.PI / 360) * 1.15);
            var eye = J.Vec(p, "eye", 1e4) ?? target + new Vec3(-0.62, -0.55, 0.56).Normalized() * distance;
            // [render-kamera] a kept camera, a standard view, the projection
            var cam = CameraOf(r, p, eye, target, fov, radius, J.Get(p, "eye") != null);
            (eye, target, fov) = (cam.Eye, cam.Target, cam.Fov);
            if ((target - eye).Length < 1e-6) throw ApiException.BadParam("eye", "must not be the target");
            double max = J.Num(p, "range_max", 0.1, 1e4) ?? Math.Max(20, (target - eye).Length * 4 + (cam.OrthoHeight > 0 ? 2 * radius : 0));

            Func<SceneBody?, (double R, double G, double B)?>? tint = null;
            JsonObject? scale = null;
            if (overlay != "none")
            {
                if (!(r is WorldRunner world) || world.Physics == null) throw new ApiException(ApiException.Unsupported, "overlays need a world", "unsupported", "overlay");
                var physics = world.Physics;
                var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var o in world.World.Objects)
                {
                    if (overlay == "temperature") values[o.Id] = physics.TemperatureOf(o.Id);
                    else if (physics.FlexStateOf(o.Id) is { } f && f.Yield > 0) values[o.Id] = f.EquivalentStress / f.Yield;   // share of the yield
                }

                double low = overlay == "temperature" ? Math.Min(world.World.Environment.AmbientC, values.Values.DefaultIfEmpty(0).Min()) : 0;
                double high = overlay == "temperature" ? Math.Max(low + 1, values.Values.DefaultIfEmpty(low + 1).Max()) : 1;
                scale = new JsonObject { ["low"] = J.N(low), ["high"] = J.N(high), ["unit"] = overlay == "temperature" ? "°C" : "of yield" };
                tint = body =>
                {
                    var o = world.ObjectOf(body);
                    if (o == null || !values.TryGetValue(o.Id, out double v)) return overlay == "stress" ? (0.5, 0.5, 0.52) : null;   // stress: what carries none is grey
                    return Heat((v - low) / (high - low));
                };
            }

            // [d11-11] a dataset's variety: each object in a colour drawn from a seed (in place of textures, which the ray
            // camera has none of), the light from another side, brighter or darker
            if (tint == null && J.Int(p, "colour_seed") is int colourSeed && r is WorldRunner coloured)
                tint = body => coloured.ObjectOf(body) is { } o ? SeededColour(o.Id, colourSeed) : null;
            var light = J.Vec(p, "light", 1e6);
            if (light is { } l && l.Length < 1e-9) throw ApiException.BadParam("light", "a direction, not [0, 0, 0]");
            double exposure = J.Num(p, "exposure", 0.05, 20) ?? 1;
            int k = samples == 16 ? 4 : samples == 4 ? 2 : 1;
            var (section, ghosts, ghostAlpha, transparent, crop) = PictureOptions(p, output, w, h);
            var layers = _layersOn ?? LayersOf(r, p, output);   // [ai-katman]
            var hidden = HiddenOf(p);
            var look = LookAt(eye, target);
            int? real = RealOf(p, output, painted: tint != null);
            var device = DeviceOf(p);
            var reading = RayCamera.Render(r, eye, look, w * k, h * k, fov, max, output, null, "render", tint, J.Bool(p, "shadows", false), light, exposure,
                default, cam.OrthoHeight, hidden, section, gpu: true, real: real, device: device);
            if (ghosts != null)
            {
                // [render-kamera] the see-through objects: the picture without them, the picture with them laid over it
                var without = new HashSet<string>(hidden ?? (IEnumerable<string>)Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                without.UnionWith(ghosts);
                var behind = RayCamera.Render(r, eye, look, w * k, h * k, fov, max, output, null, "render", tint, J.Bool(p, "shadows", false), light, exposure,
                    default, cam.OrthoHeight, without, section, gpu: true, real: real, device: device);
                Blend(reading, behind, ghostAlpha);
                reading["ghost"] = J.Strs(ghosts);
            }

            if (J.Bool(p, "shadow", false))
            {
                // [ikiz-ros-canli] the real robot's live shadow over the picture, see-through
                if (output != CameraOutput.Rgb) throw ApiException.BadParam("shadow", "the live shadow is drawn in a colour picture (output rgb)");
                DrawShadow(reading, r, eye, look, w * k, h * k, fov, max, light, exposure, cam.OrthoHeight, section, J.Num(p, "shadow_alpha", 0, 1) ?? 0.45);
            }

            if (transparent)
            {
                // [render-kamera] what is no object (the sky, the floor) clear: the objects' picture by its own id
                var ids = RayCamera.Render(r, eye, look, w * k, h * k, fov, max, CameraOutput.Instance, null, "render", null, false, null, 1,
                    default, cam.OrthoHeight, hidden, section, gpu: true, real: real);   // [arac-resmi] of the shapes in the picture: wheels and fine parts were cut away
                WithAlpha(reading, Convert.FromBase64String((string)ids["data"]!));
            }

            if (k > 1) Downsample(reading, w, h, k);
            if (output == CameraOutput.Normal && reading["data"] is JsonValue nd)
            {
                var nb = Convert.FromBase64String(nd.GetValue<string>());
                int pw = (int)reading["width"]!, ph = (int)reading["height"]!;
                var rgb = new byte[pw * ph * 3];
                for (int i = 0; i < pw * ph && 12 * i + 11 < nb.Length; i++)
                    for (int ch = 0; ch < 3; ch++)
                    {
                        float v = BitConverter.ToSingle(nb, 12 * i + 4 * ch);
                        rgb[3 * i + ch] = float.IsFinite(v) ? (byte)Math.Round(255 * (v + 1) / 2) : (byte)0;
                    }

                reading["png"] = Convert.ToBase64String(Formats.PngImage.Encode(rgb, pw, ph));   // [ai-goruntu-kanallari] (n + 1) / 2 as RGB
            }
            if (layers != null)
            {
                // [ai-katman] over the picture as it is, through its own camera; what is behind a body fainter
                var depthBytes = Convert.FromBase64String((string)RayCamera.Render(r, eye, look, w, h, fov, max, CameraOutput.Depth, null, "render", null, false, null, 1,
                    default, cam.OrthoHeight, hidden, section, gpu: true)["data"]!);
                var depth = new float[w * h];
                Buffer.BlockCopy(depthBytes, 0, depth, 0, Math.Min(depthBytes.Length, 4 * w * h));
                var drawn = Convert.FromBase64String((string)reading["data"]!);
                double away = (target - eye).Length;
                var paint = new LayerPainter(drawn, drawn.Length / (w * h), w, h, eye, look, fov, cam.OrthoHeight, depth, away);
                reading["layers"] = layers.Draw(paint, away, Math.Min(w, h), J.Num(p, "arrow_scale", 1e-9, 1e3), J.Bool(p, "labels", true), crop is { } cut0 ? (cut0.X, cut0.Y) : (0, 0));
                reading["data"] = Convert.ToBase64String(drawn);
            }

            if (crop is { } c) Crop(reading, c.X, c.Y, c.W, c.H);
            if (transparent) reading["png"] = Convert.ToBase64String(Formats.PngImage.Encode(Convert.FromBase64String((string)reading["data"]!), (int)reading["width"]!, (int)reading["height"]!, 4));
            if (section is { } cut) reading["section"] = new JsonObject { ["point"] = J.V(cut.Point), ["normal"] = J.V(cut.Normal) };
            if (J.Str(p, "camera") is { } named) reading["camera"] = named;
            if (output == CameraOutput.Rgb) reading["style"] = real != null ? "real" : "flat";
            reading["fov_deg"] = J.N(fov);
            reading["eye"] = J.V(eye);
            reading["target"] = J.V(target);
            reading["time"] = J.N(r.Time);
            if (scale != null)
            {
                reading["overlay"] = overlay;
                reading["scale"] = scale;
            }

            return reading;
        }

        /// <summary>[d11-11] An object's colour for a seed: the same object, the same seed, the same colour (a stable hash, not .NET's).</summary>
        private static (double R, double G, double B) SeededColour(string id, int seed)
        {
            uint hash = 2166136261;
            foreach (char c in id + "#" + seed.ToString(System.Globalization.CultureInfo.InvariantCulture)) hash = (hash ^ c) * 16777619;
            // the low bits of an FNV hash hardly change between "O1" and "O2": mixed (MurmurHash3's finish), the objects of one
            // picture get hues apart, not one family of pinks
            hash ^= hash >> 16;
            hash *= 0x85ebca6b;
            hash ^= hash >> 13;
            hash *= 0xc2b2ae35;
            hash ^= hash >> 16;
            double hue = (hash % 3600) / 10.0, sat = 0.35 + ((hash >> 12) % 50) / 100.0, val = 0.45 + ((hash >> 20) % 50) / 100.0;
            double cc = val * sat, x = cc * (1 - Math.Abs(hue / 60 % 2 - 1)), m = val - cc;
            var (r, g, b) = hue < 60 ? (cc, x, 0.0) : hue < 120 ? (x, cc, 0.0) : hue < 180 ? (0.0, cc, x) : hue < 240 ? (0.0, x, cc) : hue < 300 ? (x, 0.0, cc) : (cc, 0.0, x);
            return (r + m, g + m, b + m);
        }

        /// <summary>The middle of every body there is and how far the farthest is from it (m).</summary>
        private static (Vec3 Centre, double Radius) SceneBounds(SimRunner r)
        {
            var points = new List<Vec3>();
            var ids = r is WorldRunner w ? w.World.Objects.Select(o => o.Id) : new[] { "vehicle" };
            foreach (var id in ids)
            {
                if (r.TryGetBody(id, out var s) && double.IsFinite(s.Position.X))
                {
                    points.Add(s.Position);
                    continue;
                }

                // [basliksiz-render-kumas] a cloth where its particles are, a fixed one (a table, a lake) where it stands
                if (r is not WorldRunner wr || wr.World.Find(id) is not { } o) continue;
                if (wr.Physics?.ClothOf(id) is { } sheet && sheet.Positions.Count > 0)
                    points.Add(new Vec3(sheet.Positions.Average(x => x.X), sheet.Positions.Average(x => x.Y), sheet.Positions.Average(x => x.Z)));
                else
                    points.Add(new Vec3(o.Pose.X, o.Pose.Y, o.Pose.Z));
            }
            if (points.Count == 0) return (Vec3.Zero, 0.5);
            var c = new Vec3(points.Average(x => x.X), points.Average(x => x.Y), points.Average(x => x.Z));
            double radius = Math.Max(0.1, points.Max(x => (x - c).Length) + 0.05);

            // the bodies by their own size, not their middles alone (a pendulum's top beam stuck out of its picture); a floor or
            // a wall much larger than what stands on it does not set the view
            var box = Aabb.Empty;
            foreach (var id in ids)
                foreach (var b in r is WorldRunner wp ? wp.Physics?.BodiesOf(id) ?? Array.Empty<SceneBody>() : Array.Empty<SceneBody>())
                {
                    var of = BoundsOf(b);
                    if (!of.IsEmpty && double.IsFinite(of.Size.Length) && (!b.IsStatic || of.Size.Length < 3 * radius)) box = Union(box, of);
                }

            if (r is VehicleRunner { Mechanics: { } m })   // [arac-resmi] the whole vehicle: the picture stood inside it
            {
                foreach (var s in r.VisualSurfaces(true)) box = Union(box, s.Bounds);
                foreach (var l in m.Links) box = Union(box, BoundsOf(l.Body));
            }

            if (box.IsEmpty) return (c, radius);
            foreach (var p in points) box = Union(box, new Aabb(p, p));
            return ((box.Min + box.Max) * 0.5, Math.Max(0.05, box.Size.Length / 2));
        }

        /// <summary>The camera's turn that looks from <paramref name="eye"/> at <paramref name="target"/> with +z up (its +x forward, +y left).</summary>
        private static Quat LookAt(Vec3 eye, Vec3 target)
        {
            var x = (target - eye).Normalized();
            var up = Math.Abs(x.Z) > 0.999 ? Vec3.UnitY : Vec3.UnitZ;
            var y = up.Cross(x).Normalized();
            var z = x.Cross(y);
            // the rotation whose columns are x, y, z (m[i][0] = x_i, m[i][1] = y_i, m[i][2] = z_i), as a quaternion
            double m00 = x.X, m01 = y.X, m02 = z.X, m10 = x.Y, m11 = y.Y, m12 = z.Y, m20 = x.Z, m21 = y.Z, m22 = z.Z;
            double trace = m00 + m11 + m22;
            if (trace > 0)
            {
                double s = Math.Sqrt(trace + 1) * 2;
                return new Quat(0.25 * s, (m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s);
            }

            if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1 + m00 - m11 - m22) * 2;
                return new Quat((m21 - m12) / s, 0.25 * s, (m01 + m10) / s, (m02 + m20) / s);
            }

            if (m11 > m22)
            {
                double s = Math.Sqrt(1 + m11 - m00 - m22) * 2;
                return new Quat((m02 - m20) / s, (m01 + m10) / s, 0.25 * s, (m12 + m21) / s);
            }

            double t = Math.Sqrt(1 + m22 - m00 - m11) * 2;
            return new Quat((m10 - m01) / t, (m02 + m20) / t, (m12 + m21) / t, 0.25 * t);
        }

        /// <summary>Blue, cyan, green, yellow, red for 0 … 1 (outside the range held at its ends).</summary>
        private static (double R, double G, double B) Heat(double f)
        {
            f = double.IsNaN(f) ? 0 : Math.Max(0, Math.Min(1, f));
            (double, double, double)[] stops = { (0.10, 0.25, 0.85), (0.10, 0.75, 0.85), (0.20, 0.75, 0.25), (0.95, 0.85, 0.15), (0.90, 0.15, 0.10) };
            double x = f * (stops.Length - 1);
            int i = Math.Min(stops.Length - 2, (int)Math.Floor(x));
            double u = x - i;
            var (r0, g0, b0) = stops[i];
            var (r1, g1, b1) = stops[i + 1];
            return (r0 + (r1 - r0) * u, g0 + (g1 - g0) * u, b0 + (b1 - b0) * u);
        }
    }
}
