using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [sentetik-veri] A ROS 2 bag: a folder with metadata.yaml and one MCAP file (one uncompressed chunk, its message
    /// indexes, and the summary with the schemas, the channels, the statistics and the chunk index), the messages CDR
    /// (little-endian) sensor_msgs/msg/Image and sensor_msgs/msg/CameraInfo. ros2 bag, rosbags and Foxglove read it.
    /// </summary>
    public sealed class RosBag2
    {
        private readonly List<(string Topic, string Type)> _topics = new List<(string, string)>();
        private readonly List<(int Channel, long Nanoseconds, byte[] Cdr)> _messages = new List<(int, long, byte[])>();

        private int Topic(string topic, string type)
        {
            int i = _topics.IndexOf((topic, type));
            if (i >= 0) return i;
            _topics.Add((topic, type));
            return _topics.Count - 1;
        }

        /// <summary>A picture: rgb8 (3 bytes a pixel), 32FC1 (a float a pixel) or 16UC1 (a ushort a pixel), little-endian.</summary>
        public void Image(string topic, long nanoseconds, string frameId, int width, int height, string encoding, byte[] data)
        {
            int bytesPerPixel = encoding switch { "rgb8" => 3, "32FC1" => 4, "16UC1" => 2, "mono8" => 1, _ => throw new ArgumentException("rgb8, 32FC1, 16UC1 or mono8") };
            var c = new Cdr();
            c.Header(nanoseconds, frameId);
            c.U32((uint)height);
            c.U32((uint)width);
            c.String(encoding);
            c.U8(0);
            c.U32((uint)(width * bytesPerPixel));
            c.Bytes(data);
            _messages.Add((Topic(topic, "sensor_msgs/msg/Image"), nanoseconds, c.ToArray()));
        }

        /// <summary>A pinhole camera's calibration: K (row-major 3 × 3), no distortion, P = [K | 0].</summary>
        public void CameraInfo(string topic, long nanoseconds, string frameId, int width, int height, double[] k)
        {
            var c = new Cdr();
            c.Header(nanoseconds, frameId);
            c.U32((uint)height);
            c.U32((uint)width);
            c.String("plumb_bob");
            c.F64s(new double[5], true);
            c.F64s(k, false);
            c.F64s(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, false);
            c.F64s(new[] { k[0], k[1], k[2], 0, k[3], k[4], k[5], 0, k[6], k[7], k[8], 0 }, false);
            c.U32(0);
            c.U32(0);
            c.U32(0);   // roi: x, y offset, height, width, do_rectify
            c.U32(0);
            c.U32(0);
            c.U32(0);
            c.U8(0);
            _messages.Add((Topic(topic, "sensor_msgs/msg/CameraInfo"), nanoseconds, c.ToArray()));
        }

        /// <summary>Writes the bag into <paramref name="folder"/> (created): metadata.yaml and its .mcap; returns the files.</summary>
        public IReadOnlyList<string> Save(string folder)
        {
            Directory.CreateDirectory(folder);
            string name = Path.GetFileName(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string mcap = Path.Combine(folder, name + "_0.mcap");
            File.WriteAllBytes(mcap, Mcap());
            File.WriteAllText(Path.Combine(folder, "metadata.yaml"), Metadata(Path.GetFileName(mcap)));
            return new[] { Path.Combine(folder, "metadata.yaml"), mcap };
        }

        private string Metadata(string file)
        {
            var inv = CultureInfo.InvariantCulture;
            long start = _messages.Count > 0 ? _messages.Min(m => m.Nanoseconds) : 0, end = _messages.Count > 0 ? _messages.Max(m => m.Nanoseconds) : 0;
            var sb = new StringBuilder();
            sb.Append("rosbag2_bagfile_information:\n  version: 5\n  storage_identifier: mcap\n");
            sb.Append("  duration:\n    nanoseconds: ").Append((end - start).ToString(inv)).Append('\n');
            sb.Append("  starting_time:\n    nanoseconds_since_epoch: ").Append(start.ToString(inv)).Append('\n');
            sb.Append("  message_count: ").Append(_messages.Count.ToString(inv)).Append('\n');
            sb.Append("  topics_with_message_count:\n");
            for (int i = 0; i < _topics.Count; i++)
            {
                sb.Append("    - topic_metadata:\n        name: ").Append(_topics[i].Topic).Append("\n        type: ").Append(_topics[i].Type)
                  .Append("\n        serialization_format: cdr\n        offered_qos_profiles: \"\"\n      message_count: ")
                  .Append(_messages.Count(m => m.Channel == i).ToString(inv)).Append('\n');
            }

            sb.Append("  compression_format: \"\"\n  compression_mode: \"\"\n  relative_file_paths:\n    - ").Append(file).Append('\n');
            sb.Append("  files:\n    - path: ").Append(file).Append("\n      starting_time:\n        nanoseconds_since_epoch: ").Append(start.ToString(inv))
              .Append("\n      duration:\n        nanoseconds: ").Append((end - start).ToString(inv)).Append("\n      message_count: ").Append(_messages.Count.ToString(inv)).Append('\n');
            return sb.ToString();
        }

        // ------------------------------------------------------------------ MCAP

        private static readonly byte[] Magic = { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', 0x30, (byte)'\r', (byte)'\n' };

        private byte[] Mcap()
        {
            var f = new Buf();
            f.Raw(Magic);
            f.Record(0x01, r =>
            {
                r.Str("ros2");
                r.Str("RobotWin Studio");
            });

            var schemas = _topics.Select(t => t.Type).Distinct().ToList();
            void Schemas(Buf b)
            {
                for (int s = 0; s < schemas.Count; s++)
                {
                    b.Record(0x03, r =>
                    {
                        r.U16((ushort)(s + 1));
                        r.Str(schemas[s]);
                        r.Str("ros2msg");
                        var text = Encoding.UTF8.GetBytes(Definition(schemas[s]));
                        r.U32((uint)text.Length);
                        r.Raw(text);
                    });
                }
            }

            void Channels(Buf b)
            {
                for (int c = 0; c < _topics.Count; c++)
                {
                    b.Record(0x04, r =>
                    {
                        r.U16((ushort)c);
                        r.U16((ushort)(schemas.IndexOf(_topics[c].Type) + 1));
                        r.Str(_topics[c].Topic);
                        r.Str("cdr");
                        r.U32(0);   // no metadata
                    });
                }
            }

            Schemas(f);
            Channels(f);

            // one chunk with every message, then its message indexes
            var records = new Buf();
            var offsets = new Dictionary<int, List<(long Time, long Offset)>>();
            var sequence = new Dictionary<int, uint>();
            foreach (var (channel, ns, cdr) in _messages.OrderBy(m => m.Nanoseconds))
            {
                if (!offsets.TryGetValue(channel, out var list)) offsets[channel] = list = new List<(long, long)>();
                list.Add((ns, records.Length));
                sequence[channel] = sequence.TryGetValue(channel, out uint q) ? q + 1 : 0;
                records.Record(0x05, r =>
                {
                    r.U16((ushort)channel);
                    r.U32(sequence[channel]);
                    r.U64((ulong)ns);
                    r.U64((ulong)ns);
                    r.Raw(cdr);
                });
            }

            long first = _messages.Count > 0 ? _messages.Min(m => m.Nanoseconds) : 0, last = _messages.Count > 0 ? _messages.Max(m => m.Nanoseconds) : 0;
            long chunkStart = f.Length;
            var body = records.ToArray();
            f.Record(0x06, r =>
            {
                r.U64((ulong)first);
                r.U64((ulong)last);
                r.U64((ulong)body.Length);
                r.U32(0);   // no CRC
                r.Str("");
                r.U64((ulong)body.Length);
                r.Raw(body);
            });
            long chunkLength = f.Length - chunkStart;
            long indexStart = f.Length;
            var indexAt = new Dictionary<int, long>();
            foreach (var (channel, list) in offsets.OrderBy(x => x.Key))
            {
                indexAt[channel] = f.Length;
                f.Record(0x07, r =>
                {
                    r.U16((ushort)channel);
                    r.U32((uint)(list.Count * 16));
                    foreach (var (time, offset) in list)
                    {
                        r.U64((ulong)time);
                        r.U64((ulong)offset);
                    }
                });
            }

            long indexLength = f.Length - indexStart;
            f.Record(0x0F, r => r.U32(0));   // data end, no CRC

            long summaryStart = f.Length;
            Schemas(f);
            Channels(f);
            f.Record(0x0B, r =>
            {
                r.U64((ulong)_messages.Count);
                r.U16((ushort)schemas.Count);
                r.U32((uint)_topics.Count);
                r.U32(0);   // attachments
                r.U32(0);   // metadata
                r.U32(1);   // chunks
                r.U64((ulong)first);
                r.U64((ulong)last);
                r.U32((uint)(_topics.Count * 10));
                for (int c = 0; c < _topics.Count; c++)
                {
                    r.U16((ushort)c);
                    r.U64((ulong)_messages.Count(m => m.Channel == c));
                }
            });
            f.Record(0x08, r =>
            {
                r.U64((ulong)first);
                r.U64((ulong)last);
                r.U64((ulong)chunkStart);
                r.U64((ulong)chunkLength);
                r.U32((uint)(indexAt.Count * 10));
                foreach (var (channel, at) in indexAt.OrderBy(x => x.Key))
                {
                    r.U16((ushort)channel);
                    r.U64((ulong)at);
                }

                r.U64((ulong)indexLength);
                r.Str("");
                r.U64((ulong)body.Length);
                r.U64((ulong)body.Length);
            });
            f.Record(0x02, r =>
            {
                r.U64((ulong)summaryStart);
                r.U64(0);   // no summary offsets
                r.U32(0);   // no CRC
            });
            f.Raw(Magic);
            return f.ToArray();
        }

        /// <summary>The message definitions, each with the ones it uses after it (as ros2 bag writes them).</summary>
        private static string Definition(string type)
        {
            const string sep = "\n================================================================================\n";
            const string header = "MSG: std_msgs/Header\nbuiltin_interfaces/Time stamp\nstring frame_id" + sep + "MSG: builtin_interfaces/Time\nint32 sec\nuint32 nanosec";
            return type switch
            {
                "sensor_msgs/msg/Image" => "std_msgs/Header header\nuint32 height\nuint32 width\nstring encoding\nuint8 is_bigendian\nuint32 step\nuint8[] data" + sep + header,
                "sensor_msgs/msg/CameraInfo" => "std_msgs/Header header\nuint32 height\nuint32 width\nstring distortion_model\nfloat64[] d\nfloat64[9] k\nfloat64[9] r\nfloat64[12] p\nuint32 binning_x\nuint32 binning_y\nsensor_msgs/RegionOfInterest roi"
                    + sep + header + sep + "MSG: sensor_msgs/RegionOfInterest\nuint32 x_offset\nuint32 y_offset\nuint32 height\nuint32 width\nbool do_rectify",
                _ => throw new ArgumentException(type)
            };
        }

        /// <summary>Little-endian bytes with MCAP's records and strings.</summary>
        private sealed class Buf
        {
            private readonly MemoryStream _s = new MemoryStream();
            public long Length => _s.Length;
            public void Raw(byte[] b) => _s.Write(b, 0, b.Length);
            public void U16(ushort v) => Raw(BitConverter.GetBytes(v));
            public void U32(uint v) => Raw(BitConverter.GetBytes(v));
            public void U64(ulong v) => Raw(BitConverter.GetBytes(v));

            public void Str(string s)
            {
                var b = Encoding.UTF8.GetBytes(s);
                U32((uint)b.Length);
                Raw(b);
            }

            public void Record(byte op, Action<Buf> content)
            {
                var c = new Buf();
                content(c);
                var bytes = c.ToArray();
                _s.WriteByte(op);
                U64((ulong)bytes.Length);
                Raw(bytes);
            }

            public byte[] ToArray() => _s.ToArray();
        }

        /// <summary>CDR, little-endian: the 4-byte encapsulation header, then each value aligned to its size from after it.</summary>
        private sealed class Cdr
        {
            private readonly List<byte> _b = new List<byte> { 0, 1, 0, 0 };

            private void Align(int n)
            {
                while ((_b.Count - 4) % n != 0) _b.Add(0);
            }

            public void U8(byte v) => _b.Add(v);

            public void U32(uint v)
            {
                Align(4);
                _b.AddRange(BitConverter.GetBytes(v));
            }

            public void String(string s)
            {
                var b = Encoding.UTF8.GetBytes(s);
                U32((uint)b.Length + 1);
                _b.AddRange(b);
                _b.Add(0);
            }

            public void Bytes(byte[] data)
            {
                U32((uint)data.Length);
                _b.AddRange(data);
            }

            public void F64s(double[] values, bool sequence)
            {
                if (sequence) U32((uint)values.Length);
                foreach (double v in values)
                {
                    Align(8);
                    _b.AddRange(BitConverter.GetBytes(v));
                }
            }

            public void Header(long nanoseconds, string frameId)
            {
                U32((uint)(nanoseconds / 1_000_000_000));   // sec (int32)
                U32((uint)(nanoseconds % 1_000_000_000));
                String(frameId);
            }

            public byte[] ToArray() => _b.ToArray();
        }
    }
}
