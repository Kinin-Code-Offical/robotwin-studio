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
            Add("render.frame", "{eye?[x,y,z], target?[x,y,z] | object?, width=320, height=240, fov_deg=60, output?: rgb|depth|segmentation|instance|points, overlay?: temperature|stress, range_max?} → kamera okuması", RenderFrame);
        }

        private JsonNode RenderFrame(JsonObject? p)
        {
            var r = R;
            int w = J.Int(p, "width") ?? 320, h = J.Int(p, "height") ?? 240;
            if (w < 8 || w > 1280) throw ApiException.BadParam("width", "must be within 8 … 1280");
            if (h < 8 || h > 960) throw ApiException.BadParam("height", "must be within 8 … 960");
            double fov = J.Num(p, "fov_deg", 5, 170) ?? 60;
            // [d11-9][d11-3] colour, depth, the class or the object of each pixel, or the points seen ("depth": true as before)
            string kind = J.Str(p, "output") ?? (J.Bool(p, "depth", false) ? "depth" : "rgb");
            var output = kind switch
            {
                "rgb" => CameraOutput.Rgb, "depth" => CameraOutput.Depth, "segmentation" => CameraOutput.Segmentation,
                "instance" => CameraOutput.Instance, "points" => CameraOutput.Points,
                _ => throw ApiException.BadParam("output", "one of rgb | depth | segmentation | instance | points")
            };
            string overlay = J.Str(p, "overlay") ?? "none";
            if (overlay != "none" && overlay != "temperature" && overlay != "stress") throw ApiException.BadParam("overlay", "one of none | temperature | stress");

            // what to look at: an object, a point, or the whole scene
            var (centre, radius) = SceneBounds(r);
            Vec3 target;
            if (J.Str(p, "object") is { } key)
            {
                string id = ObjectId(key);
                if (!r.TryGetBody(id, out var s)) throw ApiException.Missing("body", key);
                target = s.Position;
                radius = Math.Max(0.05, radius * 0.35);
            }
            else target = J.Vec(p, "target", 1e4) ?? centre;

            double distance = Math.Max(0.15, radius / Math.Sin(fov * Math.PI / 360) * 1.15);
            var eye = J.Vec(p, "eye", 1e4) ?? target + new Vec3(-0.62, -0.55, 0.56).Normalized() * distance;
            if ((target - eye).Length < 1e-6) throw ApiException.BadParam("eye", "must not be the target");
            double max = J.Num(p, "range_max", 0.1, 1e4) ?? Math.Max(20, (target - eye).Length * 4);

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

            var reading = RayCamera.Render(r, eye, LookAt(eye, target), w, h, fov, max, output, null, "render", tint);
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

        /// <summary>The middle of every body there is and how far the farthest is from it (m).</summary>
        private static (Vec3 Centre, double Radius) SceneBounds(SimRunner r)
        {
            var points = new List<Vec3>();
            var ids = r is WorldRunner w ? w.World.Objects.Select(o => o.Id) : new[] { "vehicle" };
            foreach (var id in ids)
                if (r.TryGetBody(id, out var s) && double.IsFinite(s.Position.X)) points.Add(s.Position);
            if (points.Count == 0) return (Vec3.Zero, 0.5);
            var c = new Vec3(points.Average(x => x.X), points.Average(x => x.Y), points.Average(x => x.Z));
            return (c, Math.Max(0.1, points.Max(x => (x - c).Length) + 0.05));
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
