using System;

namespace RobotTwin.CoreSim.Compute
{
    /// <summary>[per-gpu] Where a computation runs: the host's GPU when it has one (Auto), only the CPU, or the GPU required.</summary>
    public enum ComputeDevice
    {
        Auto,
        Cpu,
        Gpu,
    }

    /// <summary>
    /// [per-gpu] A GPU a host lends the core (docs/gelistirici/tasarim/per-gpu.md): structured buffers, compute kernels written in
    /// HLSL (shader model 5) and dispatches over them. The core stays free of any graphics API: the app gives one built on its
    /// own Direct3D 11 (Render/GpuComputeDevice.cs); a headless host gives none and the core keeps its CPU path. One device is
    /// used by one thread at a time (its calls are serialised by the caller).
    /// </summary>
    public interface IGpuDevice : IDisposable
    {
        /// <summary>The card's name, for a result's provenance.</summary>
        string Name { get; }

        /// <summary>A buffer of <paramref name="count"/> elements of <paramref name="stride"/> bytes, read and written by kernels.</summary>
        IGpuBuffer CreateBuffer(int count, int stride);

        /// <summary>A kernel compiled from HLSL source (cs_5_0) at its entry point; throws <see cref="GpuException"/> with the compiler's message.</summary>
        IGpuKernel CreateKernel(string source, string entry);

        /// <summary>
        /// Runs <paramref name="kernel"/> over <paramref name="groupsX"/> × <paramref name="groupsY"/> × <paramref name="groupsZ"/> thread
        /// groups, its constants (a cbuffer at b0, a multiple of 16 bytes) and its buffers bound in order at u0, u1, …
        /// </summary>
        void Dispatch(IGpuKernel kernel, int groupsX, int groupsY, int groupsZ, ReadOnlySpan<byte> constants, params IGpuBuffer[] buffers);

        /// <summary>Writes elements into a buffer from element <paramref name="start"/> on (elements of <typeparamref name="T"/>).</summary>
        void Upload<T>(IGpuBuffer buffer, ReadOnlySpan<T> data, int start = 0) where T : unmanaged;

        /// <summary>Reads a buffer's elements from <paramref name="start"/> on back (waits for the kernels writing it).</summary>
        void Download<T>(IGpuBuffer buffer, Span<T> data, int start = 0) where T : unmanaged;
    }

    /// <summary>[per-gpu] A device's buffer; disposing it frees its memory.</summary>
    public interface IGpuBuffer : IDisposable
    {
        int Count { get; }
        int Stride { get; }
    }

    /// <summary>[per-gpu] A compiled compute kernel.</summary>
    public interface IGpuKernel : IDisposable
    {
        string Entry { get; }
    }

    /// <summary>[per-gpu] A GPU call that failed: the kernel did not compile, the device was lost or ran out of memory.</summary>
    public sealed class GpuException : Exception
    {
        public GpuException(string message, Exception? inner = null) : base(message, inner)
        {
        }
    }

    /// <summary>
    /// [per-gpu] The core's way to a GPU: the host sets <see cref="Provider"/> once (the app at its start); <see cref="Open"/> gives a
    /// device when the preference allows one and the host has one, else null and the caller runs on the CPU.
    /// </summary>
    public static class GpuCompute
    {
        /// <summary>Makes the host's device (null: none, or it could not start). Set by the host; null in a headless run.</summary>
        public static Func<IGpuDevice?>? Provider { get; set; }

        /// <summary>The preference for work that may run on either (an analysis's airflow, its LiDAR); the live world stays on the CPU.</summary>
        public static ComputeDevice Preference { get; set; } = ComputeDevice.Auto;

        /// <summary>Why the last <see cref="Open"/> gave no device (empty when it gave one or none was asked).</summary>
        public static string LastProblem { get; private set; } = string.Empty;

        /// <summary>
        /// A device for one computation (the caller disposes it), or null for the CPU: the preference is Cpu, the host has none, or
        /// it would not start (<see cref="LastProblem"/> says why). <paramref name="preference"/> overrides the setting (an API call's).
        /// </summary>
        public static IGpuDevice? Open(ComputeDevice? preference = null)
        {
            LastProblem = string.Empty;
            var p = preference ?? Preference;
            if (p == ComputeDevice.Cpu) return null;
            if (Provider == null)
            {
                LastProblem = "no GPU in this host";
                return null;
            }

            try
            {
                var device = Provider();
                if (device == null) LastProblem = "the GPU could not start";
                return device;
            }
            catch (Exception ex)
            {
                LastProblem = "the GPU could not start: " + ex.Message;
                return null;
            }
        }
    }
}
