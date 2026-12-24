using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ikiz-kayit] A real robot's recording as rosbag2 (MCAP with its chunks plain, zstd and lz4; the sqlite3 store) and as a
    /// board's serial log, set beside the simulation: a box's fall recorded 3 mm high comes back as the same bias from every
    /// form, the ROS messages decode field by field, and the report's page draws each channel's two runs over each other.
    /// </summary>
    public sealed class RecordingFormatsTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-formats-" + Guid.NewGuid().ToString("N"));

        public RecordingFormatsTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
        }

        // ================================================================ writing what a robot records

        /// <summary>A CDR message (little endian) written field by field, aligned from after its 4-byte header.</summary>
        private sealed class Cdr
        {
            private readonly List<byte> _b = new List<byte> { 0, 1, 0, 0 };

            private void Align(int n)
            {
                while ((_b.Count - 4) % n != 0) _b.Add(0);
            }

            public Cdr I32(int v)
            {
                Align(4);
                _b.AddRange(BitConverter.GetBytes(v));
                return this;
            }

            public Cdr U32(uint v)
            {
                Align(4);
                _b.AddRange(BitConverter.GetBytes(v));
                return this;
            }

            public Cdr F64(double v)
            {
                Align(8);
                _b.AddRange(BitConverter.GetBytes(v));
                return this;
            }

            public Cdr Str(string s)
            {
                var bytes = Encoding.UTF8.GetBytes(s);
                U32((uint)bytes.Length + 1);
                _b.AddRange(bytes);
                _b.Add(0);
                return this;
            }

            public Cdr Header(double t, string frame) => I32((int)Math.Floor(t)).U32((uint)Math.Round((t - Math.Floor(t)) * 1e9)).Str(frame);

            public byte[] Bytes => _b.ToArray();
        }

        private static byte[] PoseStamped(double t, double x, double y, double z, double yaw) =>
            new Cdr().Header(t, "map").F64(x).F64(y).F64(z).F64(0).F64(0).F64(Math.Sin(yaw / 2)).F64(Math.Cos(yaw / 2)).Bytes;

        private static byte[] JointState(double t, string[] names, double[] position)
        {
            var c = new Cdr().Header(t, "base").U32((uint)names.Length);
            foreach (var n in names) c.Str(n);
            c.U32((uint)position.Length);
            foreach (var p in position) c.F64(p);
            c.U32(0).U32(0);   // no velocities, no efforts
            return c.Bytes;
        }

        /// <summary>An MCAP file: a header, its schemas and channels, the messages (in one chunk when compressed), a footer.</summary>
        private static byte[] Mcap(IEnumerable<(string Topic, string Type, double Time, byte[] Data)> messages, string compression, uint crc = 0)
        {
            var records = new MemoryStream();
            void Record(Stream s, byte op, byte[] body)
            {
                s.WriteByte(op);
                s.Write(BitConverter.GetBytes((long)body.Length), 0, 8);
                s.Write(body, 0, body.Length);
            }

            byte[] Str(string v)
            {
                var b = Encoding.UTF8.GetBytes(v);
                return BitConverter.GetBytes(b.Length).Concat(b).ToArray();
            }

            var list = messages.ToList();
            var topics = list.Select(m => (m.Topic, m.Type)).Distinct().ToList();
            for (int i = 0; i < topics.Count; i++)
            {
                ushort id = (ushort)(i + 1);
                Record(records, 0x03, BitConverter.GetBytes(id).Concat(Str(topics[i].Type)).Concat(Str("ros2msg")).Concat(BitConverter.GetBytes(0)).ToArray());
                Record(records, 0x04, BitConverter.GetBytes(id).Concat(BitConverter.GetBytes(id)).Concat(Str(topics[i].Topic)).Concat(Str("cdr")).Concat(BitConverter.GetBytes(0)).ToArray());
            }

            uint seq = 0;
            foreach (var m in list)
            {
                ushort id = (ushort)(topics.IndexOf((m.Topic, m.Type)) + 1);
                ulong ns = (ulong)Math.Round(m.Time * 1e9);
                Record(records, 0x05, BitConverter.GetBytes(id).Concat(BitConverter.GetBytes(seq++)).Concat(BitConverter.GetBytes(ns)).Concat(BitConverter.GetBytes(ns)).Concat(m.Data).ToArray());
            }

            var file = new MemoryStream();
            file.Write(new byte[] { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', (byte)'0', (byte)'\r', (byte)'\n' }, 0, 8);
            Record(file, 0x01, Str("ros2").Concat(Str("test")).ToArray());
            var plain = records.ToArray();
            if (compression == "")
                file.Write(plain, 0, plain.Length);
            else
            {
                byte[] packed;
                if (compression == "zstd")
                {
                    using var z = new ZstdSharp.Compressor();
                    packed = z.Wrap(plain).ToArray();
                }
                else
                {
                    var o = new MemoryStream();
                    using (var lz = K4os.Compression.LZ4.Streams.LZ4Stream.Encode(o, leaveOpen: true)) lz.Write(plain, 0, plain.Length);
                    packed = o.ToArray();
                }

                var chunk = BitConverter.GetBytes(0L).Concat(BitConverter.GetBytes(0L)).Concat(BitConverter.GetBytes((long)plain.Length)).Concat(BitConverter.GetBytes(crc))
                    .Concat(Str(compression)).Concat(BitConverter.GetBytes((long)packed.Length)).Concat(packed).ToArray();
                Record(file, 0x06, chunk);
            }

            Record(file, 0x02, new byte[20]);
            file.Write(new byte[] { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', (byte)'0', (byte)'\r', (byte)'\n' }, 0, 8);
            return file.ToArray();
        }

        private static void Db3(string path, IEnumerable<(string Topic, string Type, double Time, byte[] Data)> messages)
        {
            SQLitePCL.Batteries_V2.Init();
            using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + path);
            db.Open();
            using (var c = db.CreateCommand())
            {
                c.CommandText = "CREATE TABLE topics(id INTEGER PRIMARY KEY, name TEXT, type TEXT, serialization_format TEXT, offered_qos_profiles TEXT);" +
                                "CREATE TABLE messages(id INTEGER PRIMARY KEY, topic_id INTEGER, timestamp INTEGER, data BLOB);";
                c.ExecuteNonQuery();
            }

            var ids = new Dictionary<string, long>();
            foreach (var m in messages)
            {
                if (!ids.TryGetValue(m.Topic, out long id))
                {
                    id = ids[m.Topic] = ids.Count + 1;
                    using var c = db.CreateCommand();
                    c.CommandText = "INSERT INTO topics VALUES($id, $name, $type, 'cdr', '')";
                    c.Parameters.AddWithValue("$id", id);
                    c.Parameters.AddWithValue("$name", m.Topic);
                    c.Parameters.AddWithValue("$type", m.Type);
                    c.ExecuteNonQuery();
                }

                using var ins = db.CreateCommand();
                ins.CommandText = "INSERT INTO messages(topic_id, timestamp, data) VALUES($t, $ts, $d)";
                ins.Parameters.AddWithValue("$t", id);
                ins.Parameters.AddWithValue("$ts", (long)Math.Round(m.Time * 1e9));
                ins.Parameters.AddWithValue("$d", m.Data);
                ins.ExecuteNonQuery();
            }
        }

        // ================================================================ reading it back

        [Fact]
        public void RosMessagesDecodeFieldByField()
        {
            var bag = Mcap(new[]
            {
                ("/joint_states", "sensor_msgs/msg/JointState", 10.0, JointState(10.0, new[] { "shoulder", "elbow" }, new[] { 0.5, -1.25 })),
                ("/pose", "geometry_msgs/msg/PoseStamped", 10.5, PoseStamped(10.5, 1.5, -2, 0.25, 0.7)),
                ("/joint_states", "sensor_msgs/msg/JointState", 11.0, JointState(11.0, new[] { "shoulder", "elbow" }, new[] { 0.75, -1.5 })),
            }, "");
            var cols = RecordingFormats.Columns(RobotTwin.CoreSim.Analysis.Reports.Mcap.Read(bag, null));
            Assert.Equal(new[] { 0.0, 0.5, 1.0 }, cols["time"].Select(x => Math.Round(x, 6)));
            Assert.Equal(0.5, cols["/joint_states.position[shoulder]"][0]);
            Assert.Equal(-1.5, cols["/joint_states.position[elbow]"][2]);
            Assert.True(double.IsNaN(cols["/joint_states.position[elbow]"][1]));   // the pose's row
            Assert.Equal(0.25, cols["/pose.pose.z"][1]);
            Assert.Equal(0.7, cols["/pose.pose.yaw"][1], 9);
            var only = RecordingFormats.Columns(RobotTwin.CoreSim.Analysis.Reports.Mcap.Read(bag, new[] { "/pose" }));
            Assert.DoesNotContain("/joint_states.position[shoulder]", only.Keys);
        }

        [Fact]
        public void ASerialLogsThreeFormsAreRead()
        {
            var ide = RecordingFormats.Read(Write("ide.log", "12:00:01.000 -> a=1 b=2\n12:00:01.250 -> a=3 b=4\nboot\n12:00:01.500 -> a=5\n"));
            Assert.Equal(new[] { 0, 0.25, 0.5 }, ide["time"]);
            Assert.Equal(new[] { 1.0, 3, 5 }, ide["a"]);
            Assert.True(double.IsNaN(ide["b"][2]));
            var plotter = RecordingFormats.Read(Write("plot.log", "t:100,speed:1.5\nt:150,speed:2.5\n"));
            Assert.Equal(new[] { 0, 0.05 }, plotter["time"].Select(x => Math.Round(x, 9)));
            Assert.Equal(new[] { 1.5, 2.5 }, plotter["speed"]);
            var own = RecordingFormats.Read(Write("own.log", "12:00:00.000 -> t_s=2.0 x=1\n12:00:05.000 -> t_s=2.1 x=2\n"));
            Assert.Equal(0.1, own["time"][1], 9);   // the line's own time wins over the stamp
            var micro = RecordingFormats.Read(Write("us.log", "t_us=2000000 x=1\nt_us=2100000 x=2\n"));
            Assert.Equal(0.1, micro["time"][1], 9);
            Assert.Contains("without a time", Assert.Throws<ArgumentException>(() => RecordingFormats.Read(Write("none.log", "x=1\nx=2\n"))).Message);
            Assert.Contains("without values", Assert.Throws<ArgumentException>(() => RecordingFormats.Read(Write("words.log", "12:00:01.000 -> ready\n"))).Message);
        }

        private static List<(string, string, double, byte[])> Twenty() => Enumerable.Range(0, 20)
            .Select(i => ("/pose", "geometry_msgs/msg/PoseStamped", 10 + i * 0.01, PoseStamped(10 + i * 0.01, i, 1, 2, 0.3))).ToList();

        private static int Index(byte[] all, byte[] part) => Enumerable.Range(0, all.Length - part.Length).First(i => part.AsSpan().SequenceEqual(all.AsSpan(i, part.Length)));

        /// <summary>[bozuk-kayit] A robot that lost its power, a card with a bad sector: the rest is used, and what is missing is said.</summary>
        [Fact]
        public void WhatOfARecordingIsDamagedIsLeftOutAndTold()
        {
            (int Rows, string Notes) Read(string name, byte[] bytes)
            {
                string p = Path.Combine(_dir, name);
                File.WriteAllBytes(p, bytes);
                var notes = new List<string>();
                int n = RecordingFormats.Read(p, null, null, notes)["time"].Length;
                return (n, string.Join("; ", notes));
            }

            var whole = Mcap(Twenty(), "");
            Assert.Equal((20, ""), Read("whole.mcap", whole));
            int last = whole.Length - 8 - 29 - 20;   // in the middle of the last message
            Assert.Matches("^the recording breaks off at byte [0-9]+ of " + last + ": what is before it is used$", Read("cut.mcap", whole.Take(last).ToArray()).Notes);
            Assert.Equal(19, Read("cut.mcap", whole.Take(last).ToArray()).Rows);
            Assert.Equal((20, "the recording has no end (its recorder was stopped, or the file is cut off): what is there is used"), Read("stopped.mcap", whole.Take(whole.Length - 8 - 29).ToArray()));

            // a message whose frame name says it is two thousand million letters long
            var bad = (byte[])whole.Clone();
            BitConverter.GetBytes(0x7F7F7F7F).CopyTo(bad, Index(bad, PoseStamped(10.05, 5, 1, 2, 0.3)) + 4 + 8);
            Assert.Equal((19, "1 damaged message(s) or record(s) left out"), Read("message.mcap", bad));

            // a chunk with a wrong bit unpacks as well as a right one: only its checksum knows
            Assert.Equal((20, ""), Read("crc.mcap", Mcap(Twenty(), "lz4", Crc(whole))));
            Assert.Equal("nothing in the recording can be read: 1 damaged chunk(s) of messages left out", Assert.Throws<ArgumentException>(() => Read("crc.mcap", Mcap(Twenty(), "lz4", Crc(whole) ^ 1))).Message);

            Assert.Equal((2, "1 line(s) with values but no time left out"), Read("boot.log", Encoding.UTF8.GetBytes("12:00:01.000 -> a=1\n12:0\u0001:01.250 -> a=2\n12:00:01.500 -> a=3\n")));

            string db = Path.Combine(_dir, "null.db3");
            Db3(db, Twenty());
            using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "UPDATE messages SET data = NULL WHERE id = 3; UPDATE messages SET data = x'00010000' WHERE id = 4;";
                cmd.ExecuteNonQuery();
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Assert.Equal((18, "2 damaged message(s) left out"), Read("null2.db3", File.ReadAllBytes(db)));
        }

        /// <summary>The checksum of the records between the first two records of a plain file and its footer, bit by bit.</summary>
        private static uint Crc(byte[] plainFile)
        {
            int start = 8 + 9 + (int)BitConverter.ToInt64(plainFile, 9);
            uint c = 0xFFFFFFFFu;
            foreach (byte b in plainFile.AsSpan(start, plainFile.Length - 8 - 29 - start))
            {
                c ^= b;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            return ~c;
        }

        /// <summary>[bozuk-kayit] Whatever the damage, a recording of a few kilobytes is read or refused, and never asks for the computer's memory.</summary>
        [Theory]
        [InlineData("")]
        [InlineData("zstd")]
        [InlineData("lz4")]
        [InlineData("db3")]
        public void ADamagedRecordingDoesNotTakeTheProgramDown(string form)
        {
            string path = Path.Combine(_dir, form == "db3" ? "d.db3" : "d.mcap");
            var messages = Twenty().Concat(Enumerable.Range(0, 20).Select(i => ("/joint_states", "sensor_msgs/msg/JointState", 10 + i * 0.01, JointState(10 + i * 0.01, new[] { "a", "b" }, new[] { 0.5, i })))).ToList();
            if (form == "db3") Db3(path, messages);
            else File.WriteAllBytes(path, Mcap(messages, form));
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var whole = File.ReadAllBytes(path);
            var rnd = new Random(7);
            for (int k = 0; k < 400; k++)
            {
                var d = (byte[])whole.Clone();
                int at = rnd.Next(d.Length - 4);
                if (k % 4 == 0) d = d.Take(at + 1).ToArray();
                else
                    for (int i = 0; i < (k % 4 == 1 ? 1 : 4); i++) d[at + i] = k % 4 == 3 ? (byte)0x7F : (byte)rnd.Next(256);
                File.WriteAllBytes(path, d);
                long before = GC.GetAllocatedBytesForCurrentThread();
                try
                {
                    RecordingFormats.Read(path);
                }
                catch (ArgumentException)
                {
                }

                long took = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.True(took < 200_000_000, $"{form} {k}: {took / 1e6:0} MB for a file of {d.Length} bytes");
                if (form == "db3") Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            }
        }

        private string Write(string name, string text)
        {
            string p = Path.Combine(_dir, name);
            File.WriteAllText(p, text);
            return p;
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Q(string s) => JsonValue.Create(s)!.ToJsonString();

        /// <summary>The stage's measure: a real robot's recording drawn over the simulation and its deviation reported, from every form.</summary>
        [Fact]
        public void AFallRecordedAsABagOrALogIsSetBesideTheRun()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.8],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.6,\"accuracy\":\"fast\",\"rate\":500}");
            string z = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"body/\"}")).Select(c => (string)c!["name"]!).First(n => n.EndsWith("/pz", StringComparison.Ordinal));
            var series = Ok(s, "analysis.channel", "{\"name\":\"" + z + "\",\"max\":5000}");
            var t = ((JsonArray)series["time"]!).Select(v => (double)v!).ToArray();
            var h = ((JsonArray)series["channels"]![0]!["values"]!).Select(v => (double)v!).ToArray();
            double At(double time)
            {
                int k = Array.BinarySearch(t, time);
                if (k >= 0) return h[k];
                k = ~k;
                if (k <= 0) return h[0];
                if (k >= t.Length) return h[^1];
                return h[k - 1] + (h[k] - h[k - 1]) * (time - t[k - 1]) / (t[k] - t[k - 1]);
            }

            // the robot's clock: epoch seconds; its tracker reads 3 mm high, at 100 Hz from 0.03 s
            const double epoch = 1_765_000_000;
            var msgs = new List<(string, string, double, byte[])>();
            var log = new StringBuilder();
            for (double time = 0.03; time < 0.57; time += 0.01)
            {
                msgs.Add(("/box", "geometry_msgs/msg/PoseStamped", epoch + time, PoseStamped(epoch + time, 0, 0, At(time) + 0.003, 0)));
                log.Append("t=").Append((time * 1000).ToString("0.###", CultureInfo.InvariantCulture)).Append(" z=").Append((At(time) + 0.003).ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            }

            var files = new List<(string Path, string Column)>
            {
                (Write2("fall.mcap", Mcap(msgs, "")), "/box.pose.z"),
                (Write2("fall-zstd.mcap", Mcap(msgs, "zstd")), "/box.pose.z"),
                (Write2("fall-lz4.mcap", Mcap(msgs, "lz4")), "/box.pose.z"),
                (Write("fall.log", log.ToString()), "z"),
            };
            string db3 = Path.Combine(_dir, "fall.db3");
            Db3(db3, msgs);
            files.Add((db3, "/box.pose.z"));

            foreach (var (path, column) in files)
            {
                string outDir = Path.Combine(_dir, "out-" + Path.GetFileNameWithoutExtension(path) + Path.GetExtension(path).TrimStart('.'));
                var r = Ok(s, "analysis.compare", "{\"path\":" + Q(path) + ",\"offset_s\":0.03,\"channels\":{" + Q(column) + ":\"" + z + "\"},\"tolerance\":{" + Q(column) + ":0.005},\"out\":" + Q(outDir) + "}");
                var row = r["channels"]![0]!;
                Assert.True((long)row["samples"]! >= 50, path + ": " + r.ToJsonString());
                Assert.Equal(-0.003, (double)row["bias"]!, 4);
                Assert.True((bool)r["passed"]!);
                Assert.Empty(r["notes"]!.AsArray());
                string html = File.ReadAllText(Path.Combine(outDir, "report.html"));
                Assert.Equal(2, html.Split("<svg").Length - 1);   // the two runs over each other, their difference below
                Assert.Contains("#0969da", html);
                Assert.Contains("#bc4c00", html);
            }

            // [bozuk-kayit] the robot lost its power: what it recorded before is compared, and the answer says the recording breaks off
            var whole = File.ReadAllBytes(files[0].Path);
            string broken = Write2("fall-broken.mcap", whole.Take(whole.Length * 6 / 10).ToArray());
            var part = Ok(s, "analysis.compare", "{\"path\":" + Q(broken) + ",\"offset_s\":0.03,\"channels\":{\"/box.pose.z\":\"" + z + "\"},\"tolerance\":{\"/box.pose.z\":0.005}}");
            Assert.True((bool)part["passed"]!);
            Assert.InRange((long)part["channels"]![0]!["samples"]!, 15, 45);
            Assert.Contains("breaks off", part["notes"]!.ToJsonString());

            Assert.Equal("invalid_param", (string)Request(s, "analysis.compare", "{\"path\":" + Q(files[0].Path) + ",\"format\":\"bag1\",\"channels\":{\"a\":\"" + z + "\"}}")["error"]!["data"]!["reason"]!);
        }

        private string Write2(string name, byte[] data)
        {
            string p = Path.Combine(_dir, name);
            File.WriteAllBytes(p, data);
            return p;
        }
    }
}
