using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [buyuk-veri] Result files other tools read: Parquet (columns of doubles, uncompressed, one row group, PLAIN encoding,
    /// the metadata as key–value pairs), VTK's XML unstructured grid (.vtu: points, cells, point data), and a moment's geometry
    /// as binary STL or glTF binary (.glb).
    /// </summary>
    public static partial class ScienceFiles
    {
        // ================================================================ Parquet

        /// <summary>A Parquet file of named double columns (all the same length) with key–value metadata.</summary>
        public static byte[] Parquet(IReadOnlyList<(string Name, double[] Values)> columns, IReadOnlyDictionary<string, string> metadata)
        {
            long rows = columns.Count == 0 ? 0 : columns[0].Values.Length;
            var file = new MemoryStream();
            void Put(byte[] b) => file.Write(b, 0, b.Length);
            Put(Encoding.ASCII.GetBytes("PAR1"));
            var chunks = new List<(string Name, long Offset, long Size)>();
            foreach (var (name, values) in columns)
            {
                var data = new byte[values.Length * 8];
                for (int i = 0; i < values.Length; i++)
                {
                    var b = BitConverter.GetBytes(values[i]);
                    if (!BitConverter.IsLittleEndian) Array.Reverse(b);
                    Buffer.BlockCopy(b, 0, data, 8 * i, 8);
                }

                var header = new Thrift();
                header.I32(1, 0);   // DATA_PAGE
                header.I32(2, data.Length);
                header.I32(3, data.Length);
                header.BeginStruct(5);   // DataPageHeader
                header.I32(1, values.Length);
                header.I32(2, 0);   // PLAIN
                header.I32(3, 3);   // RLE (no levels: the column is required)
                header.I32(4, 3);
                header.EndStruct();
                header.Stop();
                long offset = file.Position;
                var hb = header.ToArray();
                Put(hb);
                Put(data);
                chunks.Add((name, offset, hb.Length + data.Length));
            }

            var meta = new Thrift();
            meta.I32(1, 1);   // version
            meta.BeginList(2, 12, columns.Count + 1);   // schema: the root, then each column
            meta.BeginElement();
            meta.String(4, "schema");
            meta.I32(5, columns.Count);
            meta.EndElement();
            foreach (var (name, _) in columns)
            {
                meta.BeginElement();
                meta.I32(1, 5);   // DOUBLE
                meta.I32(3, 0);   // REQUIRED
                meta.String(4, name);
                meta.EndElement();
            }

            meta.I64(3, rows);
            meta.BeginList(4, 12, 1);   // one row group
            meta.BeginElement();
            meta.BeginList(1, 12, chunks.Count);
            foreach (var c in chunks)
            {
                meta.BeginElement();
                meta.I64(2, c.Offset);
                meta.BeginStruct(3);   // ColumnMetaData
                meta.I32(1, 5);
                meta.BeginList(2, 5, 1);
                meta.ListI32(0);   // PLAIN
                meta.BeginList(3, 8, 1);
                meta.ListString(c.Name);
                meta.I32(4, 0);   // UNCOMPRESSED
                meta.I64(5, rows);
                meta.I64(6, c.Size);
                meta.I64(7, c.Size);
                meta.I64(9, c.Offset);
                meta.EndStruct();
                meta.EndElement();
            }

            meta.I64(2, chunks.Sum(c => c.Size));
            meta.I64(3, rows);
            meta.EndElement();
            if (metadata.Count > 0)
            {
                meta.BeginList(5, 12, metadata.Count);
                foreach (var kv in metadata)
                {
                    meta.BeginElement();
                    meta.String(1, kv.Key);
                    meta.String(2, kv.Value);
                    meta.EndElement();
                }
            }

            meta.String(6, "RobotWin Studio " + Automation.BuildInfo.Line);
            meta.Stop();
            var mb = meta.ToArray();
            Put(mb);
            Put(BitConverter.GetBytes(mb.Length));
            Put(Encoding.ASCII.GetBytes("PAR1"));
            return file.ToArray();
        }

        /// <summary>Thrift's compact protocol, as far as Parquet's footer needs it.</summary>
        private sealed class Thrift
        {
            private readonly MemoryStream _s = new MemoryStream();
            private readonly Stack<int> _last = new Stack<int>();
            private int _field;

            public Thrift() => _field = 0;

            private void Varint(ulong v)
            {
                while (v >= 0x80)
                {
                    _s.WriteByte((byte)(v | 0x80));
                    v >>= 7;
                }

                _s.WriteByte((byte)v);
            }

            private static ulong Zig(long v) => (ulong)((v << 1) ^ (v >> 63));

            private void Header(int id, int type)
            {
                int delta = id - _field;
                if (delta > 0 && delta <= 15) _s.WriteByte((byte)(delta << 4 | type));
                else
                {
                    _s.WriteByte((byte)type);
                    Varint(Zig(id));
                }

                _field = id;
            }

            public void I32(int id, int v)
            {
                Header(id, 5);
                Varint(Zig(v));
            }

            public void I64(int id, long v)
            {
                Header(id, 6);
                Varint(Zig(v));
            }

            public void String(int id, string v)
            {
                Header(id, 8);
                var b = Encoding.UTF8.GetBytes(v);
                Varint((ulong)b.Length);
                _s.Write(b, 0, b.Length);
            }

            public void BeginStruct(int id)
            {
                Header(id, 12);
                _last.Push(_field);
                _field = 0;
            }

            public void EndStruct()
            {
                _s.WriteByte(0);
                _field = _last.Pop();
            }

            public void BeginList(int id, int elementType, int size)
            {
                Header(id, 9);
                if (size < 15) _s.WriteByte((byte)(size << 4 | elementType));
                else
                {
                    _s.WriteByte((byte)(0xF0 | elementType));
                    Varint((ulong)size);
                }
            }

            /// <summary>A struct inside a list: its own field ids from zero, closed with a stop.</summary>
            public void BeginElement()
            {
                _last.Push(_field);
                _field = 0;
            }

            public void EndElement()
            {
                _s.WriteByte(0);
                _field = _last.Pop();
            }

            public void ListI32(int v) => Varint(Zig(v));

            public void ListString(string v)
            {
                var b = Encoding.UTF8.GetBytes(v);
                Varint((ulong)b.Length);
                _s.Write(b, 0, b.Length);
            }

            public void Stop() => _s.WriteByte(0);

            public byte[] ToArray() => _s.ToArray();
        }

        // ================================================================ VTK

        /// <summary>
        /// A VTK XML unstructured grid (ASCII): points, cells by their VTK type and corner list, and point data (a value per point,
        /// or three for a vector).
        /// </summary>
        public static string Vtu(IReadOnlyList<Vec3> points, IReadOnlyList<(int Type, int[] Nodes)> cells, IReadOnlyList<(string Name, int Components, double[] Values)> pointData,
            IReadOnlyDictionary<string, string>? fieldData = null)
        {
            var inv = CultureInfo.InvariantCulture;
            var s = new StringBuilder();
            s.Append("<?xml version=\"1.0\"?>\n<VTKFile type=\"UnstructuredGrid\" version=\"1.0\" byte_order=\"LittleEndian\">\n<UnstructuredGrid>\n");
            if (fieldData != null && fieldData.Count > 0)
            {
                s.Append("<FieldData>\n");
                foreach (var kv in fieldData)
                {
                    var b = Encoding.UTF8.GetBytes(kv.Value);
                    s.Append("<DataArray type=\"UInt8\" Name=\"").Append(System.Security.SecurityElement.Escape(kv.Key)).Append("\" NumberOfTuples=\"").Append(b.Length).Append("\" format=\"ascii\">")
                     .Append(string.Join(" ", b.Select(x => x.ToString(inv)))).Append("</DataArray>\n");
                }

                s.Append("</FieldData>\n");
            }

            s.Append("<Piece NumberOfPoints=\"").Append(points.Count).Append("\" NumberOfCells=\"").Append(cells.Count).Append("\">\n");
            s.Append("<Points><DataArray type=\"Float64\" NumberOfComponents=\"3\" format=\"ascii\">\n");
            foreach (var p in points) s.Append(p.X.ToString("R", inv)).Append(' ').Append(p.Y.ToString("R", inv)).Append(' ').Append(p.Z.ToString("R", inv)).Append('\n');
            s.Append("</DataArray></Points>\n<Cells>\n<DataArray type=\"Int32\" Name=\"connectivity\" format=\"ascii\">\n");
            foreach (var c in cells) s.Append(string.Join(" ", c.Nodes.Select(x => x.ToString(inv)))).Append('\n');
            s.Append("</DataArray>\n<DataArray type=\"Int32\" Name=\"offsets\" format=\"ascii\">\n");
            int off = 0;
            foreach (var c in cells)
            {
                off += c.Nodes.Length;
                s.Append(off.ToString(inv)).Append(' ');
            }

            s.Append("\n</DataArray>\n<DataArray type=\"UInt8\" Name=\"types\" format=\"ascii\">\n").Append(string.Join(" ", cells.Select(c => c.Type.ToString(inv)))).Append("\n</DataArray>\n</Cells>\n");
            if (pointData.Count > 0)
            {
                s.Append("<PointData>\n");
                foreach (var (name, comps, values) in pointData)
                    s.Append("<DataArray type=\"Float64\" Name=\"").Append(System.Security.SecurityElement.Escape(name)).Append("\" NumberOfComponents=\"").Append(comps).Append("\" format=\"ascii\">\n")
                     .Append(string.Join(" ", values.Select(v => double.IsFinite(v) ? v.ToString("R", inv) : "0"))).Append("\n</DataArray>\n");
                s.Append("</PointData>\n");
            }

            return s.Append("</Piece>\n</UnstructuredGrid>\n</VTKFile>\n").ToString();
        }

        // ================================================================ geometry

        /// <summary>A body's solid as triangles in the world: boxes, spheres, cylinders, hulls and meshes.</summary>
        public static (List<Vec3> Vertices, List<int> Indices) Tessellate(CollisionShape shape, Vec3 position, Quat orientation)
        {
            var v = new List<Vec3>();
            var idx = new List<int>();
            void Add(MeshModel m)
            {
                int b = v.Count;
                v.AddRange(m.Vertices);
                idx.AddRange(m.Indices.Select(i => i + b));
            }

            switch (shape.Kind)
            {
                case ShapeKind.Box:
                {
                    var h = shape.HalfExtents;
                    for (int i = 0; i < 8; i++) v.Add(new Vec3((i & 1) != 0 ? h.X : -h.X, (i & 2) != 0 ? h.Y : -h.Y, (i & 4) != 0 ? h.Z : -h.Z));
                    idx.AddRange(new[] { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 });
                    break;
                }
                case ShapeKind.Sphere:
                {
                    const int lat = 12, lon = 24;
                    for (int i = 0; i <= lat; i++)
                        for (int j = 0; j <= lon; j++)
                        {
                            double th = Math.PI * i / lat, ph = 2 * Math.PI * j / lon;
                            v.Add(new Vec3(Math.Sin(th) * Math.Cos(ph), Math.Sin(th) * Math.Sin(ph), Math.Cos(th)) * shape.Radius);
                        }

                    for (int i = 0; i < lat; i++)
                        for (int j = 0; j < lon; j++)
                        {
                            int a = i * (lon + 1) + j, b = a + lon + 1;
                            idx.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                        }

                    break;
                }
                case ShapeKind.Cylinder:
                {
                    const int n = 32;
                    double r = shape.Radius, hh = shape.HalfHeight;
                    v.Add(new Vec3(0, 0, -hh));
                    v.Add(new Vec3(0, 0, hh));
                    for (int k = 0; k < n; k++)
                    {
                        double a = 2 * Math.PI * k / n;
                        v.Add(new Vec3(r * Math.Cos(a), r * Math.Sin(a), -hh));
                        v.Add(new Vec3(r * Math.Cos(a), r * Math.Sin(a), hh));
                    }

                    for (int k = 0; k < n; k++)
                    {
                        int b0 = 2 + 2 * k, t0 = b0 + 1, b1 = 2 + 2 * ((k + 1) % n), t1 = b1 + 1;
                        idx.AddRange(new[] { 0, b1, b0, 1, t0, t1, b0, b1, t0, t0, b1, t1 });
                    }

                    break;
                }
                case ShapeKind.Mesh when shape.Mesh != null:
                    Add(shape.Mesh);
                    break;
                default:
                    if (shape.Vertices.Count >= 4) Add(ConvexHull.Compute(shape.Vertices.ToList()).ToMesh());
                    break;
            }

            for (int i = 0; i < v.Count; i++) v[i] = position + orientation.Rotate(v[i]);
            return (v, idx);
        }

        /// <summary>Binary STL (metres).</summary>
        public static byte[] Stl(IReadOnlyList<Vec3> v, IReadOnlyList<int> idx, string title)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            var head = new byte[80];
            var t = Encoding.ASCII.GetBytes(title);
            Array.Copy(t, head, Math.Min(80, t.Length));
            w.Write(head);
            w.Write((uint)(idx.Count / 3));
            for (int k = 0; k + 2 < idx.Count; k += 3)
            {
                Vec3 a = v[idx[k]], b = v[idx[k + 1]], c = v[idx[k + 2]];
                var n = (b - a).Cross(c - a);
                n = n.Length > 1e-30 ? n.Normalized() : Vec3.Zero;
                foreach (var p in new[] { n, a, b, c })
                {
                    w.Write((float)p.X);
                    w.Write((float)p.Y);
                    w.Write((float)p.Z);
                }

                w.Write((ushort)0);
            }

            w.Flush();
            return ms.ToArray();
        }

        /// <summary>glTF 2.0 binary (.glb): one mesh per object (a node with its name), metres, Z up turned to glTF's Y up.</summary>
        public static byte[] Glb(IReadOnlyList<(string Name, List<Vec3> Vertices, List<int> Indices)> meshes, IReadOnlyDictionary<string, string> extras)
        {
            var bin = new MemoryStream();
            var views = new StringBuilder();
            var accessors = new StringBuilder();
            var meshJson = new StringBuilder();
            var nodes = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            int view = 0, acc = 0;
            for (int m = 0; m < meshes.Count; m++)
            {
                var (name, verts, idx) = meshes[m];
                if (verts.Count == 0 || idx.Count == 0) continue;
                long posOffset = bin.Length;
                double[] lo = { double.MaxValue, double.MaxValue, double.MaxValue }, hi = { double.MinValue, double.MinValue, double.MinValue };
                foreach (var p in verts)
                {
                    var y = new[] { p.X, p.Z, -p.Y };   // Z up → Y up
                    for (int c = 0; c < 3; c++)
                    {
                        bin.Write(BitConverter.GetBytes((float)y[c]), 0, 4);
                        lo[c] = Math.Min(lo[c], y[c]);
                        hi[c] = Math.Max(hi[c], y[c]);
                    }
                }

                long idxOffset = bin.Length;
                foreach (int i in idx) bin.Write(BitConverter.GetBytes((uint)i), 0, 4);
                if (views.Length > 0) views.Append(',');
                views.Append("{\"buffer\":0,\"byteOffset\":").Append(posOffset).Append(",\"byteLength\":").Append(idxOffset - posOffset).Append(",\"target\":34962},")
                     .Append("{\"buffer\":0,\"byteOffset\":").Append(idxOffset).Append(",\"byteLength\":").Append(bin.Length - idxOffset).Append(",\"target\":34963}");
                if (accessors.Length > 0) accessors.Append(',');
                accessors.Append("{\"bufferView\":").Append(view).Append(",\"componentType\":5126,\"count\":").Append(verts.Count).Append(",\"type\":\"VEC3\",\"min\":[")
                    .Append(string.Join(",", lo.Select(x => ((float)x).ToString("R", inv)))).Append("],\"max\":[").Append(string.Join(",", hi.Select(x => ((float)x).ToString("R", inv)))).Append("]},")
                    .Append("{\"bufferView\":").Append(view + 1).Append(",\"componentType\":5125,\"count\":").Append(idx.Count).Append(",\"type\":\"SCALAR\"}");
                if (meshJson.Length > 0) meshJson.Append(',');
                meshJson.Append("{\"name\":").Append(Json(name)).Append(",\"primitives\":[{\"attributes\":{\"POSITION\":").Append(acc).Append("},\"indices\":").Append(acc + 1).Append("}]}");
                if (nodes.Length > 0) nodes.Append(',');
                nodes.Append("{\"name\":").Append(Json(name)).Append(",\"mesh\":").Append(acc / 2).Append('}');
                view += 2;
                acc += 2;
                while (bin.Length % 4 != 0) bin.WriteByte(0);
            }

            int nodeCount = acc / 2;
            string extra = string.Join(",", extras.Select(kv => Json(kv.Key) + ":" + Json(kv.Value)));
            string json = "{\"asset\":{\"version\":\"2.0\",\"generator\":\"RobotWin Studio\",\"extras\":{" + extra + "}},\"scene\":0,\"scenes\":[{\"nodes\":["
                + string.Join(",", Enumerable.Range(0, nodeCount)) + "]}],\"nodes\":[" + nodes + "],\"meshes\":[" + meshJson + "],\"accessors\":[" + accessors
                + "],\"bufferViews\":[" + views + "],\"buffers\":[{\"byteLength\":" + bin.Length + "}]}";
            var jb = Encoding.UTF8.GetBytes(json);
            int jpad = (4 - jb.Length % 4) % 4;
            var binBytes = bin.ToArray();
            var outp = new MemoryStream();
            void U32(uint x) => outp.Write(BitConverter.GetBytes(x), 0, 4);
            U32(0x46546C67);   // "glTF"
            U32(2);
            U32((uint)(12 + 8 + jb.Length + jpad + 8 + binBytes.Length));
            U32((uint)(jb.Length + jpad));
            U32(0x4E4F534A);   // JSON
            outp.Write(jb, 0, jb.Length);
            for (int i = 0; i < jpad; i++) outp.WriteByte(0x20);
            U32((uint)binBytes.Length);
            U32(0x004E4942);   // BIN
            outp.Write(binBytes, 0, binBytes.Length);
            return outp.ToArray();
        }

        private static string Json(string s) => System.Text.Json.JsonSerializer.Serialize(s);
    }
}
