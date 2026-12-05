using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sensor-zaman-esit] Sensors recorded on one time axis, each channel with what the sensor read, the true value at the
    /// same instant, when the sensor sampled it and when it reached the board or the client. A sensor with its own rate
    /// (rate_hz) samples on its own clock; its reading reaches the reader latency_s later, and a serial one also after its
    /// message's transfer (message_bytes × 10 bits at baud). Other things the session can observe (pose:, pin:, part:,
    /// machine:) go along as true values. The truth is the same model read without its noise, so it draws nothing from the
    /// noise: the measured readings are the same with or without it.
    /// </summary>
    public sealed partial class ApiSession
    {
        private const int RecordMaxCells = 4_000_000;

        private void AddSensorRecordMethods()
        {
            Add("sensors.record", "{sensors?[] (default: every sensor but cameras), observe?[] (pose:, pin:, part:, machine:), rate_hz=100, duration_s=1, align?: hold|nearest|linear, path? (.csv)} → {rate_hz, align, times[], channels{name: {measured[], truth[], sampled_at[], delivered_at[]}}, warnings[]} — runs the world and records the sensors on one time axis with the ground truth (align: hold by default)", SensorsRecord);
        }

        private sealed class RecordedSensor
        {
            public string Name = string.Empty;
            public double? Rate;
            public double Delay;
            public double NextSample;
            public readonly List<(double At, Dictionary<string, double> Values)> Samples = new List<(double, Dictionary<string, double>)>();
            public readonly List<Dictionary<string, double>> Truth = new List<Dictionary<string, double>>();
        }

        private JsonNode SensorsRecord(JsonObject? p)
        {
            var r = R;
            double rate = J.Num(p, "rate_hz", 1e-3, 1e5) ?? 100;
            double duration = J.Num(p, "duration_s", 0, 3600) ?? 1;
            string align = (J.Str(p, "align") ?? "hold").ToLowerInvariant();
            if (align != "hold" && align != "nearest" && align != "linear") throw ApiException.BadParam("align", "one of hold | nearest | linear");
            string? csv = null;
            if (J.Str(p, "path") is { } path)   // checked before the world moves (api-atomik)
            {
                if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) throw ApiException.BadParam("path", "a .csv file (Parquet comes with the large-data formats)");
                csv = SafePath(path, ".csv");
            }

            var names = J.StrList(p, "sensors");
            if (names.Count == 0) names = r.Sensors.All.Where(s => s.Type != "camera" && s.Type != "depth").Select(s => s.Name).ToList();
            var observed = J.StrList(p, "observe");
            var warnings = new JsonArray();
            var sensors = new List<RecordedSensor>();
            foreach (var n in names)
            {
                var s = r.Sensors.Get(n);   // unknown_sensor, with the names there are
                var spec = (s as MountedSensor)?.Describe()["params"] as JsonObject;
                double? own = spec != null ? J.Num(spec, "rate_hz") : null;
                if (own is { } o && rate > o * (1 + 1e-9))
                    warnings.Add(new JsonObject
                    {
                        ["code"] = "rate_above_sensor", ["sensor"] = n,
                        ["message"] = "recorded at " + Fmt(rate) + " Hz, the sensor samples at " + Fmt(o) + " Hz: rows between its samples repeat (hold) or are drawn between them (nearest, linear)",
                        ["expected"] = J.N(o)
                    });
                double delay = spec != null ? J.Num(spec, "latency_s") ?? 0 : 0;
                if (spec != null && J.Num(spec, "baud") is { } baud && baud > 0)
                    delay += (J.Num(spec, "message_bytes") ?? (s.Type == "gps" ? 72 : 16)) * 10 / baud;   // 8N1: ten bits a byte; an NMEA GGA sentence is about 72 bytes
                sensors.Add(new RecordedSensor { Name = n, Rate = own, Delay = delay, NextSample = r.Time });
            }

            int rows = (int)Math.Floor(duration * rate + 1e-9) + 1;
            var times = new List<double>(rows);
            var observedValues = observed.ToDictionary(n => n, _ => new List<Dictionary<string, double>>(), StringComparer.Ordinal);
            double dt = 1 / rate;
            for (int k = 0; k < rows; k++)
            {
                if (k > 0) Step(new JsonObject { ["duration"] = dt });
                double t = r.Time;
                times.Add(t);
                foreach (var s in sensors)
                {
                    if (s.Rate == null || t >= s.NextSample - 1e-9)
                    {
                        s.Samples.Add((t, Flatten(r.Sensors.Read(s.Name))));
                        if (s.Rate is { } hz)
                            while (s.NextSample <= t + 1e-9) s.NextSample += 1 / hz;
                    }

                    s.Truth.Add(Flatten(r.Sensors.ReadTruth(s.Name)));
                }

                foreach (var n in observed) observedValues[n].Add(Flatten(Observe(n)));
                if (times.Count * (sensors.Count + observed.Count) * 8 > RecordMaxCells)
                    throw ApiException.BadParam("duration_s", "the record would pass " + RecordMaxCells + " cells: record fewer sensors, a lower rate_hz or a shorter duration_s");
                if (r is { Halted: true }) break;
            }

            var channels = new JsonObject();
            foreach (var s in sensors) AddSensorChannels(channels, s, times, align);
            foreach (var n in observed)
            {
                var values = observedValues[n];
                foreach (var key in values.SelectMany(v => v.Keys).Distinct(StringComparer.Ordinal))
                {
                    var column = values.Select(v => v.TryGetValue(key, out var x) ? x : double.NaN).ToList();
                    channels[n + "." + key] = new JsonObject
                    {
                        ["measured"] = J.Arr(column), ["truth"] = J.Arr(column),
                        ["sampled_at"] = J.Arr(times), ["delivered_at"] = J.Arr(times)
                    };
                }
            }

            var result = new JsonObject
            {
                ["rate_hz"] = J.N(rate), ["align"] = align, ["rows"] = times.Count,
                ["times"] = J.Arr(times), ["channels"] = channels, ["warnings"] = warnings
            };
            if (csv is { } full)
            {
                if (Path.GetDirectoryName(full) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
                File.WriteAllText(full, RecordCsv(times, channels), new UTF8Encoding(false));
                result["path"] = full;
                result.Remove("times");
                result.Remove("channels");
                result["channel_names"] = J.Strs(channels.Select(kv => kv.Key).ToList());
            }

            return result;
        }

        private static void AddSensorChannels(JsonObject channels, RecordedSensor s, List<double> times, string align)
        {
            var keys = s.Samples.SelectMany(x => x.Values.Keys).Concat(s.Truth.SelectMany(x => x.Keys)).Distinct(StringComparer.Ordinal).ToList();
            foreach (var key in keys)
            {
                var measured = new double[times.Count];
                var sampled = new double[times.Count];
                var delivered = new double[times.Count];
                int j = 0;
                for (int i = 0; i < times.Count; i++)
                {
                    double t = times[i];
                    while (j + 1 < s.Samples.Count && s.Samples[j + 1].At <= t + 1e-9) j++;   // the last sample at or before t
                    var (at, values) = s.Samples[j];
                    double v = values.TryGetValue(key, out var x) ? x : double.NaN;
                    if (align != "hold" && j + 1 < s.Samples.Count && at < t - 1e-9)
                    {
                        var (at2, values2) = s.Samples[j + 1];
                        double v2 = values2.TryGetValue(key, out var y) ? y : double.NaN;
                        if (align == "nearest")
                        {
                            if (at2 - t < t - at)
                            {
                                v = v2;
                                at = at2;
                            }
                        }
                        else
                        {
                            double f = (t - at) / (at2 - at);
                            v += (v2 - v) * f;
                            at = t;
                        }
                    }

                    measured[i] = v;
                    sampled[i] = at;
                    delivered[i] = at + s.Delay;
                }

                channels[s.Name + "." + key] = new JsonObject
                {
                    ["measured"] = J.Arr(measured),
                    ["truth"] = J.Arr(s.Truth.Select(tv => tv.TryGetValue(key, out var x) ? x : double.NaN)),
                    ["sampled_at"] = J.Arr(sampled),
                    ["delivered_at"] = J.Arr(delivered)
                };
            }
        }

        /// <summary>A reading's numbers by dotted name: a three-vector as .x .y .z, other short arrays by index; flags, text and long arrays (scans, images) stay out.</summary>
        private static Dictionary<string, double> Flatten(JsonNode? node)
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            void Walk(JsonNode? n, string key)
            {
                switch (n)
                {
                    case JsonValue v when v.TryGetValue<double>(out var x):
                        if (key.Length > 0 && key != "time") d[key] = x;
                        break;
                    case JsonObject o:
                        foreach (var kv in o) Walk(kv.Value, key.Length == 0 ? kv.Key : key + "." + kv.Key);
                        break;
                    case JsonArray a when a.Count <= 16 && a.All(e => e is JsonValue ev && ev.TryGetValue<double>(out _)):
                        for (int i = 0; i < a.Count; i++) Walk(a[i], key + "." + (a.Count == 3 ? "xyz"[i].ToString() : i.ToString(CultureInfo.InvariantCulture)));
                        break;
                }
            }

            Walk(node, string.Empty);
            return d;
        }

        private static string RecordCsv(List<double> times, JsonObject channels)
        {
            var sb = new StringBuilder("t");
            var cols = new List<JsonArray>();
            foreach (var kv in channels)
                foreach (var part in new[] { "measured", "truth", "sampled_at", "delivered_at" })
                {
                    sb.Append(',').Append(kv.Key).Append('.').Append(part);
                    cols.Add((JsonArray)kv.Value![part]!);
                }

            sb.Append('\n');
            for (int i = 0; i < times.Count; i++)
            {
                sb.Append(times[i].ToString("R", CultureInfo.InvariantCulture));
                foreach (var c in cols) sb.Append(',').Append(c[i]?.GetValue<double>().ToString("R", CultureInfo.InvariantCulture));
                sb.Append('\n');
            }

            return sb.ToString();
        }

        private static string Fmt(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
