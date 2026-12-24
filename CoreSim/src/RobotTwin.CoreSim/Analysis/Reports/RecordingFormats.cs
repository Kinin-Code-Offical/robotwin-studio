using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>
    /// [ikiz-kayit] A real robot's recording as columns on one time axis ("time" in seconds from the first sample), from a
    /// CSV, a rosbag2 (MCAP, or its sqlite3 store) or a serial log. Bag messages become columns named topic.field
    /// ("/joint_states.position[shoulder]", "/odom.pose.x", "/imu.linear_acceleration.z"); a row holds one message's values,
    /// the other columns NaN there (the comparison skips them).
    /// </summary>
    public static class RecordingFormats
    {
        public static readonly string[] Extensions = { ".csv", ".tsv", ".txt", ".mcap", ".db3", ".log" };

        /// <summary>csv | mcap | db3 | serial, from the extension unless given.</summary>
        public static string FormatOf(string path, string? given)
        {
            if (!string.IsNullOrEmpty(given)) return given!.ToLowerInvariant();
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".mcap" => "mcap",
                ".db3" => "db3",
                ".log" => "serial",
                _ => "csv"
            };
        }

        public static Dictionary<string, double[]> Read(string path, string? format = null, IReadOnlyCollection<string>? topics = null)
        {
            string f = FormatOf(path, format);
            return f switch
            {
                "csv" => RecordingComparison.ReadCsv(File.ReadAllText(path)),
                "mcap" => Columns(Mcap.Read(File.ReadAllBytes(path), topics)),
                "db3" => Columns(Rosbag2Sqlite.Read(path, topics)),
                "serial" => SerialLog.Read(File.ReadAllText(path)),
                _ => throw new ArgumentException("format: one of csv | mcap | db3 | serial")
            };
        }

        /// <summary>Decoded messages (time in s, the message's numbers by name) to columns on the merged time axis.</summary>
        public static Dictionary<string, double[]> Columns(IReadOnlyList<(double Time, Dictionary<string, double> Values)> messages)
        {
            if (messages.Count == 0) throw new ArgumentException("the recording has no message the comparison can read (JointState, Odometry, PoseStamped, Twist, Imu, Float64, Int32, Bool …)");
            var ordered = messages.OrderBy(m => m.Time).ToList();
            double t0 = ordered[0].Time;
            var names = ordered.SelectMany(m => m.Values.Keys).Distinct(StringComparer.Ordinal).ToList();
            var map = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase) { ["time"] = ordered.Select(m => m.Time - t0).ToArray() };
            foreach (var n in names)
            {
                var col = new double[ordered.Count];
                for (int i = 0; i < ordered.Count; i++) col[i] = ordered[i].Values.TryGetValue(n, out double v) ? v : double.NaN;
                map[n] = col;
            }

            return map;
        }
    }

    /// <summary>[ikiz-kayit] ROS 2 messages in CDR (little or big endian), for the types a robot's recording carries.</summary>
    public static class RosCdr
    {
        public static readonly string[] Types =
        {
            "sensor_msgs/msg/JointState", "nav_msgs/msg/Odometry", "geometry_msgs/msg/PoseStamped", "geometry_msgs/msg/Pose",
            "geometry_msgs/msg/Twist", "geometry_msgs/msg/TwistStamped", "sensor_msgs/msg/Imu", "std_msgs/msg/Float64",
            "std_msgs/msg/Float32", "std_msgs/msg/Int32", "std_msgs/msg/Int64", "std_msgs/msg/Bool"
        };

        /// <summary>The message's numbers by field name (prefixed with the topic) and its header's time when it has one.</summary>
        public static Dictionary<string, double>? Decode(string type, string topic, byte[] data, out double? stamp)
        {
            stamp = null;
            if (data.Length < 4) return null;
            var r = new Reader(data);
            var v = new Dictionary<string, double>(StringComparer.Ordinal);
            string t = type.Replace("/msg/", "/");
            switch (t)
            {
                case "sensor_msgs/JointState":
                {
                    stamp = r.Header();
                    var names = r.Strings();
                    foreach (var field in new[] { "position", "velocity", "effort" })
                    {
                        var values = r.Doubles();
                        for (int i = 0; i < values.Length; i++)
                            v[topic + "." + field + "[" + (i < names.Length ? names[i] : i.ToString(CultureInfo.InvariantCulture)) + "]"] = values[i];
                    }

                    break;
                }
                case "nav_msgs/Odometry":
                    stamp = r.Header();
                    r.String();   // child_frame_id
                    Pose(r, v, topic + ".pose");
                    r.Skip(36 * 8, 8);
                    Twist(r, v, topic + ".twist");
                    break;
                case "geometry_msgs/PoseStamped":
                    stamp = r.Header();
                    Pose(r, v, topic + ".pose");
                    break;
                case "geometry_msgs/Pose":
                    Pose(r, v, topic);
                    break;
                case "geometry_msgs/TwistStamped":
                    stamp = r.Header();
                    Twist(r, v, topic + ".twist");
                    break;
                case "geometry_msgs/Twist":
                    Twist(r, v, topic);
                    break;
                case "sensor_msgs/Imu":
                {
                    stamp = r.Header();
                    double qx = r.Double(), qy = r.Double(), qz = r.Double(), qw = r.Double();
                    Orientation(v, topic + ".orientation", qx, qy, qz, qw);
                    r.Skip(9 * 8, 8);
                    Vec(r, v, topic + ".angular_velocity");
                    r.Skip(9 * 8, 8);
                    Vec(r, v, topic + ".linear_acceleration");
                    break;
                }
                case "std_msgs/Float64":
                    v[topic + ".data"] = r.Double();
                    break;
                case "std_msgs/Float32":
                    v[topic + ".data"] = r.Float();
                    break;
                case "std_msgs/Int32":
                    v[topic + ".data"] = r.Int32();
                    break;
                case "std_msgs/Int64":
                    v[topic + ".data"] = r.Int64();
                    break;
                case "std_msgs/Bool":
                    v[topic + ".data"] = r.Byte() != 0 ? 1 : 0;
                    break;
                default:
                    return null;
            }

            return v;
        }

        private static void Pose(Reader r, Dictionary<string, double> v, string prefix)
        {
            v[prefix + ".x"] = r.Double();
            v[prefix + ".y"] = r.Double();
            v[prefix + ".z"] = r.Double();
            double qx = r.Double(), qy = r.Double(), qz = r.Double(), qw = r.Double();
            Orientation(v, prefix, qx, qy, qz, qw);
        }

        private static void Orientation(Dictionary<string, double> v, string prefix, double x, double y, double z, double w)
        {
            v[prefix + ".roll"] = Math.Atan2(2 * (w * x + y * z), 1 - 2 * (x * x + y * y));
            v[prefix + ".pitch"] = Math.Asin(Math.Max(-1, Math.Min(1, 2 * (w * y - z * x))));
            v[prefix + ".yaw"] = Math.Atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z));
        }

        private static void Twist(Reader r, Dictionary<string, double> v, string prefix)
        {
            Vec(r, v, prefix + ".linear");
            Vec(r, v, prefix + ".angular");
        }

        private static void Vec(Reader r, Dictionary<string, double> v, string prefix)
        {
            v[prefix + ".x"] = r.Double();
            v[prefix + ".y"] = r.Double();
            v[prefix + ".z"] = r.Double();
        }

        /// <summary>A CDR stream after its 4-byte encapsulation header; alignment counts from there.</summary>
        private sealed class Reader
        {
            private readonly byte[] _b;
            private readonly bool _little;
            private int _p = 4;

            public Reader(byte[] b)
            {
                _b = b;
                _little = (b[1] & 1) == 1;   // CDR_LE (0x0001), PL_CDR_LE (0x0003), CDR2_LE …
            }

            private void Align(int n)
            {
                int rel = _p - 4;
                if (rel % n != 0) _p += n - rel % n;
            }

            private byte[] Take(int n, int align)
            {
                Align(align);
                if (_p + n > _b.Length) throw new EndOfStreamException("the message ends early");
                var s = new byte[n];
                Array.Copy(_b, _p, s, 0, n);
                _p += n;
                if (_little != BitConverter.IsLittleEndian) Array.Reverse(s);
                return s;
            }

            public void Skip(int n, int align)
            {
                Align(align);
                _p += n;
            }

            public byte Byte() => Take(1, 1)[0];
            public int Int32() => BitConverter.ToInt32(Take(4, 4), 0);
            public uint UInt32() => BitConverter.ToUInt32(Take(4, 4), 0);
            public long Int64() => BitConverter.ToInt64(Take(8, 8), 0);
            public float Float() => BitConverter.ToSingle(Take(4, 4), 0);
            public double Double() => BitConverter.ToDouble(Take(8, 8), 0);

            public string String()
            {
                int n = (int)UInt32();
                if (n <= 0) return string.Empty;
                if (_p + n > _b.Length) throw new EndOfStreamException("the message ends early");
                string s = Encoding.UTF8.GetString(_b, _p, Math.Max(0, n - 1));   // the length counts the terminating NUL
                _p += n;
                return s;
            }

            public string[] Strings()
            {
                int n = (int)UInt32();
                var a = new string[n];
                for (int i = 0; i < n; i++) a[i] = String();
                return a;
            }

            public double[] Doubles()
            {
                int n = (int)UInt32();
                var a = new double[n];
                for (int i = 0; i < n; i++) a[i] = Double();
                return a;
            }

            /// <summary>std_msgs/Header: its stamp in seconds; the frame id is read past.</summary>
            public double Header()
            {
                int sec = Int32();
                uint nsec = UInt32();
                String();
                return sec + nsec * 1e-9;
            }
        }
    }

    /// <summary>[ikiz-kayit] An MCAP file (rosbag2's default store): its channels and messages, chunks unpacked (none, zstd, lz4).</summary>
    public static class Mcap
    {
        private static readonly byte[] Magic = { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', (byte)'0', (byte)'\r', (byte)'\n' };

        public static List<(double Time, Dictionary<string, double> Values)> Read(byte[] file, IReadOnlyCollection<string>? topics)
        {
            if (file.Length < 8 || !Magic.SequenceEqual(file.Take(8))) throw new ArgumentException("not an MCAP file (its first bytes are not the MCAP magic)");
            var schemas = new Dictionary<ushort, string>();
            var channels = new Dictionary<ushort, (string Topic, ushort Schema, string Encoding)>();
            var messages = new List<(double, Dictionary<string, double>)>();
            Records(file, 8, file.Length, schemas, channels, messages, topics);
            return messages;
        }

        private static void Records(byte[] b, int start, int end, Dictionary<ushort, string> schemas, Dictionary<ushort, (string, ushort, string)> channels,
            List<(double, Dictionary<string, double>)> messages, IReadOnlyCollection<string>? topics)
        {
            int p = start;
            while (p + 9 <= end)
            {
                byte op = b[p];
                long len = BitConverter.ToInt64(b, p + 1);
                int body = p + 9;
                if (len < 0 || body + len > end) break;   // the footer's magic, or a torn file's end
                switch (op)
                {
                    case 0x03:   // Schema: id, name, encoding, data
                    {
                        int q = body;
                        ushort id = BitConverter.ToUInt16(b, q);
                        q += 2;
                        string name = Str(b, ref q);
                        schemas[id] = name;
                        break;
                    }
                    case 0x04:   // Channel: id, schema id, topic, message encoding, metadata
                    {
                        int q = body;
                        ushort id = BitConverter.ToUInt16(b, q);
                        ushort schema = BitConverter.ToUInt16(b, q + 2);
                        q += 4;
                        string topic = Str(b, ref q);
                        string encoding = Str(b, ref q);
                        channels[id] = (topic, schema, encoding);
                        break;
                    }
                    case 0x05:   // Message: channel id, sequence, log time, publish time, data
                    {
                        ushort id = BitConverter.ToUInt16(b, body);
                        ulong logTime = BitConverter.ToUInt64(b, body + 6);
                        int dataStart = body + 22;
                        if (!channels.TryGetValue(id, out var ch) || !schemas.TryGetValue(ch.Item2, out var type)) break;
                        if (topics != null && topics.Count > 0 && !topics.Contains(ch.Item1)) break;
                        if (ch.Item3 != "cdr") break;
                        var data = new byte[(int)(body + len - dataStart)];
                        Array.Copy(b, dataStart, data, 0, data.Length);
                        var values = RosCdr.Decode(type, ch.Item1, data, out double? stamp);
                        if (values != null) messages.Add((stamp is double s && s > 0 ? s : logTime * 1e-9, values));
                        break;
                    }
                    case 0x06:   // Chunk: start, end, uncompressed size, crc, compression, records
                    {
                        int q = body + 8 + 8;
                        long size = BitConverter.ToInt64(b, q);
                        q += 8 + 4;
                        string compression = Str(b, ref q);
                        long n = BitConverter.ToInt64(b, q);
                        q += 8;
                        var packed = new byte[n];
                        Array.Copy(b, q, packed, 0, n);
                        var records = Unpack(packed, compression, (int)size);
                        Records(records, 0, records.Length, schemas, channels, messages, topics);
                        break;
                    }
                }

                p = (int)(body + len);
            }
        }

        private static byte[] Unpack(byte[] data, string compression, int size)
        {
            switch (compression)
            {
                case "":
                    return data;
                case "zstd":
                    using (var z = new ZstdSharp.Decompressor()) return z.Unwrap(data).ToArray();
                case "lz4":
                {
                    using var src = new MemoryStream(data);
                    using var lz = K4os.Compression.LZ4.Streams.LZ4Stream.Decode(src);
                    using var dst = new MemoryStream(size);
                    lz.CopyTo(dst);
                    return dst.ToArray();
                }
                default:
                    throw new ArgumentException("an MCAP chunk compressed with '" + compression + "' (none, zstd and lz4 are read)");
            }
        }

        private static string Str(byte[] b, ref int p)
        {
            int n = BitConverter.ToInt32(b, p);
            string s = Encoding.UTF8.GetString(b, p + 4, n);
            p += 4 + n;
            return s;
        }
    }

    /// <summary>[ikiz-kayit] rosbag2's sqlite3 store (.db3): its topics table and its messages, CDR decoded.</summary>
    public static class Rosbag2Sqlite
    {
        public static List<(double Time, Dictionary<string, double> Values)> Read(string path, IReadOnlyCollection<string>? topics)
        {
            SQLitePCL.Batteries_V2.Init();
            var result = new List<(double, Dictionary<string, double>)>();
            var builder = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly };
            using var db = new Microsoft.Data.Sqlite.SqliteConnection(builder.ToString());
            db.Open();
            var types = new Dictionary<long, (string Name, string Type, string Format)>();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT id, name, type, serialization_format FROM topics";
                using var r = cmd.ExecuteReader();
                while (r.Read()) types[r.GetInt64(0)] = (r.GetString(1), r.GetString(2), r.GetString(3));
            }

            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT topic_id, timestamp, data FROM messages ORDER BY timestamp";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (!types.TryGetValue(r.GetInt64(0), out var t) || t.Format != "cdr") continue;
                    if (topics != null && topics.Count > 0 && !topics.Contains(t.Name)) continue;
                    var data = (byte[])r.GetValue(2);
                    var values = RosCdr.Decode(t.Type, t.Name, data, out double? stamp);
                    if (values != null) result.Add((stamp is double s && s > 0 ? s : r.GetInt64(1) * 1e-9, values));
                }
            }

            return result;
        }
    }

    /// <summary>
    /// [ikiz-kayit] A board's serial log as columns: the Arduino IDE's time-stamped lines ("12:01:02.345 -> a=1 b=2"), the
    /// Serial Plotter's form ("a:1,b:2") and key=value lines. The time is the line's own "t_s" (seconds), "t", "ms" or
    /// "millis" (milliseconds) when it has one, otherwise its time stamp.
    /// </summary>
    public static class SerialLog
    {
        private static readonly Regex Stamp = new Regex(@"^\s*(\d{1,2}):(\d{2}):(\d{2})(?:\.(\d{1,6}))?\s*->\s?(.*)$", RegexOptions.Compiled);
        private static readonly Regex Pair = new Regex(@"([A-Za-z_][A-Za-z0-9_.\[\]]*)\s*[=:]\s*(-?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?)", RegexOptions.Compiled);

        /// <summary>A time that names its unit: t_ms, time_s, timeMs, t_us, micros.</summary>
        private static readonly Regex Clock = new Regex(@"^(?:(?:t|time|timestamp|zaman)(?:_(?:s|sec|ms|us|min)|[mu]s|Ms|Us)|micros)$", RegexOptions.Compiled);

        public static Dictionary<string, double[]> Read(string text)
        {
            var rows = new List<(double Time, Dictionary<string, double> Values)>();
            double? lastStamp = null;
            double dayOffset = 0;
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw;
                double? stamp = null;
                var m = Stamp.Match(line);
                if (m.Success)
                {
                    double s = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60
                               + int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)
                               + (m.Groups[4].Success ? double.Parse("0." + m.Groups[4].Value, CultureInfo.InvariantCulture) : 0);
                    if (lastStamp is double prev && s + dayOffset < prev - 43200) dayOffset += 86400;   // past midnight
                    stamp = s + dayOffset;
                    lastStamp = stamp;
                    line = m.Groups[5].Value;
                }

                var values = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (Match p in Pair.Matches(line)) values[p.Groups[1].Value] = double.Parse(p.Groups[2].Value, CultureInfo.InvariantCulture);
                if (values.Count == 0) continue;
                double? own = values.TryGetValue("t_s", out double ts) ? ts
                    : values.TryGetValue("t", out double tm) ? tm / 1000 : values.TryGetValue("ms", out double ms) ? ms / 1000 : values.TryGetValue("millis", out double ml) ? ml / 1000
                    : values.Keys.FirstOrDefault(k => Clock.IsMatch(k)) is { } clock ? values[clock] * Formats.NumberTable.Clock(clock) : null;
                double? time = own ?? stamp;
                if (time == null) throw new ArgumentException("a serial log line without a time: print t=<millis> or turn on the serial monitor's time stamps");
                rows.Add((time.Value, values));
            }

            return RecordingFormats.Columns(rows);
        }
    }
}
