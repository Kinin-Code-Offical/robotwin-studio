using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using RobotTwin.CoreSim.Compute;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [bas-gpu] Most of a picture's rays on the GPU (docs/gelistirici/tasarim/bas-gpu.md): from each place a picture sees, the rays over its half
    /// of the sky, what each meets first and whether the sun shines there. The colours stay the picture's own (<see cref="RealLook"/>), so there is one
    /// way of lighting with a card and without one. The parts' models go up once and stay while they are drawn; what changes with the moment (a liquid's
    /// surface, where everything stands) goes up with each picture. In single precision about the eye: micrometres over metres.
    /// </summary>
    internal sealed class SkyRaysGpu : IDisposable
    {
        /// <summary>A place whose sky is asked for: a hair above the surface, about the eye.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Place
        {
            public float X, Y, Z, Turn;
            public float Nx, Ny, Nz, Shift;
            public float Tx, Ty, Tz, Pad;

            public Place(Vec3 at, Vec3 normal, Vec3 across, float turn, float shift)
            {
                (X, Y, Z, Turn) = ((float)at.X, (float)at.Y, (float)at.Z, turn);
                (Nx, Ny, Nz, Shift) = ((float)normal.X, (float)normal.Y, (float)normal.Z, shift);
                (Tx, Ty, Tz, Pad) = ((float)across.X, (float)across.Y, (float)across.Z, 0);
            }
        }

        /// <summary>What a ray met.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Met
        {
            public float Distance;
            private readonly uint _what;

            /// <summary>The triangle, by its number in its mesh.</summary>
            public int Triangle;
            private readonly uint _normal, _uv;

            /// <summary>Nothing, one the CPU must follow itself, the ground, or <see cref="Thing"/>.</summary>
            public Kind What => (Kind)Math.Min(3, _what & 0x3fffffff);

            /// <summary>Which of the picture's meshes, and after them its bodies.</summary>
            public int Thing => (int)(_what & 0x3fffffff) - 3;

            /// <summary>Whether the sun shines there; null where something clear stands between.</summary>
            public bool? Sunlit => (_what >> 30) switch { 0 => false, 1 => true, _ => null };

            public double U => (_uv & 0xffff) / 65535.0;
            public double V => (_uv >> 16) / 65535.0;

            /// <summary>The face's normal, toward where the ray came from.</summary>
            public Vec3 Normal
            {
                get
                {
                    double x = (_normal & 0xffff) / 32767.5 - 1, y = (_normal >> 16) / 32767.5 - 1, z = 1 - Math.Abs(x) - Math.Abs(y);
                    if (z < 0) (x, y) = ((1 - Math.Abs(y)) * (x >= 0 ? 1 : -1), (1 - Math.Abs(x)) * (y >= 0 ? 1 : -1));
                    return new Vec3(x, y, z).Normalized();
                }
            }
        }

        public enum Kind
        {
            Sky = 0,
            Ask = 1,
            Ground = 2,
            Thing = 3
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Node
        {
            public float Ax, Ay, Az;
            public int KidA;
            public float AX, AY, AZ, PadA;
            public float Bx, By, Bz;
            public int KidB;
            public float BX, BY, BZ, PadB;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Item
        {
            public float X, Y, Z;
            public int Kind;             // ShapeKind; a mesh: Start is its tree's root
            public float Qw, Qx, Qy, Qz;
            public int Start, Count;
            public float Radius, HalfHeight, Reach;
            public int Clear;
            public int Thing, Pad;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Float4
        {
            public float X, Y, Z, W;

            public Float4(double x, double y, double z, float w = 0) => (X, Y, Z, W) = ((float)x, (float)y, (float)z, w);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Constants
        {
            public int Count, Rays, Row, Root;
            public float SunX, SunY, SunZ, Ground, Reach, Pad0, Pad1, Pad2;
        }

        /// <summary>A mesh that is on the card: its root there, in the buffers of one generation.</summary>
        private sealed class Kept
        {
            public int Root, Generation;
        }

        private const int Most = 1 << 17;   // places answered at once: 1.6 million rays, 31 MB back

        private readonly IGpuDevice _device;
        private readonly IGpuKernel _kernel;
        private readonly object _gate = new object();
        private IGpuBuffer _nodes, _geometry, _items, _places, _met;
        private readonly ConditionalWeakTable<MeshBvh, Kept> _kept = new ConditionalWeakTable<MeshBvh, Kept>();
        private int _generation = 1, _nodesKept, _geometryKept;   // what stays is before these

        private static SkyRaysGpu? _shared;
        private static Func<IGpuDevice?>? _triedWith;
        private static bool _tried;
        private static int _lost;
        private static readonly object SharedGate = new object();

        public SkyRaysGpu(IGpuDevice device)
        {
            _device = device;
            _kernel = device.CreateKernel(Source, "Sky");
            _nodes = device.CreateBuffer(1024, Marshal.SizeOf<Node>());
            _geometry = device.CreateBuffer(1024, Marshal.SizeOf<Float4>());
            _items = device.CreateBuffer(64, Marshal.SizeOf<Item>());
            _places = device.CreateBuffer(1024, Marshal.SizeOf<Place>());
            _met = device.CreateBuffer(1024, Marshal.SizeOf<Met>());
        }

        public string Name => _device.Name;

        /// <summary>The process's one, made the first time it is asked for and kept; null when the setting says CPU, the host has no GPU or it would not start.</summary>
        public static SkyRaysGpu? Shared(ComputeDevice? preference = null)
        {
            if ((preference ?? GpuCompute.Preference) == ComputeDevice.Cpu) return null;
            lock (SharedGate)
            {
                if (_tried && ReferenceEquals(_triedWith, GpuCompute.Provider)) return _shared;
                _shared?.Dispose();
                _shared = null;
                (_tried, _triedWith) = (true, GpuCompute.Provider);
                if (GpuCompute.Open(preference == ComputeDevice.Gpu ? ComputeDevice.Gpu : null) is not { } device) return null;
                try
                {
                    _shared = new SkyRaysGpu(device);
                }
                catch (GpuException)
                {
                    device.Dispose();
                }

                return _shared;
            }
        }

        /// <summary>A card that stopped (its driver started again): the next picture asks for a new device, three times in a process.</summary>
        public static void Lost(SkyRaysGpu card)
        {
            lock (SharedGate)
            {
                if (!ReferenceEquals(card, _shared)) return;
                _shared = null;
                _tried = ++_lost >= 3;
                try
                {
                    card.Dispose();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // (a device already gone)
                }
            }
        }

        public void Dispose()
        {
            foreach (var b in new IDisposable[] { _kernel, _nodes, _geometry, _items, _places, _met }) b.Dispose();
            _device.Dispose();
        }

        /// <summary>
        /// One picture's rays: the world as it stands goes up, then <paramref name="ask"/> gives places and takes what their rays met, as often as it likes.
        /// </summary>
        /// <param name="ground">The height of a flat ground, null for none.</param>
        /// <param name="clear">Whether light goes through a thing (by its number): a mesh's faces of its own colour, a body.</param>
        public void Picture(IReadOnlyList<VisualSurface> meshes, IReadOnlyList<SceneBody> bodies, Vec3 eye, Vec3 sun, double? ground, Func<int, bool> clear, Action<Asking> ask)
        {
            lock (_gate)
            {
                Stand(meshes, bodies, eye, clear, out int root);
                ask(new Asking(this, sun, ground is { } z ? (float)(z - eye.Z) : -3e38f, root));
            }
        }

        internal readonly struct Asking
        {
            private readonly SkyRaysGpu _card;
            private readonly Vec3 _sun;
            private readonly float _ground;
            private readonly int _root;

            public Asking(SkyRaysGpu card, Vec3 sun, float ground, int root) => (_card, _sun, _ground, _root) = (card, sun, ground, root);

            /// <summary>How many places may be asked for at once.</summary>
            public int Room => Most;

            /// <param name="places">The places, <see cref="Room"/> at most.</param>
            /// <param name="rays">The rays over each one's half of the sky.</param>
            /// <param name="reach">How far they look.</param>
            /// <param name="met">What they met: <paramref name="rays"/> for each place.</param>
            public void Ask(ReadOnlySpan<Place> places, int rays, double reach, Span<Met> met) => _card.Ask(places, rays, reach, met, _sun, _ground, _root);
        }

        private void Ask(ReadOnlySpan<Place> places, int rays, double reach, Span<Met> met, Vec3 sun, float ground, int root)
        {
            int n = places.Length * rays;
            if (n == 0) return;
            Room(ref _places, places.Length);
            Room(ref _met, n);
            _device.Upload(_places, places);
            int groups = (n + 63) / 64, gx = Math.Min(groups, 65535), gy = (groups + gx - 1) / gx;
            var c = new Constants { Count = n, Rays = rays, Row = gx * 64, Root = root, SunX = (float)sun.X, SunY = (float)sun.Y, SunZ = (float)sun.Z, Ground = ground, Reach = (float)reach };
            _device.Dispatch(_kernel, gx, gy, 1, MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref c, 1)), _nodes, _geometry, _items, _places, _met);
            _device.Download(_met, met[..n]);
        }

        private void Room(ref IGpuBuffer buffer, int count)
        {
            if (buffer.Count >= count) return;
            int stride = buffer.Stride;
            buffer.Dispose();
            buffer = _device.CreateBuffer(Math.Max(count, buffer.Count + buffer.Count / 2), stride);
        }

        // ------------------------------------------------------------------ the world on the card

        /// <summary>A box about the eye.</summary>
        private struct Box
        {
            public float X, Y, Z, X1, Y1, Z1;

            public static Box None => new Box { X = 3e38f, Y = 3e38f, Z = 3e38f, X1 = -3e38f, Y1 = -3e38f, Z1 = -3e38f };

            public void Take(in Box b)
            {
                (X, Y, Z) = (Math.Min(X, b.X), Math.Min(Y, b.Y), Math.Min(Z, b.Z));
                (X1, Y1, Z1) = (Math.Max(X1, b.X1), Math.Max(Y1, b.Y1), Math.Max(Z1, b.Z1));
            }

            public float Half => X1 < X ? 0 : (X1 - X) * (Y1 - Y) + (Y1 - Y) * (Z1 - Z) + (Z1 - Z) * (X1 - X);

            public float Middle(int axis) => axis == 0 ? X + X1 : axis == 1 ? Y + Y1 : Z + Z1;
        }

        private void Stand(IReadOnlyList<VisualSurface> meshes, IReadOnlyList<SceneBody> bodies, Vec3 eye, Func<int, bool> clear, out int root)
        {
            // what of the meshes is not there yet; those built for this one picture go after what stays
            var stay = new List<(MeshBvh Tree, LookMesh? Look)>();
            var pass = new List<MeshBvh>();
            var seen = new HashSet<MeshBvh>();
            static long Nodes(MeshBvh tree) => tree.NodeCount + tree.TriangleCount / 7 + 2;
            long nodes = 0, floats = 0, stayNodes = 0, stayFloats = 0, inUse = 0;
            foreach (var m in meshes)
            {
                var tree = m.Tree;
                if (tree.NodeCount == 0 || !seen.Add(tree)) continue;
                if (!m.Placed)
                {
                    pass.Add(tree);
                    nodes += Nodes(tree);
                    floats += 3L * tree.TriangleCount;
                    continue;
                }

                inUse += 3L * tree.TriangleCount;
                if (Has(tree)) continue;
                stay.Add((tree, m.Look));
                stayNodes += Nodes(tree);
                stayFloats += 3L * tree.TriangleCount;
            }

            int things = meshes.Count + bodies.Count, planes = 0, pieces = 0;
            foreach (var b in bodies)
                if (b.Pieces is { } parts)
                {
                    pieces += parts.Length;
                    foreach (var p in parts) planes += p.Planes.Length;
                }
                else
                {
                    pieces++;
                    planes += b.EffectiveShape!.Planes.Length;
                }

            // the bodies held by a mesh of triangles are few; their trees pass too
            foreach (var b in bodies)
                foreach (var s in b.Pieces ?? new[] { b.EffectiveShape! })
                    if (s.Kind == ShapeKind.Mesh && s.Bvh is { NodeCount: > 0 } tree && seen.Add(tree))
                    {
                        pass.Add(tree);
                        nodes += Nodes(tree);
                        floats += 3L * tree.TriangleCount;
                    }

            nodes += 2L * (meshes.Count + pieces) + 2;
            floats += planes;
            if (_nodesKept + stayNodes + nodes > _nodes.Count || _geometryKept + stayFloats + floats > _geometry.Count || _geometryKept > 3 * inUse + (1 << 21))
            {
                // no room, or most of what is kept is no longer drawn: all of this picture's go up into new buffers
                _generation++;
                (_nodesKept, _geometryKept) = (0, 0);
                stay.Clear();
                seen.Clear();
                (stayNodes, stayFloats) = (0, 0);
                foreach (var m in meshes)
                {
                    if (!m.Placed || m.Tree.NodeCount == 0 || !seen.Add(m.Tree)) continue;
                    stay.Add((m.Tree, m.Look));
                    stayNodes += Nodes(m.Tree);
                    stayFloats += 3L * m.Tree.TriangleCount;
                }

                long needNodes = (stayNodes + nodes) * 5 / 4 + 1024, needFloats = (stayFloats + floats) * 5 / 4 + 1024;
                if (needNodes > int.MaxValue / 64 || needFloats > int.MaxValue / 16) throw new GpuException("more triangles than a buffer holds");
                Room(ref _nodes, (int)needNodes);
                Room(ref _geometry, (int)needFloats);
            }

            var nodeUp = new List<Node>();
            var geometryUp = new List<Float4>();
            foreach (var (tree, look) in stay)
            {
                int at = Add(tree, look, nodeUp, geometryUp, _nodesKept, _geometryKept);
                var entry = _kept.GetOrCreateValue(tree);
                (entry.Root, entry.Generation) = (at, _generation);
            }

            int stayN = nodeUp.Count, stayG = geometryUp.Count;
            var passing = new Dictionary<MeshBvh, int>();
            foreach (var tree in pass) passing[tree] = Add(tree, null, nodeUp, geometryUp, _nodesKept, _geometryKept);

            var items = new List<Item>();
            var boxes = new List<Box>();
            void Put(in Item item, Vec3 lo, Vec3 hi)
            {
                items.Add(item);
                boxes.Add(new Box { X = Down(lo.X - eye.X), Y = Down(lo.Y - eye.Y), Z = Down(lo.Z - eye.Z), X1 = Up(hi.X - eye.X), Y1 = Up(hi.Y - eye.Y), Z1 = Up(hi.Z - eye.Z) });
            }

            for (int i = 0; i < meshes.Count; i++)
            {
                var m = meshes[i];
                if (m.Tree.NodeCount == 0 || m.Bounds.IsEmpty) continue;
                int at = m.Placed ? _kept.TryGetValue(m.Tree, out var k) ? k.Root : throw new GpuException("a mesh is not there") : passing[m.Tree];
                Put(Placed(m.Position - eye, m.Orientation, i, clear(i), (int)ShapeKind.Mesh, at), m.Bounds.Min, m.Bounds.Max);
            }

            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                var whole = b.EffectiveShape!;
                bool through = clear(meshes.Count + i);
                var round = new Vec3(whole.BoundingRadius, whole.BoundingRadius, whole.BoundingRadius);
                foreach (var s in b.Pieces ?? new[] { whole })
                {
                    if (s.Kind == ShapeKind.Mesh)
                    {
                        if (s.Bvh is { NodeCount: > 0 } tree) Put(Placed(b.Position - eye, b.Orientation, meshes.Count + i, through, (int)ShapeKind.Mesh, passing[tree]), b.Position - round, b.Position + round);
                        continue;
                    }

                    if (s.Planes.Length == 0 && s.Kind is not (ShapeKind.Sphere or ShapeKind.Cylinder)) continue;
                    var item = Placed(b.Position - eye, b.Orientation, meshes.Count + i, through, (int)s.Kind, _geometryKept + geometryUp.Count);
                    (item.Count, item.Radius, item.HalfHeight, item.Reach) = (s.Planes.Length, (float)s.Radius, (float)s.HalfHeight, (float)whole.BoundingRadius);
                    foreach (var p in s.Planes) geometryUp.Add(new Float4(p.Normal.X, p.Normal.Y, p.Normal.Z, (float)p.Offset));
                    Put(item, b.Position - round, b.Position + round);
                }
            }

            root = -1;
            if (items.Count > 0)
            {
                var order = new int[items.Count];
                for (int i = 0; i < order.Length; i++) order[i] = i;
                root = Halve(order, 0, order.Length, boxes, nodeUp, out var all);
                if (root < 0) root = Alone(root, all, nodeUp, _nodesKept);
            }

            _device.Upload(_nodes, Whole(nodeUp), _nodesKept);
            _device.Upload(_geometry, Whole(geometryUp), _geometryKept);
            _nodesKept += stayN;
            _geometryKept += stayG;
            Room(ref _items, Math.Max(1, items.Count));
            _device.Upload<Item>(_items, items.ToArray());

            bool Has(MeshBvh tree) => _kept.TryGetValue(tree, out var k) && k.Generation == _generation;
        }

        private static ReadOnlySpan<T> Whole<T>(List<T> list) =>
#if NET9_0_OR_GREATER
            CollectionsMarshal.AsSpan(list);
#else
            list.ToArray();
#endif

        private static Item Placed(Vec3 at, Quat q, int thing, bool clear, int kind, int start) => new Item
        {
            X = (float)at.X, Y = (float)at.Y, Z = (float)at.Z, Kind = kind, Qw = (float)q.W, Qx = (float)q.X, Qy = (float)q.Y, Qz = (float)q.Z, Start = start, Clear = clear ? 1 : 0, Thing = thing
        };

        private static float Down(double v) => (float)(v - 1e-6 - 2e-7 * Math.Abs(v));

        private static float Up(double v) => (float)(v + 1e-6 + 2e-7 * Math.Abs(v));

        /// <summary>The tree over what stands in the picture: split where the two halves' surfaces times what they hold are least. An item is a leaf: ~ its number.</summary>
        private int Halve(int[] order, int start, int count, List<Box> boxes, List<Node> into, out Box box)
        {
            box = Box.None;
            for (int i = start; i < start + count; i++) box.Take(boxes[order[i]]);
            if (count == 1) return ~order[start];
            var span = new float[count];
            int bestAxis = 0, bestAt = count / 2;
            double best = double.PositiveInfinity;
            for (int axis = 0; axis < 3; axis++)
            {
                int along = axis;
                Array.Sort(order, start, count, Comparer<int>.Create((a, b) => boxes[a].Middle(along).CompareTo(boxes[b].Middle(along)) is var c && c != 0 ? c : a.CompareTo(b)));
                var side = Box.None;
                for (int i = count - 1; i > 0; i--)
                {
                    side.Take(boxes[order[start + i]]);
                    span[i] = side.Half;
                }

                side = Box.None;
                for (int i = 1; i < count; i++)
                {
                    side.Take(boxes[order[start + i - 1]]);
                    double cost = (double)side.Half * i + (double)span[i] * (count - i);
                    if (cost < best) (best, bestAxis, bestAt) = (cost, axis, i);
                }
            }

            if (bestAxis != 2) Array.Sort(order, start, count, Comparer<int>.Create((a, b) => boxes[a].Middle(bestAxis).CompareTo(boxes[b].Middle(bestAxis)) is var c && c != 0 ? c : a.CompareTo(b)));
            int at = into.Count;
            into.Add(default);
            int left = Halve(order, start, bestAt, boxes, into, out var a1), right = Halve(order, start + bestAt, count - bestAt, boxes, into, out var b1);
            into[at] = Two(left, a1, right, b1);
            return _nodesKept + at;
        }

        private static Node Two(int kidA, in Box a, int kidB, in Box b) => new Node
        {
            Ax = a.X, Ay = a.Y, Az = a.Z, KidA = kidA, AX = a.X1, AY = a.Y1, AZ = a.Z1, Bx = b.X, By = b.Y, Bz = b.Z, KidB = kidB, BX = b.X1, BY = b.Y1, BZ = b.Z1
        };

        /// <summary>A node of one kid: the rays begin at a node.</summary>
        private static int Alone(int kid, in Box box, List<Node> into, int kept)
        {
            into.Add(Two(kid, box, kid, Box.None));
            return kept + into.Count - 1;
        }

        /// <summary>A mesh's tree as the card goes down it: each node with both its halves' boxes. Returns its root.</summary>
        private static int Add(MeshBvh tree, LookMesh? look, List<Node> nodes, List<Float4> geometry, int nodesFrom, int geometryFrom)
        {
            var (box, left, right, start, count, n, tri) = tree.Arrays;
            var ids = tree.Order;
            int first = geometryFrom + geometry.Count, zero = nodesFrom + nodes.Count;   // (its leaves count from its own first triangle)
            // the nodes that have halves, numbered in their order
            var number = new int[n];
            int inner = 0;
            for (int k = 0; k < n; k++) number[k] = left[k] >= 0 ? inner++ : -1;
            for (int k = 0; k < inner; k++) nodes.Add(default);
            Box Of(int k)
            {
                double pad = 1e-6 * (Math.Abs(box[6 * k + 3] - box[6 * k]) + Math.Abs(box[6 * k + 4] - box[6 * k + 1]) + Math.Abs(box[6 * k + 5] - box[6 * k + 2])) + 1e-7;
                return new Box
                {
                    X = (float)(box[6 * k] - pad), Y = (float)(box[6 * k + 1] - pad), Z = (float)(box[6 * k + 2] - pad), X1 = (float)(box[6 * k + 3] + pad), Y1 = (float)(box[6 * k + 4] + pad),
                    Z1 = (float)(box[6 * k + 5] + pad)
                };
            }

            // seven triangles to a leaf at most: more that lie on one spot, in a chain of nodes with the same box
            int Leaf(int from, int many, in Box b)
            {
                if (many <= 7) return ~((from << 3) | many);
                int rest = Leaf(from + 7, many - 7, b);
                nodes.Add(Two(~((from << 3) | 7), b, rest, b));
                return nodesFrom + nodes.Count - 1;
            }

            int Kid(int k, in Box b) => left[k] >= 0 ? zero + number[k] : Leaf(start[k], count[k], b);

            for (int k = 0; k < n; k++)
            {
                if (left[k] < 0) continue;
                Box a = Of(left[k]), b = Of(right[k]);
                int kidA = Kid(left[k], a), kidB = Kid(right[k], b);
                nodes[zero - nodesFrom + number[k]] = Two(kidA, a, kidB, b);
            }

            for (int i = 0; i < ids.Length; i++)
            {
                int of = ids[i];
                float flag = 0;
                if (look != null)
                {
                    var m = look.Materials[look.MaterialAt(of)];
                    flag = m.Own ? 2 : m.Clear > 0 || m.Picture is { Clear: true } ? 1 : 0;
                }
                else flag = 2;

                geometry.Add(new Float4(tri[9 * i], tri[9 * i + 1], tri[9 * i + 2], flag));
                geometry.Add(new Float4(tri[9 * i + 3], tri[9 * i + 4], tri[9 * i + 5], of));   // (as a number: a float whose bits are a small whole number may be read as nought)
                geometry.Add(new Float4(tri[9 * i + 6], tri[9 * i + 7], tri[9 * i + 8]));
            }

            // and before them all where its triangles begin and which node is its first
            var whole = Of(0);
            int root = n == 1 ? Alone(Leaf(start[0], count[0], whole), whole, nodes, nodesFrom) : zero;
            nodes.Add(new Node { KidA = first, KidB = root });
            return nodesFrom + nodes.Count - 1;
        }

        private const string Source = @"
cbuffer P : register(b0)
{
    uint Count; uint Rays; uint Row; int Root;   // Row: threads across a row of groups; Root -1: nothing stands there
    float3 Sun; float Ground;                    // Ground: its height about the eye
    float Reach; float Pad0, Pad1, Pad2;
};

struct Node { float3 LoA; int KidA; float3 HiA; float PadA; float3 LoB; int KidB; float3 HiB; float PadB; };
struct Item { float3 At; int Kind; float4 Q; int Start; int Count; float Radius; float HalfHeight; float Reach; int Clear; int Thing; int Pad; };
struct Place { float3 At; float Turn; float3 N; float Shift; float3 T; float Pad; };
struct Met { float Distance; uint What; int Triangle; uint Normal; uint Uv; };

RWStructuredBuffer<Node> Nodes : register(u0);
RWStructuredBuffer<float4> Geom : register(u1);
RWStructuredBuffer<Item> Items : register(u2);
RWStructuredBuffer<Place> Places : register(u3);
RWStructuredBuffer<Met> Out : register(u4);

" + SceneRaysGpu.Convex + @"
#define DEEP 64
#define LEAVE (-2147483647 - 1)

float3 Over(float3 d)
{
    // (along a plane as good as nothing: no 0 · ∞ for a ray that lies in it)
    float3 s = float3(d.x < 0 ? -1 : 1, d.y < 0 ? -1 : 1, d.z < 0 ? -1 : 1);
    return s / max(abs(d), 1e-18);
}

bool Meets(float3 lo, float3 hi, float3 o, float3 over, float reach, out float near)
{
    float3 a = (lo - o) * over, b = (hi - o) * over, l = min(a, b), h = max(a, b);
    near = max(l.x, max(l.y, l.z));
    float far = min(h.x, min(h.y, h.z)) * 1.0000005;   // (its own roundings: a flat face's box has no thickness)
    return far >= max(near, 0) && near <= reach;
}

// The first thing a ray meets (any: whether an opaque one stands in its way at all). found -1: none, -2: deeper than there is room for.
void Find(float3 o, float3 d, float reach, bool any, out float best, out int found, out int triangle_, out float3 normal, out float2 uv, out bool clear)
{
    best = reach;
    found = -1;
    triangle_ = -1;
    normal = float3(0, 0, 1);
    uv = float2(0, 0);
    clear = false;
    if (Root < 0) return;
    int stack[DEEP];
    int sp = 0, cur = Root, item = -1, from = 0;
    float3 ro = o, rd = d, over = Over(d);
    float4 turn = float4(1, 0, 0, 0);
    int thing = -1, own = 0;
    bool done = false;
    [loop] while (!done)
    {
        bool pop = true;
        if (cur >= 0)
        {
            Node nd = Nodes[cur];
            float na, nb;
            bool a = Meets(nd.LoA, nd.HiA, ro, over, best, na), b = Meets(nd.LoB, nd.HiB, ro, over, best, nb);
            if (a && b)
            {
                bool first = na <= nb;
                if (sp < DEEP) { stack[sp] = first ? nd.KidB : nd.KidA; sp++; }
                else { found = -2; done = true; }
                cur = first ? nd.KidA : nd.KidB;
                pop = false;
            }
            else if (a) { cur = nd.KidA; pop = false; }
            else if (b) { cur = nd.KidB; pop = false; }
        }
        else if (cur == LEAVE)
        {
            item = -1;
            ro = o; rd = d; over = Over(d);
        }
        else if (item >= 0)
        {
            int leaf = ~cur, first = from + 3 * (leaf >> 3), last = first + 3 * (leaf & 7);
            [loop] for (int g = first; g < last; g += 3)
            {
                float4 a = Geom[g], e1 = Geom[g + 1];
                float3 e2 = Geom[g + 2].xyz, p = cross(rd, e2);
                float det = dot(e1.xyz, p), size = abs(e1.x) + abs(e1.y) + abs(e1.z) + abs(e2.x) + abs(e2.y) + abs(e2.z);
                if (abs(det) < 1e-14 * size * size) continue;
                float inv = 1 / det;
                float3 s = ro - a.xyz, q = cross(s, e1.xyz);
                float u = dot(s, p) * inv, v = dot(rd, q) * inv, t = dot(e2, q) * inv;
                if (u < 0 || v < 0 || u + v > 1 || t < 0 || t >= best) continue;
                if (any)
                {
                    if (a.w == 0 || (a.w == 2 && own == 0)) { found = thing; done = true; }
                    else clear = true;
                    continue;
                }

                best = t;
                found = thing;
                triangle_ = (int)e1.w;
                normal = Rotate(turn, cross(e1.xyz, e2));
                uv = float2(u, v);
            }
        }
        else
        {
            Item it = Items[~cur];
            if (it.Kind == K_MESH)
            {
                // into its frame, and back out once its tree is done
                Node head = Nodes[it.Start];
                item = ~cur;
                turn = it.Q; thing = it.Thing; own = it.Clear; from = head.KidA;
                ro = InverseRotate(turn, o - it.At); rd = InverseRotate(turn, d); over = Over(rd);
                if (sp < DEEP) { stack[sp] = LEAVE; sp++; }
                else { found = -2; done = true; }
                cur = head.KidB;
                pop = false;
            }
            else
            {
                // up to the ball round it first: from metres off a ray loses the micrometres it needs to graze it
                float along = max(0, dot(it.At - o, d) - it.Reach), t;
                float3 n;
                if (along < best && RayConvex(it.Kind, it.Start, it.Count, it.Radius, it.HalfHeight, InverseRotate(it.Q, o + d * along - it.At), InverseRotate(it.Q, d), best - along, t, n) && along + t < best)
                {
                    if (any)
                    {
                        if (it.Clear == 0) { found = it.Thing; done = true; }
                        else clear = true;
                    }
                    else
                    {
                        best = along + t;
                        found = it.Thing;
                        triangle_ = -1;
                        normal = Rotate(it.Q, n);
                    }
                }
            }
        }

        if (pop && !done)
        {
            if (sp == 0) done = true;
            else { sp--; cur = stack[sp]; }
        }
    }
}

uint Folded(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    float2 p = n.xy;
    if (n.z < 0) p = (1 - abs(n.yx)) * float2(n.x >= 0 ? 1 : -1, n.y >= 0 ? 1 : -1);
    uint2 k = (uint2)round(saturate(p * 0.5 + 0.5) * 65535);
    return k.x | (k.y << 16);
}

[numthreads(64, 1, 1)]
void Sky(uint3 id : SV_DispatchThreadID)
{
    uint r = id.y * Row + id.x;
    if (r >= Count) return;
    Place p = Places[r / Rays];
    uint i = r % Rays;
    // RealLook.SkyOver's ray
    float u = (i + p.Shift) / Rays, phi = 6.28318530718 * frac(p.Turn + i * 0.6180339887498949), sn, cs;
    sincos(phi, sn, cs);
    float3 d = normalize(p.T * (sqrt(u) * cs) + cross(p.N, p.T) * (sqrt(u) * sn) + p.N * sqrt(max(0, 1 - u)));

    Met m;
    float best;
    int found, tri;
    float3 n;
    float2 uv;
    bool clear;
    float reach = Reach, flat = -1;
    if (Ground > -1e38)
    {
        float above = p.At.z - Ground;
        flat = above < 0 ? 0 : d.z < -1e-12 ? above / -d.z : -1;
        if (flat >= 0 && flat < reach) reach = flat;
        else flat = -1;
    }

    Find(p.At, d, reach, false, best, found, tri, n, uv, clear);
    m.Distance = best;
    m.Triangle = tri;
    m.Uv = 0;
    m.Normal = 0;
    m.What = found == -2 ? 1 : found >= 0 ? (uint)found + 3 : flat >= 0 ? 2 : 0;
    if (m.What >= 2)
    {
        n = m.What == 2 ? float3(0, 0, 1) : normalize(n);
        if (dot(n, d) > 0) n = -n;
        m.Normal = Folded(n);
        uint2 k = (uint2)round(saturate(uv) * 65535);
        m.Uv = k.x | (k.y << 16);
        if (dot(n, Sun) > 0)
        {
            float b2;
            int f2, t2;
            float3 n2;
            float2 w2;
            Find(p.At + d * best + n * 1e-4, Sun, 50, true, b2, f2, t2, n2, w2, clear);
            m.What |= (f2 == -2 ? 2u : f2 >= 0 ? 0u : clear ? 2u : 1u) << 30;
        }
    }

    Out[r] = m;
}
";
    }
}
