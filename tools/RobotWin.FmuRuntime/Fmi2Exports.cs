using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using RobotTwin.CoreSim.Fmi;

namespace RobotWin.FmuRuntime
{
    /// <summary>
    /// [fmu-export] The FMI 2.0 co-simulation functions of an exported circuit, over <see cref="CircuitFmuModel"/>. Every
    /// function the standard names is exported; the optional ones this FMU does not offer (FMU state, directional
    /// derivatives, input derivatives, asynchronous steps) answer fmi2Error, as its description says it has none.
    /// </summary>
    public static unsafe class Fmi2Exports
    {
        private const int Ok = 0, Warning = 1, Discard = 2, Error = 3, Fatal = 4;
        private static readonly IntPtr Platform = Marshal.StringToHGlobalAnsi("default");
        private static readonly IntPtr Version = Marshal.StringToHGlobalAnsi("2.0");

        [StructLayout(LayoutKind.Sequential)]
        public struct Callbacks
        {
            public IntPtr Logger, Allocate, Free, StepFinished, Environment;
        }

        private sealed class Instance
        {
            public string Name = string.Empty;
            public string Resources = string.Empty;
            public IFmuModel Model = null!;
            public IntPtr Logger, Environment;
            public double Start;
            public bool Initialised;

            public void Log(int status, string category, string message)
            {
                if (Logger == IntPtr.Zero) return;
                var name = Encoding.UTF8.GetBytes(Name + "\0");
                var cat = Encoding.UTF8.GetBytes(category + "\0");
                var msg = Encoding.UTF8.GetBytes(message.Replace("%", "%%") + "\0");   // the logger is printf-like
                fixed (byte* n = name, c = cat, m = msg)
                    ((delegate* unmanaged[Cdecl]<IntPtr, byte*, int, byte*, byte*, void>)Logger)(Environment, n, status, c, m);
            }
        }

        /// <summary>[fmu-disa] A world when the resources hold one, else the circuit.</summary>
        internal static IFmuModel LoadModel(string resources)
        {
            RobotTwin.CoreSim.Formats.RobotWinFormats.UseResolver(System.Text.Json.Serialization.Metadata.JsonTypeInfoResolver.Combine(WorldJson.Default, SchematicJson.Default));
            if (!WorldFmuModel.IsWorld(resources)) return CircuitFmuModel.Load(resources, InterfaceJson.Default.CircuitFmuInterface, SchematicJson.Default.Schematic);
            return WorldFmuModel.Load(resources, WorldInterfaceJson.Default.WorldFmuInterface);
        }

        private static Instance? Of(IntPtr c) => c == IntPtr.Zero ? null : GCHandle.FromIntPtr(c).Target as Instance;

        private static int Guard(IntPtr c, string what, Func<Instance, int> body)
        {
            var i = Of(c);
            if (i == null) return Fatal;
            try
            {
                return body(i);
            }
            catch (Exception ex)
            {
                i.Log(Error, "logStatusError", $"{what}: {ex.Message}");
                return Error;
            }
        }

        private static string Utf8(byte* s) => s == null ? string.Empty : Marshal.PtrToStringUTF8((IntPtr)s) ?? string.Empty;

        private static string ResourcePath(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return string.Empty;
            if (Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.IsFile) return u.LocalPath;
            return uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(uri.Substring(5).TrimStart('/')) : uri;
        }

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetTypesPlatform", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static IntPtr GetTypesPlatform() => Platform;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetVersion", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static IntPtr GetVersion() => Version;

        [UnmanagedCallersOnly(EntryPoint = "fmi2SetDebugLogging", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetDebugLogging(IntPtr c, int loggingOn, UIntPtr nCategories, IntPtr categories) => Of(c) == null ? Fatal : Ok;

        [UnmanagedCallersOnly(EntryPoint = "fmi2Instantiate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static IntPtr Instantiate(byte* instanceName, int fmuType, byte* guid, byte* resourceUri, Callbacks* functions, int visible, int loggingOn)
        {
            var inst = new Instance { Name = Utf8(instanceName) };
            if (functions != null)
            {
                inst.Logger = functions->Logger;
                inst.Environment = functions->Environment;
            }

            try
            {
                if (fmuType != 1) throw new InvalidOperationException("this FMU is for co-simulation only (fmi2CoSimulation)");
                inst.Resources = ResourcePath(Utf8(resourceUri));
                inst.Model = LoadModel(inst.Resources);
                if (!string.Equals(inst.Model.Guid, Utf8(guid), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("the GUID does not match the modelDescription");
                return GCHandle.ToIntPtr(GCHandle.Alloc(inst));
            }
            catch (Exception ex)
            {
                inst.Log(Error, "logStatusError", "fmi2Instantiate: " + ex.Message);
                return IntPtr.Zero;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "fmi2FreeInstance", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static void FreeInstance(IntPtr c)
        {
            if (c == IntPtr.Zero) return;
            if (Of(c)?.Model is IDisposable world) world.Dispose();   // [fmu-disa] a world's engine lets go
            GCHandle.FromIntPtr(c).Free();
        }

        [UnmanagedCallersOnly(EntryPoint = "fmi2SetupExperiment", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetupExperiment(IntPtr c, int toleranceDefined, double tolerance, double startTime, int stopTimeDefined, double stopTime) =>
            Guard(c, "fmi2SetupExperiment", i =>
            {
                i.Start = startTime;
                return Ok;
            });

        [UnmanagedCallersOnly(EntryPoint = "fmi2EnterInitializationMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int EnterInitializationMode(IntPtr c) => Of(c) == null ? Fatal : Ok;

        [UnmanagedCallersOnly(EntryPoint = "fmi2ExitInitializationMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ExitInitializationMode(IntPtr c) => Guard(c, "fmi2ExitInitializationMode", i =>
        {
            i.Model.Initialise(i.Start);   // the operating point with the inputs given during initialisation
            i.Initialised = true;
            foreach (var w in i.Model.Warnings) i.Log(Warning, "logStatusWarning", w);
            return Ok;
        });

        [UnmanagedCallersOnly(EntryPoint = "fmi2Terminate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int Terminate(IntPtr c) => Of(c) == null ? Fatal : Ok;

        [UnmanagedCallersOnly(EntryPoint = "fmi2Reset", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int Reset(IntPtr c) => Guard(c, "fmi2Reset", i =>
        {
            i.Model = LoadModel(i.Resources);
            i.Initialised = false;
            return Ok;
        });

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetReal", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetReal(IntPtr c, uint* vr, UIntPtr nvr, double* value) => Guard(c, "fmi2GetReal", i =>
        {
            if (!i.Initialised && (ulong)nvr > 0) i.Model.Initialise(i.Start);   // an output asked in initialisation mode
            for (ulong k = 0; k < (ulong)nvr; k++)
            {
                if (!i.Model.Get(vr[k], out double v)) throw new ArgumentException($"there is no value reference {vr[k]}");
                value[k] = v;
            }

            return Ok;
        });

        [UnmanagedCallersOnly(EntryPoint = "fmi2SetReal", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetReal(IntPtr c, uint* vr, UIntPtr nvr, double* value) => Guard(c, "fmi2SetReal", i =>
        {
            for (ulong k = 0; k < (ulong)nvr; k++)
                if (!i.Model.Set(vr[k], value[k])) throw new ArgumentException($"value reference {vr[k]} cannot be set: not an input, or a parameter out of its range or after the first step");
            return Ok;
        });

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetInteger", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetInteger(IntPtr c, uint* vr, UIntPtr nvr, int* value) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2SetInteger", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetInteger(IntPtr c, uint* vr, UIntPtr nvr, int* value) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetBoolean", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetBoolean(IntPtr c, uint* vr, UIntPtr nvr, int* value) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2SetBoolean", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetBoolean(IntPtr c, uint* vr, UIntPtr nvr, int* value) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetString", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetString(IntPtr c, uint* vr, UIntPtr nvr, IntPtr* value) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2SetString", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetString(IntPtr c, uint* vr, UIntPtr nvr, IntPtr* value) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2DoStep", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int DoStep(IntPtr c, double currentCommunicationPoint, double communicationStepSize, int noSetFmuStatePriorToCurrentPoint) =>
            Guard(c, "fmi2DoStep", i =>
            {
                if (!i.Initialised) throw new InvalidOperationException("a step was asked before the initialisation");
                i.Model.DoStep(communicationStepSize);
                return Ok;
            });

        [UnmanagedCallersOnly(EntryPoint = "fmi2CancelStep", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int CancelStep(IntPtr c) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetStatus", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetStatus(IntPtr c, int kind, int* value) => Discard;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetRealStatus", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetRealStatus(IntPtr c, int kind, double* value)
        {
            var i = Of(c);
            if (i == null || kind != 2) return Discard;   // fmi2LastSuccessfulTime
            *value = i.Model.Time;
            return Ok;
        }

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetIntegerStatus", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetIntegerStatus(IntPtr c, int kind, int* value) => Discard;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetBooleanStatus", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetBooleanStatus(IntPtr c, int kind, int* value) => Discard;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetStringStatus", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetStringStatus(IntPtr c, int kind, IntPtr* value) => Discard;

        // ---------------------------------------------------------------- not offered (the description says so)

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetFMUstate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetFmuState(IntPtr c, IntPtr* state) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2SetFMUstate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetFmuState(IntPtr c, IntPtr state) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2FreeFMUstate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int FreeFmuState(IntPtr c, IntPtr* state) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2SerializedFMUstateSize", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SerializedFmuStateSize(IntPtr c, IntPtr state, UIntPtr* size) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2SerializeFMUstate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SerializeFmuState(IntPtr c, IntPtr state, byte* bytes, UIntPtr size) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2DeSerializeFMUstate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int DeSerializeFmuState(IntPtr c, byte* bytes, UIntPtr size, IntPtr* state) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetDirectionalDerivative", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetDirectionalDerivative(IntPtr c, uint* unknown, UIntPtr nUnknown, uint* known, UIntPtr nKnown, double* dvKnown, double* dvUnknown) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2SetRealInputDerivatives", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetRealInputDerivatives(IntPtr c, uint* vr, UIntPtr nvr, int* order, double* value) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi2GetRealOutputDerivatives", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetRealOutputDerivatives(IntPtr c, uint* vr, UIntPtr nvr, int* order, double* value) => Error;
    }
}
