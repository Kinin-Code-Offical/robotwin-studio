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

        /// <param name="notes">[bozuk-kayit] What of the file could not be read and was left out.</param>
        public static Dictionary<string, double[]> Read(string path, string? format = null, IReadOnlyCollection<string>? topics = null, ICollection<string>? notes = null)
        {
            string f = FormatOf(path, format);
            notes ??= new List<string>();
            return f switch
            {
                "csv" => RecordingComparison.ReadCsv(File.ReadAllText(path)),
                "mcap" => Columns(Mcap.Read(File.ReadAllBytes(path), topics, notes), notes),
                "db3" => Columns(Rosbag2Sqlite.Read(path, topics, notes), notes),
                "serial" => SerialLog.Read(File.ReadAllText(path), notes),
                _ => throw new ArgumentException("format: one of csv | mcap | db3 | serial")
            };
        }

        /// <summary>Decoded messages (time in s, the message's numbers by name) to columns on the merged time axis.</summary>
        public static Dictionary<string, double[]> Columns(IReadOnlyList<(double Time, Dictionary<string, double> Values)> messages, ICollection<string>? lost = null)
        {
            if (messages.Count == 0 && lost?.Count > 0) throw new ArgumentException("nothing in the recording can be read: " + string.Join("; ", lost));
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

        /// <summary>[bozuk-kayit] As <see cref="Decode"/>; false when the message ends before its fields do.</summary>
        public static bool TryDecode(string type, string topic, byte[] data, out Dictionary<string, double>? values, out double? stamp)
        {
            try
            {
                values = Decode(type, topic, data, out stamp);
                return true;
            }
            catch (EndOfStreamException)
            {
                values = null;
                stamp = null;
                return false;
            }
        }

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

            /// <summary>How many items follow, each of at least so many bytes: more than the message has room for is damage, not an array to make.</summary>
            private int Count(int bytes)
            {
                uint n = UInt32();
                return n <= (uint)(_b.Length - _p) / (uint)bytes ? (int)n : throw new EndOfStreamException("the message ends early");
            }

            public string String()
            {
                int n = Count(1);
                if (n == 0) return string.Empty;
                string s = Encoding.UTF8.GetString(_b, _p, Math.Max(0, n - 1));   // the length counts the terminating NUL
                _p += n;
                return s;
            }

            public string[] Strings()
            {
                var a = new string[Count(4)];
                for (int i = 0; i < a.Length; i++) a[i] = String();
                return a;
            }

            public double[] Doubles()
            {
                var a = new double[Count(8)];
                for (int i = 0; i < a.Length; i++) a[i] = Double();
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

    /// <summary>
    /// [ikiz-kayit] An MCAP file (rosbag2's default store): its channels and messages, chunks unpacked (none, zstd, lz4).
    /// [bozuk-kayit] A robot that loses its power leaves a recording without its end, and a card with bad sectors one with holes: what
    /// cannot be read, or fails its chunk's checksum, is left out and told, and the rest is used. No length in the file is believed
    /// before the bytes are there.
    /// </summary>
    public static class Mcap
    {
        private static readonly byte[] Magic = { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', (byte)'0', (byte)'\r', (byte)'\n' };

        public static List<(double Time, Dictionary<string, double> Values)> Read(byte[] file, IReadOnlyCollection<string>? topics, ICollection<string>? notes = null)
        {
            if (file.Length < 8 || !Magic.SequenceEqual(file.Take(8))) throw new ArgumentException("not an MCAP file (its first bytes are not the MCAP magic)");
            var bag = new Bag(topics);
            int at = bag.Records(file, 8, false);
            if (notes == null) return bag.Messages;
            if (!bag.Ended)
                notes.Add(at < file.Length ? "the recording breaks off at byte " + N(at) + " of " + N(file.Length) + ": what is before it is used"
                    : "the recording has no end (its recorder was stopped, or the file is cut off): what is there is used");
            if (bag.LostChunks > 0) notes.Add(N(bag.LostChunks) + " damaged chunk(s) of messages left out");
            if (bag.LostRecords > 0) notes.Add(N(bag.LostRecords) + " damaged message(s) or record(s) left out");
            return bag.Messages;
        }

        private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

        private sealed class Bag
        {
            private readonly Dictionary<ushort, string> _schemas = new Dictionary<ushort, string>();
            private readonly Dictionary<ushort, (string Topic, ushort Schema, string Encoding)> _channels = new Dictionary<ushort, (string, ushort, string)>();
            private readonly IReadOnlyCollection<string>? _topics;

            public Bag(IReadOnlyCollection<string>? topics) => _topics = topics != null && topics.Count > 0 ? topics : null;

            public List<(double, Dictionary<string, double>)> Messages { get; } = new List<(double, Dictionary<string, double>)>();
            public int LostChunks { get; private set; }
            public int LostRecords { get; private set; }

            /// <summary>The footer was reached: the recorder closed the file.</summary>
            public bool Ended { get; private set; }

            /// <summary>Reads the records from <paramref name="p"/> on; the place where they can no longer be followed, or the end.</summary>
            public int Records(byte[] b, int p, bool inChunk)
            {
                while (b.Length - p >= 9)
                {
                    ulong len = BitConverter.ToUInt64(b, p + 1);
                    if (len > (ulong)(b.Length - p - 9)) return p;
                    var c = new Cursor(b, p + 9, p + 9 + (int)len);
                    bool whole = true;
                    switch (b[p])
                    {
                        case 0x02 when !inChunk:   // Footer: only the magic comes after it
                            Ended = true;
                            return b.Length;
                        case 0x03:   // Schema: id, name, encoding, data
                        {
                            ushort id = c.U16();
                            string name = c.Str();
                            whole = c.Ok;
                            if (whole) _schemas[id] = name;
                            break;
                        }
                        case 0x04:   // Channel: id, schema id, topic, message encoding, metadata
                        {
                            ushort id = c.U16(), schema = c.U16();
                            string topic = c.Str(), encoding = c.Str();
                            whole = c.Ok;
                            if (whole) _channels[id] = (topic, schema, encoding);
                            break;
                        }
                        case 0x05:   // Message: channel id, sequence, log time, publish time, data
                            whole = Message(ref c);
                            break;
                        case 0x06 when !inChunk:   // Chunk: start, end, uncompressed size, crc, compression, records
                        {
                            c.U64();
                            c.U64();
                            ulong size = c.U64();
                            uint crc = c.U32();
                            string compression = c.Str();
                            var packed = c.Bytes(c.U64());
                            var records = c.Ok ? Unpack(packed, compression, size) : null;
                            if (records == null || crc != 0 && Formats.Crc32.Of(records) != crc) LostChunks++;
                            else if (Records(records, 0, true) < records.Length) LostRecords++;
                            break;
                        }
                    }

                    if (!whole) LostRecords++;
                    p += 9 + (int)len;
                }

                return p;
            }

            private bool Message(ref Cursor c)
            {
                ushort id = c.U16();
                c.U32();
                ulong logTime = c.U64();
                c.U64();
                if (!c.Ok) return false;
                if (!_channels.TryGetValue(id, out var ch) || !_schemas.TryGetValue(ch.Schema, out var type)) return true;
                if (_topics != null && !_topics.Contains(ch.Topic) || ch.Encoding != "cdr") return true;
                if (!RosCdr.TryDecode(type, ch.Topic, c.Rest(), out var values, out double? stamp)) return false;
                if (values != null) Messages.Add((stamp is double s && s > 0 ? s : logTime * 1e-9, values));
                return true;
            }
        }

        /// <summary>A record's fields one after another; past its end every one is empty and <see cref="Ok"/> is false.</summary>
        private struct Cursor
        {
            private readonly byte[] _b;
            private readonly int _end;
            private int _p;

            public Cursor(byte[] b, int start, int end)
            {
                _b = b;
                _p = start;
                _end = end;
                Ok = true;
            }

            public bool Ok { get; private set; }

            private bool Has(ulong n) => Ok = Ok && n <= (ulong)(_end - _p);

            private int Past(int n) => (_p += n) - n;

            public ushort U16() => Has(2) ? BitConverter.ToUInt16(_b, Past(2)) : (ushort)0;
            public uint U32() => Has(4) ? BitConverter.ToUInt32(_b, Past(4)) : 0;
            public ulong U64() => Has(8) ? BitConverter.ToUInt64(_b, Past(8)) : 0;

            public string Str()
            {
                uint n = U32();
                return Has(n) ? Encoding.UTF8.GetString(_b, Past((int)n), (int)n) : string.Empty;
            }

            public byte[] Bytes(ulong n)
            {
                if (!Has(n)) return Array.Empty<byte>();
                var a = new byte[(int)n];
                Array.Copy(_b, Past((int)n), a, 0, a.Length);
                return a;
            }

            public byte[] Rest() => Bytes((ulong)(_end - _p));
        }

        /// <summary>A chunk's records, or null when they do not unpack to the size it names.</summary>
        private static byte[]? Unpack(byte[] data, string compression, ulong size)
        {
            if (compression.Length == 0) return (ulong)data.Length == size ? data : null;
            if (compression != "zstd" && compression != "lz4") throw new ArgumentException("an MCAP chunk compressed with '" + compression + "' (none, zstd and lz4 are read)");
            try
            {
                using var packed = new MemoryStream(data);
                using Stream from = compression == "zstd" ? new ZstdSharp.DecompressionStream(packed) : K4os.Compression.LZ4.Streams.LZ4Stream.Decode(packed);
                using var records = new MemoryStream();   // grows with what comes out, not with what the file says will
                var part = new byte[1 << 16];
                for (int n; (n = from.Read(part, 0, part.Length)) > 0;)
                {
                    if ((ulong)(records.Length + n) > size) return null;
                    records.Write(part, 0, n);
                }

                return (ulong)records.Length == size ? records.ToArray() : null;
            }
            catch (Exception ex) when (ex is ZstdSharp.ZstdException || ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is ArgumentException || ex is NotSupportedException)
            {
                return null;
            }
        }
    }

    /// <summary>[ikiz-kayit] rosbag2's sqlite3 store (.db3): its topics table and its messages, CDR decoded.</summary>
    public static class Rosbag2Sqlite
    {
        public static List<(double Time, Dictionary<string, double> Values)> Read(string path, IReadOnlyCollection<string>? topics, ICollection<string>? notes = null)
        {
            SQLitePCL.Batteries_V2.Init();
            var result = new List<(double, Dictionary<string, double>)>();
            int lost = 0;
            try
            {
                Rows(path, topics, result, ref lost);
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex)
            {
                // [bozuk-kayit] what was read before the damaged page is there
                if (result.Count == 0) throw new ArgumentException("the bag's database cannot be read: " + ex.Message);
                notes?.Add("the bag's database is damaged after " + result.Count.ToString(CultureInfo.InvariantCulture) + " messages, which are used: " + ex.Message);
            }

            if (lost > 0) notes?.Add(lost.ToString(CultureInfo.InvariantCulture) + " damaged message(s) left out");
            return result;
        }

        private static void Rows(string path, IReadOnlyCollection<string>? topics, List<(double, Dictionary<string, double>)> result, ref int lost)
        {
            var builder = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly };
            using var db = new Microsoft.Data.Sqlite.SqliteConnection(builder.ToString());
            db.Open();
            var types = new Dictionary<long, (string Name, string Type, string Format)>();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT id, name, type, serialization_format FROM topics";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    if (r.GetValue(0) is long id && r.GetValue(1) is string name && r.GetValue(2) is string type && r.GetValue(3) is string form) types[id] = (name, type, form);
            }

            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT topic_id, timestamp, data FROM messages";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (!(r.GetValue(0) is long id && r.GetValue(1) is long at && r.GetValue(2) is byte[] data))
                    {
                        lost++;
                        continue;
                    }

                    if (!types.TryGetValue(id, out var t) || t.Format != "cdr") continue;
                    if (topics != null && topics.Count > 0 && !topics.Contains(t.Name)) continue;
                    if (!RosCdr.TryDecode(t.Type, t.Name, data, out var values, out double? stamp)) lost++;
                    else if (values != null) result.Add((stamp is double s && s > 0 ? s : at * 1e-9, values));
                }
            }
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

        public static Dictionary<string, double[]> Read(string text, ICollection<string>? notes = null)
        {
            var rows = new List<(double Time, Dictionary<string, double> Values)>();
            int untimed = 0;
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
                if (time == null) untimed++;
                else rows.Add((time.Value, values));
            }

            // [bozuk-kayit] a board's reset garbles a line now and then: that line is left out, a log with no time at all refused
            if (rows.Count == 0 && untimed > 0) throw new ArgumentException("a serial log without a time: print t=<millis> or turn on the serial monitor's time stamps");
            if (rows.Count == 0) throw new ArgumentException("a serial log without values: print them as name=value or name:value");
            if (untimed > 0) notes?.Add(untimed.ToString(CultureInfo.InvariantCulture) + " line(s) with values but no time left out");

            return RecordingFormats.Columns(rows);
        }
    }
}
