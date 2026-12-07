using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    public static partial class ScienceFiles
    {
        private const ulong Undefined = ulong.MaxValue;

        /// <summary>
        /// [buyuk-veri] An HDF5 file of named double columns: a name with slashes ("body/Kutu/z") is a dataset in nested groups,
        /// so a reader finds it by the same path; each dataset one-dimensional, contiguous, IEEE little-endian; the metadata as
        /// string attributes on the root, a "unit:name" entry as the dataset's own "unit". Version 2 superblock, version 2
        /// object headers with compact links (HDF5 1.8 and later read it), each with its Jenkins lookup3 checksum.
        /// </summary>
        public static byte[] Hdf5(IReadOnlyList<(string Name, double[] Values)> columns, IReadOnlyDictionary<string, string> metadata) =>
            Hdf5Arrays(columns.Select(c => (c.Name, (Array)c.Values, new[] { c.Values.Length })).ToList(), metadata);

        /// <summary>
        /// [sentetik-veri] An HDF5 file of named arrays of any shape (C order): bytes as uint8, ushorts as uint16, floats as
        /// float32, doubles as float64; names and metadata as <see cref="Hdf5(IReadOnlyList{ValueTuple{string, double[]}}, IReadOnlyDictionary{string, string})"/>.
        /// </summary>
        public static byte[] Hdf5Arrays(IReadOnlyList<(string Name, Array Data, int[] Shape)> arrays, IReadOnlyDictionary<string, string> metadata)
        {
            var root = new H5Group();
            foreach (var kv in metadata.Where(kv => !kv.Key.StartsWith("unit:", StringComparison.Ordinal))) root.Attributes.Add((kv.Key, kv.Value));
            foreach (var (name, values, shape) in arrays)
            {
                var parts = name.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) parts = new[] { "_" };
                var g = root;
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    if (!(g.Children.FirstOrDefault(c => c.Name == parts[i]).Node is H5Group next))
                    {
                        next = new H5Group();
                        g.Children.Add((parts[i], next));
                    }

                    g = next;
                }

                var ds = new H5Dataset(values, shape);
                if (metadata.TryGetValue("unit:" + name, out var unit)) ds.Attributes.Add(("unit", unit));
                string leaf = parts[parts.Length - 1];
                while (g.Children.Any(c => c.Name == leaf)) leaf += "_";
                g.Children.Add((leaf, ds));
            }

            // addresses: the superblock, every object header (depth first), then the data
            var order = new List<H5Node>();
            void Visit(H5Node n)
            {
                order.Add(n);
                if (n is H5Group g)
                    foreach (var (_, c) in g.Children)
                        Visit(c);
            }

            Visit(root);
            ulong at = 48;
            foreach (var n in order)
            {
                n.Address = at;
                at += (ulong)n.Header(0).Length;   // its size does not depend on the addresses in it
            }

            foreach (var d in order.OfType<H5Dataset>())
            {
                at = (at + 7) / 8 * 8;
                d.DataAddress = at;
                at += (ulong)d.Raw.Length;
            }

            var file = new byte[at];
            var sb = new List<byte>();
            sb.AddRange(new byte[] { 0x89, (byte)'H', (byte)'D', (byte)'F', 0x0D, 0x0A, 0x1A, 0x0A, 2, 8, 8, 0 });
            sb.AddRange(BitConverter.GetBytes(0UL));   // base address
            sb.AddRange(BitConverter.GetBytes(Undefined));   // no superblock extension
            sb.AddRange(BitConverter.GetBytes(at));   // end of file
            sb.AddRange(BitConverter.GetBytes(root.Address));
            sb.AddRange(BitConverter.GetBytes(Lookup3(sb.ToArray())));
            sb.CopyTo(file);
            foreach (var n in order) n.Header(n.Address).CopyTo(file, (int)n.Address);
            foreach (var d in order.OfType<H5Dataset>()) d.Raw.CopyTo(file, (int)d.DataAddress);
            return file;
        }

        private abstract class H5Node
        {
            public ulong Address { get; set; }
            public List<(string Name, string Value)> Attributes { get; } = new List<(string, string)>();

            protected abstract IEnumerable<(int Type, byte[] Data)> Messages();

            /// <summary>The version 2 object header: "OHDR", its messages, the checksum.</summary>
            public byte[] Header(ulong address)
            {
                var body = new List<byte>();
                foreach (var (type, data) in Messages().Concat(Attributes.Select(a => (12, Attribute(a.Name, a.Value)))))
                {
                    body.Add((byte)type);
                    body.AddRange(BitConverter.GetBytes((ushort)data.Length));
                    body.Add(0);   // message flags
                    body.AddRange(data);
                }

                var h = new List<byte> { (byte)'O', (byte)'H', (byte)'D', (byte)'R', 2, 2 };   // version 2; chunk size in 4 bytes
                h.AddRange(BitConverter.GetBytes((uint)body.Count));
                h.AddRange(body);
                h.AddRange(BitConverter.GetBytes(Lookup3(h.ToArray())));
                return h.ToArray();
            }
        }

        private sealed class H5Group : H5Node
        {
            public List<(string Name, H5Node Node)> Children { get; } = new List<(string, H5Node)>();

            protected override IEnumerable<(int Type, byte[] Data)> Messages()
            {
                var info = new List<byte> { 0, 0 };   // link info: version 0, no creation order
                info.AddRange(BitConverter.GetBytes(Undefined));   // no fractal heap
                info.AddRange(BitConverter.GetBytes(Undefined));   // no name index
                yield return (2, info.ToArray());
                yield return (10, new byte[] { 0, 0 });   // group info
                foreach (var (name, node) in Children)
                {
                    var n = Encoding.UTF8.GetBytes(name);
                    var link = new List<byte> { 1 };   // version 1
                    if (n.Length < 256) link.AddRange(new byte[] { 0x10, 1, (byte)n.Length });   // a UTF-8 name, its length in a byte
                    else
                    {
                        link.AddRange(new byte[] { 0x11, 1 });
                        link.AddRange(BitConverter.GetBytes((ushort)n.Length));
                    }

                    link.AddRange(n);
                    link.AddRange(BitConverter.GetBytes(node.Address));   // a hard link
                    yield return (6, link.ToArray());
                }
            }
        }

        private sealed class H5Dataset : H5Node
        {
            public H5Dataset(Array values, int[] shape)
            {
                Shape = shape;
                Raw = new byte[Buffer.ByteLength(values)];
                Buffer.BlockCopy(values, 0, Raw, 0, Raw.Length);
                Type = values switch
                {
                    double[] => FloatType(8),
                    float[] => FloatType(4),
                    ushort[] => IntegerType(2),
                    byte[] => IntegerType(1),
                    _ => throw new ArgumentException("bytes, ushorts, floats or doubles")
                };
            }

            public int[] Shape { get; }
            public byte[] Raw { get; }
            public byte[] Type { get; }
            public ulong DataAddress { get; set; }

            protected override IEnumerable<(int Type, byte[] Data)> Messages()
            {
                var space = new List<byte> { 2, (byte)Shape.Length, 0, 1 };   // version 2, its rank, no maxima, simple
                foreach (int n in Shape) space.AddRange(BitConverter.GetBytes((ulong)n));
                yield return (1, space.ToArray());
                yield return (3, Type);
                yield return (5, new byte[] { 3, 0x05 });   // fill value: version 3, allocated early, never written
                var layout = new List<byte> { 3, 1 };   // version 3, contiguous
                layout.AddRange(BitConverter.GetBytes(DataAddress));
                layout.AddRange(BitConverter.GetBytes((ulong)Raw.Length));
                yield return (8, layout.ToArray());
            }
        }

        /// <summary>IEEE 754 little-endian, double or single: class 1 version 1, the sign at the top bit, the exponent biased.</summary>
        private static byte[] FloatType(int size)
        {
            bool d = size == 8;
            var t = new List<byte> { 0x11, 0x20, (byte)(d ? 63 : 31), 0 };
            t.AddRange(BitConverter.GetBytes((uint)size));
            t.AddRange(BitConverter.GetBytes((ushort)0));
            t.AddRange(BitConverter.GetBytes((ushort)(8 * size)));
            t.AddRange(d ? new byte[] { 52, 11, 0, 52 } : new byte[] { 23, 8, 0, 23 });
            t.AddRange(BitConverter.GetBytes(d ? 1023u : 127u));
            return t.ToArray();
        }

        /// <summary>An unsigned little-endian integer: class 0 version 1.</summary>
        private static byte[] IntegerType(int size)
        {
            var t = new List<byte> { 0x10, 0, 0, 0 };
            t.AddRange(BitConverter.GetBytes((uint)size));
            t.AddRange(BitConverter.GetBytes((ushort)0));
            t.AddRange(BitConverter.GetBytes((ushort)(8 * size)));
            return t.ToArray();
        }

        /// <summary>A scalar fixed-length UTF-8 string attribute (version 3).</summary>
        private static byte[] Attribute(string name, string value)
        {
            var n = Encoding.UTF8.GetBytes(name + "\0");
            var v = Encoding.UTF8.GetBytes(value);
            if (v.Length == 0) v = new byte[1];
            var type = new List<byte> { 0x13, 0x11, 0, 0 };   // string, null-padded, UTF-8
            type.AddRange(BitConverter.GetBytes((uint)v.Length));
            var space = new byte[] { 2, 0, 0, 0 };   // scalar
            var a = new List<byte> { 3, 0 };
            a.AddRange(BitConverter.GetBytes((ushort)n.Length));
            a.AddRange(BitConverter.GetBytes((ushort)type.Count));
            a.AddRange(BitConverter.GetBytes((ushort)space.Length));
            a.Add(1);   // the name in UTF-8
            a.AddRange(n);
            a.AddRange(type);
            a.AddRange(space);
            a.AddRange(v);
            return a.ToArray();
        }

        /// <summary>Bob Jenkins' lookup3 hashlittle with seed 0: HDF5's metadata checksum.</summary>
        public static uint Lookup3(byte[] k)
        {
            uint a, b, c;
            int length = k.Length, o = 0;
            a = b = c = 0xdeadbeef + (uint)length;
            static uint Rot(uint x, int r) => (x << r) | (x >> (32 - r));
            uint W(int i) => (uint)(k[i] | k[i + 1] << 8 | k[i + 2] << 16 | k[i + 3] << 24);
            while (length > 12)
            {
                a += W(o);
                b += W(o + 4);
                c += W(o + 8);
                a -= c; a ^= Rot(c, 4); c += b;
                b -= a; b ^= Rot(a, 6); a += c;
                c -= b; c ^= Rot(b, 8); b += a;
                a -= c; a ^= Rot(c, 16); c += b;
                b -= a; b ^= Rot(a, 19); a += c;
                c -= b; c ^= Rot(b, 4); b += a;
                length -= 12;
                o += 12;
            }

            if (length == 0) return c;
            for (int i = length - 1; i >= 0; i--)
            {
                uint v = (uint)k[o + i] << (8 * (i % 4));
                if (i >= 8) c += v;
                else if (i >= 4) b += v;
                else a += v;
            }

            c ^= b; c -= Rot(b, 14);
            a ^= c; a -= Rot(c, 11);
            b ^= a; b -= Rot(a, 25);
            c ^= b; c -= Rot(b, 16);
            a ^= c; a -= Rot(c, 4);
            b ^= a; b -= Rot(a, 14);
            c ^= b; c -= Rot(b, 24);
            return c;
        }
    }
}
