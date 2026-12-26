using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RobotTwin.CoreSim.Compute;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[per-gpu] One ray for <see cref="SceneRaysGpu"/>: world frame; the direction need not be a unit vector.</summary>
    public struct SceneRay
    {
        public Vec3 Origin;
        public Vec3 Direction;
        public double MaxDistance;

        public SceneRay(Vec3 origin, Vec3 direction, double maxDistance)
        {
            Origin = origin;
            Direction = direction;
            MaxDistance = maxDistance;
        }
    }

    /// <summary>
    /// [per-gpu] Many rays against the physics scene at once on the GPU (docs/gelistirici/tasarim/per-gpu.md): each ray's answer
    /// is <see cref="PhysicsScene.Raycast"/>'s, the bodies taken in the scene's order with the same culling and the same tests
    /// (sphere, box and convex hull by their planes, cylinder, a mesh by its BVH, a cracked body's pieces), the ground or the
    /// terrain on the CPU after. Single precision, about the rays' first origin: a distance agrees with the CPU's to a few
    /// micrometres over metres; a ray grazing an edge may meet the other side of it. The shapes go up once and stay while they
    /// are used; the bodies' poses go up with each batch. A device is used by one thread at a time: the calls are serialised.
    /// </summary>
    public sealed class SceneRaysGpu : IDisposable
    {
        private readonly IGpuDevice _device;
        private readonly IGpuKernel _cast;
        private readonly object _gate = new object();
        private readonly Dictionary<CollisionShape, int> _shapes = new Dictionary<CollisionShape, int>();
        private readonly List<ShapeRec> _shapeData = new List<ShapeRec>();
        private readonly List<Float4> _geom = new List<Float4>();
        private readonly List<NodeRec> _nodes = new List<NodeRec>();
        private IGpuBuffer _shapeBuf, _geomBuf, _nodeBuf, _bodyBuf, _pieceBuf, _rayBuf, _hitBuf;
        private bool _shapesDirty = true;

        private readonly bool _ownsDevice;
        private static SceneRaysGpu? _shared;
        private static Func<IGpuDevice?>? _triedWith;
        private static bool _tried;
        private static readonly object SharedGate = new object();

        public string Name => _device.Name;

        /// <summary>How many rays of the last batch the CPU answered (a mesh deeper than the kernel's stack).</summary>
        public int LastCpuRays { get; private set; }

        /// <summary>
        /// The process's one for renders, on the device <see cref="GpuCompute.Open"/> gives (made the first time it is asked
        /// for, kept): null when the setting says CPU, the host has no GPU or the kernel would not start.
        /// </summary>
        public static SceneRaysGpu? Shared(ComputeDevice? preference = null)
        {
            if ((preference ?? GpuCompute.Preference) == ComputeDevice.Cpu) return null;
            lock (SharedGate)
            {
                // asked again when the host's provider changed (set after a first, empty answer)
                if (_tried && ReferenceEquals(_triedWith, GpuCompute.Provider)) return _shared;
                _shared?.Dispose();
                _shared = null;
                _tried = true;
                _triedWith = GpuCompute.Provider;
                var device = GpuCompute.Open(preference == ComputeDevice.Gpu ? ComputeDevice.Gpu : null);
                if (device == null) return null;
                try
                {
                    _shared = new SceneRaysGpu(device, ownsDevice: true);
                }
                catch (GpuException)
                {
                    device.Dispose();
                }

                return _shared;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Float4
        {
            public float X, Y, Z, W;

            public Float4(double x, double y, double z, double w)
            {
                X = (float)x;
                Y = (float)y;
                Z = (float)z;
                W = (float)w;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ShapeRec
        {
            public int Kind;            // ShapeKind
            public float Radius, HalfHeight;
            public int PlaneStart, PlaneCount;
            public int NodeStart, TriStart;
            public int Pad;
            public float Cx, Cy, Cz, LocalRadius;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NodeRec
        {
            public float LoX, LoY, LoZ;
            public int Left;            // −1: a leaf
            public float HiX, HiY, HiZ;
            public int Right;
            public int Start, Count;
            public int Pad0, Pad1;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BodyRec
        {
            public float X, Y, Z, BoundingRadius;
            public float Qw, Qx, Qy, Qz;
            public int PieceStart, PieceCount;
            public float Transmittance, Reflectance;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RayRec
        {
            public float Ox, Oy, Oz, Max;
            public float Dx, Dy, Dz, Pad;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HitRec
        {
            public float T, Nx, Ny, Nz;
            public int Body;            // the index among the batch's bodies, −1 none, −2 the CPU must answer (a BVH deeper than the stack)
            public float Through;       // an optical ray: the share of the light that got there, one way
            public int Pad1, Pad2;
        }

        public SceneRaysGpu(IGpuDevice device, bool ownsDevice = false)
        {
            _device = device;
            _ownsDevice = ownsDevice;
            _cast = device.CreateKernel(Source, "Cast");
            _shapeBuf = device.CreateBuffer(16, Marshal.SizeOf<ShapeRec>());
            _geomBuf = device.CreateBuffer(64, 16);
            _nodeBuf = device.CreateBuffer(16, Marshal.SizeOf<NodeRec>());
            _bodyBuf = device.CreateBuffer(64, Marshal.SizeOf<BodyRec>());
            _pieceBuf = device.CreateBuffer(64, 4);
            _rayBuf = device.CreateBuffer(1024, Marshal.SizeOf<RayRec>());
            _hitBuf = device.CreateBuffer(1024, Marshal.SizeOf<HitRec>());
        }

        /// <summary>
        /// Each ray as <see cref="PhysicsScene.Raycast"/> answers it: <paramref name="found"/>[i] whether it met anything within its
        /// reach, <paramref name="hits"/>[i] where and what. <paramref name="filter"/> leaves bodies out, as the CPU's does.
        /// </summary>
        public void Cast(PhysicsScene scene, IReadOnlyList<SceneRay> rays, SceneRayHit[] hits, bool[] found, Func<SceneBody, bool>? filter = null, bool ground = true)
        {
            int n = rays.Count;
            if (n == 0) return;
            using var batch = Cast(scene, rays, filter, ground);
            System.Threading.Tasks.Parallel.For(0, (n + 4095) / 4096, block =>
            {
                for (int i = block * 4096, end = Math.Min(n, i + 4096); i < end; i++)
                    found[i] = batch.Hit(i, rays[i].Origin, rays[i].Direction, rays[i].MaxDistance, out hits[i]);
            });
        }

        /// <summary>The rays at once; each one's answer is read from the batch (<see cref="SceneRayBatch.Hit"/>) as it is needed.</summary>
        public SceneRayBatch Cast(PhysicsScene scene, IReadOnlyList<SceneRay> rays, Func<SceneBody, bool>? filter = null, bool ground = true) =>
            Cast(scene, rays, filter, ground, -1);

        /// <summary>
        /// [per-gpu] The rays as light, each as <see cref="PhysicsScene.RaycastOptical"/> answers it without the ground: through clear
        /// bodies, off mirrors, back from a pane met within <paramref name="returnAngle"/> of square on. Read them with
        /// <see cref="SceneRayBatch.HitOptical"/>.
        /// </summary>
        public SceneRayBatch CastOptical(PhysicsScene scene, IReadOnlyList<SceneRay> rays, Func<SceneBody, bool>? filter, double returnAngle) =>
            Cast(scene, rays, filter, false, returnAngle);

        private SceneRayBatch Cast(PhysicsScene scene, IReadOnlyList<SceneRay> rays, Func<SceneBody, bool>? filter, bool ground, double returnAngle)
        {
            int n = rays.Count;
            var origin = n > 0 ? rays[0].Origin : Vec3.Zero;
            lock (_gate)
            {
                var bodies = Bodies(scene, filter, origin);
                var rayRecs = new RayRec[n];
                System.Threading.Tasks.Parallel.For(0, (n + 4095) / 4096, block =>
                {
                    for (int i = block * 4096, end = Math.Min(n, i + 4096); i < end; i++)
                    {
                        var r = rays[i];
                        var d = r.Direction.Normalized();
                        var o = r.Origin - origin;
                        rayRecs[i] = new RayRec
                        {
                            Ox = (float)o.X, Oy = (float)o.Y, Oz = (float)o.Z, Max = (float)Math.Min(r.MaxDistance, 3e38),
                            Dx = (float)d.X, Dy = (float)d.Y, Dz = (float)d.Z, Pad = d.LengthSquared < 0.5 ? 1 : 0
                        };
                    }
                });

                Upload(ref _rayBuf, rayRecs);
                return Run(scene, bodies, n, default, filter, ground, returnAngle);
            }
        }

        /// <summary>
        /// [per-gpu] A pinhole camera's rays, made on the GPU: pixel (u, v) of <paramref name="w"/> × <paramref name="h"/> looks along
        /// <paramref name="q"/>'s (1, −(u + ½ − w/2)/f, −(v + ½ − h/2)/f) from <paramref name="eye"/>, to <paramref name="max"/>; ray i
        /// is pixel (i mod w, i div w). Nothing goes up but the bodies.
        /// </summary>
        public SceneRayBatch CastCamera(PhysicsScene scene, Vec3 eye, Quat q, int w, int h, double f, double max, Func<SceneBody, bool>? filter = null, bool ground = true)
        {
            lock (_gate)
            {
                var bodies = Bodies(scene, filter, eye);
                return Run(scene, bodies, w * h, (q, w, h, f, max), filter, ground, -1);
            }
        }

        private List<SceneBody> Bodies(PhysicsScene scene, Func<SceneBody, bool>? filter, Vec3 origin)
        {
            var bodies = new List<SceneBody>();
            var bodyRecs = new List<BodyRec>();
            var pieces = new List<int>();
            foreach (var b in scene.Bodies)
            {
                var shape = b.EffectiveShape;
                if (shape == null || (filter != null && !filter(b))) continue;
                if (shape.Kind == ShapeKind.Points && shape.Planes.Length == 0) continue;
                int start = pieces.Count;
                if (b.Pieces is { } parts)
                    foreach (var p in parts) pieces.Add(ShapeIndex(p));
                else pieces.Add(ShapeIndex(shape));
                var at = b.Position - origin;
                var q = b.Orientation;
                bodies.Add(b);
                bodyRecs.Add(new BodyRec
                {
                    X = (float)at.X, Y = (float)at.Y, Z = (float)at.Z, BoundingRadius = (float)shape.BoundingRadius,
                    Qw = (float)q.W, Qx = (float)q.X, Qy = (float)q.Y, Qz = (float)q.Z,
                    PieceStart = start, PieceCount = pieces.Count - start,
                    Transmittance = (float)Optics.Of(b), Reflectance = (float)b.Reflectance
                });
            }

            if (_shapesDirty)
            {
                Upload(ref _shapeBuf, _shapeData.ToArray());
                Upload(ref _geomBuf, _geom.ToArray());
                Upload(ref _nodeBuf, _nodes.ToArray());
                _shapesDirty = false;
            }

            Upload(ref _bodyBuf, bodyRecs.ToArray());
            Upload(ref _pieceBuf, pieces.ToArray());
            _bodyCount = bodyRecs.Count;
            return bodies;
        }

        private int _bodyCount;

        /// <param name="returnAngle">−1: the rays as PhysicsScene.Raycast; else as light (RaycastOptical), with this return angle.</param>
        private SceneRayBatch Run(PhysicsScene scene, List<SceneBody> bodies, int n, (Quat Q, int W, int H, double F, double Max) camera, Func<SceneBody, bool>? filter, bool ground,
            double returnAngle)
        {
            var back = System.Buffers.ArrayPool<HitRec>.Shared.Rent(Math.Max(1, n));
            if (n > 0)
            {
                if (_hitBuf.Count < n)
                {
                    _hitBuf.Dispose();
                    _hitBuf = _device.CreateBuffer(n, Marshal.SizeOf<HitRec>());
                }

                var c = new byte[64];
                BitConverter.GetBytes(n).CopyTo(c, 0);
                BitConverter.GetBytes(_bodyCount).CopyTo(c, 4);
                int groups = (n + 63) / 64, gx = Math.Min(groups, 65535), gy = (groups + gx - 1) / gx;
                BitConverter.GetBytes(gx * 64).CopyTo(c, 8);
                BitConverter.GetBytes(camera.W).CopyTo(c, 12);   // 0: the rays from their buffer
                BitConverter.GetBytes((float)camera.Q.W).CopyTo(c, 16);
                BitConverter.GetBytes((float)camera.Q.X).CopyTo(c, 20);
                BitConverter.GetBytes((float)camera.Q.Y).CopyTo(c, 24);
                BitConverter.GetBytes((float)camera.Q.Z).CopyTo(c, 28);
                BitConverter.GetBytes(camera.H).CopyTo(c, 32);
                BitConverter.GetBytes((float)camera.F).CopyTo(c, 36);
                BitConverter.GetBytes((float)Math.Min(camera.Max, 3e38)).CopyTo(c, 40);
                BitConverter.GetBytes((float)(returnAngle > 0 ? Math.Cos(returnAngle) : 2)).CopyTo(c, 44);
                BitConverter.GetBytes(returnAngle >= 0 ? 1 : 0).CopyTo(c, 48);
                _device.Dispatch(_cast, gx, gy, 1, c, _shapeBuf, _geomBuf, _nodeBuf, _bodyBuf, _pieceBuf, _rayBuf, _hitBuf);
                _device.Download<HitRec>(_hitBuf, back.AsSpan(0, n));
            }

            int cpu = 0;
            for (int i = 0; i < n; i++) if (back[i].Body == -2) cpu++;
            LastCpuRays = cpu;
            return new SceneRayBatch(scene, bodies, back, filter, ground, returnAngle);
        }

        /// <summary>
        /// [per-gpu] A batch's answers, read ray by ray (from any thread): the body the kernel found, the ground or terrain if
        /// nearer, the CPU's own answer for a ray the kernel could not finish. Dispose it when the rays are read.
        /// </summary>
        public sealed class SceneRayBatch : IDisposable
        {
            private readonly PhysicsScene _scene;
            private readonly List<SceneBody> _bodies;
            private HitRec[]? _hits;
            private readonly Func<SceneBody, bool>? _filter;
            private readonly bool _ground;
            private readonly double _returnAngle;

            internal SceneRayBatch(PhysicsScene scene, List<SceneBody> bodies, HitRec[] hits, Func<SceneBody, bool>? filter, bool ground, double returnAngle)
            {
                _scene = scene;
                _bodies = bodies;
                _hits = hits;
                _filter = filter;
                _ground = ground;
                _returnAngle = returnAngle;
            }

            /// <summary>
            /// An optical batch's ray <paramref name="i"/> (<see cref="CastOptical"/>): the surface the light met and the share of it that got
            /// there, as RaycastOptical gives them (the hit's distance along the whole path, mirrors included).
            /// </summary>
            public bool HitOptical(int i, Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit, out double transmitted)
            {
                hit = default;
                transmitted = 1;
                var d = direction.Normalized();
                if (d.LengthSquared < 0.5) return false;
                var h = _hits![i];
                if (h.Body == -2) return _scene.RaycastOptical(origin, direction, maxDistance, out hit, out transmitted, _filter, false, _returnAngle);
                if (h.Body < 0) return false;
                var b = _bodies[h.Body];
                transmitted = h.Through;
                hit = new SceneRayHit { Distance = h.T, Normal = new Vec3(h.Nx, h.Ny, h.Nz).Normalized(), Body = b, Material = b.Material };
                return true;
            }

            /// <summary>Ray <paramref name="i"/>'s answer, as the scene's raycast from <paramref name="origin"/> along <paramref name="direction"/> gives it.</summary>
            public bool Hit(int i, Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit)
            {
                hit = default;
                var d = direction.Normalized();
                if (d.LengthSquared < 0.5) return false;
                var h = _hits![i];
                if (h.Body == -2) return _scene.Raycast(origin, direction, maxDistance, out hit, _filter, _ground);   // a mesh deeper than the kernel's stack
                bool found = false;
                double best = maxDistance;
                if (h.Body >= 0 && h.T < maxDistance)
                {
                    var b = _bodies[h.Body];
                    best = h.T;
                    found = true;
                    hit = new SceneRayHit { Distance = h.T, Point = origin + d * h.T, Normal = new Vec3(h.Nx, h.Ny, h.Nz).Normalized(), Body = b, Material = b.Material };
                }

                if (_ground && _scene.GroundEnabled)
                {
                    double t = _scene.Terrain != null ? _scene.Terrain.Raycast(origin, d, best) : (d.Z < -1e-12 && origin.Z >= 0 ? -origin.Z / d.Z : origin.Z < 0 ? 0 : -1);
                    if (t >= 0 && t < best)
                    {
                        var p = origin + d * t;
                        found = true;
                        hit = new SceneRayHit { Distance = t, Point = p, Normal = _scene.GroundNormal(p.X, p.Y), Body = null, Material = _scene.GroundMaterialAt(p.X, p.Y) };
                    }
                }

                return found;
            }

            public void Dispose()
            {
                if (_hits != null) System.Buffers.ArrayPool<HitRec>.Shared.Return(_hits);
                _hits = null;
            }
        }

        private void Upload<T>(ref IGpuBuffer buffer, T[] data) where T : unmanaged
        {
            if (data.Length == 0) return;
            if (buffer.Count < data.Length)
            {
                int stride = buffer.Stride;
                buffer.Dispose();
                buffer = _device.CreateBuffer(Math.Max(data.Length, buffer.Count * 2), stride);
            }

            _device.Upload<T>(buffer, data);
        }

        /// <summary>The shape's record, made the first time it is met (its planes, its mesh's nodes and triangles with it).</summary>
        private int ShapeIndex(CollisionShape s)
        {
            if (_shapes.TryGetValue(s, out int index)) return index;
            if (_shapes.Count > 4096)
            {
                // shapes made and dropped as a world changes (the contact points' hulls): start the cache again
                _shapes.Clear();
                _shapeData.Clear();
                _geom.Clear();
                _nodes.Clear();
            }

            var rec = new ShapeRec
            {
                Kind = (int)s.Kind, Radius = (float)s.Radius, HalfHeight = (float)s.HalfHeight,
                PlaneStart = _geom.Count, PlaneCount = s.Planes.Length,
                NodeStart = -1, TriStart = -1,
                Cx = (float)s.LocalCentre.X, Cy = (float)s.LocalCentre.Y, Cz = (float)s.LocalCentre.Z, LocalRadius = (float)s.LocalRadius
            };
            foreach (var p in s.Planes) _geom.Add(new Float4(p.Normal.X, p.Normal.Y, p.Normal.Z, p.Offset));
            if (s.Kind == ShapeKind.Mesh && s.Bvh is { } bvh && bvh.NodeCount > 0)
            {
                var (box, left, right, start, count, nodes, tri) = bvh.Arrays;
                rec.NodeStart = _nodes.Count;
                rec.TriStart = _geom.Count;
                for (int k = 0; k < nodes; k++)
                {
                    // the bounds in single precision, widened a little: a ray the double box lets through is not cut
                    double pad = 1e-6 * (Math.Abs(box[6 * k + 3] - box[6 * k]) + Math.Abs(box[6 * k + 4] - box[6 * k + 1]) + Math.Abs(box[6 * k + 5] - box[6 * k + 2])) + 1e-7;
                    _nodes.Add(new NodeRec
                    {
                        LoX = (float)(box[6 * k] - pad), LoY = (float)(box[6 * k + 1] - pad), LoZ = (float)(box[6 * k + 2] - pad),
                        HiX = (float)(box[6 * k + 3] + pad), HiY = (float)(box[6 * k + 4] + pad), HiZ = (float)(box[6 * k + 5] + pad),
                        Left = left[k], Right = right[k], Start = start[k], Count = count[k], Pad0 = bvh.Depth
                    });
                }

                for (int t = 0; t < tri.Length / 9; t++)
                {
                    _geom.Add(new Float4(tri[9 * t], tri[9 * t + 1], tri[9 * t + 2], 0));
                    _geom.Add(new Float4(tri[9 * t + 3], tri[9 * t + 4], tri[9 * t + 5], 0));
                    _geom.Add(new Float4(tri[9 * t + 6], tri[9 * t + 7], tri[9 * t + 8], 0));
                }

                rec.Pad = bvh.Depth;
            }

            index = _shapeData.Count;
            _shapeData.Add(rec);
            _shapes[s] = index;
            _shapesDirty = true;
            return index;
        }

        public void Dispose()
        {
            foreach (var d in new IDisposable[] { _cast, _shapeBuf, _geomBuf, _nodeBuf, _bodyBuf, _pieceBuf, _rayBuf, _hitBuf }) d.Dispose();
            if (_ownsDevice) _device.Dispose();
        }

        /// <summary>
        /// The convex shapes a ray meets (CollisionShape.RaycastLocal's), for a kernel that has their planes in a buffer named Geom: this one's and the picture's
        /// (Automation/SkyRaysGpu.cs).
        /// </summary>
        internal const string Convex = @"
#define K_POINTS 0
#define K_BOX 1
#define K_SPHERE 2
#define K_CYLINDER 3
#define K_HULL 4
#define K_MESH 5

float3 Rotate(float4 q, float3 v) { float3 u = q.yzw; float3 t = 2.0 * cross(u, v); return v + q.x * t + cross(u, t); }
float3 InverseRotate(float4 q, float3 v) { return Rotate(float4(q.x, -q.yzw), v); }

bool RayPlanes(int planes, int count, float3 o, float3 d, float maxT, out float t, out float3 n)
{
    float tEnter = 0, tExit = maxT;
    n = float3(0, 0, 1);
    t = 0;
    bool entered = false;
    for (int i = 0; i < count; i++)
    {
        float4 pl = Geom[planes + i];
        float denom = dot(pl.xyz, d), dist = dot(pl.xyz, o) - pl.w;
        if (abs(denom) < 1e-14)
        {
            if (dist > 0) return false;
            continue;
        }

        float ti = -dist / denom;
        if (denom < 0)
        {
            if (ti > tEnter) { tEnter = ti; n = pl.xyz; entered = true; }
        }
        else if (ti < tExit) tExit = ti;
        if (tEnter > tExit) return false;
    }

    if (!entered && count > 0) tEnter = 0;
    t = tEnter;
    return t <= maxT;
}

bool RayConvex(int kind, int planes, int count, float radius, float halfHeight, float3 o, float3 d, float maxT, out float t, out float3 n)
{
    t = 0;
    n = float3(0, 0, 1);
    if (kind == K_SPHERE)
    {
        float b = dot(o, d), c = dot(o, o) - radius * radius;
        if (c > 0 && b > 0) return false;
        float3 f = o - d * b;   // b² − c from the ray's closest approach: no difference of two large squares
        float disc = radius * radius - dot(f, f);
        if (disc < 0) return false;
        t = max(0, -b - sqrt(disc));
        if (t > maxT) return false;
        n = normalize(o + d * t);
        return true;
    }

    if (kind == K_CYLINDER)
    {
        float best = 3.4e38;
        float3 bn = float3(0, 0, 1);
        float a = d.x * d.x + d.y * d.y;
        if (a > 1e-14)
        {
            float b = o.x * d.x + o.y * d.y;
            float cr = o.x * d.y - o.y * d.x;   // b² − a·c as a·R² − (o × d)²
            float disc = a * radius * radius - cr * cr;
            if (disc >= 0)
            {
                float ts = (-b - sqrt(disc)) / a;
                if (ts >= 0)
                {
                    float3 p = o + d * ts;
                    if (abs(p.z) <= halfHeight && ts < best) { best = ts; bn = normalize(float3(p.x, p.y, 0)); }
                }
            }
        }

        if (abs(d.z) > 1e-14)
        {
            [unroll] for (int cap = 0; cap < 2; cap++)
            {
                float z = cap == 0 ? halfHeight : -halfHeight;
                float tc = (z - o.z) / d.z;
                if (tc < 0 || tc >= best) continue;
                if ((z > 0 && d.z > 0) || (z < 0 && d.z < 0)) continue;
                float3 p = o + d * tc;
                if (p.x * p.x + p.y * p.y <= radius * radius) { best = tc; bn = float3(0, 0, sign(z)); }
            }
        }

        if (o.x * o.x + o.y * o.y <= radius * radius && abs(o.z) <= halfHeight) best = 0;
        if (best > maxT) return false;
        t = best;
        n = bn;
        return true;
    }

    return count > 0 && RayPlanes(planes, count, o, d, maxT, t, n);
}

";

        private const string Source = @"
cbuffer P : register(b0)
{
    uint Rays; uint Bodies; uint RowThreads; uint CamW;   // CamW 0: the rays from their buffer; else a pinhole camera's
    float4 CamQ;
    uint CamH; float CamF; float CamMax; float CosReturn;   // CosReturn: a clear body or mirror met this square on sends the ray back
    uint Optical; uint OptPad0, OptPad1, OptPad2;           // 1: the rays as light (RaycastOptical), 0: as PhysicsScene.Raycast
};

struct Shape { int Kind; float Radius; float HalfHeight; int PlaneStart; int PlaneCount; int NodeStart; int TriStart; int Depth; float Cx; float Cy; float Cz; float LocalRadius; };
struct Node { float LoX; float LoY; float LoZ; int Left; float HiX; float HiY; float HiZ; int Right; int Start; int Count; int P0; int P1; };
struct Body { float X; float Y; float Z; float BoundingRadius; float Qw; float Qx; float Qy; float Qz; int PieceStart; int PieceCount; float Transmittance; float Reflectance; };
struct Ray { float Ox; float Oy; float Oz; float Max; float Dx; float Dy; float Dz; float Bad; };
struct Hit { float T; float Nx; float Ny; float Nz; int Body; float Through; int P1; int P2; };

RWStructuredBuffer<Shape> Shapes : register(u0);
RWStructuredBuffer<float4> Geom : register(u1);
RWStructuredBuffer<Node> Nodes : register(u2);
RWStructuredBuffer<Body> BodyList : register(u3);
RWStructuredBuffer<int> Pieces : register(u4);
RWStructuredBuffer<Ray> RayList : register(u5);
RWStructuredBuffer<Hit> Hits : register(u6);

" + Convex + @"
bool BoxHit(Node nd, float3 o, float3 inv, float maxT, out float tEnter)
{
    float t1 = (nd.LoX - o.x) * inv.x, t2 = (nd.HiX - o.x) * inv.x;
    float tmin = min(t1, t2), tmax = max(t1, t2);
    t1 = (nd.LoY - o.y) * inv.y; t2 = (nd.HiY - o.y) * inv.y;
    tmin = max(tmin, min(t1, t2)); tmax = min(tmax, max(t1, t2));
    t1 = (nd.LoZ - o.z) * inv.z; t2 = (nd.HiZ - o.z) * inv.z;
    tmin = max(tmin, min(t1, t2)); tmax = min(tmax, max(t1, t2));
    tEnter = tmin;
    // NaN (an origin on a slab with no direction across it): conservative, a hit; no isnan, the compiler drops it
    if (!(tmin <= tmax) && !(tmin > tmax)) return true;
    return tmax >= max(tmin, 0) && tmin <= maxT;
}

// -1 none, else the hit; overflow when the BVH needs more stack than the kernel has
bool RayMesh(Shape s, float3 o, float3 d, float maxT, out float t, out float3 n, inout bool overflow)
{
    t = maxT;
    n = float3(0, 0, 1);
    float3 inv = 1.0 / d;
    float best = maxT;
    int bestTri = -1;
    int stack[48];
    int sp = 0;
    stack[sp++] = 0;
    [loop] while (sp > 0)
    {
        int node = stack[--sp];
        Node nd = Nodes[s.NodeStart + node];
        float te;
        if (!BoxHit(nd, o, inv, best, te)) continue;
        if (nd.Left < 0)
        {
            int end = nd.Start + nd.Count;
            for (int i = nd.Start; i < end; i++)
            {
                float3 a = Geom[s.TriStart + 3 * i].xyz, e1 = Geom[s.TriStart + 3 * i + 1].xyz, e2 = Geom[s.TriStart + 3 * i + 2].xyz;
                float3 p = cross(d, e2);
                float det = dot(e1, p);
                float scale = abs(e1.x) + abs(e1.y) + abs(e1.z) + abs(e2.x) + abs(e2.y) + abs(e2.z);
                if (abs(det) < 1e-14 * scale * scale) continue;
                float invDet = 1 / det;
                float3 sv = o - a;
                float u = dot(sv, p) * invDet;
                if (u < 0 || u > 1) continue;
                float3 qv = cross(sv, e1);
                float v = dot(d, qv) * invDet;
                if (v < 0 || u + v > 1) continue;
                float tt = dot(e2, qv) * invDet;
                if (tt >= 0 && tt < best) { best = tt; bestTri = i; }
            }

            continue;
        }

        Node ln = Nodes[s.NodeStart + nd.Left], rn = Nodes[s.NodeStart + nd.Right];
        float tl, tr;
        bool hl = BoxHit(ln, o, inv, best, tl), hr = BoxHit(rn, o, inv, best, tr);
        // past the stack the ray goes to the CPU (a return out of this loop crashed the compiler)
        if (sp + 2 > 48) { overflow = true; sp = 0; continue; }
        if (hl && hr)
        {
            if (tl <= tr) { stack[sp++] = nd.Right; stack[sp++] = nd.Left; }
            else { stack[sp++] = nd.Left; stack[sp++] = nd.Right; }
        }
        else if (hl) stack[sp++] = nd.Left;
        else if (hr) stack[sp++] = nd.Right;
    }

    if (bestTri < 0) return false;
    float3 f1 = Geom[s.TriStart + 3 * bestTri + 1].xyz, f2 = Geom[s.TriStart + 3 * bestTri + 2].xyz;
    n = normalize(cross(f1, f2));
    if (dot(n, d) > 0) n = -n;
    t = best;
    return true;
}

// CollisionShape.RaycastLocal
bool RayShape(Shape s, float3 o, float3 d, float maxT, out float t, out float3 n, inout bool overflow)
{
    t = 0;
    n = float3(0, 0, 1);
    if (s.Kind == K_HULL || s.Kind == K_POINTS || s.Kind == K_MESH)
    {
        float dd = dot(d, d);
        if (dd > 0)
        {
            float3 c = float3(s.Cx, s.Cy, s.Cz);
            float along = max(0, min(maxT, dot(c - o, d) / dd));
            float3 w = o + d * along - c;
            if (dot(w, w) > s.LocalRadius * s.LocalRadius) return false;
        }
    }

    if (s.Kind == K_MESH) return s.NodeStart >= 0 && RayMesh(s, o, d, maxT, t, n, overflow);
    return RayConvex(s.Kind, s.PlaneStart, s.PlaneCount, s.Radius, s.HalfHeight, o, d, maxT, t, n);
}

// The nearest body the ray from o along d meets before best (PhysicsScene.Raycast's loop: the bodies in order, each culled by
// its bounding sphere, a cracked body by its nearest piece), leaving out the bodies passed and the mirror it comes from;
// −1 none. best becomes its distance, n its world normal.
int Nearest(float3 o, float3 d, inout float best, out float3 n, inout bool overflow, int passed[16], int np, int mirror)
{
    int found = -1;
    n = float3(0, 0, 1);
    [loop] for (uint b = 0; b < Bodies; b++)
    {
        if ((int)b == mirror) continue;
        bool skip = false;
        for (int k0 = 0; k0 < np; k0++) skip = skip || passed[k0] == (int)b;
        if (skip) continue;
        Body body = BodyList[b];
        float3 oc = float3(body.X, body.Y, body.Z) - o;
        float tc = dot(oc, d), rad = body.BoundingRadius;
        if (tc < -rad || tc - rad > best) continue;
        float3 off = oc - d * tc;
        if (dot(off, off) > rad * rad) continue;
        float4 q = float4(body.Qw, body.Qx, body.Qy, body.Qz);
        // the ray taken up to the body's bounding sphere first: in single precision an origin metres off loses the
        // micrometres a grazing ray needs; the sphere holds the whole body, so what the ray meets lies past this
        float t0 = max(0, tc - rad);
        float3 lo = InverseRotate(q, o + d * t0 - float3(body.X, body.Y, body.Z)), ld = InverseRotate(q, d);
        float tb = best - t0;
        float3 nb = float3(0, 0, 1);
        bool any = false;
        [loop] for (int k = 0; k < body.PieceCount; k++)
        {
            float tp;
            float3 npc;
            if (RayShape(Shapes[Pieces[body.PieceStart + k]], lo, ld, tb, tp, npc, overflow) && tp < tb)
            {
                tb = tp;
                nb = npc;
                any = true;
            }
        }

        if (!any || t0 + tb >= best) continue;
        best = t0 + tb;
        n = Rotate(q, nb);
        found = (int)b;
    }

    return found;
}

[numthreads(64, 1, 1)]
void Cast(uint3 id : SV_DispatchThreadID)
{
    uint r = id.y * RowThreads + id.x;
    if (r >= Rays) return;
    Hit h;
    h.T = 0; h.Nx = 0; h.Ny = 0; h.Nz = 1; h.Body = -1; h.Through = 1; h.P1 = 0; h.P2 = 0;
    float3 o, d;
    float maxT;
    if (CamW > 0)
    {
        // the camera's pixel (r mod w, r div w): its pinhole ray, from the eye the bodies are placed about
        uint u = r % CamW, v = r / CamW;
        float nx = (u + 0.5 - CamW / 2.0) / CamF, ny = (v + 0.5 - CamH / 2.0) / CamF;
        o = float3(0, 0, 0);
        d = Rotate(CamQ, normalize(float3(1, -nx, -ny)));
        maxT = CamMax;
    }
    else
    {
        Ray ray = RayList[r];
        if (ray.Bad > 0) { Hits[r] = h; return; }
        o = float3(ray.Ox, ray.Oy, ray.Oz);
        d = float3(ray.Dx, ray.Dy, ray.Dz);
        maxT = ray.Max;
    }

    bool overflow = false;
    int passed[16];
    [unroll] for (int k1 = 0; k1 < 16; k1++) passed[k1] = -1;
    if (Optical == 0)
    {
        float best = maxT;
        float3 n;
        int b = Nearest(o, d, best, n, overflow, passed, 0, -1);
        if (b >= 0) { h.T = best; h.Nx = n.x; h.Ny = n.y; h.Nz = n.z; h.Body = b; }
    }
    else
    {
        // PhysicsScene.RaycastOptical: through clear bodies (each its share of the light), off mirrors as light is turned, to the
        // first opaque surface or a clear one met within the return angle of square on
        float travelled = 0, through = 1;
        int np = 0, mirror = -1;
        bool done = false;
        [loop] for (int pane = 0; pane < 16; pane++)
        {
            if (done) continue;
            float best = maxT - travelled;
            float3 n;
            int b = Nearest(o, d, best, n, overflow, passed, np, mirror);
            if (b < 0) { done = true; continue; }
            Body body = BodyList[b];
            bool square = abs(dot(n, d)) >= CosReturn;
            if (body.Reflectance > 0 && !square)
            {
                through *= body.Reflectance;
                travelled += best;
                o += d * best;
                float3 nn = normalize(n);
                d = normalize(d - nn * (2 * dot(d, nn)));
                np = 0;
                mirror = b;
                continue;
            }

            if (body.Transmittance <= 0 || square)
            {
                h.T = best + travelled; h.Nx = n.x; h.Ny = n.y; h.Nz = n.z; h.Body = b; h.Through = through;
                done = true;
                continue;
            }

            through *= body.Transmittance;
            if (np < 16) passed[np++] = b;
            travelled += best;
            o += d * best;
        }
    }

    if (overflow) h.Body = -2;
    Hits[r] = h;
}
";
    }
}
