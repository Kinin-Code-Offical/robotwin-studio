using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using D3D9 = Vortice.Direct3D9;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [render] RobotWin's own renderer, on the GPU through Direct3D 11 (Vortice is only the binding to Windows' API).
    /// It draws what <see cref="SceneMirror"/> read: first the sun's shadow map, then the opaque meshes with physically
    /// based shading and 4× multisampling, then the transparent ones back to front; the result is resolved into a
    /// texture shared with Direct3D 9, which WPF shows through a D3DImage (so the 2D overlays stay as they are).
    /// </summary>
    internal sealed partial class GpuRenderer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FrameData
        {
            public Matrix4x4 ViewProj, Light0, Light1, Light2;
            public Vector3 CameraPos; public float Exposure;
            public Vector3 SunDir; public float ShadowTexel;
            public Vector3 SunColor; public float ShadowsOn;
            public Vector3 SkyColor; public float AmbientScale;
            public Vector3 GroundColor; public float FillCount;
            public Vector4 FillDir0, FillDir1, FillDir2;
            public Vector4 FillColor0, FillColor1, FillColor2;
            public Vector4 Cascades, CascadeBias, CameraDir;
            public Matrix4x4 InvViewProj;   // [ao] a pixel's depth back to where it is
            public Vector4 Ao;              // [ao] x: on, y: the radius looked around (m), z: the depth has samples, w: strength
            public Vector4 AoSize;          // [ao] the view's size in pixels and its inverse
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ObjectData
        {
            public Matrix4x4 World, NormalMatrix;
            public Vector4 BaseColor;
            public Vector3 Emissive; public float Roughness;
            public float Metallic, HasTexture, Unlit, Mark;   // [golge] Mark: an annotation, the occlusion leaves it alone
            public Vector4 UvTransform;
            public Vector4 Overlay;
            public Vector4 GlowUv;
            public Vector4 GlowTint;   // w: has a glowing picture
            public Vector4 Optics;     // [optics] x: refractive index (0: not bent), y: how far light goes through it (m)
            public Vector4 Relief;     // [pbr] x: has a relief map, y: how strongly it tilts the light, z: roughness follows its height
        }

        private sealed class GpuMesh
        {
            /// <summary>[instancing] Its number, for sorting copies of it side by side.</summary>
            public int Id;

            public ID3D11Buffer? Vertices, Indices;
            public int VertexBytes, IndexBytes;
            public int IndexCount;
            public Vector3 Min, Max;
            public System.Windows.Rect UvBounds;
            public bool Dirty;
            public int LastUsed;
            public EventHandler? OnChanged;

            /// <summary>[gpu-cizgi] Edges, not a surface: how wide (px) and which of them.</summary>
            public LineSet? Lines;

            /// <summary>[lod] Coarser versions of a heavy mesh, finest first (null: none); they share its vertices.</summary>
            public Lod[]? Lods;
        }

        /// <summary>[lod] A coarser version of a mesh: its own triangle list over the mesh's vertices, and its cell (mesh units).</summary>
        private sealed class Lod
        {
            public ID3D11Buffer? Indices;
            public int Bytes, Count;
            public float Cell;
        }

        /// <summary>[lod] A mesh with this many triangles or more gets coarser versions for when it is far.</summary>
        private const int LodMinTriangles = 2000;

        /// <summary>[lod] Triangles drawn in the view (not the shadow) last frame.</summary>
        public int LastTriangles { get; private set; }

        /// <summary>[instancing] Draw calls the view (not the shadow) took last frame.</summary>
        public int LastDrawCalls { get; private set; }

        /// <summary>[instancing] Copies of one mesh go to the GPU as one draw (on; off draws each alone, for the self-test).</summary>
        public static bool InstancingEnabled { get; set; } = true;

        /// <summary>[lod] Coarser versions are drawn when far (on; off draws every mesh whole, for the self-test's comparison).</summary>
        public static bool LodEnabled { get; set; } = true;

        // [quality] the 3D quality profile (Settings → 3D quality, apart from the physics' accuracy): the sun's shadow map
        // size and cascades, the anti-aliasing samples and the texture filtering; low one cascade / none / 2×, medium two /
        // 2× / 4×, high three / 4× / 8× (a 2048 map each: at 1024 one cascade over the whole scene streaked the shadows)
        private int ShadowSize = 2048;
        private int _cascadeLimit = MaxCascades;
        private uint _wantSamples = 4;
        private uint _anisotropy = 8;
        private string _quality = string.Empty;
        private const int MaxLamps = 16;
        private const int VertexStride = 32;

        private readonly ID3D11Device _device;
        private readonly ID3D11DeviceContext _ctx;
        private readonly D3D9.IDirect3D9Ex? _d3d9;
        private readonly D3D9.IDirect3DDevice9Ex? _d9;
        private readonly ID3D11VertexShader _vs, _vsDepth, _vsFull;
        private readonly ID3D11PixelShader _ps, _psAo, _psOit, _psOitComposite;
        private readonly ID3D11BlendState _oitBlend;

        /// <summary>[oit] See-through things blended in any order (on; off: one after another, farthest first, for the self-test).</summary>
        public static bool OitEnabled { get; set; } = true;
        private readonly ID3D11RasterizerState _noCull;
        private ID3D11SamplerState _linearClamp = null!;

        /// <summary>[ao] Ambient occlusion drawn (on; off for the self-test's comparison).</summary>
        public static bool AoEnabled { get; set; } = true;

        /// <summary>[ao] Ambient occlusion on (the medium and high 3D quality; low leaves it out).</summary>
        private bool _aoOn = true;

        /// <summary>[ao] How far ahead what the view looks at stood last frame (m): the occlusion's radius follows it.</summary>
        private float _focus = 1;
        private readonly ID3D11InputLayout _layout;
        private readonly ID3D11Buffer _frameCb, _lampCb;
        private readonly string _shaderModel;
        private ID3D11Buffer? _objects, _instanceIds;

        // [instancing] The frame's draw order, one buffer for every pass (each object's number, read per instance): the
        // opaque things, then each shadow cascade's, sorted so copies of a mesh lie side by side and go as one draw; then
        // the transparent things, farthest first, and the glows, one draw each.
        private uint[] _order = Array.Empty<uint>();
        private long[] _orderKey = Array.Empty<long>();
        private (int Start, int Length) _opaqueSeg, _transparentSeg, _glowSeg;
        private (int Start, int Length) _solidSeg;   // [golge] the opaque things less the annotations: what the occlusion is found from
        private readonly (int Start, int Length)[] _cascadeSeg = new (int Start, int Length)[MaxCascades];
        private ID3D11ShaderResourceView?[] _drawAlbedo = Array.Empty<ID3D11ShaderResourceView?>(), _drawGlow = Array.Empty<ID3D11ShaderResourceView?>(), _drawRelief = Array.Empty<ID3D11ShaderResourceView?>();
        private readonly Dictionary<(ID3D11ShaderResourceView?, ID3D11ShaderResourceView?, ID3D11ShaderResourceView?, bool, bool), int> _looks = new Dictionary<(ID3D11ShaderResourceView?, ID3D11ShaderResourceView?, ID3D11ShaderResourceView?, bool, bool), int>();
        private int _nextMeshId;
        private ID3D11ShaderResourceView? _objectsView;
        private int _objectCapacity;
        private ObjectData[] _objectData = Array.Empty<ObjectData>();
        private GpuMesh?[] _drawMesh = Array.Empty<GpuMesh?>();
        private Pass[] _drawPass = Array.Empty<Pass>();
        private float[] _drawDepth = Array.Empty<float>();
        private Vector4[] _drawSphere = Array.Empty<Vector4>();
        private bool[] _drawSeen = Array.Empty<bool>();   // [perf] in the view this frame (see Cull)
        private int[] _drawLod = Array.Empty<int>();   // [lod] 0 = the mesh itself, k = its k-th coarser version
        private float[] _drawScale = Array.Empty<float>();   // [lod] the item's largest scale (mesh units to world)
        private readonly List<int> _transparentOrder = new List<int>();

        /// <summary>Which pass draws a thing.</summary>
        private enum Pass : byte { None, Opaque, Transparent, Glow }

        private const int ObjectStride = 272;
        private readonly Vector4[] _lampData = new Vector4[1 + 4 * MaxLamps];
        private readonly ID3D11RasterizerState _cullBack, _cullFront, _shadowRaster;
        private readonly ID3D11BlendState _opaque, _alpha, _additive;
        private readonly ID3D11DepthStencilState _depthWrite, _sceneWrite, _sceneRead;
        private ID3D11SamplerState _wrap = null!, _clamp = null!, _shadowCmp;
        private readonly ID3D11ShaderResourceView _white;
        private ID3D11Texture2D _shadowTex = null!;
        private readonly ID3D11DepthStencilView[] _shadowDsv = new ID3D11DepthStencilView[MaxCascades];
        private ID3D11ShaderResourceView _shadowSrv = null!;
        private readonly ID3D11Buffer _cascadeCb;
        private readonly uint[] _cascadeIndex = new uint[4];
        private readonly Matrix4x4[] _cascadeLight = new Matrix4x4[MaxCascades];
        private readonly float[] _cascadeRadius = new float[MaxCascades];
        private const int MaxCascades = 3;
        private readonly ID3D11Query _done;

        // [perf] The GPU's own time per frame: timestamps around the frame, read a few frames later without waiting (the
        // interface no longer waits for the GPU, so the time it spends there says nothing of the GPU's load).
        private const int TimerSlots = 4;
        private readonly ID3D11Query[] _timerDisjoint = new ID3D11Query[TimerSlots], _timerStart = new ID3D11Query[TimerSlots], _timerEnd = new ID3D11Query[TimerSlots];
        private readonly bool[] _timerUsed = new bool[TimerSlots];
        private int _timerNext, _timerOldest;
        private readonly IntPtr _timerData = Marshal.AllocHGlobal(16);

        /// <summary>[perf] The on-screen renderer reports its GPU time to the performance figures ("GPU süresi").</summary>
        private bool _reportsTime;

        /// <summary>[perf] The GPU's time for the last frame it finished timing (ms), or 0.</summary>
        public double LastGpuMs { get; private set; }
        private uint _samples;

        private sealed class GpuTexture
        {
            public ID3D11Texture2D Texture = null!;
            public ID3D11ShaderResourceView View = null!;
            public int Width, Height;

            /// <summary>Some of it is see-through (alpha below 250 of 255): drawn over what is behind.</summary>
            public bool Clear;

            public bool Dirty;
            public int LastUsed;
            public EventHandler? OnChanged;
        }

        /// <summary>
        /// Where one view draws: its multisampled colour and depth, and the resolved picture shared with Direct3D 9 (the
        /// surface its D3DImage shows). Each view has its own; the device, shaders and caches are the renderer's.
        /// </summary>
        public sealed class Target : IDisposable
        {
            private readonly GpuRenderer _r;
            internal int Width, Height;
            internal ID3D11Texture2D? Shared, Msaa, Depth;
            internal ID3D11RenderTargetView? Rtv;
            internal ID3D11DepthStencilView? Dsv;

            /// <summary>[ao] The depth as the shaders read it, and how open each pixel is to the sky (1: wholly).</summary>
            internal ID3D11ShaderResourceView? DepthView, AoView;
            internal ID3D11Texture2D? AoTex;
            internal ID3D11RenderTargetView? AoRtv;

            /// <summary>[oit] The see-through layers' weighted sum and how much of what is behind them still shows.</summary>
            internal ID3D11Texture2D? OitAccum, OitReveal;
            internal ID3D11RenderTargetView? OitAccumRtv, OitRevealRtv;
            internal ID3D11ShaderResourceView? OitAccumView, OitRevealView;

            /// <summary>[optics] The scene behind the see-through things, copied before a refracting one is drawn.</summary>
            internal ID3D11Texture2D? Behind;
            internal ID3D11ShaderResourceView? BehindView;
            private D3D9.IDirect3DTexture9? _d9Texture;
            private D3D9.IDirect3DSurface9? _surface;

            private uint _samples;   // the anti-aliasing samples it was made with

            /// <summary>The anti-aliasing samples its colour has (1: none, copied rather than resolved).</summary>
            internal uint Samples => _samples;

            internal Target(GpuRenderer r) => _r = r;

            /// <summary>Drawn for reading back only (tests): no surface shared with WPF.</summary>
            private bool Offscreen => _r._d9 == null;

            /// <summary>The Direct3D 9 surface WPF shows (D3DImage.SetBackBuffer), or zero before the first size.</summary>
            public IntPtr Surface => _surface?.NativePointer ?? IntPtr.Zero;

            /// <summary>Makes the target <paramref name="width"/> × <paramref name="height"/> pixels; true when the surface changed.</summary>
            public bool Resize(int width, int height)
            {
                width = Math.Clamp(width, 1, 16384);
                height = Math.Clamp(height, 1, 16384);
                if (width == Width && height == Height && Shared != null && _samples == _r._samples) return false;   // [quality] new samples: made again
                Release();
                _samples = _r._samples;
                Width = width;
                Height = height;
                var d = _r._device;
                Shared = d.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, Offscreen ? ResourceOptionFlags.None : ResourceOptionFlags.Shared));
                Msaa = d.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, _r._samples, 0, ResourceOptionFlags.None));
                Rtv = d.CreateRenderTargetView(Msaa);
                // [ao] typeless, so the occlusion pass reads the depth the scene was drawn with
                Depth = d.CreateTexture2D(new Texture2DDescription(Format.R32_Typeless, (uint)width, (uint)height, 1, 1, BindFlags.DepthStencil | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, _r._samples, 0, ResourceOptionFlags.None));
                bool ms = _r._samples > 1;
                Dsv = d.CreateDepthStencilView(Depth, new DepthStencilViewDescription(ms ? DepthStencilViewDimension.Texture2DMultisampled : DepthStencilViewDimension.Texture2D, Format.D32_Float));
                DepthView = d.CreateShaderResourceView(Depth, new ShaderResourceViewDescription
                {
                    Format = Format.R32_Float,
                    ViewDimension = ms ? ShaderResourceViewDimension.Texture2DMultisampled : ShaderResourceViewDimension.Texture2D,
                    Texture2D = new Texture2DShaderResourceView { MipLevels = 1 },
                });
                var sampled = ms ? ShaderResourceViewDimension.Texture2DMultisampled : ShaderResourceViewDimension.Texture2D;
                OitAccum = d.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, _r._samples, 0, ResourceOptionFlags.None));
                OitReveal = d.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, _r._samples, 0, ResourceOptionFlags.None));
                OitAccumRtv = d.CreateRenderTargetView(OitAccum);
                OitRevealRtv = d.CreateRenderTargetView(OitReveal);
                OitAccumView = d.CreateShaderResourceView(OitAccum, new ShaderResourceViewDescription { Format = Format.R16G16B16A16_Float, ViewDimension = sampled, Texture2D = new Texture2DShaderResourceView { MipLevels = 1 } });
                OitRevealView = d.CreateShaderResourceView(OitReveal, new ShaderResourceViewDescription { Format = Format.R8_UNorm, ViewDimension = sampled, Texture2D = new Texture2DShaderResourceView { MipLevels = 1 } });
                AoTex = d.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None));
                AoRtv = d.CreateRenderTargetView(AoTex);
                AoView = d.CreateShaderResourceView(AoTex);
                Behind = d.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None));
                BehindView = d.CreateShaderResourceView(Behind);
                if (Offscreen) return true;
                using var resource = Shared.QueryInterface<IDXGIResource>();
                IntPtr handle = resource.SharedHandle;
                _d9Texture = _r._d9!.CreateTexture((uint)width, (uint)height, 1, D3D9.Usage.RenderTarget, D3D9.Format.A8R8G8B8, D3D9.Pool.Default, ref handle);
                _surface = _d9Texture.GetSurfaceLevel(0);
                return true;
            }

            private void Release()
            {
                _surface?.Dispose();
                _d9Texture?.Dispose();
                BehindView?.Dispose();
                Behind?.Dispose();
                OitAccumView?.Dispose();
                OitRevealView?.Dispose();
                OitAccumRtv?.Dispose();
                OitRevealRtv?.Dispose();
                OitAccum?.Dispose();
                OitReveal?.Dispose();
                OitAccumView = OitRevealView = null;
                OitAccumRtv = OitRevealRtv = null;
                OitAccum = OitReveal = null;
                AoView?.Dispose();
                AoRtv?.Dispose();
                AoTex?.Dispose();
                DepthView?.Dispose();
                AoView = null;
                AoRtv = null;
                AoTex = null;
                DepthView = null;
                BehindView = null;
                Behind = null;
                Dsv?.Dispose();
                Depth?.Dispose();
                Rtv?.Dispose();
                Msaa?.Dispose();
                Shared?.Dispose();
                _surface = null;
                _d9Texture = null;
                Dsv = null;
                Depth = null;
                Rtv = null;
                Msaa = null;
                Shared = null;
                Width = Height = 0;
            }

            public void Dispose()
            {
                Release();
                _r._targets.Remove(this);
            }
        }

        private readonly HashSet<Target> _targets = new HashSet<Target>();   // the UI thread's

        /// <summary>A new place for a view to draw into.</summary>
        public Target CreateTarget()
        {
            var target = new Target(this);
            _targets.Add(target);
            return target;
        }

        // ================================================================ [cikis-karti] the end

        private static readonly List<GpuRenderer> Living = new List<GpuRenderer>();   // the UI thread's
        private bool _disposed;

        /// <summary>[cikis-karti] What still held the last renderer's Direct3D 11 device when it was let go (0: nothing).</summary>
        internal static int LeftOnDevice { get; private set; }

        /// <summary>
        /// [cikis-karti] Lets every renderer's device go, as the program ends. A graphics card's driver kept a process that ended with
        /// its device open for 15 to 20 s: out of sight, but its files in use for all that time.
        /// </summary>
        public static void ReleaseAll()
        {
            _shared1 = null;
            foreach (var r in Living.ToArray())
            {
                try
                {
                    r.Dispose();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // a device already lost: the process ends without it
                }
            }
        }

        // ================================================================ [per-render] the render thread

        /// <summary>
        /// [per-render] A frame handed to the render thread: the view's target, what it shows and how it is seen. Done once
        /// the GPU has finished it (its picture may go on screen); an error ends it too.
        /// </summary>
        internal sealed class FrameJob
        {
            internal Target Target = null!;
            internal SceneMirror Scene = null!;
            internal Camera Camera;
            internal System.Windows.Media.Color Background;

            /// <summary>Which of the view's two surfaces it was drawn into.</summary>
            internal int Slot;

            internal volatile bool Done;
            internal Exception? Error;

            /// <summary>The render thread's time on it (ms): the commands and the wait for the GPU.</summary>
            internal double ThreadMs;
        }

        /// <summary>
        /// [per-render] Kept by whichever thread uses the device's context (Direct3D 11's immediate context is one thread's
        /// at a time), the caches of meshes and pictures, the shadow map and the samplers: the render thread while it records
        /// a frame, the UI thread while it reads the scene's meshes and pictures into the caches (<see cref="Queue"/>), sweeps
        /// them (<see cref="Finish"/>) or takes a new quality profile.
        /// </summary>
        private readonly object _gate = new object();

        private System.Threading.Thread? _thread;
        private readonly Queue<FrameJob> _jobs = new Queue<FrameJob>();
        private readonly System.Threading.AutoResetEvent _wake = new System.Threading.AutoResetEvent(false);
        private volatile bool _stop;

        /// <summary>[per-render] Recording a frame on the render thread: meshes and pictures come from the caches only (no WPF).</summary>
        private bool _cacheOnly;

        /// <summary>[per-render] The GPU time the render thread read, reported on the UI thread (the figures are the UI's); negative: none.</summary>
        private double _gpuMsUnreported = -1;

        /// <summary>[per-render] On the render thread (it reports nothing to the UI's figures itself).</summary>
        [ThreadStatic] private static bool _onRenderThread;

        /// <summary>
        /// [per-render] ROBOTWIN_RENDER_THREAD=1: frames recorded on a render thread. Off by default: its picture came a frame
        /// after the WPF overlays drawn over it, so a selected plane's outline slid off the plane while it flew or the view
        /// was panned, and it gained ~5 % only while panning (122 against 116 FPS, mini-drone; none while running).
        /// </summary>
        internal static bool RenderThreadAllowed { get; set; } = Environment.GetEnvironmentVariable("ROBOTWIN_RENDER_THREAD") == "1";

        /// <summary>[per-render] Views of this renderer draw on its render thread (the window's renderer; an offscreen one draws inline).</summary>
        internal bool Threaded => _d9 != null && RenderThreadAllowed;

        /// <summary>
        /// [per-render] The UI thread's part of a frame: the meshes and pictures the scene shows, read from WPF (whose objects
        /// only it may read) and uploaded where new or changed; then the frame goes to the render thread, which records it
        /// and waits for the GPU. The view keeps <paramref name="scene"/> as it is until the job is done.
        /// </summary>
        internal FrameJob Queue(Target target, SceneMirror scene, Camera camera, System.Windows.Media.Color background, int slot)
        {
            lock (_gate)
            {
                foreach (var it in scene.Items)
                {
                    Mesh(it.Mesh);
                    if (it.Material.Albedo is { } a) Texture(a.Image);
                    if (it.Material.Glow is { } g) Texture(g.Image);
                    if (it.Material.Relief is { } r) Texture(r.Image);
                }

                if (scene.Ground?.Picture is { } floor) Texture(floor);
            }

            var job = new FrameJob { Target = target, Scene = scene, Camera = camera, Background = background, Slot = slot };
            if (_thread == null)
            {
                _thread = new System.Threading.Thread(Loop) { IsBackground = true, Name = "RobotWin render", Priority = System.Threading.ThreadPriority.AboveNormal };
                _thread.Start();
            }

            lock (_jobs) _jobs.Enqueue(job);
            _wake.Set();
            return job;
        }

        /// <summary>[per-render] The UI thread's end of a done frame: meshes and pictures no longer drawn go, the timings are reported.</summary>
        internal void Finish(FrameJob job)
        {
            lock (_gate) Sweep();
            if (!_reportsTime) return;
            if (_gpuMsUnreported >= 0)
            {
                Shell.Perf.Add("GPU süresi", _gpuMsUnreported);
                _gpuMsUnreported = -1;
            }

            Shell.Perf.Add("çizim iş parçacığı", job.ThreadMs);
        }

        private void Loop()
        {
            _onRenderThread = true;
            while (!_stop)
            {
                _wake.WaitOne();
                while (!_stop)
                {
                    FrameJob? job;
                    lock (_jobs) job = _jobs.Count > 0 ? _jobs.Dequeue() : null;
                    if (job == null) break;
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    try
                    {
                        lock (_gate)
                        {
                            _cacheOnly = true;
                            try
                            {
                                Render(job.Target, job.Scene, job.Camera, job.Background, false);
                            }
                            finally
                            {
                                _cacheOnly = false;
                            }
                        }

                        // the GPU's end of the frame, waited for here rather than on the UI thread; the gate is let go
                        // between looks, so the UI can read the next frame's meshes meanwhile
                        var spin = new System.Threading.SpinWait();
                        while (true)
                        {
                            lock (_gate)
                            {
                                if (!_pending || _ctx.IsDataAvailable(_done))
                                {
                                    _pending = false;
                                    break;
                                }
                            }

                            spin.SpinOnce(20);
                        }
                    }
                    catch (Exception ex)
                    {
                        job.Error = ex;
                    }

                    job.ThreadMs = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    job.Done = true;
                }
            }
        }

        /// <summary>Why the GPU renderer could not start, or null when it runs.</summary>
        public static string? Failure { get; private set; }

        /// <param name="window">A window for the Direct3D 9 device WPF shares the picture with; zero draws offscreen only.</param>
        /// <param name="driver">The GPU, or (tests on a machine without one) Windows' software rasterizer, WARP.</param>
        /// <param name="adapter">[d15-1] The graphics card to draw on (the compatibility run tries each), or null for Windows' choice.</param>
        /// <param name="levels">[d15-1] The Direct3D feature levels to accept, highest first.</param>
        private GpuRenderer(IntPtr window, DriverType driver = DriverType.Hardware, IDXGIAdapter? adapter = null, FeatureLevel[]? levels = null)
        {
            if (window != IntPtr.Zero) (_d3d9, _d9) = CreateD3D9(window);
            // [d15-1] Shown through WPF, the picture must be drawn on the card WPF's Direct3D 9 device is on: on a computer
            // with two (an integrated and a separate one), Windows may give Direct3D 11 the other, and a picture drawn there
            // cannot be shared (the renderer fell back to WPF's own drawing). Measured: --render-compat.
            var same = adapter == null && _d3d9 != null && driver == DriverType.Hardware ? SameCardAs(_d3d9) : null;
            try
            {
                var on = adapter ?? same;
                D3D11.D3D11CreateDevice(on?.NativePointer ?? IntPtr.Zero, on != null ? DriverType.Unknown : driver, DeviceCreationFlags.BgraSupport,
                    levels ?? new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 }, out var device, out var ctx).CheckError();
                _device = device!;
                _ctx = ctx!;
            }
            catch
            {
                _d9?.Dispose();
                _d3d9?.Dispose();
                throw;
            }
            finally
            {
                same?.Dispose();
            }

            using (var dxgi = _device.QueryInterface<IDXGIDevice>())
            using (var card = dxgi.GetAdapter())
                CardName = card.Description.Description.Trim();
            // [d15-1] Shader model 5 needs feature level 11; a 10.1 card (and 10.0) takes the same shaders compiled for its model.
            string sm = _shaderModel = _device.FeatureLevel >= FeatureLevel.Level_11_0 ? "5_0" : _device.FeatureLevel >= FeatureLevel.Level_10_1 ? "4_1" : "4_0";
            string vs = "vs_" + sm, ps = "ps_" + sm;
            // all of them at once: compiled one after the other they were most of the renderer's start
            System.Threading.Tasks.Parallel.ForEach(new[] { ("PSOit", ps), ("PS", ps), ("GroundPS", ps), ("AoPS", ps), ("OitCompositePS", ps), ("VS", vs), ("VSDepth", vs), ("FullscreenVS", vs), ("GroundVS", vs) },
                new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 9 }, s => Code(s.Item1, s.Item2));
            var vsCode = Code("VS", vs);
            _vs = _device.CreateVertexShader(vsCode);
            _vsDepth = _device.CreateVertexShader(Code("VSDepth", vs));
            _ps = _device.CreatePixelShader(Code("PS", ps));
            _vsFull = _device.CreateVertexShader(Code("FullscreenVS", vs));
            _psAo = _device.CreatePixelShader(Code("AoPS", ps));
            _psOit = _device.CreatePixelShader(Code("PSOit", ps));
            _psOitComposite = _device.CreatePixelShader(Code("OitCompositePS", ps));
            _layout = _device.CreateInputLayout(new[]
            {
                new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
                new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
                new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0),
                // The object's number, from a buffer of 0, 1, 2 … read at the draw's first instance.
                new InputElementDescription("OBJECT", 0, Format.R32_UInt, 0, 1, InputClassification.PerInstanceData, 1),
            }, vsCode);
            if (Marshal.SizeOf<ObjectData>() != ObjectStride) throw new InvalidOperationException("ObjectData");

            _frameCb = _device.CreateBuffer((uint)Marshal.SizeOf<FrameData>(), BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
            _lampCb = _device.CreateBuffer((uint)(16 * _lampData.Length), BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0);

            // WPF's front faces wind counter-clockwise.
            _cullBack = _device.CreateRasterizerState(new RasterizerDescription(CullMode.Back, FillMode.Solid) { FrontCounterClockwise = true, DepthClipEnable = true, MultisampleEnable = true, AntialiasedLineEnable = false });
            _cullFront = _device.CreateRasterizerState(new RasterizerDescription(CullMode.Front, FillMode.Solid) { FrontCounterClockwise = true, DepthClipEnable = true, MultisampleEnable = true });
            _noCull = _device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { DepthClipEnable = true });
            _shadowRaster = _device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { DepthBias = 600, SlopeScaledDepthBias = 2.0f, DepthBiasClamp = 0.01f, DepthClipEnable = true });
            _opaque = _device.CreateBlendState(new BlendDescription(Blend.One, Blend.Zero));
            _alpha = _device.CreateBlendState(new BlendDescription(Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.One, Blend.InverseSourceAlpha));
            _additive = _device.CreateBlendState(new BlendDescription(Blend.One, Blend.One, Blend.Zero, Blend.One));
            // [oit] the weighted sum of the see-through layers adds up; how much of what is behind still shows multiplies down
            var oit = new BlendDescription { IndependentBlendEnable = true };
            oit.RenderTarget[0] = new RenderTargetBlendDescription
            {
                BlendEnable = true, SourceBlend = Blend.One, DestinationBlend = Blend.One, BlendOperation = BlendOperation.Add,
                SourceBlendAlpha = Blend.One, DestinationBlendAlpha = Blend.One, BlendOperationAlpha = BlendOperation.Add, RenderTargetWriteMask = ColorWriteEnable.All,
            };
            oit.RenderTarget[1] = new RenderTargetBlendDescription
            {
                BlendEnable = true, SourceBlend = Blend.Zero, DestinationBlend = Blend.InverseSourceColor, BlendOperation = BlendOperation.Add,
                SourceBlendAlpha = Blend.Zero, DestinationBlendAlpha = Blend.InverseSourceAlpha, BlendOperationAlpha = BlendOperation.Add, RenderTargetWriteMask = ColorWriteEnable.All,
            };
            _oitBlend = _device.CreateBlendState(oit);
            _depthWrite = _device.CreateDepthStencilState(new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.LessEqual));
            _sceneWrite = _device.CreateDepthStencilState(new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.GreaterEqual));
            _sceneRead = _device.CreateDepthStencilState(new DepthStencilDescription(true, DepthWriteMask.Zero, ComparisonFunction.GreaterEqual));
            ReadQuality(Shell.AppSettings.Current.Quality3D);
            CreateSamplers();
            _shadowCmp = _device.CreateSamplerState(new SamplerDescription(Filter.ComparisonMinMagLinearMipPoint, TextureAddressMode.Border, TextureAddressMode.Border, TextureAddressMode.Border, 0, 1, ComparisonFunction.LessEqual, new Color4(1, 1, 1, 1), 0, 0));

            var white = _device.CreateTexture2D(new uint[] { 0xFFFFFFFF }, Format.B8G8R8A8_UNorm, 1, 1, 1, 1, BindFlags.ShaderResource, ResourceOptionFlags.None, ResourceUsage.Immutable, CpuAccessFlags.None);
            _white = _device.CreateShaderResourceView(white);
            white.Dispose();

            CreateShadowMap();
            _cascadeCb = _device.CreateBuffer(16, BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
            _done = _device.CreateQuery(QueryType.Event, QueryFlags.None);
            for (int i = 0; i < TimerSlots; i++)
            {
                _timerDisjoint[i] = _device.CreateQuery(QueryType.TimestampDisjoint, QueryFlags.None);
                _timerStart[i] = _device.CreateQuery(QueryType.Timestamp, QueryFlags.None);
                _timerEnd[i] = _device.CreateQuery(QueryType.Timestamp, QueryFlags.None);
            }

            _samples = SupportedSamples(_wantSamples);
            Living.Add(this);
        }

        /// <summary>[quality] The profile's numbers ("low", "medium", "high"; anything else is high).</summary>
        private void ReadQuality(string quality)
        {
            _quality = quality;
            _aoOn = quality != "low";
            (ShadowSize, _cascadeLimit, _wantSamples, _anisotropy) = quality switch
            {
                "low" => (2048, 1, 1u, 2u),
                "medium" => (2048, 2, 2u, 4u),
                _ => (2048, MaxCascades, 4u, 8u),
            };
        }

        /// <summary>The most anti-aliasing samples up to <paramref name="want"/> the device does.</summary>
        private uint SupportedSamples(uint want)
        {
            uint n = Math.Max(1, want);
            while (n > 1 && _device.CheckMultisampleQualityLevels(Format.B8G8R8A8_UNorm, n) == 0) n /= 2;
            return n;
        }

        private void CreateSamplers()
        {
            _wrap = _device.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Wrap, 0, _anisotropy, ComparisonFunction.Never, 0, float.MaxValue));
            _clamp = _device.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Clamp, 0, _anisotropy, ComparisonFunction.Never, 0, float.MaxValue));
            _linearClamp ??= _device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, 0, 1, ComparisonFunction.Never, 0, float.MaxValue));
        }

        private void CreateShadowMap()
        {
            _shadowTex = _device.CreateTexture2D(new Texture2DDescription(Format.R32_Typeless, (uint)ShadowSize, (uint)ShadowSize, MaxCascades, 1, BindFlags.DepthStencil | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None));
            for (int k = 0; k < MaxCascades; k++)
                _shadowDsv[k] = _device.CreateDepthStencilView(_shadowTex, new DepthStencilViewDescription(DepthStencilViewDimension.Texture2DArray, Format.D32_Float, 0, (uint)k, 1, DepthStencilViewFlags.None));
            _shadowSrv = _device.CreateShaderResourceView(_shadowTex, new ShaderResourceViewDescription
            {
                Format = Format.R32_Float,
                ViewDimension = ShaderResourceViewDimension.Texture2DArray,
                Texture2DArray = new Texture2DArrayShaderResourceView { MipLevels = 1, FirstArraySlice = 0, ArraySize = MaxCascades },
            });
        }

        /// <summary>
        /// [quality] Takes the 3D quality profile now: the shadow map and the samplers are made again, and each view's
        /// target at its next frame (its anti-aliasing samples changed). Nothing to do when it is the profile in use.
        /// </summary>
        public void ApplyQuality(string quality)
        {
            lock (_gate) ApplyQualityNow(quality);   // [per-render] not while the render thread draws with the old shadow map
        }

        private void ApplyQualityNow(string quality)
        {
            if (quality == _quality) return;
            int oldShadow = ShadowSize;
            uint oldAniso = _anisotropy;
            ReadQuality(quality);
            _samples = SupportedSamples(_wantSamples);
            if (ShadowSize != oldShadow)
            {
                for (int k = 0; k < MaxCascades; k++) _shadowDsv[k]?.Dispose();
                _shadowSrv?.Dispose();
                _shadowTex?.Dispose();
                CreateShadowMap();
            }

            if (_anisotropy != oldAniso)
            {
                _wrap?.Dispose();
                _clamp?.Dispose();
                CreateSamplers();
            }
        }

        /// <summary>[quality] The profile changed in the settings: the shared renderer takes it at once.</summary>
        public static void QualityChanged()
        {
            QualityVersion++;
            if (_shared1 != null) _shared1.ApplyQuality(Shell.AppSettings.Current.Quality3D);
        }

        /// <summary>[perf] Times the quality profile changed (a frame drawn before looks different now).</summary>
        public static int QualityVersion { get; private set; }

        /// <summary>
        /// [perf] Times a mesh or a picture this renderer drew changed since (WPF's Changed: a cable moved, a display drawn
        /// anew): a view whose items, camera and lights are as they were draws again only when this moved.
        /// </summary>
        public long Changes => _changes + (_mediumMade is { IsCompleted: true } ? 1 : 0);   // [buhar-hacim] its steam can be drawn now

        private long _changes;

        private static (D3D9.IDirect3D9Ex, D3D9.IDirect3DDevice9Ex) CreateD3D9(IntPtr window)
        {
            var d3d9 = D3D9.D3D9.Direct3DCreate9Ex();
            var pp = new D3D9.PresentParameters
            {
                Windowed = true,
                SwapEffect = D3D9.SwapEffect.Discard,
                DeviceWindowHandle = window,
                PresentationInterval = D3D9.PresentInterval.Default,
                BackBufferFormat = D3D9.Format.Unknown,
                BackBufferWidth = 1,
                BackBufferHeight = 1,
            };
            var d9 = d3d9.CreateDeviceEx(0, D3D9.DeviceType.Hardware, window,
                D3D9.CreateFlags.HardwareVertexProcessing | D3D9.CreateFlags.Multithreaded | D3D9.CreateFlags.FpuPreserve, pp);
            return (d3d9, d9);
        }

        /// <summary>[d15-1] The feature level the device runs at.</summary>
        internal FeatureLevel Level => _device.FeatureLevel;

        /// <summary>[d15-1] The graphics card the device draws on.</summary>
        internal string CardName { get; } = string.Empty;

        /// <summary>[d15-1] The DXGI card Direct3D 9's first card is (the one WPF shows pictures on), or null.</summary>
        private static IDXGIAdapter1? SameCardAs(D3D9.IDirect3D9Ex d3d9)
        {
            try
            {
                var luid = d3d9.GetAdapterLuid(0);
                using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
                for (uint i = 0; factory.EnumAdapters1(i, out var a).Success; i++)
                {
                    var l = a.Description1.Luid;
                    if (l.LowPart == luid.LowPart && l.HighPart == luid.HighPart) return a;
                    a.Dispose();
                }
            }
            catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException || ex is COMException)
            {
            }

            return null;
        }

        /// <summary>
        /// [d15-1] A renderer on one graphics card at the given feature levels (the compatibility run): offscreen, or sharing
        /// its pictures with a Direct3D 9 device as the app's views do when <paramref name="window"/> is given. Throws when
        /// the card refuses.
        /// </summary>
        internal static GpuRenderer CreateOn(IDXGIAdapter? adapter, DriverType driver, FeatureLevel[] levels, IntPtr window = default) =>
            new GpuRenderer(window, driver, adapter, levels);

        /// <summary>
        /// A renderer that draws offscreen only, for the render self-test: on the GPU, or with WARP where there is none
        /// (a build machine). Null when neither works.
        /// </summary>
        internal static GpuRenderer? CreateOffscreen(out string driver)
        {
            // RW_RENDER_WARP=1: WARP only (to check the software path on a machine that has a GPU).
            var kinds = Environment.GetEnvironmentVariable("RW_RENDER_WARP") == "1" ? new[] { DriverType.Warp } : new[] { DriverType.Hardware, DriverType.Warp };
            foreach (var kind in kinds)
            {
                try
                {
                    driver = kind.ToString();
                    return new GpuRenderer(IntPtr.Zero, kind);
                }
                catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException || ex is COMException || ex is DllNotFoundException)
                {
                }
            }

            driver = "none";
            return null;
        }

        /// <summary>The target's last picture as BGRA bytes, rows top to bottom (tests, and pictures of a view).</summary>
        internal byte[] ReadPixels(Target target)
        {
            lock (_gate) return ReadPixelsNow(target);   // [per-render] not while the render thread uses the context
        }

        private byte[] ReadPixelsNow(Target target)
        {
            int w = target.Width, h = target.Height;
            var data = new byte[w * h * 4];
            if (target.Shared == null) return data;
            using var staging = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read, 1, 0, ResourceOptionFlags.None));
            _ctx.CopyResource(staging, target.Shared);
            var map = _ctx.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(map.DataPointer + y * (int)map.RowPitch, data, y * w * 4, w * 4);
            }
            finally
            {
                _ctx.Unmap(staging, 0);
            }

            return data;
        }

        private static GpuRenderer? _shared1;
        private static bool _tried;

        /// <summary>The process's renderer (one device for every view), or null when the GPU cannot be used.</summary>
        public static GpuRenderer? Get(IntPtr window)
        {
            if (_tried) return _shared1;
            _tried = true;
            try
            {
                _shared1 = new GpuRenderer(window) { _reportsTime = true };
            }
            catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException || ex is COMException || ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is InvalidOperationException)
            {
                Failure = Shell.Lang.Of(ex);
                _shared1 = null;
            }

            return _shared1;
        }

        /// <summary>A camera as the renderer needs it: a perspective one (WPF's field of view is horizontal) or an orthographic one.</summary>
        public readonly struct Camera
        {
            public Camera(Point3D position, Vector3D look, Vector3D up, double horizontalFov, double near, double far)
                : this(position, look, up, near, far, false, horizontalFov * Math.PI / 180, 0)
            {
            }

            private Camera(Point3D position, Vector3D look, Vector3D up, double near, double far, bool orthographic, double fov, double width)
            {
                Position = new Vector3((float)position.X, (float)position.Y, (float)position.Z);
                Look = new Vector3((float)look.X, (float)look.Y, (float)look.Z);
                Up = new Vector3((float)up.X, (float)up.Y, (float)up.Z);
                HorizontalFov = (float)fov;
                Near = (float)near;
                Far = double.IsInfinity(far) || far > 1e12 ? float.PositiveInfinity : (float)far;
                Orthographic = orthographic;
                Width = (float)width;
            }

            /// <summary>An orthographic camera <paramref name="width"/> wide (WPF's OrthographicCamera.Width).</summary>
            public static Camera Ortho(Point3D position, Vector3D look, Vector3D up, double width, double near, double far) =>
                new Camera(position, look, up, near, far, true, 0, width);

            public Vector3 Position { get; }
            public Vector3 Look { get; }
            public Vector3 Up { get; }
            public float HorizontalFov { get; }
            public float Near { get; }

            /// <summary>The far plane; infinite when WPF's is (its default).</summary>
            public float Far { get; }

            public bool Orthographic { get; }
            public float Width { get; }

            /// <summary>How far ahead what the view looks at stands (an orbit camera's distance); 0 when not known.</summary>
            public float Focus { get; init; }
        }

        /// <summary>Draws the scene from the camera onto the shared surface; the colour behind everything is <paramref name="background"/>.</summary>
        public void Render(Target target, SceneMirror scene, Camera camera, System.Windows.Media.Color background) => Render(target, scene, camera, background, true);

        /// <summary>
        /// [perf] Draws a frame; with <paramref name="wait"/> false the commands are handed to the GPU and the call returns at
        /// once: <see cref="WaitFinished"/> before the picture is shown (a view shows another surface meanwhile).
        /// </summary>
        public void Render(Target target, SceneMirror scene, Camera camera, System.Windows.Media.Color background, bool wait)
        {
            _waitThisFrame = wait;
            if (target.Rtv == null || target.Dsv == null || target.Shared == null || target.Msaa == null) return;
            int timer = BeginTimer();
            int width = target.Width, height = target.Height;
            float aspect = width / (float)height;
            var view = Matrix4x4.CreateLookAt(camera.Position, camera.Position + camera.Look, camera.Up);
            Matrix4x4 proj;
            float nearest = Math.Max(camera.Near, 1e-5f), farthest = 0;
            if (camera.Orthographic)
            {
                // An orthographic view needs a far plane: the farthest the scene reaches along the view when WPF's is infinite.
                float far = float.IsInfinity(camera.Far) ? SceneFar(scene.Items, camera) : camera.Far;
                nearest = camera.Near;
                farthest = Math.Max(far, camera.Near + 1e-4f);
                proj = ReversedOrtho(camera.Width, camera.Width / aspect, nearest, farthest);
            }
            else
            {
                float vfov = 2 * MathF.Atan(MathF.Tan(camera.HorizontalFov / 2) / aspect);
                // [sonsuz-taban] a view with a ground sees to the horizon: no far plane
                proj = float.IsInfinity(camera.Far) || scene.Ground != null ? ReversedInfinite(vfov, aspect, nearest) : ReversedPerspective(vfov, aspect, nearest, Math.Max(camera.Far, nearest * 2));
            }

            // ---- lights: the strongest directional light is the sun (it casts the shadow), the rest fill in
            var suns = scene.Suns.OrderByDescending(s => s.Color.X + s.Color.Y + s.Color.Z).ToList();
            var sun = suns.Count > 0 ? suns[0] : new SunLight(Vector3.Normalize(new Vector3(-0.4f, 0.5f, -0.75f)), new Vector3(0.8f));
            var frame = new FrameData
            {
                ViewProj = view * proj,
                CameraPos = camera.Position,
                Exposure = 1.0f,
                SunDir = sun.Direction,
                SunColor = sun.Color * MathF.PI,   // WPF's light colours are irradiance on a Lambert surface: π × that is radiance
                SkyColor = scene.Ambient * 1.25f + new Vector3(0.02f, 0.025f, 0.035f),
                GroundColor = scene.Ambient * 0.55f,
                AmbientScale = 1.0f,
                ShadowTexel = 1f / ShadowSize,
            };
            int fills = Math.Min(3, suns.Count - 1);
            frame.FillCount = fills;
            for (int i = 0; i < fills; i++)
            {
                var d = new Vector4(suns[i + 1].Direction, 0);
                var c = new Vector4(suns[i + 1].Color * MathF.PI, 0);
                if (i == 0) { frame.FillDir0 = d; frame.FillColor0 = c; }
                else if (i == 1) { frame.FillDir1 = d; frame.FillColor1 = c; }
                else { frame.FillDir2 = d; frame.FillColor2 = c; }
            }

            // ---- the sun's shadow: up to three cascades along the view, each an orthographic map over its slice
            var items = scene.Items;
            float shadowFov = camera.Orthographic ? 0 : 2 * MathF.Atan(MathF.Tan(camera.HorizontalFov / 2) / aspect);
            _focus = LooseFocus(items, camera);   // the shadow's fit refines it when there is something opaque to fit
            frame.CameraDir = new Vector4(Vector3.Normalize(camera.Look), 0);
            int cascades = FitCascades(items, camera, aspect, shadowFov, sun.Direction, ref frame, scene.Ground is { } under ? (float)(under.Z - scene.Origin.Z) : (float?)null);
            frame.ShadowsOn = cascades > 0 ? 1 : 0;
            bool ao = AoEnabled && _aoOn && target.DepthView != null && target.AoRtv != null;
            if (Matrix4x4.Invert(frame.ViewProj, out var inverse))
            {
                // [ao] it looks around a pixel over 6 % of the distance to what the view looks at (3.6 cm at 60 cm, 72 cm at 12 m)
                frame.InvViewProj = inverse;
            }
            else
            {
                ao = false;
            }

            frame.Ao = new Vector4(ao ? 1 : 0, Math.Clamp(_focus * 0.06f, 0.002f, 4f), target.Samples > 1 ? 1 : 0, 1);
            frame.AoSize = new Vector4(width, height, 1f / width, 1f / height);
            frame.CameraDir.W = 10 / Math.Max(_focus, 1e-3f);   // [oit] distances weighed in tenths of the view's focus

            _ctx.UpdateSubresource(in frame, _frameCb);

            // ---- lamps: the nearest (to what the camera looks at) and brightest first
            var lamps = scene.Lamps;
            if (lamps.Count > MaxLamps)
            {
                var look = camera.Position + camera.Look;
                lamps = lamps.OrderByDescending(l => (l.Color.X + l.Color.Y + l.Color.Z) / (1 + (l.Position - look).LengthSquared())).Take(MaxLamps).ToList();
            }

            Array.Clear(_lampData, 0, _lampData.Length);
            _lampData[0] = new Vector4(lamps.Count, 0, 0, 0);
            for (int i = 0; i < lamps.Count; i++)
            {
                var l = lamps[i];
                _lampData[1 + i] = new Vector4(l.Position, l.Range);
                _lampData[1 + MaxLamps + i] = new Vector4(l.Color * MathF.PI, l.Spot ? 1 : 0);
                _lampData[1 + 2 * MaxLamps + i] = new Vector4(l.Attenuation, l.CosInner);
                _lampData[1 + 3 * MaxLamps + i] = new Vector4(l.Direction, l.CosOuter);
            }

            _ctx.UpdateSubresource(_lampData, _lampCb);

            PrepareGround(scene, camera, aspect, nearest, farthest, background);   // [sonsuz-taban]

            // ---- every object's data, once for the frame
            int count = Prepare(items, camera.Position);
            Cull(count, view, camera, aspect, height);
            Order(items, count, cascades);
            _ctx.IASetInputLayout(_layout);
            _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            _ctx.IASetVertexBuffer(1, _instanceIds!, 4, 0);
            _ctx.VSSetConstantBuffer(0, _frameCb);
            _ctx.PSSetConstantBuffer(0, _frameCb);
            _ctx.PSSetConstantBuffer(2, _lampCb);
            _ctx.VSSetShaderResource(3, _objectsView!);
            _ctx.PSSetShaderResource(3, _objectsView!);
            ResetFilter();

            if (cascades > 0)
            {
                _ctx.PSSetShaderResource(1, null!);
                _ctx.RSSetViewport(0, 0, ShadowSize, ShadowSize, 0, 1);
                _ctx.RSSetState(_shadowRaster);
                _ctx.OMSetDepthStencilState(_depthWrite, 0);
                _ctx.VSSetShader(_vsDepth);
                _ctx.PSSetShader(null);
                _ctx.VSSetConstantBuffer(3, _cascadeCb);
                for (int k = 0; k < cascades; k++)
                {
                    _ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!, _shadowDsv[k]);
                    _ctx.ClearDepthStencilView(_shadowDsv[k], DepthStencilClearFlags.Depth, 1, 0);
                    _cascadeIndex[0] = (uint)k;
                    _ctx.UpdateSubresource(_cascadeIndex, _cascadeCb);
                    DrawGroups(_cascadeSeg[k], null);
                }
            }

            // ---- the scene (reversed depth: near is 1, far 0, so a float depth buffer keeps its precision far away)
            _ctx.OMSetRenderTargets(target.Rtv, target.Dsv);
            // Premultiplied, as WPF composes the picture: a clear background lets the panel behind show through.
            float ca = background.A / 255f;
            var clear = new Color4(background.R / 255f * ca, background.G / 255f * ca, background.B / 255f * ca, ca);
            _ctx.ClearRenderTargetView(target.Rtv, clear);
            _ctx.ClearDepthStencilView(target.Dsv, DepthStencilClearFlags.Depth, 0, 0);
            _ctx.RSSetViewport(0, 0, width, height, 0, 1);
            _ctx.VSSetShader(_vs);
            _ctx.OMSetBlendState(_opaque);
            _ctx.OMSetDepthStencilState(_sceneWrite, 0);
            if (ao) Occlusion(target, items, count);
            _ctx.PSSetShader(_ps);
            _ctx.PSSetShaderResource(1, _shadowSrv);
            _ctx.PSSetSampler(1, _shadowCmp);
            _ctx.PSSetSampler(4, _linearClamp);
            ResetFilter();
            LastTriangles = 0;
            LastDrawCalls = 0;
            _countTriangles = true;
            DrawGroups(_opaqueSeg, items);
            DrawGround(depthOnly: false);   // [sonsuz-taban] after what stands on it: only what shows of it is shaded

            // ---- transparent things, farthest first, over what is behind them
            _ctx.OMSetBlendState(_alpha);
            _ctx.OMSetDepthStencilState(_sceneRead, 0);
            bool oitOn = OitEnabled && target.OitAccumRtv != null;
            int batch = -1;   // [oit] where the run of see-through things waiting to be blended starts
            for (int at = _transparentSeg.Start; at < _transparentSeg.Start + _transparentSeg.Length; at++)
            {
                int i = (int)_order[at];
                bool bends = _objectData[i].Optics.X > 1 && target.Behind != null;
                if (oitOn && !bends)
                {
                    if (batch < 0) batch = at;
                    continue;
                }

                if (batch >= 0)
                {
                    Blended(target, items, batch, at);
                    batch = -1;
                }

                if (bends)
                {
                    // [optics] Water and glass bend what is behind them: the picture so far (the transparent things
                    // drawn before this one too) is copied, and the shader looks up where the bent ray goes; it
                    // writes the result whole, as the blend would have put it over the picture.
                    _ctx.PSSetShaderResource(4, null!);
                    if (target.Samples > 1) _ctx.ResolveSubresource(target.Behind, 0, target.Msaa, 0, Format.B8G8R8A8_UNorm);
                    else _ctx.CopyResource(target.Behind, target.Msaa);
                    _ctx.PSSetShaderResource(4, target.BehindView!);
                    _ctx.PSSetSampler(3, _clamp);
                    _ctx.OMSetBlendState(_opaque);
                    DrawShaded(items[i], i, at, 1);
                    _ctx.OMSetBlendState(_alpha);
                    continue;
                }

                DrawShaded(items[i], i, at, 1);
            }

            if (batch >= 0) Blended(target, items, batch, _transparentSeg.Start + _transparentSeg.Length);
            _ctx.PSSetShaderResource(4, null!);

            if (scene.Media.Count > 0) DrawMedia(target, scene.Media, camera, scene.Origin);   // [buhar-hacim] steam, over all that is behind it

            // ---- light of their own (a glow, a halo, the editor's handles): added to what is behind, as WPF does
            _ctx.OMSetBlendState(_additive);
            for (int at = _glowSeg.Start; at < _glowSeg.Start + _glowSeg.Length; at++)
                DrawShaded(items[(int)_order[at]], (int)_order[at], at, 1);

            _countTriangles = false;
            _ctx.PSSetShaderResource(5, null!);
            _ctx.ResolveSubresource(target.Shared, 0, target.Msaa, 0, Format.B8G8R8A8_UNorm);
            EndTimer(timer);
            _ctx.End(_done);
            _ctx.Flush();
            _pending = true;
            if (!_waitThisFrame) return;
            // WPF composes the surface from another device: it must be finished before it is shown.
            WaitFinished();
        }

        /// <summary>
        /// [ao] Ambient occlusion, before the scene is shaded: the opaque things' depth alone first (the shading pass then
        /// draws each pixel once, where its depth is), then a pass over the view finds how much of each pixel's hemisphere
        /// the scene closes off within a radius. The shading dims only the light from the sky and the ground by it: a
        /// corner, a gap between parts, the floor under a box darken as they do in a room, the sun's light stays.
        /// </summary>
        private void Occlusion(Target target, List<DrawItem> items, int count)
        {
            _ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!, target.Dsv);
            _ctx.PSSetShader(null);
            ResetFilter();
            DrawGroups(_solidSeg, items, depthOnly: true);   // [golge] an annotation closes off no light
            DrawGround(depthOnly: true);

            _ctx.OMSetRenderTargets(target.AoRtv!, (ID3D11DepthStencilView)null!);
            bool ms = target.Samples > 1;
            _ctx.PSSetShaderResource(5, null!);
            _ctx.PSSetShaderResource(ms ? 6u : 7u, target.DepthView!);
            _ctx.RSSetState(_noCull);
            _ctx.IASetInputLayout(null!);
            _ctx.VSSetShader(_vsFull);
            _ctx.PSSetShader(_psAo);
            _ctx.Draw(3, 0);
            _ctx.PSSetShaderResource(ms ? 6u : 7u, null!);
            _ctx.IASetInputLayout(_layout);
            _ctx.VSSetShader(_vs);
            _ctx.OMSetRenderTargets(target.Rtv!, target.Dsv);
            _ctx.PSSetShaderResource(5, target.AoView!);
            // the depth is there already: each pixel is shaded once, where it is
            _ctx.OMSetDepthStencilState(_sceneRead, 0);
        }

        /// <summary>
        /// [oit] A run of see-through things in any order, weighted and blended (McGuire and Bavoil): each layer adds its
        /// colour times its coverage times a weight that falls with distance, and multiplies down how much of what is
        /// behind still shows; then the sum, divided by its weight, goes over the picture. Where layers of one mesh
        /// overlap (a cup's near and far wall, a tank's sides) the nearest shows most, whatever order its triangles have.
        /// Water and glass are not in it: they bend what is behind and are drawn in order between the runs.
        /// </summary>
        private void Blended(Target target, List<DrawItem> items, int from, int to)
        {
            _ctx.ClearRenderTargetView(target.OitAccumRtv!, new Color4(0, 0, 0, 0));
            _ctx.ClearRenderTargetView(target.OitRevealRtv!, new Color4(1, 1, 1, 1));
            _ctx.OMSetRenderTargets(new[] { target.OitAccumRtv!, target.OitRevealRtv! }, target.Dsv);
            _ctx.OMSetBlendState(_oitBlend);
            _ctx.PSSetShader(_psOit);
            for (int at = from; at < to; at++) DrawShaded(items[(int)_order[at]], (int)_order[at], at, 1);

            // over the picture
            bool ms = target.Samples > 1;
            _ctx.OMSetRenderTargets(target.Rtv!, (ID3D11DepthStencilView)null!);
            _ctx.PSSetShaderResource(ms ? 9u : 11u, target.OitAccumView!);
            _ctx.PSSetShaderResource(ms ? 10u : 12u, target.OitRevealView!);
            _ctx.OMSetBlendState(_alpha);
            _ctx.RSSetState(_noCull);
            _ctx.IASetInputLayout(null!);
            _ctx.VSSetShader(_vsFull);
            _ctx.PSSetShader(_psOitComposite);
            _ctx.Draw(3, 0);
            _ctx.PSSetShaderResource(ms ? 9u : 11u, null!);
            _ctx.PSSetShaderResource(ms ? 10u : 12u, null!);
            _ctx.IASetInputLayout(_layout);
            _ctx.VSSetShader(_vs);
            _ctx.PSSetShader(_ps);
            _ctx.OMSetRenderTargets(target.Rtv!, target.Dsv);
            _boundRaster = null;
            _boundMesh = null;
            _boundIndices = null;
        }

        /// <summary>
        /// How far ahead what the view looks at stands, whatever is in the scene (a view of see-through things only has
        /// nothing for the shadow to fit): the camera's own focus, an orbit's look drawn to its target, or the middle
        /// distance of the things ahead.
        /// </summary>
        private float LooseFocus(List<DrawItem> items, Camera camera)
        {
            if (camera.Focus > 0) return camera.Focus;
            float lookLength = camera.Look.Length();
            if (MathF.Abs(lookLength - 1) > 0.01f && lookLength > 1e-6f) return lookLength;
            var dir = Vector3.Normalize(camera.Look);
            _depths.Clear();
            foreach (var it in items)
            {
                Vector3 c;
                if (_cacheOnly)
                {
                    // [per-render] the render thread: the mesh's bounds as it was uploaded (WPF's are the UI thread's)
                    if (Mesh(it.Mesh) is not { } gm) continue;
                    c = Vector3.Transform((gm.Min + gm.Max) / 2, it.World);
                }
                else
                {
                    var b = it.Mesh.Bounds;
                    if (b.IsEmpty) continue;
                    c = Vector3.Transform(new Vector3((float)(b.X + b.SizeX / 2), (float)(b.Y + b.SizeY / 2), (float)(b.Z + b.SizeZ / 2)), it.World);
                }

                float d = Vector3.Dot(c - camera.Position, dir);
                if (d > camera.Near) _depths.Add(d);
            }

            if (_depths.Count == 0) return 1;
            _depths.Sort();
            return _depths[_depths.Count / 2];
        }

        private bool _waitThisFrame = true, _pending, _countTriangles;

        /// <summary>[perf] Reads the timings the GPU has finished, then starts timing this frame in a free slot (−1: none free).</summary>
        private int BeginTimer()
        {
            while (_timerUsed[_timerOldest])
            {
                int k = _timerOldest;
                if (!Ready(_timerDisjoint[k], 16)) break;
                long frequency = Marshal.ReadInt64(_timerData);
                bool disjoint = Marshal.ReadInt32(_timerData, 8) != 0;
                if (!Ready(_timerStart[k], 8)) break;
                long start = Marshal.ReadInt64(_timerData);
                if (!Ready(_timerEnd[k], 8)) break;
                long end = Marshal.ReadInt64(_timerData);
                _timerUsed[k] = false;
                _timerOldest = (k + 1) % TimerSlots;
                if (disjoint || frequency <= 0 || end < start) continue;
                LastGpuMs = (end - start) * 1000.0 / frequency;
                if (_reportsTime && _onRenderThread) _gpuMsUnreported = LastGpuMs;   // [per-render] the UI reports it (Finish)
                else if (_reportsTime) Shell.Perf.Add("GPU süresi", LastGpuMs);
            }

            int slot = _timerNext;
            if (_timerUsed[slot]) return -1;
            _ctx.Begin(_timerDisjoint[slot]);
            _ctx.End(_timerStart[slot]);
            return slot;
        }

        private void EndTimer(int slot)
        {
            if (slot < 0) return;
            _ctx.End(_timerEnd[slot]);
            _ctx.End(_timerDisjoint[slot]);
            _timerUsed[slot] = true;
            _timerNext = (slot + 1) % TimerSlots;
        }

        /// <summary>The query's answer in <see cref="_timerData"/>, if the GPU has it (never waits).</summary>
        private bool Ready(ID3D11Query query, int size) => _ctx.GetData(query, _timerData, (uint)size, AsyncGetDataFlags.DoNotFlush).Code == 0;

        /// <summary>[perf] Waits until the last frame handed to the GPU is complete (usually it already is a frame later).</summary>
        public void WaitFinished()
        {
            if (!_pending) return;
            while (!_ctx.IsDataAvailable(_done)) System.Threading.Thread.SpinWait(32);
            _pending = false;
            Sweep();
        }

        /// <summary>
        /// Builds the frame's object table (world matrix, normals, material, picture mappings) and sorts each thing into
        /// its pass; the table goes to the GPU in one write. Returns how many things there are.
        /// </summary>
        private int Prepare(List<DrawItem> items, Vector3 eye)
        {
            int n = items.Count;
            EnsureObjects(n);
            for (int i = 0; i < n; i++)
            {
                var it = items[i];
                var gm = Mesh(it.Mesh);
                _drawMesh[i] = gm;
                if (gm == null)
                {
                    _drawPass[i] = Pass.None;
                    continue;
                }

                _objectData[i] = Object(it, gm);
                if (gm.Lines is { } set) _objectData[i].Optics = new Vector4(0, set.WidthPx, 1, set.Draws == LineSet.Which.Outline ? 1 : 0);
                // [instancing] its pictures, looked up once for the frame (the sort and the draw both need them)
                _drawAlbedo[i] = it.Material.Albedo is { } a && Texture(a.Image) is { } at ? at.View : null;
                _drawGlow[i] = it.Material.Glow is { } g && Texture(g.Image) is { } gt ? gt.View : null;
                _drawRelief[i] = it.Material.Relief is { } rm && Texture(rm.Image) is { } rt ? rt.View : null;
                if (_drawRelief[i] == null) _objectData[i].Relief.X = 0;
                var w = it.World;
                float scale = MathF.Sqrt(MathF.Max(new Vector3(w.M11, w.M12, w.M13).LengthSquared(), MathF.Max(new Vector3(w.M21, w.M22, w.M23).LengthSquared(), new Vector3(w.M31, w.M32, w.M33).LengthSquared())));
                _drawSphere[i] = new Vector4(Vector3.Transform((gm.Min + gm.Max) / 2, w), (gm.Max - gm.Min).Length() / 2 * scale);
                _drawScale[i] = scale;
                if (it.Material.Ior > 1)
                {
                    // [optics] how far light goes through it: its wall, or (solid) its smallest size
                    var size = (gm.Max - gm.Min) * new Vector3(new Vector3(w.M11, w.M12, w.M13).Length(), new Vector3(w.M21, w.M22, w.M23).Length(), new Vector3(w.M31, w.M32, w.M33).Length());
                    _objectData[i].Optics.Y = it.Material.Thickness > 0 ? it.Material.Thickness * scale : MathF.Min(size.X, MathF.Min(size.Y, size.Z));
                }

                if (it.Material.Unlit)
                {
                    _drawPass[i] = Pass.Glow;
                }
                else if (IsTransparent(it))
                {
                    _drawPass[i] = Pass.Transparent;
                    _drawDepth[i] = (Vector3.Transform((gm.Min + gm.Max) / 2, it.World) - eye).LengthSquared();
                }
                else
                {
                    _drawPass[i] = Pass.Opaque;
                }
            }

            if (n > 0)
                _ctx.UpdateSubresource(new ReadOnlySpan<ObjectData>(_objectData, 0, n), _objects!, 0, 0, 0, new Box(0, 0, 0, n * ObjectStride, 1, 1));
            return n;
        }

        /// <summary>
        /// [perf] Which objects the view shows: one whose bounding sphere lies wholly outside the view's sides or behind
        /// it is not drawn, nor one that would cover less than half a pixel across (a screw on the far side of a field).
        /// The sun's shadow still has them all: what is out of view still casts shade into it.
        /// </summary>
        private void Cull(int count, Matrix4x4 view, Camera camera, float aspect, int heightPx)
        {
            float halfH = camera.Orthographic ? camera.Width / 2 : MathF.Tan(camera.HorizontalFov / 2);
            float halfV = halfH / aspect;
            // The side planes through the eye (perspective), as normals in view space (x right, y up, looking down −z).
            float ch = 1 / MathF.Sqrt(1 + halfH * halfH), sh = halfH * ch, cv = 1 / MathF.Sqrt(1 + halfV * halfV), sv = halfV * cv;
            // Half a pixel across, as an angle (perspective) or a length (orthographic).
            float halfPixel = 0.5f * 2 * halfV / Math.Max(1, heightPx);
            for (int i = 0; i < count; i++)
            {
                _drawLod[i] = 0;
                if (_drawPass[i] == Pass.None)
                {
                    _drawSeen[i] = false;
                    continue;
                }

                var s = _drawSphere[i];
                var c = Vector3.Transform(new Vector3(s.X, s.Y, s.Z), view);
                float r = s.W, z = -c.Z;   // depth ahead of the eye
                // [lod] The coarsest version whose cells stay under a pixel where the thing stands (its nearest point): it
                // looks the same, with a fraction of the triangles. The shadow uses the same version.
                if (LodEnabled && _drawMesh[i]!.Lods is { } lods)
                {
                    float pixel = 2 * halfPixel * (camera.Orthographic ? 1 : z - r);
                    for (int l = lods.Length - 1; l >= 0 && pixel > 0; l--)
                        if (lods[l].Cell * _drawScale[i] <= pixel)
                        {
                            _drawLod[i] = l + 1;
                            break;
                        }
                }

                bool seen;
                if (camera.Orthographic)
                    seen = MathF.Abs(c.X) <= halfH + r && MathF.Abs(c.Y) <= halfV + r && 2 * r >= halfPixel;
                else
                    seen = z >= -r
                           && c.X * ch - z * sh <= r && -c.X * ch - z * sh <= r
                           && c.Y * cv - z * sv <= r && -c.Y * cv - z * sv <= r
                           && (z <= r || 2 * r >= halfPixel * z);
                _drawSeen[i] = seen;
            }
        }

        /// <summary>Room for <paramref name="n"/> objects in the GPU's table (it doubles as needed).</summary>
        private void EnsureObjects(int n)
        {
            if (n <= _objectCapacity && _objects != null) return;
            int cap = Math.Max(1024, _objectCapacity);
            while (cap < n) cap *= 2;
            _objectsView?.Dispose();
            _objects?.Dispose();
            _instanceIds?.Dispose();
            _objects = _device.CreateBuffer(new BufferDescription((uint)(cap * ObjectStride), BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, ObjectStride));
            _objectsView = _device.CreateShaderResourceView(_objects, new ShaderResourceViewDescription
            {
                Format = Format.Unknown,
                ViewDimension = ShaderResourceViewDimension.Buffer,
                Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)cap },
            });
            // [instancing] room for the view's objects and each cascade's
            _instanceIds = _device.CreateBuffer(new BufferDescription((uint)(cap * (1 + MaxCascades) * 4), BindFlags.VertexBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0));
            Array.Resize(ref _order, cap * (1 + MaxCascades));
            Array.Resize(ref _orderKey, cap * (1 + MaxCascades));
            Array.Resize(ref _drawAlbedo, cap);
            Array.Resize(ref _drawGlow, cap);
            Array.Resize(ref _drawRelief, cap);
            Array.Resize(ref _objectData, cap);
            Array.Resize(ref _drawMesh, cap);
            Array.Resize(ref _drawPass, cap);
            Array.Resize(ref _drawDepth, cap);
            Array.Resize(ref _drawSphere, cap);
            Array.Resize(ref _drawSeen, cap);
            Array.Resize(ref _drawLod, cap);
            Array.Resize(ref _drawScale, cap);
            _objectCapacity = cap;
        }

        // What is bound now: a draw sets only what differs from the one before.
        private GpuMesh? _boundMesh;
        private ID3D11Buffer? _boundIndices;
        private ID3D11RasterizerState? _boundRaster;
        private ID3D11ShaderResourceView? _boundAlbedo, _boundGlow, _boundRelief;
        private ID3D11SamplerState? _boundAlbedoSampler, _boundGlowSampler;

        private void ResetFilter()
        {
            _boundMesh = null;
            _boundIndices = null;
            _boundRaster = null;
            _boundAlbedo = _boundGlow = _boundRelief = null;
            _boundAlbedoSampler = _boundGlowSampler = null;
        }

        /// <summary>
        /// [instancing] The frame's draw order: the opaque things in view, sorted by mesh, coarseness, side and pictures (what
        /// one draw must share; colour, place and the rest are each object's own data); each cascade's casters by mesh and
        /// coarseness; the transparent things farthest first; the glows. Written to the GPU once for the frame.
        /// </summary>
        private void Order(List<DrawItem> items, int count, int cascades)
        {
            _looks.Clear();
            int n = 0;
            int Look(int i)
            {
                var m = items[i].Material;
                var key = (_drawAlbedo[i], _drawGlow[i], _drawRelief[i], m.Albedo is { Tile: true }, m.Glow is { Tile: true });
                if (!_looks.TryGetValue(key, out int id)) _looks[key] = id = _looks.Count;
                return id;
            }

            // [golge] an annotation sorts after every solid thing: the occlusion's depth pass draws the solid ones only
            long Key(int i, bool look)
            {
                long mark = items[i].Annotation ? 1L << 62 : 0;
                if (!InstancingEnabled) return mark | (long)i;
                return mark | ((long)_drawMesh[i]!.Id << 36) | ((long)_drawLod[i] << 32) | ((items[i].Back ? 1L : 0) << 31) | (look ? Look(i) & 0x7FFFFFFF : 0);
            }

            (int, int) Sorted(int start)
            {
                Array.Sort(_orderKey, _order, start, n - start);
                return (start, n - start);
            }

            int s = n;
            for (int i = 0; i < count; i++)
                if (_drawPass[i] == Pass.Opaque && _drawSeen[i])
                {
                    _orderKey[n] = Key(i, true);
                    _order[n++] = (uint)i;
                }

            _opaqueSeg = Sorted(s);
            int solid = 0;
            while (solid < _opaqueSeg.Item2 && (_orderKey[s + solid] & (1L << 62)) == 0) solid++;
            _solidSeg = (s, solid);
            for (int k = 0; k < MaxCascades; k++)
            {
                s = n;
                if (k < cascades)
                    for (int i = 0; i < count; i++)
                        if (_drawPass[i] == Pass.Opaque && !items[i].Back && !items[i].Annotation && InCascade(i, k))   // [golge] an annotation throws no shade
                        {
                            _orderKey[n] = Key(i, false);
                            _order[n++] = (uint)i;
                        }

                _cascadeSeg[k] = Sorted(s);
            }

            _transparentOrder.Clear();
            for (int i = 0; i < count; i++)
                if (_drawPass[i] == Pass.Transparent && _drawSeen[i])
                    _transparentOrder.Add(i);
            _transparentOrder.Sort((x, y) => _drawDepth[y].CompareTo(_drawDepth[x]));
            s = n;
            foreach (int i in _transparentOrder) _order[n++] = (uint)i;
            _transparentSeg = (s, n - s);
            s = n;
            for (int i = 0; i < count; i++)
                if (_drawPass[i] == Pass.Glow && _drawSeen[i])
                    _order[n++] = (uint)i;
            _glowSeg = (s, n - s);
            if (n > 0) _ctx.UpdateSubresource(new ReadOnlySpan<uint>(_order, 0, n), _instanceIds!, 0, 0, 0, new Box(0, 0, 0, n * 4, 1, 1));
        }

        /// <summary>
        /// [instancing] Draws a sorted run of the order: each stretch of one mesh (and one look, unless
        /// <paramref name="items"/> is null: the shadow, or <paramref name="depthOnly"/>) as one instanced draw.
        /// </summary>
        private void DrawGroups((int Start, int Length) seg, List<DrawItem>? items, bool depthOnly = false)
        {
            int end = seg.Start + seg.Length;
            for (int at = seg.Start; at < end;)
            {
                int run = 1;
                long key = _orderKey[at];
                while (at + run < end && _orderKey[at + run] == key) run++;
                int first = (int)_order[at];
                if (items == null)
                {
                    Draw(first, at, run);   // the shadow: its casters need no look
                }
                else if (depthOnly)
                {
                    var raster = items[first].Back ? _cullFront : _cullBack;   // the depth alone: only the side matters
                    if (raster != _boundRaster) _ctx.RSSetState(_boundRaster = raster);
                    Draw(first, at, run);
                }
                else
                {
                    DrawShaded(items[first], first, at, run);
                }

                at += run;
            }
        }

        private void DrawShaded(DrawItem it, int index, int at, int instances)
        {
            var raster = it.Back ? _cullFront : _cullBack;
            if (raster != _boundRaster) _ctx.RSSetState(_boundRaster = raster);
            var m = it.Material;
            var albedo = _drawAlbedo[index] ?? _white;
            if (albedo != _boundAlbedo) _ctx.PSSetShaderResource(0, _boundAlbedo = albedo);
            var albedoSampler = m.Albedo is { Tile: true } ? _wrap : _clamp;
            if (albedoSampler != _boundAlbedoSampler) _ctx.PSSetSampler(0, _boundAlbedoSampler = albedoSampler);
            var glow = _drawGlow[index] ?? _white;
            if (glow != _boundGlow) _ctx.PSSetShaderResource(2, _boundGlow = glow);
            var glowSampler = m.Glow is { Tile: true } ? _wrap : _clamp;
            if (glowSampler != _boundGlowSampler) _ctx.PSSetSampler(2, _boundGlowSampler = glowSampler);
            var relief = _drawRelief[index] ?? _white;   // [pbr] read with the picture's sampler: it is mapped as the picture is
            if (relief != _boundRelief) _ctx.PSSetShaderResource(8, _boundRelief = relief);
            Draw(index, at, instances);
        }

        /// <summary>Draws <paramref name="instances"/> copies of an object's mesh, the objects named from place <paramref name="at"/> of the order on.</summary>
        private void Draw(int index, int at, int instances)
        {
            var gm = _drawMesh[index]!;
            if (gm != _boundMesh)
            {
                _boundMesh = gm;
                _ctx.IASetVertexBuffer(0, gm.Vertices!, VertexStride, 0);
            }

            int lod = _drawLod[index];
            var indices = lod > 0 ? gm.Lods![lod - 1].Indices! : gm.Indices!;
            int count = lod > 0 ? gm.Lods![lod - 1].Count : gm.IndexCount;
            if (indices != _boundIndices) _ctx.IASetIndexBuffer(_boundIndices = indices, Format.R32_UInt, 0);
            if (_countTriangles)
            {
                LastTriangles += count / 3 * instances;
                LastDrawCalls++;
            }

            // Each instance names its object through the order: the shaders read its data from the table.
            _ctx.DrawIndexedInstanced((uint)count, (uint)instances, 0, 0, (uint)at);
        }

        /// <summary>As <see cref="ReversedPerspective"/> with the far plane at infinity (depth near / distance).</summary>
        private static Matrix4x4 ReversedInfinite(float vfov, float aspect, float near)
        {
            float y = 1 / MathF.Tan(vfov / 2);
            return new Matrix4x4(
                y / aspect, 0, 0, 0,
                0, y, 0, 0,
                0, 0, 0, -1,
                0, 0, near, 0);
        }

        /// <summary>A right-handed orthographic projection <paramref name="width"/> × <paramref name="height"/>, reversed depth.</summary>
        private static Matrix4x4 ReversedOrtho(float width, float height, float near, float far)
        {
            float range = far - near;
            return new Matrix4x4(
                2 / width, 0, 0, 0,
                0, 2 / height, 0, 0,
                0, 0, 1 / range, 0,
                0, 0, far / range, 1);
        }

        /// <summary>How far along the view the scene reaches (for an orthographic camera with WPF's infinite far plane).</summary>
        private float SceneFar(List<DrawItem> items, Camera camera)
        {
            var dir = Vector3.Normalize(camera.Look);
            float far = camera.Near + 1;
            foreach (var it in items)
            {
                if (Mesh(it.Mesh) is not { } gm) continue;
                for (int i = 0; i < 8; i++)
                {
                    var p = Vector3.Transform(Corner(gm, i), it.World);
                    far = Math.Max(far, Vector3.Dot(p - camera.Position, dir));
                }
            }

            return far * 1.05f;
        }

        private static Vector3 Corner(GpuMesh gm, int i) =>
            new Vector3((i & 1) == 0 ? gm.Min.X : gm.Max.X, (i & 2) == 0 ? gm.Min.Y : gm.Max.Y, (i & 4) == 0 ? gm.Min.Z : gm.Max.Z);

        /// <summary>A right-handed perspective with reversed depth (near → 1, far → 0), as the scene pass expects.</summary>
        private static Matrix4x4 ReversedPerspective(float vfov, float aspect, float near, float far)
        {
            float y = 1 / MathF.Tan(vfov / 2);
            return new Matrix4x4(
                y / aspect, 0, 0, 0,
                0, y, 0, 0,
                0, 0, near / (far - near), -1,
                0, 0, near * far / (far - near), 0);
        }

        private static ObjectData Object(DrawItem it, GpuMesh gm)
        {
            // A part scaled flat (zero along an axis) has no inverse: its normals then go through the matrix itself.
            var normal = Matrix4x4.Invert(it.World, out var inv) ? Matrix4x4.Transpose(inv) : it.World;
            normal.M41 = normal.M42 = normal.M43 = 0;
            var m = it.Material;
            return new ObjectData
            {
                World = it.World,
                NormalMatrix = normal,
                BaseColor = m.BaseColor,
                Emissive = m.Emissive,
                Roughness = m.Roughness,
                Metallic = m.Metallic,
                HasTexture = m.Albedo != null ? 1 : 0,
                Unlit = m.Unlit ? 1 : 0,
                Mark = it.Annotation ? 1 : 0,
                UvTransform = m.Albedo is { } a ? UvTransform(a, gm) : new Vector4(1, 1, 0, 0),
                Overlay = m.Overlay,
                GlowUv = m.Glow is { } g ? UvTransform(g, gm) : new Vector4(1, 1, 0, 0),
                GlowTint = new Vector4(m.GlowTint, m.Glow != null ? 1 : 0),
                Optics = new Vector4(m.Ior, 0, 0, 0),
                Relief = new Vector4(m.Relief != null ? 1 : 0, m.ReliefAmount.X, m.ReliefAmount.Y, 0),
            };
        }

        /// <summary>A picture's mapping as uv · xy + zw: its viewport, or (relative units) a part of the texture coordinates' own bounds.</summary>
        private static Vector4 UvTransform(TextureMap map, GpuMesh gm)
        {
            var r = map.UvRect;
            if (map.Relative)
            {
                var b = gm.UvBounds;
                r = new System.Windows.Rect(b.X + r.X * b.Width, b.Y + r.Y * b.Height, Math.Max(1e-9, r.Width * b.Width), Math.Max(1e-9, r.Height * b.Height));
            }

            float sx = (float)(1 / Math.Max(1e-9, r.Width)), sy = (float)(1 / Math.Max(1e-9, r.Height));
            return new Vector4(sx, sy, (float)(-r.X * sx), (float)(-r.Y * sy));
        }

        /// <summary>Drawn over what is behind it: a see-through colour, or a picture with clear parts.</summary>
        private bool IsTransparent(DrawItem it) =>
            it.Material.Transparent || (it.Material.Albedo is { } a && Texture(a.Image) is { Clear: true });

        /// <summary>The middle and reach of what the shadow must cover: the scene, but no farther than a few views' depth around the look point.</summary>
        private readonly List<float> _depths = new List<float>();

        /// <summary>
        /// The scene's box (what casts and takes shadows: opaque, lit) and how far ahead the camera's subject stands: the
        /// view's orbit distance when it gives one, a look direction drawn to the target, else where most things in
        /// sight stand (not the middle of a kilometre of terrain). False for an empty scene.
        /// </summary>
        private bool SceneBox(List<DrawItem> items, Camera camera, out Vector3 min, out Vector3 max, out float focus)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            focus = 0;
            var dir = Vector3.Normalize(camera.Look);
            float cone = camera.Orthographic ? -1 : MathF.Cos(MathF.Min(1.4f, camera.HorizontalFov * 0.75f));
            _depths.Clear();
            foreach (var it in items)
            {
                if (it.Material.Unlit || IsTransparent(it) || Mesh(it.Mesh) is not { } gm) continue;
                for (int i = 0; i < 8; i++)
                {
                    var p = Vector3.Transform(Corner(gm, i), it.World);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }

                var v = Vector3.Transform((gm.Min + gm.Max) / 2, it.World) - camera.Position;
                float d = Vector3.Dot(v, dir), len = v.Length();
                if (d > camera.Near && (camera.Orthographic || d >= cone * len)) _depths.Add(d);
            }

            if (min.X > max.X) return false;
            float lookLength = camera.Look.Length();
            if (camera.Focus > 0)
            {
                focus = camera.Focus;
            }
            else if (MathF.Abs(lookLength - 1) > 0.01f)
            {
                focus = lookLength;   // a look direction drawn to the target (the world's orbit camera)
            }
            else if (_depths.Count > 0)
            {
                _depths.Sort();
                focus = _depths[(int)(_depths.Count * 0.4)];
            }
            else
            {
                focus = Vector3.Dot((min + max) / 2 - camera.Position, dir);
            }

            focus = Math.Max(focus, (max - min).Length() * 0.002f);
            return true;
        }

        /// <summary>
        /// Fits the sun's shadow cascades: the view split at 1.6, 5 and 20 times the subject's distance (fewer when the
        /// scene ends sooner), each slice of the view enclosed in a sphere, shrunk to the scene when that is smaller (a
        /// small table gets the map's whole resolution), and seen by the sun from far enough back to catch whatever in
        /// the scene can cast into it. An orthographic view has one cascade over the scene. Returns how many.
        /// </summary>
        private int FitCascades(List<DrawItem> items, Camera camera, float aspect, float vfov, Vector3 sunDir, ref FrameData frame, float? ground)
        {
            if (!SceneBox(items, camera, out var min, out var max, out float focus)) return 0;
            if (ground is { } z) WithShadow(z, sunDir, ref min, ref max);
            _focus = focus;
            var dir = Vector3.Normalize(camera.Look);
            float sceneNear = float.MaxValue, sceneFar = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
                float d = Vector3.Dot(c - camera.Position, dir);
                sceneNear = Math.Min(sceneNear, d);
                sceneFar = Math.Max(sceneFar, d);
            }

            if (!camera.Orthographic && sceneFar <= camera.Near) return 0;   // all of it behind the camera
            Span<float> ends = stackalloc float[MaxCascades];
            int n;
            if (camera.Orthographic)
            {
                n = 1;
                ends[0] = 1e30f;
            }
            else
            {
                n = 0;
                float[] want = { focus * 1.6f, focus * 5f, focus * 20f };
                int limit = Math.Clamp(_cascadeLimit, 1, MaxCascades);   // [quality]
                for (int k = 0; k < limit; k++)
                {
                    ends[k] = want[k];
                    n++;
                    if (want[k] >= sceneFar || k == limit - 1)
                    {
                        ends[k] = 1e30f;   // the scene ends inside this cascade: no fading out at its end
                        break;
                    }
                }
            }

            var right = Vector3.Cross(dir, camera.Up);
            right = right.LengthSquared() > 1e-12f ? Vector3.Normalize(right) : Vector3.Normalize(Vector3.Cross(dir, MathF.Abs(dir.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
            var up = Vector3.Cross(right, dir);
            float th = camera.Orthographic ? camera.Width / aspect / 2 : MathF.Tan(vfov / 2);
            float tw = camera.Orthographic ? camera.Width / 2 : th * aspect;
            float a = camera.Orthographic ? Math.Max(sceneNear, camera.Near) : Math.Max(camera.Near, 1e-5f);
            Span<Vector3> corners = stackalloc Vector3[8];
            for (int k = 0; k < n; k++)
            {
                float b = Math.Max(Math.Min(ends[k], sceneFar * 1.001f), a + 1e-4f);
                var center = Vector3.Zero;
                for (int i = 0; i < 8; i++)
                {
                    float d = (i & 4) == 0 ? a : b;
                    float hh = camera.Orthographic ? th : d * th, hw = camera.Orthographic ? tw : d * tw;
                    corners[i] = camera.Position + dir * d + right * ((i & 1) == 0 ? -hw : hw) + up * ((i & 2) == 0 ? -hh : hh);
                    center += corners[i];
                }

                center /= 8;
                float radius = 0;
                for (int i = 0; i < 8; i++) radius = Math.Max(radius, (corners[i] - center).Length());
                // No bigger than the scene within it.
                var lo = Vector3.Max(min, center - new Vector3(radius));
                var hi = Vector3.Min(max, center + new Vector3(radius));
                if (lo.X <= hi.X && lo.Y <= hi.Y && lo.Z <= hi.Z && (hi - lo).Length() / 2 < radius)
                {
                    center = (lo + hi) / 2;
                    radius = (hi - lo).Length() / 2;
                }

                radius = Math.Max(radius, 1e-4f);
                // The sun stands back as far as the scene reaches toward it, so a tall thing outside the slice still casts in.
                float back = radius;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
                    back = Math.Max(back, Vector3.Dot(c - center, -sunDir));
                }

                back *= 1.01f;
                var light = LightMatrix(sunDir, center, radius, back);
                _cascadeLight[k] = light;
                _cascadeRadius[k] = radius;
                if (k == 0) frame.Light0 = light;
                else if (k == 1) frame.Light1 = light;
                else frame.Light2 = light;
                // A shadow texel in the map's depth units (its depth spans back + radius).
                float bias = 2 * (2 * radius / ShadowSize) / (back + radius);
                if (k == 0) frame.CascadeBias.X = bias;
                else if (k == 1) frame.CascadeBias.Y = bias;
                else frame.CascadeBias.Z = bias;
                // The next slice starts where this one begins to fade into it.
                a = a + (b - a) * 0.85f;
            }

            frame.Cascades = new Vector4(ends[0], n > 1 ? ends[1] : ends[0], n > 2 ? ends[2] : (n > 1 ? ends[1] : ends[0]), n);
            frame.CameraDir = new Vector4(dir, 0);
            return n;
        }

        /// <summary>Whether a thing can cast into cascade <paramref name="k"/>: its sphere overlaps the map's square.</summary>
        private bool InCascade(int index, int k)
        {
            var s = _drawSphere[index];
            var p = Vector4.Transform(new Vector4(s.X, s.Y, s.Z, 1), _cascadeLight[k]);
            float reach = 1 + s.W / _cascadeRadius[k];
            return MathF.Abs(p.X) <= reach && MathF.Abs(p.Y) <= reach;
        }

        /// <summary>The sun's view of a sphere: from <paramref name="back"/> up-sun, an orthographic square around it.</summary>
        private Matrix4x4 LightMatrix(Vector3 dir, Vector3 center, float radius, float back)
        {
            var up = MathF.Abs(dir.Z) > 0.9f ? Vector3.UnitY : Vector3.UnitZ;
            var eye = center - dir * back;
            var view = Matrix4x4.CreateLookAt(eye, center, up);
            // Snap the centre to whole shadow texels, so the shadow does not shimmer as the camera moves.
            var c = Vector3.Transform(center, view);
            float texel = 2 * radius / ShadowSize;
            var snap = Matrix4x4.CreateTranslation(-(c.X - MathF.Floor(c.X / texel) * texel), -(c.Y - MathF.Floor(c.Y / texel) * texel), 0);
            var ortho = Matrix4x4.CreateOrthographic(2 * radius, 2 * radius, 0, back + radius);
            return view * snap * ortho;
        }

        // ================================================================ meshes and pictures on the GPU

        private int _frame;
        private readonly Dictionary<MeshGeometry3D, GpuMesh> _meshes = new Dictionary<MeshGeometry3D, GpuMesh>(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<ImageSource, GpuTexture> _textures = new Dictionary<ImageSource, GpuTexture>(ReferenceEqualityComparer.Instance);
        private readonly List<(ID3D11Buffer Buffer, int Bytes)> _freeVertices = new List<(ID3D11Buffer, int)>();
        private readonly List<(ID3D11Buffer Buffer, int Bytes)> _freeIndices = new List<(ID3D11Buffer, int)>();
        private readonly List<MeshGeometry3D> _staleMeshes = new List<MeshGeometry3D>();
        private readonly List<ImageSource> _staleTextures = new List<ImageSource>();

        /// <summary>A mesh not drawn for this many frames gives its buffers back (a cable built anew every frame leaves its old one).</summary>
        private const int KeepMeshFrames = 8;

        /// <summary>A picture not drawn for this many frames is let go.</summary>
        private const int KeepTextureFrames = 600;

        /// <summary>Meshes and pictures on the GPU now (for tests and the performance overlay).</summary>
        internal (int Meshes, int Textures, int FreeBuffers) CacheSizes => (_meshes.Count, _textures.Count, _freeVertices.Count + _freeIndices.Count);

        private GpuMesh? Mesh(MeshGeometry3D mesh)
        {
            if (_meshes.TryGetValue(mesh, out var gm) && (!gm.Dirty || _cacheOnly))
            {
                // [per-render] on the render thread a mesh WPF changed since Queue read it is drawn as read (the next frame has it)
                gm.LastUsed = _frame;
                return gm.Vertices != null ? gm : null;
            }

            if (_cacheOnly) return null;   // [per-render] not read by Queue: empty (as the UI thread found it)

            if (mesh.GetValue(LineSet.OfProperty) is LineSet { Indices.Length: > 0 } lines)
            {
                gm = _meshes[mesh] = new GpuMesh { Id = ++_nextMeshId, Lines = lines };
                Upload(gm, lines.Vertices, lines.Indices, lines.Min, lines.Max);
                return gm;
            }

            var positions = mesh.Positions;
            int n = positions.Count;
            if (n == 0) return null;
            var normals = mesh.Normals;
            var uvs = mesh.TextureCoordinates;
            var idx = mesh.TriangleIndices;
            int[] indices;
            if (idx.Count >= 3)
            {
                indices = new int[idx.Count - idx.Count % 3];
                for (int i = 0; i < indices.Length; i++) indices[i] = Math.Clamp(idx[i], 0, n - 1);
            }
            else
            {
                indices = new int[n - n % 3];
                for (int i = 0; i < indices.Length; i++) indices[i] = i;
            }

            if (indices.Length == 0) return null;
            var nrm = new Vector3[n];
            if (normals.Count == n)
            {
                for (int i = 0; i < n; i++) nrm[i] = new Vector3((float)normals[i].X, (float)normals[i].Y, (float)normals[i].Z);
            }
            else
            {
                // As WPF does when a mesh has none: each vertex the sum of its triangles' (area-weighted) normals.
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    var a = positions[indices[t]];
                    var b = positions[indices[t + 1]];
                    var c = positions[indices[t + 2]];
                    var f = Vector3D.CrossProduct(b - a, c - a);
                    var fv = new Vector3((float)f.X, (float)f.Y, (float)f.Z);
                    nrm[indices[t]] += fv;
                    nrm[indices[t + 1]] += fv;
                    nrm[indices[t + 2]] += fv;
                }
            }

            var data = new float[n * 8];
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            double uMin = double.MaxValue, vMin = double.MaxValue, uMax = double.MinValue, vMax = double.MinValue;
            bool hasUv = uvs.Count == n;
            for (int i = 0; i < n; i++)
            {
                var p = positions[i];
                var v = new Vector3((float)p.X, (float)p.Y, (float)p.Z);
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
                var nn = nrm[i].LengthSquared() > 0 ? Vector3.Normalize(nrm[i]) : Vector3.UnitZ;
                double u = 0, w = 0;
                if (hasUv)
                {
                    var uv = uvs[i];
                    u = uv.X;
                    w = uv.Y;
                    uMin = Math.Min(uMin, u);
                    uMax = Math.Max(uMax, u);
                    vMin = Math.Min(vMin, w);
                    vMax = Math.Max(vMax, w);
                }

                int k = 8 * i;
                data[k] = v.X;
                data[k + 1] = v.Y;
                data[k + 2] = v.Z;
                data[k + 3] = nn.X;
                data[k + 4] = nn.Y;
                data[k + 5] = nn.Z;
                data[k + 6] = (float)u;
                data[k + 7] = (float)w;
            }

            if (gm == null)
            {
                gm = new GpuMesh { Id = ++_nextMeshId };
                if (!mesh.IsFrozen)
                {
                    // A cable, a liquid's surface: built again when it changes.
                    var self = gm;
                    gm.OnChanged = (_, _) =>
                    {
                        self.Dirty = true;
                        _changes++;
                    };
                    mesh.Changed += gm.OnChanged;
                }

                _meshes[mesh] = gm;
            }

            Upload(gm, data, indices, min, max);
            if (mesh.IsFrozen && indices.Length / 3 >= LodMinTriangles && !(bool)mesh.GetValue(Annotation.PassingProperty)) BuildLods(gm, data, indices, min, max);
            gm.UvBounds = uMin <= uMax ? new System.Windows.Rect(uMin, vMin, Math.Max(1e-9, uMax - uMin), Math.Max(1e-9, vMax - vMin)) : new System.Windows.Rect(0, 0, 1, 1);
            return gm;
        }

        private void Upload(GpuMesh gm, float[] data, int[] indices, Vector3 min, Vector3 max)
        {
            // Into buffers big enough, taken from those other meshes gave back when there are (no new allocation per cable per frame).
            int vertexBytes = data.Length * 4, indexBytes = indices.Length * 4;
            if (gm.Vertices == null || gm.VertexBytes < vertexBytes)
            {
                if (gm.Vertices != null) Give(_freeVertices, gm.Vertices, gm.VertexBytes);
                (gm.Vertices, gm.VertexBytes) = Take(_freeVertices, vertexBytes, BindFlags.VertexBuffer);
            }

            if (gm.Indices == null || gm.IndexBytes < indexBytes)
            {
                if (gm.Indices != null) Give(_freeIndices, gm.Indices, gm.IndexBytes);
                (gm.Indices, gm.IndexBytes) = Take(_freeIndices, indexBytes, BindFlags.IndexBuffer);
            }

            _ctx.UpdateSubresource(new ReadOnlySpan<float>(data), gm.Vertices, 0, 0, 0, new Box(0, 0, 0, vertexBytes, 1, 1));
            _ctx.UpdateSubresource(new ReadOnlySpan<int>(indices), gm.Indices, 0, 0, 0, new Box(0, 0, 0, indexBytes, 1, 1));
            gm.IndexCount = indices.Length;
            gm.Min = min;
            gm.Max = max;
            ReleaseLods(gm);
            gm.Dirty = false;
            gm.LastUsed = _frame;
        }

        /// <summary>
        /// [lod] Coarser versions of a heavy mesh, by vertex clustering: the mesh's box is cut into cells (48, 24 and 12 along
        /// its longest side), every vertex of a cell that faces the same way (the dominant axis of its normal, so hard edges
        /// stay hard) is replaced by the first such vertex, and triangles that fold to a line or a point are dropped. A
        /// version is kept only when it has at most 60 % of the triangles of the one before.
        /// </summary>
        private void BuildLods(GpuMesh gm, float[] data, int[] indices, Vector3 min, Vector3 max)
        {
            int n = data.Length / 8;
            var size = max - min;
            float longest = Math.Max(size.X, Math.Max(size.Y, size.Z));
            if (longest <= 0) return;
            var lods = new List<Lod>();
            int previous = indices.Length;
            var rep = new int[n];
            var cells = new Dictionary<long, int>();
            foreach (int grid in new[] { 48, 24, 12 })
            {
                float cell = longest / grid, inv = 1 / cell;
                cells.Clear();
                for (int v = 0; v < n; v++)
                {
                    int k = 8 * v;
                    long cx = (long)((data[k] - min.X) * inv), cy = (long)((data[k + 1] - min.Y) * inv), cz = (long)((data[k + 2] - min.Z) * inv);
                    float nx = data[k + 3], ny = data[k + 4], nz = data[k + 5];
                    float ax = MathF.Abs(nx), ay = MathF.Abs(ny), az = MathF.Abs(nz);
                    int face = ax >= ay && ax >= az ? (nx >= 0 ? 0 : 1) : ay >= az ? (ny >= 0 ? 2 : 3) : (nz >= 0 ? 4 : 5);
                    long key = (((cz * 64 + cy) * 64 + cx) << 3) | (long)face;
                    if (!cells.TryGetValue(key, out int r)) cells[key] = r = v;
                    rep[v] = r;
                }

                var kept = new List<int>(indices.Length / 2);
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    int a = rep[indices[t]], b = rep[indices[t + 1]], c = rep[indices[t + 2]];
                    if (a == b || b == c || a == c) continue;
                    kept.Add(a);
                    kept.Add(b);
                    kept.Add(c);
                }

                if (kept.Count == 0 || kept.Count > previous * 0.6) continue;
                var arr = kept.ToArray();
                var (buffer, bytes) = Take(_freeIndices, arr.Length * 4, BindFlags.IndexBuffer);
                _ctx.UpdateSubresource(new ReadOnlySpan<int>(arr), buffer, 0, 0, 0, new Box(0, 0, 0, arr.Length * 4, 1, 1));
                lods.Add(new Lod { Indices = buffer, Bytes = bytes, Count = arr.Length, Cell = cell });
                previous = arr.Length;
            }

            gm.Lods = lods.Count > 0 ? lods.ToArray() : null;
        }

        /// <summary>[lod] Gives a mesh's coarser versions' buffers back.</summary>
        private void ReleaseLods(GpuMesh gm)
        {
            if (gm.Lods == null) return;
            foreach (var l in gm.Lods)
                if (l.Indices != null)
                    Give(_freeIndices, l.Indices, l.Bytes);
            gm.Lods = null;
        }

        /// <summary>The smallest free buffer that holds <paramref name="bytes"/> (and is not wastefully bigger), else a new one.</summary>
        private (ID3D11Buffer Buffer, int Bytes) Take(List<(ID3D11Buffer Buffer, int Bytes)> pool, int bytes, BindFlags bind)
        {
            int best = -1;
            for (int i = 0; i < pool.Count; i++)
                if (pool[i].Bytes >= bytes && (best < 0 || pool[i].Bytes < pool[best].Bytes))
                    best = i;
            if (best >= 0 && pool[best].Bytes <= Math.Max(4096, bytes * 4))
            {
                var found = pool[best];
                pool.RemoveAt(best);
                return found;
            }

            int size = 1024;
            while (size < bytes) size *= 2;
            return (_device.CreateBuffer(new BufferDescription((uint)size, bind, ResourceUsage.Default)), size);
        }

        private static void Give(List<(ID3D11Buffer Buffer, int Bytes)> pool, ID3D11Buffer buffer, int bytes)
        {
            pool.Add((buffer, bytes));
            // Enough for a frame's worth of changing meshes; the oldest beyond that are freed.
            while (pool.Count > 512)
            {
                pool[0].Buffer.Dispose();
                pool.RemoveAt(0);
            }
        }

        /// <summary>After a frame: meshes and pictures no longer drawn give back what they hold on the GPU.</summary>
        private void Sweep()
        {
            _frame++;
            if ((_frame & 3) != 0) return;
            _staleMeshes.Clear();
            foreach (var pair in _meshes)
                if (_frame - pair.Value.LastUsed > KeepMeshFrames)
                    _staleMeshes.Add(pair.Key);
            foreach (var mesh in _staleMeshes)
            {
                var gm = _meshes[mesh];
                if (gm.OnChanged != null && !mesh.IsFrozen) mesh.Changed -= gm.OnChanged;
                if (gm.Vertices != null) Give(_freeVertices, gm.Vertices, gm.VertexBytes);
                if (gm.Indices != null) Give(_freeIndices, gm.Indices, gm.IndexBytes);
                ReleaseLods(gm);
                _meshes.Remove(mesh);
            }

            _staleTextures.Clear();
            foreach (var pair in _textures)
                if (_frame - pair.Value.LastUsed > KeepTextureFrames)
                    _staleTextures.Add(pair.Key);
            foreach (var image in _staleTextures)
            {
                var t = _textures[image];
                if (t.OnChanged != null && !image.IsFrozen) image.Changed -= t.OnChanged;
                t.View.Dispose();
                t.Texture.Dispose();
                _textures.Remove(image);
            }
        }

        private GpuTexture? Texture(ImageSource image)
        {
            if (_textures.TryGetValue(image, out var cached) && (!cached.Dirty || _cacheOnly))
            {
                cached.LastUsed = _frame;
                return cached.Texture != null ? cached : null;
            }

            if (_cacheOnly) return null;   // [per-render] a picture Queue could not read

            if (image is not BitmapSource bmp) return null;
            try
            {
                var src = bmp.Format == PixelFormats.Bgra32 || bmp.Format == PixelFormats.Pbgra32 ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
                int w = src.PixelWidth, h = src.PixelHeight;
                if (w <= 0 || h <= 0) return null;
                var pixels = new byte[w * h * 4];
                src.CopyPixels(pixels, w * 4, 0);
                bool clear = false;
                for (int i = 3; i < pixels.Length && !clear; i += 4) clear = pixels[i] < 250;
                if (src.Format == PixelFormats.Pbgra32)
                {
                    // Premultiplied: back to straight alpha, as the shader blends it.
                    for (int i = 0; i < pixels.Length; i += 4)
                    {
                        int a = pixels[i + 3];
                        if (a == 0 || a == 255) continue;
                        pixels[i] = (byte)Math.Min(255, pixels[i] * 255 / a);
                        pixels[i + 1] = (byte)Math.Min(255, pixels[i + 1] * 255 / a);
                        pixels[i + 2] = (byte)Math.Min(255, pixels[i + 2] * 255 / a);
                    }
                }

                if (cached == null)
                {
                    cached = new GpuTexture();
                    if (!image.IsFrozen)
                    {
                        // A display's picture drawn anew, a written bitmap: uploaded again when it changes.
                        var self = cached;
                        cached.OnChanged = (_, _) =>
                        {
                            self.Dirty = true;
                            _changes++;
                        };
                        image.Changed += cached.OnChanged;
                    }

                    _textures[image] = cached;
                }

                if (cached.Texture == null || cached.Width != w || cached.Height != h)
                {
                    cached.View?.Dispose();
                    cached.Texture?.Dispose();
                    cached.Texture = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 0, BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.GenerateMips));
                    cached.View = _device.CreateShaderResourceView(cached.Texture);
                    cached.Width = w;
                    cached.Height = h;
                }

                _ctx.UpdateSubresource(pixels, cached.Texture, 0, (uint)(w * 4), 0, null);
                _ctx.GenerateMips(cached.View);
                cached.Clear = clear;
                cached.Dirty = false;
                cached.LastUsed = _frame;
                return cached;
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is InvalidOperationException || ex is ArgumentException || ex is SharpGen.Runtime.SharpGenException)
            {
                return null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Living.Remove(this);
            if (_thread != null)
            {
                // [per-render] the render thread finishes its frame and ends
                _stop = true;
                _wake.Set();
                _thread.Join(2000);
            }

            foreach (var target in _targets.ToArray()) target.Dispose();
            foreach (var gm in _meshes.Values)
            {
                gm.Vertices?.Dispose();
                gm.Indices?.Dispose();
                if (gm.Lods != null)
                    foreach (var l in gm.Lods)
                        l.Indices?.Dispose();
            }

            foreach (var t in _textures.Values)
            {
                t.View.Dispose();
                t.Texture.Dispose();
            }

            DisposeMedia();
            DisposeGround();
            foreach (var (buffer, _) in _freeVertices) buffer.Dispose();
            foreach (var (buffer, _) in _freeIndices) buffer.Dispose();
            _done.Dispose();
            for (int i = 0; i < TimerSlots; i++)
            {
                _timerDisjoint[i].Dispose();
                _timerStart[i].Dispose();
                _timerEnd[i].Dispose();
            }

            Marshal.FreeHGlobal(_timerData);
            _shadowSrv.Dispose();
            foreach (var dsv in _shadowDsv) dsv.Dispose();
            _shadowTex.Dispose();
            _cascadeCb.Dispose();
            _white.Dispose();
            _shadowCmp.Dispose();
            _clamp.Dispose();
            _wrap.Dispose();
            _sceneRead.Dispose();
            _sceneWrite.Dispose();
            _depthWrite.Dispose();
            _additive.Dispose();
            _alpha.Dispose();
            _opaque.Dispose();
            _shadowRaster.Dispose();
            _cullFront.Dispose();
            _cullBack.Dispose();
            _lampCb.Dispose();
            _objectsView?.Dispose();
            _objects?.Dispose();
            _instanceIds?.Dispose();
            _frameCb.Dispose();
            _layout.Dispose();
            _ps.Dispose();
            _psAo.Dispose();
            _psOit.Dispose();
            _psOitComposite.Dispose();
            _oitBlend.Dispose();
            _noCull.Dispose();
            _linearClamp.Dispose();
            _vsFull.Dispose();
            _vsDepth.Dispose();
            _vs.Dispose();
            _d9?.Dispose();
            _d3d9?.Dispose();
            _ctx.ClearState();
            _ctx.Flush();
            _ctx.Dispose();
            Marshal.AddRef(_device.NativePointer);
            LeftOnDevice = Marshal.Release(_device.NativePointer) - 1;
            _device.Dispose();
        }
    }
}
