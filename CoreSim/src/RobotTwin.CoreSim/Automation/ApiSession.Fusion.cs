using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [fuzyon-ekf] GPS and IMU fused by an extended Kalman filter while the world runs: the IMU's yaw rate and forward
    /// acceleration predict, GPS fixes (and an odometer's speed, an attitude heading) correct. The estimate is set against the
    /// GPS antenna's true place at every step; a GPS outage shows the error and the filter's own σ growing, then falling.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddFusionMethods()
        {
            Add("fusion.slam", "{lidar (a LiDAR on an object), drive?: {path: [[x, y], …], speed=0.3} (the object moved along it; else the world runs duration_s), duration_s=10, rate_hz=10, resolution_m=0.05, particles=30, beams=90, odom_noise=0.02, extent_m=12, path? (.pgm)} → {map_error_m, map_error_p95_m, occupied_cells, pose_rms_m, final_pose_error_m, scans, map{width, height, resolution_m, origin}} — 2D SLAM from the LiDAR and the odometry (a particle filter on an occupancy grid), the map against the world's solids", FusionSlam);
            Add("fusion.ekf", "{imu, gps, odom?, duration_s=10, rate_hz=100, gps_hz=5, gps_sigma? (the sensor's noise, else 1 m), heading=true, gps_outage?: [t0, t1], path? (.csv)} → {rms_m, max_m, outage{start, end, error_at_end_m, sigma_at_end_m, error_1s_after_m}?, final_sigma_m, biases{gyro, accel}, track{t[], est[[x,y]], truth[[x,y]], sigma[]}} — runs the world and fuses its GPS and IMU (and odometer) with an extended Kalman filter, against the true place", FusionEkf);
        }

        private JsonNode FusionSlam(JsonObject? p)
        {
            var r = R as WorldRunner ?? throw new ApiException(ApiException.Unsupported, "SLAM needs a world", "unsupported", null);
            var lidar = r.Sensors.Get(J.ReqStr(p, "lidar")) as MountedSensor ?? throw ApiException.BadParam("lidar", "a LiDAR sensor");
            if (lidar.Type != "lidar") throw ApiException.BadParam("lidar", "a LiDAR sensor (this one is " + lidar.Type + ")");
            string carrier = lidar.Spec.Object ?? throw ApiException.BadParam("lidar", "a LiDAR on an object (sensor.add {object})");
            double rate = J.Num(p, "rate_hz", 0.5, 200) ?? 10, res = J.Num(p, "resolution_m", 0.005, 1) ?? 0.05, noise = J.Num(p, "odom_noise", 0, 1) ?? 0.02;
            int particles = (int)(J.Num(p, "particles", 1, 2000) ?? 30), beams = (int)(J.Num(p, "beams", 8, 4096) ?? 90);
            double extent = J.Num(p, "extent_m", 1, 200) ?? 12;
            string? pgm = J.Str(p, "path") is { } pp ? SafePath(pp, ".pgm") : null;

            // the carrier driven along the waypoints at a speed, facing where it goes; or the world left to run for duration_s
            var waypoints = new List<Vec3>();
            double speed = 0.3, duration = J.Num(p, "duration_s", 0.1, 3600) ?? 10;
            if (J.Get(p, "drive") is JsonObject drive)
            {
                speed = J.Num(drive, "speed", 0.01, 50) ?? 0.3;
                foreach (var w in drive["path"] as JsonArray ?? new JsonArray())
                    if (w is JsonArray xy && xy.Count >= 2) waypoints.Add(new Vec3((double)xy[0]!, (double)xy[1]!, 0));
                if (waypoints.Count < 2) throw ApiException.BadParam("drive", "path: two waypoints or more [[x, y], …]");
            }

            if (!r.TryGetBody(carrier, out var start)) throw ApiException.Missing("object", carrier);
            double z = start.Position.Z;
            var route = new List<(Vec3 P, double Yaw)>();
            if (waypoints.Count >= 2)
            {
                double step = speed / rate;
                for (int k = 0; k + 1 < waypoints.Count; k++)
                {
                    var a0 = waypoints[k];
                    var d = waypoints[k + 1] - a0;
                    double len = Math.Sqrt(d.X * d.X + d.Y * d.Y), yaw = Math.Atan2(d.Y, d.X);
                    for (double s0 = 0; s0 < len; s0 += step) route.Add((new Vec3(a0.X + d.X * s0 / len, a0.Y + d.Y * s0 / len, z), yaw));
                }

                route.Add((new Vec3(waypoints[waypoints.Count - 1].X, waypoints[waypoints.Count - 1].Y, z), route[route.Count - 1].Yaw));
            }

            double Yaw(Quat q) => q.ToEuler().Yaw;
            var odomRng = new Random(r.Seed + 17);
            double Gauss()
            {
                double u1 = 1 - odomRng.NextDouble(), u2 = odomRng.NextDouble();
                return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            }

            (Vec3 P, double Yaw) Truth()
            {
                // [slam-montaj] the LiDAR's own pose, where its beams start: taken for its carrier's, a LiDAR mounted ahead of the
                // robot's middle drew every wall off by its lever arm, another way at each heading
                r.TryGetBody(carrier, out var b);
                return (b.Position + b.Orientation.Rotate(lidar.Spec.Offset), Yaw(b.Orientation * lidar.Spec.Rotation));
            }

            if (route.Count > 0) r.SetPose(carrier, route[0].P, Quat.FromAxisAngle(new Vec3(0, 0, 1), route[0].Yaw), true);
            r.Step(1e-3);
            var t0 = Truth();
            var slam = new GridSlam(t0.P.X, t0.P.Y, t0.Yaw, res, extent, particles, r.Seed + 1);
            double sq = 0, last = 0;
            int n = 0;
            var prev = t0;
            int steps = route.Count > 0 ? route.Count : (int)Math.Round(duration * rate);
            for (int k = 0; k < steps; k++)
            {
                if (route.Count > 0) r.SetPose(carrier, route[k].P, Quat.FromAxisAngle(new Vec3(0, 0, 1), route[k].Yaw), true);
                r.Step(1 / rate);
                var now = Truth();
                // the odometry: the true motion in the old pose's frame, with noise in proportion
                var dw = now.P - prev.P;
                double c = Math.Cos(prev.Yaw), sn = Math.Sin(prev.Yaw);
                double fwd = c * dw.X + sn * dw.Y, side = -sn * dw.X + c * dw.Y, turn = Ekf2D.Wrap(now.Yaw - prev.Yaw);
                double dist = Math.Sqrt(fwd * fwd + side * side);
                slam.Move(fwd + Gauss() * noise * dist, side + Gauss() * noise * dist, turn + Gauss() * noise * (Math.Abs(turn) + dist));
                prev = now;
                var scan = lidar.Read();
                if (!(bool)(scan["valid"] ?? false)) continue;
                double amin = (double)scan["angle_min"]!, inc = (double)scan["angle_increment"]!, rmax = (double)scan["range_max"]!;
                var ranges = (JsonArray)scan["ranges"]!;
                int stride = Math.Max(1, ranges.Count / beams);
                var beamsList = new List<(double, double)>();
                for (int i = 0; i < ranges.Count; i += stride)
                    beamsList.Add((amin + i * inc, ranges[i] is JsonValue v && v.TryGetValue(out double rr) && double.IsFinite(rr) ? rr : double.PositiveInfinity));
                slam.Observe(beamsList, rmax, k > 0);
                var est = slam.Pose;
                double e = Math.Sqrt((est.X - now.P.X) * (est.X - now.P.X) + (est.Y - now.P.Y) * (est.Y - now.P.Y));
                sq += e * e;
                n++;
                last = e;
            }

            // the map against the world: each occupied cell's distance to the nearest solid at the sensor's height (the ground left
            // out: horizontal rays round the cell; inside a solid, nought)
            var scene = r.Physics!.Scene;
            var robot = r.Physics.BodiesOf(carrier).FirstOrDefault();
            double height = Truth().P.Z;
            var dists = new List<double>();
            foreach (var (x, y) in slam.OccupiedCells())
            {
                var q = new Vec3(x, y, height);
                if (scene.IsInsideSolid(q, 0, robot))
                {
                    dists.Add(0);
                    continue;
                }

                double best = 0.5;
                for (int k = 0; k < 32; k++)
                {
                    double ang = 2 * Math.PI * k / 32;
                    if (scene.Raycast(q, new Vec3(Math.Cos(ang), Math.Sin(ang), 0), best, out var hit, b => b != robot, ground: false)) best = Math.Min(best, hit.Distance);
                }

                dists.Add(best);
            }

            if (pgm != null)
            {
                var head = System.Text.Encoding.ASCII.GetBytes("P5\n# RobotWin SLAM map, " + res.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " m a cell\n" + slam.Size + " " + slam.Size + "\n255\n");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pgm))!);
                File.WriteAllBytes(pgm, head.Concat(slam.Grey()).ToArray());
            }

            return new JsonObject
            {
                ["map_error_m"] = J.N(dists.Count > 0 ? dists.Average() : double.NaN),
                ["map_error_p95_m"] = J.N(dists.Count > 0 ? ExperimentSampling.Percentile(dists.OrderBy(x => x).ToList(), 0.95) : double.NaN),
                ["occupied_cells"] = dists.Count,
                ["pose_rms_m"] = J.N(n > 0 ? Math.Sqrt(sq / n) : double.NaN),
                ["final_pose_error_m"] = J.N(last),
                ["scans"] = n,
                ["map"] = new JsonObject { ["width"] = slam.Size, ["height"] = slam.Size, ["resolution_m"] = res, ["origin"] = new JsonArray(J.N(slam.OriginX), J.N(slam.OriginY)) },
                ["path"] = pgm
            };
        }

        private JsonNode FusionEkf(JsonObject? p)
        {
            var r = R;
            var imu = r.Sensors.Get(J.ReqStr(p, "imu")) as MountedSensor ?? throw ApiException.BadParam("imu", "an IMU sensor");
            var gps = r.Sensors.Get(J.ReqStr(p, "gps")) as MountedSensor ?? throw ApiException.BadParam("gps", "a GPS sensor");
            MountedSensor? odom = J.Str(p, "odom") is { } on ? r.Sensors.Get(on) as MountedSensor : null;
            if (imu.Type != "imu") throw ApiException.BadParam("imu", "an IMU sensor (this one is " + imu.Type + ")");
            if (gps.Type != "gps") throw ApiException.BadParam("gps", "a GPS sensor (this one is " + gps.Type + ")");
            double duration = J.Num(p, "duration_s", 0.01, 3600) ?? 10, rate = J.Num(p, "rate_hz", 1, 2000) ?? 100, gpsHz = J.Num(p, "gps_hz", 0.1, 100) ?? 5;
            double gpsSigma = J.Num(p, "gps_sigma", 1e-4, 100) ?? (gps.Spec.Num("noise", 0) > 0 ? gps.Spec.Num("noise", 0) : 1.0);
            bool heading = J.Bool(p, "heading", true);
            double outageStart = double.NaN, outageEnd = double.NaN;
            if (J.Get(p, "gps_outage") is JsonArray oa && oa.Count == 2)
            {
                outageStart = (double)oa[0]!;
                outageEnd = (double)oa[1]!;
                if (!(outageEnd > outageStart)) throw ApiException.BadParam("gps_outage", "[start, end] with end after start");
            }

            string? csv = J.Str(p, "path") is { } path ? SafePath(path, ".csv") : null;
            static (double X, double Y) Xy(JsonObject o, string key)
            {
                var a = (JsonArray)o[key]!;
                return ((double)a[0]!, (double)a[1]!);
            }

            var first = gps.ReadTruth();
            if (!(bool)(first["valid"] ?? false)) throw new ApiException(ApiException.Unsupported, "the GPS has no fix", "no_fix", "gps");
            var fix0 = gps.Read();
            var (gx0, gy0) = Xy(fix0, "position_enu");
            double yaw0 = (double)((JsonArray)imu.Read()["rpy"]!)[2]!;
            var ekf = new Ekf2D(gx0, gy0, yaw0, gpsSigma, 0.05)
            {
                GyroNoise = Math.Max(1e-4, imu.Spec.Num("gyro_noise", 0) * 2 + 0.002),
                AccelNoise = Math.Max(1e-3, imu.Spec.Num("accel_noise", 0) * 2 + 0.05)
            };

            double dt = 1 / rate, t0 = r.Time, nextGps = 1 / gpsHz, nextHeading = 0.1;
            var ts = new List<double>();
            var est = new List<(double, double)>();
            var truth = new List<(double, double)>();
            var sig = new List<double>();
            double sq = 0, worst = 0;
            int n = 0;
            double errEnd = double.NaN, sigEnd = double.NaN, errAfter = double.NaN;
            int steps = (int)Math.Round(duration * rate);
            for (int k = 1; k <= steps; k++)
            {
                r.Step(dt);
                double t = r.Time - t0;
                var ir = imu.Read();
                if ((bool)(ir["valid"] ?? false))
                {
                    var w = (JsonArray)ir["angular_velocity"]!;
                    var a = (JsonArray)ir["linear_acceleration"]!;
                    ekf.Predict((double)w[2]!, (double)a[0]!, dt);
                    if (heading && t >= nextHeading - 1e-9)
                    {
                        ekf.UpdateHeading((double)((JsonArray)ir["rpy"]!)[2]!, 0.02);
                        nextHeading += 0.1;
                    }
                }

                bool outage = t >= outageStart && t < outageEnd;
                if (t >= nextGps - 1e-9)
                {
                    nextGps += 1 / gpsHz;
                    if (!outage)
                    {
                        var g = gps.Read();
                        if ((bool)(g["valid"] ?? false))
                        {
                            var (x, y) = Xy(g, "position_enu");
                            ekf.UpdatePosition(x, y, gpsSigma);
                        }
                    }
                }

                if (odom != null)
                {
                    var o = odom.Read();
                    if ((bool)(o["valid"] ?? false) && o["linear_velocity"] is JsonArray lv) ekf.UpdateSpeed((double)lv[0]!, 0.05);
                }

                var tr = gps.ReadTruth();
                var (tx, ty) = Xy(tr, "position_enu");
                double e = Math.Sqrt((ekf.X[0] - tx) * (ekf.X[0] - tx) + (ekf.X[1] - ty) * (ekf.X[1] - ty));
                sq += e * e;
                n++;
                worst = Math.Max(worst, e);
                if (!double.IsNaN(outageEnd))
                {
                    if (double.IsNaN(errEnd) && t >= outageEnd - dt / 2)
                    {
                        errEnd = e;
                        sigEnd = ekf.PositionSigma;
                    }

                    if (double.IsNaN(errAfter) && t >= outageEnd + 1)
                        errAfter = e;
                }

                ts.Add(t);
                est.Add((ekf.X[0], ekf.X[1]));
                truth.Add((tx, ty));
                sig.Add(ekf.PositionSigma);
            }

            if (csv != null)
            {
                var sb = new StringBuilder("time,est_x,est_y,true_x,true_y,error_m,sigma_m\n");
                var inv = CultureInfo.InvariantCulture;
                for (int i = 0; i < ts.Count; i++)
                {
                    double e = Math.Sqrt((est[i].Item1 - truth[i].Item1) * (est[i].Item1 - truth[i].Item1) + (est[i].Item2 - truth[i].Item2) * (est[i].Item2 - truth[i].Item2));
                    sb.Append(ts[i].ToString("R", inv)).Append(',').Append(est[i].Item1.ToString("R", inv)).Append(',').Append(est[i].Item2.ToString("R", inv)).Append(',')
                      .Append(truth[i].Item1.ToString("R", inv)).Append(',').Append(truth[i].Item2.ToString("R", inv)).Append(',').Append(e.ToString("R", inv)).Append(',').Append(sig[i].ToString("R", inv)).Append('\n');
                }

                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(csv))!);
                File.WriteAllText(csv, sb.ToString());
            }

            int stride = Math.Max(1, ts.Count / 2000);
            var idx = Enumerable.Range(0, ts.Count).Where(i => i % stride == 0).ToList();
            var result = new JsonObject
            {
                ["rms_m"] = J.N(n == 0 ? double.NaN : Math.Sqrt(sq / n)),
                ["max_m"] = J.N(worst),
                ["final_sigma_m"] = J.N(ekf.PositionSigma),
                ["biases"] = new JsonObject { ["gyro"] = J.N(ekf.X[4]), ["accel"] = J.N(ekf.X[5]) },
                ["gps_sigma_m"] = J.N(gpsSigma),
                ["track"] = new JsonObject
                {
                    ["t"] = new JsonArray(idx.Select(i => (JsonNode)J.N(ts[i])!).ToArray()),
                    ["est"] = new JsonArray(idx.Select(i => (JsonNode)new JsonArray(J.N(est[i].Item1), J.N(est[i].Item2))).ToArray()),
                    ["truth"] = new JsonArray(idx.Select(i => (JsonNode)new JsonArray(J.N(truth[i].Item1), J.N(truth[i].Item2))).ToArray()),
                    ["sigma"] = new JsonArray(idx.Select(i => (JsonNode)J.N(sig[i])!).ToArray())
                }
            };
            if (!double.IsNaN(outageStart))
                result["outage"] = new JsonObject
                {
                    ["start"] = outageStart, ["end"] = outageEnd, ["error_at_end_m"] = J.N(errEnd), ["sigma_at_end_m"] = J.N(sigEnd), ["error_1s_after_m"] = J.N(errAfter)
                };
            if (csv != null) result["path"] = csv;
            return result;
        }
    }
}
