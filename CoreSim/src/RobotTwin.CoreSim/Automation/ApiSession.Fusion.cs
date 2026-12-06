using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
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
            Add("fusion.ekf", "{imu, gps, odom?, duration_s=10, rate_hz=100, gps_hz=5, gps_sigma? (the sensor's noise, else 1 m), heading=true, gps_outage?: [t0, t1], path? (.csv)} → {rms_m, max_m, outage{start, end, error_at_end_m, sigma_at_end_m, error_1s_after_m}?, final_sigma_m, biases{gyro, accel}, track{t[], est[[x,y]], truth[[x,y]], sigma[]}} — runs the world and fuses its GPS and IMU (and odometer) with an extended Kalman filter, against the true place", FusionEkf);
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
