using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using RobotTwin.CoreSim.Compute;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [per-gpu] The core's GPU (<see cref="IGpuDevice"/>) on Direct3D 11 compute shaders (docs/gelistirici/tasarim/per-gpu.md): a
    /// device of its own beside the renderer's (a computation runs on its own thread; the renderer's context belongs to the
    /// UI's), structured buffers with an unordered-access view each, kernels compiled for cs_5_0. A card below feature level 11
    /// gives none; so does a machine without a GPU (WARP would run the kernels slower than the core's vectorised CPU code).
    /// </summary>
    internal sealed class GpuComputeDevice : IGpuDevice
    {
        private readonly ID3D11Device _device;
        private readonly ID3D11DeviceContext _ctx;
        private readonly Dictionary<int, ID3D11Buffer> _constants = new Dictionary<int, ID3D11Buffer>();
        // compiled kernels by source and entry, for the process: a second airflow (or the nested box's second) compiles nothing
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Source, string Entry), byte[]> Compiled = new();
        private ID3D11Buffer? _staging;   // the read-back buffer, kept and grown: a field read back every step makes no new one
        private int _stagingSize;
        private bool _disposed;

        // [cikis-karti] what was made on it goes with it, and it does not go while a solver's thread uses it
        private readonly object _gate = new object();
        private readonly HashSet<IDisposable> _made = new HashSet<IDisposable>();
        private static readonly List<GpuComputeDevice> Living = new List<GpuComputeDevice>();

        /// <summary>[cikis-karti] Lets every device go, as the program ends (see <see cref="GpuRenderer.ReleaseAll"/>).</summary>
        public static void ReleaseAll()
        {
            GpuComputeDevice[] all;
            lock (Living) all = Living.ToArray();
            foreach (var d in all)
            {
                try
                {
                    d.Dispose();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // a device already lost: the process ends without it
                }
            }
        }

        private void Alive()
        {
            if (_disposed) throw new GpuException("the GPU's device was let go");
        }

        private T Made<T>(T thing) where T : IDisposable
        {
            _made.Add(thing);
            return thing;
        }

        private void LetGo(IDisposable thing, Action free)
        {
            lock (_gate)
                if (_made.Remove(thing)) free();
        }

        public string Name { get; }

        private GpuComputeDevice(ID3D11Device device, ID3D11DeviceContext ctx, string name)
        {
            _device = device;
            _ctx = ctx;
            Name = name;
            lock (Living) Living.Add(this);
        }

        /// <summary>[per-gpu] The setting's text ("auto", "cpu", "gpu") as the core's preference.</summary>
        public static ComputeDevice PreferenceOf(string? setting) => setting switch
        {
            "cpu" => ComputeDevice.Cpu,
            "gpu" => ComputeDevice.Gpu,
            _ => ComputeDevice.Auto
        };

        /// <summary>A device on the GPU Windows picks, or null when there is none at feature level 11 (<paramref name="warp"/>: Windows' software rasterizer instead, for tests).</summary>
        public static GpuComputeDevice? TryCreate(bool warp = false)
        {
            try
            {
                var result = D3D11.D3D11CreateDevice(IntPtr.Zero, warp ? DriverType.Warp : DriverType.Hardware, DeviceCreationFlags.None,
                    new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 }, out var device, out var ctx);
                if (result.Failure || device == null || ctx == null) return null;
                string name;
                using (var dxgi = device.QueryInterface<Vortice.DXGI.IDXGIDevice>())
                using (var card = dxgi.GetAdapter())
                    name = card.Description.Description.Trim();
                return new GpuComputeDevice(device, ctx, warp ? name + " (WARP)" : name);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public IGpuBuffer CreateBuffer(int count, int stride)
        {
            if (count <= 0 || stride <= 0 || stride % 4 != 0) throw new GpuException($"a buffer of {count} × {stride} bytes");
            lock (_gate) try
            {
                Alive();
                var buffer = _device.CreateBuffer((uint)((long)count * stride), BindFlags.UnorderedAccess | BindFlags.ShaderResource, ResourceUsage.Default,
                    CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, (uint)stride);
                var view = _device.CreateUnorderedAccessView(buffer, null);
                return Made(new Buffer(this, buffer, view, count, stride));
            }
            catch (Exception ex) when (ex is not GpuException)
            {
                throw new GpuException($"the GPU could not hold a buffer of {(long)count * stride / 1048576.0:0.#} MB", ex);
            }
        }

        public IGpuKernel CreateKernel(string source, string entry)
        {
            try
            {
                if (Compiled.TryGetValue((source, entry), out var known)) return Shader(known, entry);
                string? file = KernelCache.PathOf(source, entry, "cs_5_0 " + ShaderFlags.OptimizationLevel3);
                if (KernelCache.Read(file) is { } kept)
                {
                    try
                    {
                        var made = Shader(kept, entry);
                        Compiled[(source, entry)] = kept;
                        return made;
                    }
                    catch (SharpGen.Runtime.SharpGenException)
                    {
                        // a file the device does not take: compiled again, and kept in its place
                    }
                }

                var code = Compiler.Compile(source, entry, "kernel", "cs_5_0", ShaderFlags.OptimizationLevel3, EffectFlags.None).ToArray();
                var kernel = Shader(code, entry);
                Compiled[(source, entry)] = code;
                KernelCache.Write(file, code);
                return kernel;
            }
            catch (Exception ex)
            {
                throw new GpuException("the kernel " + entry + " did not compile: " + ex.Message, ex);
            }
        }

        private Kernel Shader(byte[] code, string entry)
        {
            lock (_gate)
            {
                Alive();
                return Made(new Kernel(this, _device.CreateComputeShader(code), entry));
            }
        }

        public void Dispatch(IGpuKernel kernel, int groupsX, int groupsY, int groupsZ, ReadOnlySpan<byte> constants, params IGpuBuffer[] buffers)
        {
            lock (_gate)
            {
                Alive();
                var views = new ID3D11UnorderedAccessView[buffers.Length];
                for (int i = 0; i < buffers.Length; i++) views[i] = ((Buffer)buffers[i]).View;
                _ctx.CSSetShader(((Kernel)kernel).Shader);
                if (constants.Length > 0)
                {
                    int size = (constants.Length + 15) / 16 * 16;
                    if (!_constants.TryGetValue(size, out var cb))
                    {
                        cb = _device.CreateBuffer((uint)size, BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
                        _constants[size] = cb;
                    }

                    var padded = new byte[size];
                    constants.CopyTo(padded);
                    _ctx.UpdateSubresource(padded, cb);
                    _ctx.CSSetConstantBuffer(0, cb);
                }

                _ctx.CSSetUnorderedAccessViews(0, views);
                _ctx.Dispatch((uint)groupsX, (uint)groupsY, (uint)groupsZ);
                // unbound, so a buffer can be read back or bound elsewhere
                _ctx.CSSetUnorderedAccessViews(0, new ID3D11UnorderedAccessView[views.Length]);
            }
        }

        public void Upload<T>(IGpuBuffer buffer, ReadOnlySpan<T> data, int start = 0) where T : unmanaged
        {
            var b = (Buffer)buffer;
            var bytes = MemoryMarshal.AsBytes(data);
            long at = (long)start * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
            if (start < 0 || at + bytes.Length > (long)b.Count * b.Stride) throw new GpuException("more data than the buffer holds");
            if (bytes.Length == 0) return;
            lock (_gate)
            {
                Alive();
                unsafe
                {
                    fixed (byte* p = bytes)
                    {
                        var box = new Vortice.Mathematics.Box((int)at, 0, 0, (int)at + bytes.Length, 1, 1);
                        _ctx.UpdateSubresource(b.Resource, 0, box, (IntPtr)p, 0, 0);
                    }
                }
            }
        }

        public void Download<T>(IGpuBuffer buffer, Span<T> data, int start = 0) where T : unmanaged
        {
            var b = (Buffer)buffer;
            var bytes = MemoryMarshal.AsBytes(data);
            long at = (long)start * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
            if (start < 0 || at + bytes.Length > (long)b.Count * b.Stride) throw new GpuException("more data asked than the buffer holds");
            if (bytes.Length == 0) return;
            lock (_gate)
            {
                Alive();
                try
                {
                    if (_staging == null || _stagingSize < bytes.Length)
                    {
                        _staging?.Dispose();
                        _stagingSize = Math.Max(bytes.Length, _stagingSize + _stagingSize / 2);
                        _staging = _device.CreateBuffer((uint)_stagingSize, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read, ResourceOptionFlags.None, 0);
                    }

                    var region = new Vortice.Mathematics.Box((int)at, 0, 0, (int)at + bytes.Length, 1, 1);
                    _ctx.CopySubresourceRegion(_staging, 0, 0, 0, 0, b.Resource, 0, region);
                    var map = _ctx.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                    try
                    {
                        unsafe
                        {
                            new ReadOnlySpan<byte>((void*)map.DataPointer, bytes.Length).CopyTo(bytes);
                        }
                    }
                    finally
                    {
                        _ctx.Unmap(_staging, 0);
                    }
                }
                catch (Exception ex) when (ex is not GpuException)
                {
                    // the device was lost (a driver reset, the card removed): what it held is gone
                    throw new GpuException("the GPU stopped: " + ex.Message, ex);
                }
            }
        }

        public void Dispose()
        {
            lock (Living) Living.Remove(this);
            lock (_gate)
            {
                if (_disposed) return;
                foreach (var thing in _made.ToArray()) thing.Dispose();
                _disposed = true;
                foreach (var cb in _constants.Values) cb.Dispose();
                _constants.Clear();
                _staging?.Dispose();
                _staging = null;
                _ctx.ClearState();
                _ctx.Flush();
                _ctx.Dispose();
                _device.Dispose();
            }
        }

        private sealed class Buffer : IGpuBuffer
        {
            private readonly GpuComputeDevice _on;

            public Buffer(GpuComputeDevice on, ID3D11Buffer resource, ID3D11UnorderedAccessView view, int count, int stride)
            {
                _on = on;
                Resource = resource;
                View = view;
                Count = count;
                Stride = stride;
            }

            public ID3D11Buffer Resource { get; }
            public ID3D11UnorderedAccessView View { get; }
            public int Count { get; }
            public int Stride { get; }

            public void Dispose() => _on.LetGo(this, () =>
            {
                View.Dispose();
                Resource.Dispose();
            });
        }

        private sealed class Kernel : IGpuKernel
        {
            private readonly GpuComputeDevice _on;

            public Kernel(GpuComputeDevice on, ID3D11ComputeShader shader, string entry)
            {
                _on = on;
                Shader = shader;
                Entry = entry;
            }

            public ID3D11ComputeShader Shader { get; }
            public string Entry { get; }

            public void Dispose() => _on.LetGo(this, Shader.Dispose);
        }
    }
}
