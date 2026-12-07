using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    public static partial class ScienceFiles
    {
        /// <summary>
        /// [buyuk-veri] An Arrow IPC file (Feather v2) of named double columns, all the same length, in one record batch with
        /// no validity bitmaps and no compression, the metadata as the schema's key–value pairs: "ARROW1", the schema
        /// message, the record batch, the end-of-stream marker, the footer.
        /// </summary>
        public static byte[] Arrow(IReadOnlyList<(string Name, double[] Values)> columns, IReadOnlyDictionary<string, string> metadata)
        {
            long rows = columns.Count == 0 ? 0 : columns[0].Values.Length;
            FlatTable Schema() => new FlatTable()
                .Short(0, 0)   // little endian
                .Child(1, new FlatTables(columns.Select(c => new FlatTable()
                    .Child(0, new FlatString(c.Name))
                    .Byte(1, 0)   // not nullable
                    .Byte(2, 3)   // Type: FloatingPoint
                    .Child(3, new FlatTable().Short(0, 2))   // DOUBLE
                    .Child(5, new FlatTables(new FlatTable[0])))))
                .Child(2, new FlatTables(metadata.Select(kv => new FlatTable().Child(0, new FlatString(kv.Key)).Child(1, new FlatString(kv.Value)))));

            var file = new List<byte>();
            file.AddRange(Encoding.ASCII.GetBytes("ARROW1"));
            file.Add(0);
            file.Add(0);

            // the schema
            var schemaMessage = FlatBuffer.Build(new FlatTable().Short(0, 4).Byte(1, 1).Child(2, Schema()).Long(3, 0));   // V5, Schema
            Encapsulated(file, schemaMessage, Array.Empty<byte>());

            // the record batch: per column a validity buffer of nothing and the values
            var body = new List<byte>();
            var nodes = new List<byte>();
            var buffers = new List<byte>();
            foreach (var (_, values) in columns)
            {
                nodes.AddRange(BitConverter.GetBytes((long)values.Length));
                nodes.AddRange(BitConverter.GetBytes(0L));
                buffers.AddRange(BitConverter.GetBytes((long)body.Count));
                buffers.AddRange(BitConverter.GetBytes(0L));
                buffers.AddRange(BitConverter.GetBytes((long)body.Count));
                buffers.AddRange(BitConverter.GetBytes((long)values.Length * 8));
                foreach (double v in values) body.AddRange(BitConverter.GetBytes(v));
                while (body.Count % 8 != 0) body.Add(0);
            }

            var batch = new FlatTable().Long(0, rows).Child(1, new FlatStructs(nodes.ToArray(), columns.Count)).Child(2, new FlatStructs(buffers.ToArray(), 2 * columns.Count));
            var batchMessage = FlatBuffer.Build(new FlatTable().Short(0, 4).Byte(1, 3).Child(2, batch).Long(3, body.Count));   // V5, RecordBatch
            long batchOffset = file.Count;
            int batchMeta = Encapsulated(file, batchMessage, body.ToArray());

            file.AddRange(BitConverter.GetBytes(-1));   // end of stream
            file.AddRange(BitConverter.GetBytes(0));

            var block = new List<byte>();
            block.AddRange(BitConverter.GetBytes(batchOffset));
            block.AddRange(BitConverter.GetBytes(batchMeta));
            block.AddRange(BitConverter.GetBytes(0));
            block.AddRange(BitConverter.GetBytes((long)body.Count));
            var footer = FlatBuffer.Build(new FlatTable().Short(0, 4).Child(1, Schema()).Child(2, new FlatStructs(Array.Empty<byte>(), 0)).Child(3, new FlatStructs(block.ToArray(), 1)));
            file.AddRange(footer);
            file.AddRange(BitConverter.GetBytes(footer.Length));
            file.AddRange(Encoding.ASCII.GetBytes("ARROW1"));
            return file.ToArray();
        }

        /// <summary>An encapsulated IPC message: the continuation marker, the metadata's length (padded so the body starts on 8), the metadata, the body; returns the prefix and metadata's length.</summary>
        private static int Encapsulated(List<byte> file, byte[] flat, byte[] body)
        {
            int padded = flat.Length;
            while ((8 + padded) % 8 != 0) padded++;
            file.AddRange(BitConverter.GetBytes(-1));
            file.AddRange(BitConverter.GetBytes(padded));
            file.AddRange(flat);
            for (int i = flat.Length; i < padded; i++) file.Add(0);
            file.AddRange(body);
            return 8 + padded;
        }

        // ------------------------------------------------------------------ a small FlatBuffers writer

        /// <summary>A FlatBuffers value written after the table that points at it.</summary>
        private abstract class FlatNode
        {
        }

        private sealed class FlatString : FlatNode
        {
            public FlatString(string text) => Text = text;
            public string Text { get; }
        }

        private sealed class FlatTables : FlatNode
        {
            public FlatTables(IEnumerable<FlatTable> items) => Items = items.ToList();
            public List<FlatTable> Items { get; }
        }

        /// <summary>A vector of structs (8-byte aligned): their bytes and how many.</summary>
        private sealed class FlatStructs : FlatNode
        {
            public FlatStructs(byte[] data, int count)
            {
                Data = data;
                Count = count;
            }

            public byte[] Data { get; }
            public int Count { get; }
        }

        /// <summary>A table: each field a scalar (its little-endian bytes) or a child written after it.</summary>
        private sealed class FlatTable : FlatNode
        {
            public SortedDictionary<int, object> Fields { get; } = new SortedDictionary<int, object>();

            public FlatTable Byte(int i, byte v)
            {
                Fields[i] = new[] { v };
                return this;
            }

            public FlatTable Short(int i, short v)
            {
                Fields[i] = BitConverter.GetBytes(v);
                return this;
            }

            public FlatTable Long(int i, long v)
            {
                Fields[i] = BitConverter.GetBytes(v);
                return this;
            }

            public FlatTable Child(int i, FlatNode v)
            {
                Fields[i] = v;
                return this;
            }
        }

        /// <summary>
        /// Lays a FlatBuffer out front to back: the root offset, then each table after its vtable (each field in an 8-byte
        /// slot), then what its fields point at; every offset points forward.
        /// </summary>
        private static class FlatBuffer
        {
            public static byte[] Build(FlatTable root)
            {
                var b = new List<byte> { 0, 0, 0, 0 };
                int at = Write(b, root);
                Patch(b, 0, at);
                return b.ToArray();
            }

            private static void Align(List<byte> b, int to, int phase = 0)
            {
                while ((b.Count + phase) % to != 0) b.Add(0);
            }

            private static void Patch(List<byte> b, int slot, int target)
            {
                var v = BitConverter.GetBytes(target - slot);
                for (int k = 0; k < 4; k++) b[slot + k] = v[k];
            }

            private static int Write(List<byte> b, FlatNode node)
            {
                switch (node)
                {
                    case FlatString s:
                    {
                        Align(b, 4);
                        int at = b.Count;
                        var bytes = Encoding.UTF8.GetBytes(s.Text);
                        b.AddRange(BitConverter.GetBytes(bytes.Length));
                        b.AddRange(bytes);
                        b.Add(0);
                        return at;
                    }
                    case FlatStructs v:
                    {
                        Align(b, 8, 4);   // the elements after the count start on 8
                        int at = b.Count;
                        b.AddRange(BitConverter.GetBytes(v.Count));
                        b.AddRange(v.Data);
                        return at;
                    }
                    case FlatTables v:
                    {
                        Align(b, 4);
                        int at = b.Count;
                        b.AddRange(BitConverter.GetBytes(v.Items.Count));
                        int first = b.Count;
                        for (int k = 0; k < v.Items.Count; k++) b.AddRange(new byte[4]);
                        for (int k = 0; k < v.Items.Count; k++) Patch(b, first + 4 * k, Write(b, v.Items[k]));
                        return at;
                    }
                    case FlatTable t:
                    {
                        int count = t.Fields.Count == 0 ? 0 : t.Fields.Keys.Max() + 1;
                        Align(b, 2);
                        int vtable = b.Count;
                        b.AddRange(BitConverter.GetBytes((short)(4 + 2 * count)));
                        b.AddRange(BitConverter.GetBytes((short)(8 + 8 * t.Fields.Count)));
                        var slotOf = new Dictionary<int, int>();
                        int n = 0;
                        foreach (int i in t.Fields.Keys) slotOf[i] = 8 + 8 * n++;
                        for (int i = 0; i < count; i++) b.AddRange(BitConverter.GetBytes((short)(slotOf.TryGetValue(i, out int o) ? o : 0)));
                        Align(b, 8);
                        int table = b.Count;
                        b.AddRange(BitConverter.GetBytes(table - vtable));
                        b.AddRange(new byte[4]);
                        var children = new List<(int Slot, FlatNode Node)>();
                        foreach (var (i, value) in t.Fields)
                        {
                            int slot = b.Count;
                            var bytes = new byte[8];
                            if (value is byte[] scalar) Array.Copy(scalar, bytes, scalar.Length);
                            else children.Add((slot, (FlatNode)value));
                            b.AddRange(bytes);
                        }

                        foreach (var (slot, child) in children) Patch(b, slot, Write(b, child));
                        return table;
                    }
                    default:
                        throw new ArgumentException("not a FlatBuffers value");
                }
            }
        }
    }
}
