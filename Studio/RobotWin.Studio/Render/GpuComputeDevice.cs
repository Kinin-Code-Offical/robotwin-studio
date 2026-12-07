using System;
using System.Collections.Generic;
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
        private bool _disposed;

        public string Name { get; }

        private GpuComputeDevice(ID3D11Device device, ID3D11DeviceContext ctx, string name)
        {
            _device = device;
            _ctx = ctx;
            Name = name;
        }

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
            try
            {
                var buffer = _device.CreateBuffer((uint)((long)count * stride), BindFlags.UnorderedAccess | BindFlags.ShaderResource, ResourceUsage.Default,
                    CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, (uint)stride);
                var view = _device.CreateUnorderedAccessView(buffer, null);
                return new Buffer(buffer, view, count, stride);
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
                var code = Compiler.Compile(source, entry, "kernel", "cs_5_0", ShaderFlags.OptimizationLevel3, EffectFlags.None);
                return new Kernel(_device.CreateComputeShader(code.Span), entry);
            }
            catch (Exception ex)
            {
                throw new GpuException("the kernel " + entry + " did not compile: " + ex.Message, ex);
            }
        }

        public void Dispatch(IGpuKernel kernel, int groupsX, int groupsY, int groupsZ, ReadOnlySpan<byte> constants, params IGpuBuffer[] buffers)
        {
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

        public void Upload<T>(IGpuBuffer buffer, ReadOnlySpan<T> data) where T : unmanaged
        {
            var b = (Buffer)buffer;
            var bytes = MemoryMarshal.AsBytes(data);
            if (bytes.Length > (long)b.Count * b.Stride) throw new GpuException("more data than the buffer holds");
            if (bytes.Length == 0) return;
            var copy = bytes.ToArray();
            var pin = GCHandle.Alloc(copy, GCHandleType.Pinned);
            try
            {
                var box = new Vortice.Mathematics.Box(0, 0, 0, copy.Length, 1, 1);
                _ctx.UpdateSubresource(b.Resource, 0, box, pin.AddrOfPinnedObject(), 0, 0);
            }
            finally
            {
                pin.Free();
            }
        }

        public void Download<T>(IGpuBuffer buffer, Span<T> data) where T : unmanaged
        {
            var b = (Buffer)buffer;
            var bytes = MemoryMarshal.AsBytes(data);
            if (bytes.Length > (long)b.Count * b.Stride) throw new GpuException("more data asked than the buffer holds");
            if (bytes.Length == 0) return;
            using var staging = _device.CreateBuffer((uint)bytes.Length, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read, ResourceOptionFlags.None, 0);
            var region = new Vortice.Mathematics.Box(0, 0, 0, bytes.Length, 1, 1);
            _ctx.CopySubresourceRegion(staging, 0, 0, 0, 0, b.Resource, 0, region);
            var map = _ctx.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                var copy = new byte[bytes.Length];
                Marshal.Copy(map.DataPointer, copy, 0, copy.Length);
                copy.CopyTo(bytes);
            }
            finally
            {
                _ctx.Unmap(staging, 0);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var cb in _constants.Values) cb.Dispose();
            _constants.Clear();
            _ctx.ClearState();
            _ctx.Dispose();
            _device.Dispose();
        }

        private sealed class Buffer : IGpuBuffer
        {
            public Buffer(ID3D11Buffer resource, ID3D11UnorderedAccessView view, int count, int stride)
            {
                Resource = resource;
                View = view;
                Count = count;
                Stride = stride;
            }

            public ID3D11Buffer Resource { get; }
            public ID3D11UnorderedAccessView View { get; }
            public int Count { get; }
            public int Stride { get; }

            public void Dispose()
            {
                View.Dispose();
                Resource.Dispose();
            }
        }

        private sealed class Kernel : IGpuKernel
        {
            public Kernel(ID3D11ComputeShader shader, string entry)
            {
                Shader = shader;
                Entry = entry;
            }

            public ID3D11ComputeShader Shader { get; }
            public string Entry { get; }

            public void Dispose() => Shader.Dispose();
        }
    }
}
