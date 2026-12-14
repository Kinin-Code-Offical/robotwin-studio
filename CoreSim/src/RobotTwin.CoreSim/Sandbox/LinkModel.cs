using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-baglanti] The learned connection model (MIMARI §17 step 10) for rigid mechanics and heat: from the parts' geometry,
    /// materials, placement and state alone it says which couplings are active (contact, friction, friction heat,
    /// conduction for each pair; temperature-dependent friction for each part; whether the step's coupling is strong).
    /// Its classical twin is the engine itself (the interaction graph's edges); the model only advises and is checked
    /// against it. Loaded from a file outside the open repository (the private training pipeline writes it); on load it
    /// runs the file's own check example and is refused unless it matches what the trainer computed. Inference is our own
    /// code: a message-passing net of small dense layers.
    /// </summary>
    public sealed class LinkModel
    {
        private sealed class Dense
        {
            public double[][] W = null!;
            public double[] B = null!;
            private double[]? _flat;   // [perf] the rows end to end, for the vector loop
            private int _in;

            public double[] Apply(double[] x)
            {
                var y = (double[])B.Clone();
                AddPart(x, 0, x.Length, y);
                return y;
            }

            /// <summary>[perf] y += W[:, from … from + len) · x: a layer's product with one part of its input.</summary>
            public void AddPart(double[] x, int from, int len, double[] y)
            {
                if (_flat == null)
                {
                    _in = W[0].Length;
                    var flat = new double[B.Length * _in];
                    for (int o = 0; o < B.Length; o++) Array.Copy(W[o], 0, flat, o * _in, _in);
                    _flat = flat;
                }

                int vc = Vector<double>.Count;
                for (int o = 0; o < y.Length; o++)
                {
                    int row = o * _in + from, i = 0;
                    var acc = Vector<double>.Zero;
                    for (; i <= len - vc; i += vc) acc += new Vector<double>(_flat, row + i) * new Vector<double>(x, i);
                    double s = System.Numerics.Vector.Dot(acc, Vector<double>.One);
                    for (; i < len; i++) s += _flat[row + i] * x[i];
                    y[o] += s;
                }
            }
        }

        private sealed class Mlp
        {
            public Dense[] L = null!;

            public double[] Apply(double[] x) => L[2].Apply(Gelu(L[1].Apply(Gelu(L[0].Apply(x)))));

            /// <summary>[perf] The rest of it from its first layer's sum (before the activation).</summary>
            public double[] FromFirst(double[] y0) => L[2].Apply(Gelu(L[1].Apply(Gelu(y0))));

            /// <summary>
            /// [perf] For an edge's input (its own state, its source's, its target's): the first layer's products with each
            /// node's state, once a node instead of once an edge (a node is the end of several edges).
            /// </summary>
            public (double[][] Src, double[][] Dst) NodeParts(double[][] n, int h)
            {
                var s = new double[n.Length][];
                var d = new double[n.Length][];
                for (int i = 0; i < n.Length; i++)
                {
                    s[i] = new double[L[0].B.Length];
                    d[i] = new double[L[0].B.Length];
                    L[0].AddPart(n[i], h, h, s[i]);
                    L[0].AddPart(n[i], 2 * h, h, d[i]);
                }

                return (s, d);
            }

            /// <summary>[perf] The edge's output from its own state and its ends' first-layer parts.</summary>
            public double[] Edge(double[] e, double[] src, double[] dst)
            {
                var y0 = (double[])L[0].B.Clone();
                L[0].AddPart(e, 0, e.Length, y0);
                for (int j = 0; j < y0.Length; j++) y0[j] += src[j] + dst[j];
                return FromFirst(y0);
            }

            private static double[] Gelu(double[] v)
            {
                for (int i = 0; i < v.Length; i++) v[i] = 0.5 * v[i] * ToleranceStack.Erfc(-v[i] / Math.Sqrt(2));
                return v;
            }
        }

        private double[] _nm = null!, _ns = null!, _em = null!, _es = null!;
        private Mlp _encN = null!, _encE = null!, _decE = null!, _decN = null!, _decG = null!;
        private Mlp[] _updE = null!, _updN = null!;

        /// <summary>The edge labels in its output's order (temas, surtunme, surtunme_isisi, iletim).</summary>
        public IReadOnlyList<string> EdgeLabels { get; private set; } = Array.Empty<string>();

        /// <summary>Its model card: the trainer's validation on unseen setups.</summary>
        public string Card { get; private set; } = "{}";

        /// <summary>
        /// [hf-baglanti] Its format: 1 reads parts and the floor; 2 also reads fixed bodies as their own kind of node (a flag on
        /// every node), each pair a flag for a fixed body and how hard the part is pressed onto the surface the pair meets at;
        /// 3 also reads the true distance between a pair's shapes and how hard the pushes press the two together; 4 reads that
        /// distance once more, spread out below a millimetre.
        /// </summary>
        public int Format { get; private set; } = 1;

        public static int NodeLength(int format) => format == 1 ? 23 : 24;

        public static int EdgeLength(int format) => format == 1 ? 11 : format == 2 ? 15 : format == 3 ? 18 : 19;

        /// <summary>[hf-baglanti] What the model was trained on, from its card's "kapsam" (the first model's card has none: its training).</summary>
        public LinkScope Scope { get; private set; } = new LinkScope();

        /// <summary>The largest difference between its own answer to the file's check example and the trainer's.</summary>
        public double CheckError { get; private set; }

        /// <summary>
        /// The model ROBOTWIN_LINK_MODEL names when it is set (a model being examined goes before the shipped one), else the
        /// one shipped with the app (models\baglanti-mi.rwmodel beside it); null when there is none or it is refused.
        /// </summary>
        public static LinkModel? Default => DefaultModel.Value;

        private static readonly Lazy<LinkModel?> DefaultModel = new Lazy<LinkModel?>(() =>
        {
            string shipped = Path.Combine(AppContext.BaseDirectory, "models", "baglanti-mi.rwmodel");
            string? named = Environment.GetEnvironmentVariable("ROBOTWIN_LINK_MODEL");
            string? path = !string.IsNullOrWhiteSpace(named) && File.Exists(named) ? named : shipped;
            return string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null : Load(path!, out _);
        });

        /// <summary>A model file (.rwmodel: gzip'd JSON, or plain JSON), or null with the reason when it cannot be read or its check example does not match (1e-4).</summary>
        public static LinkModel? Load(string path, out string? why)
        {
            why = null;
            try
            {
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
                {
                    using var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
                    using var plain = new MemoryStream();
                    gz.CopyTo(plain);
                    bytes = plain.ToArray();
                }

                using var doc = JsonDocument.Parse(bytes);
                var r = doc.RootElement;
                string? format = r.GetProperty("bicim").GetString();
                int version = format == "robotwin-linknet-1" ? 1 : format == "robotwin-linknet-2" ? 2 : format == "robotwin-linknet-3" ? 3 : format == "robotwin-linknet-4" ? 4 : 0;
                if (version == 0)
                {
                    why = "unknown format";
                    return null;
                }

                var m = new LinkModel { Format = version };
                var n = r.GetProperty("norm");
                m._nm = Vector(n.GetProperty("nm"));
                m._ns = Vector(n.GetProperty("ns"));
                m._em = Vector(n.GetProperty("em"));
                m._es = Vector(n.GetProperty("es"));
                if (m._nm.Length != NodeLength(version) || m._em.Length != EdgeLength(version))
                {
                    why = $"its features ({m._nm.Length} a node, {m._em.Length} a pair) are not format {version}'s";
                    return null;
                }
                m._encN = Net(r.GetProperty("enc_n"));
                m._encE = Net(r.GetProperty("enc_e"));
                m._decE = Net(r.GetProperty("dec_e"));
                m._decN = Net(r.GetProperty("dec_n"));
                m._decG = Net(r.GetProperty("dec_g"));
                m._updE = Nets(r.GetProperty("upd_e"));
                m._updN = Nets(r.GetProperty("upd_n"));
                var labels = new List<string>();
                foreach (var e in r.GetProperty("kenar").EnumerateArray()) labels.Add(e.GetString() ?? "");
                m.EdgeLabels = labels;
                m.Card = r.TryGetProperty("kart", out var card) ? card.GetRawText() : "{}";
                if (card.ValueKind == JsonValueKind.Object && card.TryGetProperty("kapsam", out var scope)) m.Scope = LinkScope.Of(scope);

                // the file's own check: the trainer's inputs (already normalised) and outputs
                var c = r.GetProperty("denetim");
                var x = Matrix(c.GetProperty("x"));
                var ea = Matrix(c.GetProperty("ea"));
                var src = Ints(c.GetProperty("src"));
                var dst = Ints(c.GetProperty("dst"));
                var (edge, node, graph) = m.Forward(x, src, dst, ea);
                var want = Matrix(c.GetProperty("kenar"));
                var wantNode = Vector(c.GetProperty("dugum"));
                double err = Math.Abs(graph - c.GetProperty("duzenek").GetDouble());
                for (int i = 0; i < want.Length; i++)
                    for (int k = 0; k < want[i].Length; k++) err = Math.Max(err, Math.Abs(edge[i][k] - want[i][k]));
                for (int i = 0; i < wantNode.Length; i++) err = Math.Max(err, Math.Abs(node[i] - wantNode[i]));
                m.CheckError = err;
                if (!(err < 1e-4))
                {
                    why = $"its check example differs from the trainer's by {err:G3}";
                    return null;
                }

                return m;
            }
            catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
            {
                why = ex.Message;
                return null;
            }
        }

        /// <summary>The net on normalised inputs: edge logits, node logits and the setup's logit.</summary>
        private (double[][] Edge, double[] Node, double Graph) Forward(double[][] x, int[] src, int[] dst, double[][] ea)
        {
            var n = new double[x.Length][];
            for (int i = 0; i < x.Length; i++) n[i] = _encN.Apply(x[i]);
            var e = new double[ea.Length][];
            for (int k = 0; k < ea.Length; k++) e[k] = _encE.Apply(ea[k]);
            int h = n[0].Length;
            for (int round = 0; round < _updE.Length; round++)
            {
                var (ps, pd) = _updE[round].NodeParts(n, h);
                for (int k = 0; k < e.Length; k++)
                {
                    var d = _updE[round].Edge(e[k], ps[src[k]], pd[dst[k]]);
                    for (int j = 0; j < d.Length; j++) e[k][j] += d[j];
                }

                var agg = new double[n.Length][];
                for (int i = 0; i < n.Length; i++) agg[i] = new double[n[i].Length];
                for (int k = 0; k < e.Length; k++)
                    for (int j = 0; j < e[k].Length; j++) agg[dst[k]][j] += e[k][j];
                for (int i = 0; i < n.Length; i++)
                {
                    var d = _updN[round].Apply(Concat(n[i], agg[i]));
                    for (int j = 0; j < d.Length; j++) n[i][j] += d[j];
                }
            }

            var edge = new double[e.Length][];
            var (es, ed) = _decE.NodeParts(n, h);
            for (int k = 0; k < e.Length; k++) edge[k] = _decE.Edge(e[k], es[src[k]], ed[dst[k]]);
            var node = new double[n.Length];
            for (int i = 0; i < n.Length; i++) node[i] = _decN.Apply(n[i])[0];
            var pooled = new double[n[0].Length];
            foreach (var v in n)
                for (int j = 0; j < v.Length; j++) pooled[j] += v[j];
            return (edge, node, _decG.Apply(pooled)[0]);
        }

        /// <summary>
        /// Its answer for a set of parts on a floor: each pair's edge probabilities (the pair given both ways, averaged), each
        /// part's μ(T) probability and the setup's strong-coupling probability. Raw features in; normalised here.
        /// </summary>
        public (double[][] Pair, double[] Part, double Strong) Predict(IReadOnlyList<double[]> nodes, IReadOnlyList<(int A, int B, double[] Features)> pairs)
        {
            var x = new double[nodes.Count][];
            for (int i = 0; i < x.Length; i++) x[i] = Normalise(nodes[i], _nm, _ns);
            var src = new int[2 * pairs.Count];
            var dst = new int[2 * pairs.Count];
            var ea = new double[2 * pairs.Count][];
            for (int k = 0; k < pairs.Count; k++)
            {
                var f = Normalise(pairs[k].Features, _em, _es);
                src[2 * k] = pairs[k].A; dst[2 * k] = pairs[k].B; ea[2 * k] = f;
                src[2 * k + 1] = pairs[k].B; dst[2 * k + 1] = pairs[k].A; ea[2 * k + 1] = (double[])f.Clone();
            }

            var (edge, node, graph) = Forward(x, src, dst, ea);
            var pair = new double[pairs.Count][];
            for (int k = 0; k < pairs.Count; k++)
            {
                pair[k] = new double[edge[2 * k].Length];
                for (int j = 0; j < pair[k].Length; j++) pair[k][j] = 0.5 * (Sigmoid(edge[2 * k][j]) + Sigmoid(edge[2 * k + 1][j]));
            }

            var part = new double[node.Length];
            for (int i = 0; i < part.Length; i++) part[i] = Sigmoid(node[i]);
            return (pair, part, Sigmoid(graph));
        }

        private static double Sigmoid(double v) => 1 / (1 + Math.Exp(-v));

        private static double[] Normalise(double[] v, double[] mean, double[] std)
        {
            var o = new double[v.Length];
            for (int i = 0; i < v.Length; i++) o[i] = (v[i] - mean[i]) / std[i];
            return o;
        }

        private static double[] Concat(params double[][] parts)
        {
            int len = 0;
            foreach (var p in parts) len += p.Length;
            var o = new double[len];
            int at = 0;
            foreach (var p in parts)
            {
                Array.Copy(p, 0, o, at, p.Length);
                at += p.Length;
            }

            return o;
        }

        private static double[] Vector(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Object) return Floats(e);
            var o = new double[e.GetArrayLength()];
            int i = 0;
            foreach (var v in e.EnumerateArray()) o[i++] = v.GetDouble();
            return o;
        }

        /// <summary>A packed array: little-endian float32 in base64 (the trainer's own values, as it computed with them).</summary>
        private static double[] Floats(JsonElement e)
        {
            var raw = Convert.FromBase64String(e.GetProperty("f32").GetString() ?? "");
            var o = new double[raw.Length / 4];
            for (int i = 0; i < o.Length; i++)
            {
                if (!BitConverter.IsLittleEndian) Array.Reverse(raw, 4 * i, 4);
                o[i] = BitConverter.ToSingle(raw, 4 * i);
            }

            return o;
        }

        private static double[][] Matrix(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Object)
            {
                var flat = Floats(e);
                var shape = Ints(e.GetProperty("shape"));
                int cols = shape.Length > 1 ? shape[1] : flat.Length;
                var rows = new double[flat.Length / Math.Max(1, cols)][];
                for (int r = 0; r < rows.Length; r++)
                {
                    rows[r] = new double[cols];
                    Array.Copy(flat, r * cols, rows[r], 0, cols);
                }

                return rows;
            }

            var o = new double[e.GetArrayLength()][];
            int i = 0;
            foreach (var row in e.EnumerateArray()) o[i++] = Vector(row);
            return o;
        }

        private static int[] Ints(JsonElement e)
        {
            var o = new int[e.GetArrayLength()];
            int i = 0;
            foreach (var v in e.EnumerateArray()) o[i++] = v.GetInt32();
            return o;
        }

        private static Mlp Net(JsonElement e)
        {
            var layers = new Dense[3];
            int i = 0;
            foreach (var l in e.EnumerateArray()) layers[i++] = new Dense { W = Matrix(l.GetProperty("w")), B = Vector(l.GetProperty("b")) };
            return new Mlp { L = layers };
        }

        private static Mlp[] Nets(JsonElement e)
        {
            var list = new List<Mlp>();
            foreach (var m in e.EnumerateArray()) list.Add(Net(m));
            return list.ToArray();
        }

        // ------------------------------------------------------------------ the world as the model reads it

        /// <summary>The training's materials (the pipeline's MATERIALS): ρ, μ, β (1/K), c, k, E.</summary>
        private static readonly Dictionary<string, (double Rho, double Mu, double Beta, double C, double K, double E)> Materials =
            new Dictionary<string, (double, double, double, double, double, double)>(StringComparer.Ordinal)
            {
                ["celik"] = (7850, 0.55, -0.0004, 490, 45, 200e9),
                ["aluminyum"] = (2700, 0.60, -0.0005, 900, 205, 69e9),
                ["pirinc"] = (8500, 0.45, -0.0004, 380, 110, 100e9),
                ["ahsap"] = (600, 0.45, -0.0010, 1700, 0.15, 11e9),
                ["plastik"] = (1200, 0.35, -0.0020, 1500, 0.20, 2.5e9),
                ["kaucuk"] = (1100, 0.90, -0.0030, 2000, 0.16, 0.05e9),
            };

        /// <summary>A world material as one of the training's, null for one outside its scope.</summary>
        public static string? TrainingMaterial(string? name) => ObjectMaterial.SurfaceOf(name) switch
        {
            "steel" => "celik",
            "aluminium" => "aluminyum",
            "brass" => "pirinc",
            "wood" or "mdf" => "ahsap",
            "rubber" => "kaucuk",
            "pla" or "petg" or "abs" or "acrylic" or "plastic" => "plastik",
            _ => null
        };

        private static double[] MaterialFeatures(string m)
        {
            var p = Materials[m];
            return new[] { Math.Log10(p.Rho), p.Mu, p.Beta * 1000, Math.Log10(p.C), Math.Log10(p.K), Math.Log10(p.E) };
        }

        private const double AirC = 20.0, G = 9.81;

        /// <summary>A part as the model reads it: its shape and half sizes, material, mass, temperature, motion and push (N/kg).</summary>
        public sealed class Part
        {
            public string Shape = "box";   // box, sphere, cylinder
            public double[] Half = { 0.01, 0.01, 0.01 };
            public string Material = "plastik";
            public double Mass, TemperatureC = AirC, PushPerKg;
            public Vec3 Position, Velocity, Spin;
            public Vec3 Push;   // [format 2] the push's direction and size, N/kg (horizontal)
            public Quat Orientation = Quat.Identity;   // [format 2] for how far it reaches in a direction (a cylinder's axis: its z)

            public double Reach => Shape == "box" ? Math.Sqrt(Half[0] * Half[0] + Half[1] * Half[1] + Half[2] * Half[2]) : Shape == "sphere" ? Half[0] : Half[0] + Half[1];

            public double Area => Shape switch
            {
                "box" => 8 * (Half[0] * Half[1] + Half[1] * Half[2] + Half[0] * Half[2]),
                "sphere" => 4 * Math.PI * Half[0] * Half[0],
                _ => 2 * Math.PI * Half[0] * 2 * Half[1] + 2 * Math.PI * Half[0] * Half[0]
            };
        }

        /// <summary>[format 2] A fixed body as the model reads it: a box, its half sizes, material, centre and orientation.</summary>
        public sealed class Fixed
        {
            public double[] Half = { 0.1, 0.1, 0.01 };
            public string Material = "celik";
            public Vec3 Position;
            public Quat Orientation = Quat.Identity;

            public double Reach => Math.Sqrt(Half[0] * Half[0] + Half[1] * Half[1] + Half[2] * Half[2]);

            public double Area => 8 * (Half[0] * Half[1] + Half[1] * Half[2] + Half[0] * Half[2]);
        }

        /// <summary>[format 2] A fixed body's node features (the pipeline's fixed_features): its top's tilt in the last two before the flag.</summary>
        public static double[] FixedFeatures(Fixed f)
        {
            double up = Math.Abs(f.Orientation.Rotate(new Vec3(0, 0, 1)).Z);
            var x = new List<double> { 1, 0, 0, 0, 0 };
            for (int i = 0; i < 3; i++) x.Add(Math.Log10(Math.Max(f.Half[i], 1e-4)));
            x.AddRange(MaterialFeatures(f.Material));
            x.Add(Math.Log10(Materials[f.Material].Rho * 8 * f.Half[0] * f.Half[1] * f.Half[2]));
            x.Add(Math.Log10(f.Reach));
            x.Add(Math.Log10(f.Area));
            x.AddRange(new double[] { 0, 0, 0, 0, Math.Sqrt(Math.Max(0, 1 - up * up)), up, 1 });
            return x.ToArray();
        }

        /// <summary>[format 2] How far a part reaches from its centre in direction u (its support): box, sphere, cylinder (axis its z).</summary>
        public static double Extent(Part b, Vec3 u)
        {
            if (b.Shape == "sphere") return b.Half[0];
            if (b.Shape == "box")
                return Math.Abs(b.Orientation.Rotate(new Vec3(1, 0, 0)).Dot(u)) * b.Half[0] + Math.Abs(b.Orientation.Rotate(new Vec3(0, 1, 0)).Dot(u)) * b.Half[1]
                    + Math.Abs(b.Orientation.Rotate(new Vec3(0, 0, 1)).Dot(u)) * b.Half[2];
            double c = Math.Abs(b.Orientation.Rotate(new Vec3(0, 0, 1)).Dot(u));
            return c * b.Half[1] + b.Half[0] * Math.Sqrt(Math.Max(0, 1 - c * c));
        }

        public const double Gravity = G;

        public static double FrictionOf(string material) => Materials[material].Mu;

        /// <summary>The gap between two parts along the line between their centres, by how far each reaches along it (negative: they overlap).</summary>
        public static double GapBetween(Part a, Part b)
        {
            var d = b.Position - a.Position;
            double dist = d.Length;
            var u = d / Math.Max(dist, 1e-12);
            return dist - Extent(a, u) - Extent(b, u);
        }

        /// <summary>The outward normal of a fixed box at its point nearest a part's centre (inside: the face it is least deep under).</summary>
        public static Vec3 NormalFrom(Fixed f, Part b) => NearestOn(f, b.Position).Normal;

        /// <summary>The gap between a fixed box and a part along that normal, by how far the part reaches toward it.</summary>
        public static double GapToFixed(Fixed f, Part b)
        {
            var (n, over) = NearestOn(f, b.Position);
            return over - Extent(b, n);
        }

        private static (Vec3 Normal, double Over) NearestOn(Fixed f, Vec3 at)
        {
            var local = f.Orientation.InverseRotate(at - f.Position);
            var near = new Vec3(Math.Clamp(local.X, -f.Half[0], f.Half[0]), Math.Clamp(local.Y, -f.Half[1], f.Half[1]), Math.Clamp(local.Z, -f.Half[2], f.Half[2]));
            var dl = local - near;
            double dist = dl.Length;
            double ex = f.Half[0] - Math.Abs(local.X), ey = f.Half[1] - Math.Abs(local.Y), ez = f.Half[2] - Math.Abs(local.Z);
            double over = dist > 0 ? dist : -Math.Min(ex, Math.Min(ey, ez));
            if (dist < 1e-9)
                dl = ex <= ey && ex <= ez ? new Vec3(local.X < 0 ? -1 : 1, 0, 0) : ey <= ez ? new Vec3(0, local.Y < 0 ? -1 : 1, 0) : new Vec3(0, 0, local.Z < 0 ? -1 : 1);
            return (f.Orientation.Rotate(dl / dl.Length), over);
        }

        /// <summary>[format 2] A gap two ways: over the reaches' sum, and the signed log of its millimetres.</summary>
        private static double[] Gap(double gap, double scale) => new[] { gap / scale, Math.Sign(gap) * Math.Log10(Math.Abs(gap) / 0.001 + 1) };

        /// <summary>[format 2] A part and the floor: v1's eleven, no fixed flag, the press, and the lowest point's height (its support gap).</summary>
        public static double[] FloorPairFeatures2(Part b, string floor, double slopeRad = 0, double grip = 1)
        {
            var n = new Vec3(Math.Sin(slopeRad), 0, Math.Cos(slopeRad));
            return Concat(Concat(FloorPairFeatures(b, floor, slopeRad, grip), new[] { 0, Press(b, n) }), Gap(b.Position.Dot(n) - Extent(b, n), b.Reach));
        }

        /// <summary>[format 2] Two parts: v1's eleven, no fixed flag or press, and their gap along the line between their centres, from each one's reach along it.</summary>
        public static double[] PairFeatures2(Part bi, Part bj)
        {
            var d = bj.Position - bi.Position;
            double dist = d.Length;
            var u = d / Math.Max(dist, 1e-12);
            return Concat(Concat(PairFeatures(bi, bj), new double[] { 0, 0 }), Gap(dist - Extent(bi, u) - Extent(bj, u), bi.Reach + bj.Reach));
        }

        /// <summary>[format 3] Beyond this (m) two shapes are far for the model, however far.</summary>
        public const double Far = 0.05;

        private static Mechanics.CollisionShape ShapeOf(Part p) => p.Shape switch
        {
            "sphere" => Mechanics.CollisionShape.Sphere(p.Half[0]),
            "cylinder" => Mechanics.CollisionShape.Cylinder(p.Half[0], 2 * p.Half[1]),
            _ => Mechanics.CollisionShape.Box(new Vec3(2 * p.Half[0], 2 * p.Half[1], 2 * p.Half[2]))
        };

        /// <summary>
        /// [format 3] The shortest distance between two shapes (0: they touch or overlap; at most <see cref="Far"/>). Format 2's
        /// gap runs along the line between the centres, from each one's reach along it: for two boxes side by side it is off by
        /// 2–4 mm, at worst 30, so a pair that touches looked the same as one half a millimetre apart.
        /// </summary>
        public static double TrueGap(Part a, Part b) => TrueGap(ShapeOf(a), a.Position, a.Orientation, a.Reach, b);

        /// <summary>[format 3] The shortest distance between a fixed box and a part, as <see cref="TrueGap(Part, Part)"/>.</summary>
        public static double TrueGap(Fixed f, Part b) =>
            TrueGap(Mechanics.CollisionShape.Box(new Vec3(2 * f.Half[0], 2 * f.Half[1], 2 * f.Half[2])), f.Position, f.Orientation, f.Reach, b);

        private static double TrueGap(Mechanics.CollisionShape a, Vec3 at, Quat turn, double reach, Part b)
        {
            if ((b.Position - at).Length - reach - b.Reach > Far) return Far;
            return Mechanics.PhysicsScene.NearestPoints(a, at, turn, ShapeOf(b), b.Position, b.Orientation, out var pa, out var pb) ? Math.Min(Far, (pa - pb).Length) : 0;
        }

        /// <summary>[format 3] A part and the floor: format 2's, whose height over the floor is already the true one, and no push between two parts.</summary>
        public static double[] FloorPairFeatures3(Part b, string floor, double slopeRad = 0, double grip = 1)
        {
            var two = FloorPairFeatures2(b, floor, slopeRad, grip);
            return Concat(two, new[] { two[^2], two[^1], 0 });
        }

        /// <summary>[format 3] Two parts: format 2's, their true gap two ways, and how hard their pushes press them together along their centres' line, in g.</summary>
        public static double[] PairFeatures3(Part bi, Part bj)
        {
            var d = bj.Position - bi.Position;
            var u = d / Math.Max(d.Length, 1e-12);
            return Concat(Concat(PairFeatures2(bi, bj), Gap(TrueGap(bi, bj), bi.Reach + bj.Reach)), new[] { (bi.Push - bj.Push).Dot(u) / G });
        }

        /// <summary>[format 3] A fixed box and a part: format 2's, their true gap two ways, and the press onto the box again.</summary>
        public static double[] FixedPairFeatures3(Fixed f, Part b)
        {
            var two = FixedPairFeatures(f, b);
            return Concat(Concat(two, Gap(TrueGap(f, b), b.Reach)), new[] { two[12] });
        }

        /// <summary>
        /// [format 4] A pair's eighteen of format 3 and its true gap once more, as the logarithm of hundredths of a millimetre (0 for
        /// what touches or sinks in a little, 0.8 for 0.05 mm, 1.7 for 0.5 mm, 3.7 for 50 mm). Format 3's, of whole millimetres, has 0 and 0.1 mm 0.04 apart:
        /// a model read it and called a tenth of the parts that stand against each other in a pushed row apart.
        /// </summary>
        public static double[] WithNearGap(double[] three)
        {
            return Concat(three, new[] { Math.Log10(100 * (Math.Pow(10, Math.Max(0, three[16])) - 1) + 1) });
        }

        /// <summary>[format 2] How hard the part's weight and push press it onto a surface whose outward normal is n, in g.</summary>
        private static double Press(Part b, Vec3 n) => (G * n.Z - b.Push.Dot(n)) / G;

        /// <summary>
        /// [format 2] A fixed box and a part (the pipeline's fixed_edge_features): from the box's point nearest the part's
        /// centre, the height over it, the velocity along and across its normal, the slide ratio on it and the press onto it.
        /// </summary>
        public static double[] FixedPairFeatures(Fixed f, Part b)
        {
            var (n, over) = NearestOn(f, b.Position);
            double dist = Math.Max(0, over);
            var mz = Materials[f.Material];
            var mj = Materials[b.Material];
            double vn = b.Velocity.Dot(n), vt = (b.Velocity - n * vn).Length;
            double cos = Math.Max(n.Z, 0), sin = Math.Sqrt(Math.Max(0, 1 - cos * cos)), mu = Math.Sqrt(mz.Mu * mj.Mu);
            double drive = (b.PushPerKg + G * sin) / Math.Max(mu * G * cos, 1e-3);
            double k = 2 * mz.K * mj.K / (mz.K + mj.K);
            return Concat(new[] { 1, dist / b.Reach, vn, vt, drive, Math.Log10(drive + 1e-6), mu, (b.TemperatureC - AirC) / 100,
                Math.Abs(b.TemperatureC - AirC) / 100, Math.Log10(k), Math.Log10(b.Reach), 1, Press(b, n) }, Gap(over - Extent(b, n), b.Reach));
        }

        /// <summary>A node or pair feature row in the given format: format 2 adds the fixed flag (and on a pair the press).</summary>
        public static double[] InFormat(double[] v1, int format, params double[] extra) => format == 1 ? v1 : Concat(v1, extra);

        private static double[] Concat(double[] a, double[] b)
        {
            var r = new double[a.Length + b.Length];
            a.CopyTo(r, 0);
            b.CopyTo(r, a.Length);
            return r;
        }

        /// <summary>[format 2] The floor's press on a part (flat floor: its weight, the push being level).</summary>
        public static double FloorPress(Part b, double slopeRad = 0) => Press(b, new Vec3(Math.Sin(slopeRad), 0, Math.Cos(slopeRad)));

        /// <summary>A part's node features (the pipeline's body_features).</summary>
        public static double[] PartFeatures(Part b)
        {
            var f = new List<double>();
            foreach (var s in new[] { "box", "sphere", "cylinder", "capsule" }) f.Add(b.Shape == s ? 1 : 0);
            f.Add(0);
            for (int i = 0; i < 3; i++) f.Add(Math.Log10(Math.Max(i < b.Half.Length ? b.Half[i] : 0, 1e-4)));
            f.AddRange(MaterialFeatures(b.Material));
            f.Add(Math.Log10(b.Mass));
            f.Add(Math.Log10(b.Reach));
            f.Add(Math.Log10(b.Area));
            f.Add((b.TemperatureC - AirC) / 100);
            f.Add(b.Velocity.Length);
            f.Add(b.Spin.Length / 10);
            f.Add(b.PushPerKg / G);
            f.Add(0);
            f.Add(0);
            return f.ToArray();
        }

        /// <summary>The floor's node features (flat floor: slope 0). The world's grip scales every pair on the floor; a pair's μ is the geometric mean, so the floor's own takes its square.</summary>
        public static double[] FloorFeatures(string material, double slopeRad = 0, double grip = 1)
        {
            var f = new List<double> { 0, 0, 0, 0, 1, 0, 0, 0 };
            var m = MaterialFeatures(material);
            m[1] *= grip * grip;
            f.AddRange(m);
            for (int i = 0; i < 7; i++) f.Add(0);
            f.Add(Math.Sin(slopeRad));
            f.Add(Math.Cos(slopeRad));
            return f.ToArray();
        }

        /// <summary>A part and the floor (the pipeline's edge_features with i = −1), the floor flat at z = 0.</summary>
        public static double[] FloorPairFeatures(Part b, string floor, double slopeRad = 0, double grip = 1)
        {
            var n = new Vec3(Math.Sin(slopeRad), 0, Math.Cos(slopeRad));
            var mz = Materials[floor];
            var mj = Materials[b.Material];
            double vn = b.Velocity.Dot(n), vt = (b.Velocity - n * vn).Length, mu = Math.Sqrt(mz.Mu * mj.Mu) * grip;
            double drive = (b.PushPerKg + G * Math.Sin(slopeRad)) / Math.Max(mu * G * Math.Cos(slopeRad), 1e-9);
            double k = 2 * mz.K * mj.K / (mz.K + mj.K);
            return new[] { 1, b.Position.Dot(n) / b.Reach, vn, vt, drive, Math.Log10(drive + 1e-6), mu, (b.TemperatureC - AirC) / 100,
                Math.Abs(b.TemperatureC - AirC) / 100, Math.Log10(k), Math.Log10(b.Reach) };
        }

        /// <summary>Two parts (the pipeline's edge_features).</summary>
        public static double[] PairFeatures(Part bi, Part bj)
        {
            var mi = Materials[bi.Material];
            var mj = Materials[bj.Material];
            var d = bj.Position - bi.Position;
            double dist = d.Length;
            var u = d / Math.Max(dist, 1e-12);
            double gap = dist / (bi.Reach + bj.Reach);
            var vrel = bj.Velocity - bi.Velocity;
            double closing = -vrel.Dot(u), mu = Math.Sqrt(mi.Mu * mj.Mu), k = 2 * mi.K * mj.K / (mi.K + mj.K);
            return new[] { 0, gap, closing, vrel.Length, Math.Log10(gap), closing * 4 / Math.Max(dist, 1e-3), mu, (bj.TemperatureC - bi.TemperatureC) / 100,
                Math.Abs(bj.TemperatureC - bi.TemperatureC) / 100, Math.Log10(k), Math.Log10(dist) };
        }
    }

    /// <summary>
    /// [hf-baglanti] The worlds a connection model was trained on, as its card states them ("kapsam"). A world outside them is
    /// answered by the classical twin alone, as a whole: the model is never asked about what it has not seen. The defaults
    /// are the first model's training: 2–5 parts of box, sphere or cylinder shape, 5–40 mm half sizes, each resting on the
    /// floor (none on another, none on a fixed body), no fixed body besides the floor, nothing joined, tied or pulled, at
    /// 15–200 °C, starting at most 1.6 m/s without spin, pushed at most 4 N/kg, their centres at most 0.34 m apart.
    /// </summary>
    public sealed class LinkScope
    {
        public int MinParts = 2, MaxParts = 5;
        public double MinHalf = 0.005, MaxHalf = 0.04;   // m
        public double MinTemperature = 15, MaxTemperature = 200;   // °C
        public double MaxSpeed = 1.6;   // m/s
        public double MaxSpin = 1;   // rad/s
        public double MaxPush = 4;   // N/kg
        public double MaxSpread = 0.34;   // m between two parts' centres
        public bool Stacked;   // a part resting on another part
        public bool FixedBodies;   // a fixed body besides the floor (a box)
        public double MinFixedHalf = 0.0025, MaxFixedHalf = 0.3;   // m, a fixed box's half sizes
        public double MinGrip = 1, MaxGrip = 1;   // the world's floor grip over the materials' table; 1–1: trained without it
        public bool ReadsGrip => MaxGrip > MinGrip;

        internal static LinkScope Of(JsonElement k)
        {
            var s = new LinkScope();
            static bool Range(JsonElement k, string name, ref double lo, ref double hi)
            {
                if (!k.TryGetProperty(name, out var v)) return false;
                if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 2)
                {
                    lo = v[0].GetDouble();
                    hi = v[1].GetDouble();
                }
                else if (v.ValueKind == JsonValueKind.Number) hi = v.GetDouble();
                return true;
            }

            double a = s.MinParts, b = s.MaxParts;
            if (Range(k, "parca", ref a, ref b)) (s.MinParts, s.MaxParts) = ((int)a, (int)b);
            Range(k, "yari_boyut_m", ref s.MinHalf, ref s.MaxHalf);
            Range(k, "sicaklik_C", ref s.MinTemperature, ref s.MaxTemperature);
            double z = 0;
            Range(k, "hiz_m_s", ref z, ref s.MaxSpeed);
            Range(k, "donus_rad_s", ref z, ref s.MaxSpin);
            Range(k, "itis_N_kg", ref z, ref s.MaxPush);
            Range(k, "yayilim_m", ref z, ref s.MaxSpread);
            if (k.TryGetProperty("ust_uste", out var st)) s.Stacked = st.ValueKind == JsonValueKind.True;
            if (k.TryGetProperty("sabit_cisim", out var fx)) s.FixedBodies = fx.ValueKind == JsonValueKind.True;
            Range(k, "sabit_yari_boyut_m", ref s.MinFixedHalf, ref s.MaxFixedHalf);
            Range(k, "zemin_tutusu", ref s.MinGrip, ref s.MaxGrip);
            return s;
        }
    }
}
