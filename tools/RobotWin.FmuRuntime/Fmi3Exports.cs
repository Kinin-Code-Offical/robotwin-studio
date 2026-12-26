using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using RobotTwin.CoreSim.Fmi;

namespace RobotWin.FmuRuntime
{
    /// <summary>
    /// [fmu-export] The FMI 3.0 co-simulation functions of an exported circuit, over the same <see cref="CircuitFmuModel"/> as
    /// FMI 2.0 (one binary answers both, the archive's description says which). Every function the standard names is exported:
    /// model exchange and scheduled execution cannot be instantiated, the optional capabilities (FMU state, derivatives,
    /// event mode, clocks, configuration mode) answer fmi3Error, as the description says they are not offered. The
    /// independent variable (time) reads as the model's time.
    /// </summary>
    public static unsafe class Fmi3Exports
    {
        private const int Ok = 0, Warning = 1, Discard = 2, Error = 3, Fatal = 4;
        private static readonly IntPtr Version = Marshal.StringToHGlobalAnsi("3.0");

        private sealed class Instance
        {
            public string Resources = string.Empty;
            public IFmuModel Model = null!;   // [fmu-disa] a circuit or a world
            public IntPtr Logger, Environment;
            public double Start;
            public bool Initialised;
            public uint TimeReference;

            public void Log(int status, string category, string message)
            {
                if (Logger == IntPtr.Zero) return;
                var cat = Encoding.UTF8.GetBytes(category + "\0");
                var msg = Encoding.UTF8.GetBytes(message + "\0");
                fixed (byte* c = cat, m = msg)
                    ((delegate* unmanaged[Cdecl]<IntPtr, int, byte*, byte*, void>)Logger)(Environment, status, c, m);
            }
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

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetVersion", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static IntPtr GetVersion() => Version;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetDebugLogging", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetDebugLogging(IntPtr c, byte loggingOn, UIntPtr nCategories, IntPtr categories) => Of(c) == null ? Fatal : Ok;

        // ---------------------------------------------------------------- instances

        [UnmanagedCallersOnly(EntryPoint = "fmi3InstantiateCoSimulation", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static IntPtr InstantiateCoSimulation(byte* instanceName, byte* instantiationToken, byte* resourcePath, byte visible, byte loggingOn,
            byte eventModeUsed, byte earlyReturnAllowed, uint* requiredIntermediateVariables, UIntPtr nRequiredIntermediateVariables,
            IntPtr instanceEnvironment, IntPtr logMessage, IntPtr intermediateUpdate)
        {
            var inst = new Instance { Logger = logMessage, Environment = instanceEnvironment };
            try
            {
                // FMI 3.0 gives the resources as a path (with its trailing separator), not a URI
                inst.Resources = Utf8(resourcePath);
                inst.Model = Fmi2Exports.LoadModel(inst.Resources);
                if (!string.Equals(inst.Model.Guid, Utf8(instantiationToken), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("the instantiationToken does not match the modelDescription");
                inst.TimeReference = inst.Model is WorldFmuModel world ? WorldFmuExporter.TimeReference(world.Interface) : CircuitFmuExporter.TimeReference(((CircuitFmuModel)inst.Model).Interface);
                return GCHandle.ToIntPtr(GCHandle.Alloc(inst));
            }
            catch (Exception ex)
            {
                inst.Log(Error, "logStatusError", "fmi3InstantiateCoSimulation: " + ex.Message);
                return IntPtr.Zero;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "fmi3InstantiateModelExchange", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static IntPtr InstantiateModelExchange(byte* instanceName, byte* instantiationToken, byte* resourcePath, byte visible, byte loggingOn,
            IntPtr instanceEnvironment, IntPtr logMessage) => IntPtr.Zero;   // a co-simulation FMU only

        [UnmanagedCallersOnly(EntryPoint = "fmi3InstantiateScheduledExecution", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static IntPtr InstantiateScheduledExecution(byte* instanceName, byte* instantiationToken, byte* resourcePath, byte visible, byte loggingOn,
            IntPtr instanceEnvironment, IntPtr logMessage, IntPtr clockUpdate, IntPtr lockPreemption, IntPtr unlockPreemption) => IntPtr.Zero;

        [UnmanagedCallersOnly(EntryPoint = "fmi3FreeInstance", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static void FreeInstance(IntPtr c)
        {
            if (c != IntPtr.Zero) GCHandle.FromIntPtr(c).Free();
        }

        [UnmanagedCallersOnly(EntryPoint = "fmi3EnterInitializationMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int EnterInitializationMode(IntPtr c, byte toleranceDefined, double tolerance, double startTime, byte stopTimeDefined, double stopTime) =>
            Guard(c, "fmi3EnterInitializationMode", i =>
            {
                i.Start = startTime;
                return Ok;
            });

        [UnmanagedCallersOnly(EntryPoint = "fmi3ExitInitializationMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ExitInitializationMode(IntPtr c) => Guard(c, "fmi3ExitInitializationMode", i =>
        {
            if (!i.Initialised) i.Model.Initialise(i.Start);   // the operating point with the inputs given during initialisation
            i.Initialised = true;
            foreach (var w in i.Model.Warnings) i.Log(Warning, "logStatusWarning", w);
            return Ok;
        });

        [UnmanagedCallersOnly(EntryPoint = "fmi3EnterEventMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int EnterEventMode(IntPtr c) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3Terminate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int Terminate(IntPtr c) => Of(c) == null ? Fatal : Ok;

        [UnmanagedCallersOnly(EntryPoint = "fmi3Reset", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int Reset(IntPtr c) => Guard(c, "fmi3Reset", i =>
        {
            i.Model = Fmi2Exports.LoadModel(i.Resources);
            i.Initialised = false;
            return Ok;
        });

        // ---------------------------------------------------------------- values: the ports are Float64, time is the independent variable

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetFloat64", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetFloat64(IntPtr c, uint* vr, UIntPtr nvr, double* values, UIntPtr nValues) => Guard(c, "fmi3GetFloat64", i =>
        {
            if (!i.Initialised && (ulong)nvr > 0)
            {
                i.Model.Initialise(i.Start);   // an output asked in initialisation mode
                i.Initialised = true;
            }

            for (ulong k = 0; k < (ulong)nvr; k++)
            {
                if (vr[k] == i.TimeReference)
                {
                    values[k] = i.Model.Time;   // absolute: the start time plus the steps taken
                    continue;
                }

                if (!i.Model.Get(vr[k], out double v)) throw new ArgumentException($"there is no value reference {vr[k]}");
                values[k] = v;
            }

            return Ok;
        });

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetFloat64", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetFloat64(IntPtr c, uint* vr, UIntPtr nvr, double* values, UIntPtr nValues) => Guard(c, "fmi3SetFloat64", i =>
        {
            for (ulong k = 0; k < (ulong)nvr; k++)
                if (!i.Model.Set(vr[k], values[k])) throw new ArgumentException($"value reference {vr[k]} cannot be set: not an input, or a parameter out of its range or after the first step");
            return Ok;
        });

        // no variables of the other types: an empty request is fine, any other is an error
        [UnmanagedCallersOnly(EntryPoint = "fmi3GetFloat32", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetFloat32(IntPtr c, uint* vr, UIntPtr nvr, float* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetFloat32", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetFloat32(IntPtr c, uint* vr, UIntPtr nvr, float* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetInt8", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetInt8(IntPtr c, uint* vr, UIntPtr nvr, sbyte* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetInt8", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetInt8(IntPtr c, uint* vr, UIntPtr nvr, sbyte* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetUInt8", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetUInt8(IntPtr c, uint* vr, UIntPtr nvr, byte* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetUInt8", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetUInt8(IntPtr c, uint* vr, UIntPtr nvr, byte* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetInt16", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetInt16(IntPtr c, uint* vr, UIntPtr nvr, short* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetInt16", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetInt16(IntPtr c, uint* vr, UIntPtr nvr, short* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetUInt16", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetUInt16(IntPtr c, uint* vr, UIntPtr nvr, ushort* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetUInt16", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetUInt16(IntPtr c, uint* vr, UIntPtr nvr, ushort* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetInt32", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetInt32(IntPtr c, uint* vr, UIntPtr nvr, int* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetInt32", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetInt32(IntPtr c, uint* vr, UIntPtr nvr, int* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetUInt32", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetUInt32(IntPtr c, uint* vr, UIntPtr nvr, uint* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetUInt32", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetUInt32(IntPtr c, uint* vr, UIntPtr nvr, uint* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetInt64", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetInt64(IntPtr c, uint* vr, UIntPtr nvr, long* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetInt64", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetInt64(IntPtr c, uint* vr, UIntPtr nvr, long* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetUInt64", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetUInt64(IntPtr c, uint* vr, UIntPtr nvr, ulong* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetUInt64", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetUInt64(IntPtr c, uint* vr, UIntPtr nvr, ulong* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetBoolean", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetBoolean(IntPtr c, uint* vr, UIntPtr nvr, byte* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetBoolean", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetBoolean(IntPtr c, uint* vr, UIntPtr nvr, byte* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetString", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetString(IntPtr c, uint* vr, UIntPtr nvr, IntPtr* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetString", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetString(IntPtr c, uint* vr, UIntPtr nvr, IntPtr* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetBinary", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetBinary(IntPtr c, uint* vr, UIntPtr nvr, UIntPtr* sizes, IntPtr* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetBinary", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetBinary(IntPtr c, uint* vr, UIntPtr nvr, UIntPtr* sizes, IntPtr* v, UIntPtr n) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetClock", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetClock(IntPtr c, uint* vr, UIntPtr nvr, byte* v) => (ulong)nvr == 0 ? Ok : Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetClock", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetClock(IntPtr c, uint* vr, UIntPtr nvr, byte* v) => (ulong)nvr == 0 ? Ok : Error;

        // ---------------------------------------------------------------- dependencies: none declared beyond the model structure

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetNumberOfVariableDependencies", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetNumberOfVariableDependencies(IntPtr c, uint vr, UIntPtr* n)
        {
            if (n != null) *n = UIntPtr.Zero;
            return Of(c) == null ? Fatal : Ok;
        }

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetVariableDependencies", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetVariableDependencies(IntPtr c, uint dependent, UIntPtr* elementIndicesOfDependent, uint* independents, UIntPtr* elementIndicesOfIndependents, int* kinds, UIntPtr n) =>
            (ulong)n == 0 ? Ok : Error;

        // ---------------------------------------------------------------- not offered (the description says so)

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetFMUState", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetFmuState(IntPtr c, IntPtr* state) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetFMUState", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetFmuState(IntPtr c, IntPtr state) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3FreeFMUState", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int FreeFmuState(IntPtr c, IntPtr* state) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SerializedFMUStateSize", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SerializedFmuStateSize(IntPtr c, IntPtr state, UIntPtr* size) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SerializeFMUState", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SerializeFmuState(IntPtr c, IntPtr state, byte* serialized, UIntPtr size) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3DeserializeFMUState", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int DeserializeFmuState(IntPtr c, byte* serialized, UIntPtr size, IntPtr* state) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetDirectionalDerivative", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetDirectionalDerivative(IntPtr c, uint* unknowns, UIntPtr nUnknowns, uint* knowns, UIntPtr nKnowns, double* seed, UIntPtr nSeed, double* sensitivity, UIntPtr nSensitivity) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetAdjointDerivative", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetAdjointDerivative(IntPtr c, uint* unknowns, UIntPtr nUnknowns, uint* knowns, UIntPtr nKnowns, double* seed, UIntPtr nSeed, double* sensitivity, UIntPtr nSensitivity) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3EnterConfigurationMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int EnterConfigurationMode(IntPtr c) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3ExitConfigurationMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ExitConfigurationMode(IntPtr c) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetIntervalDecimal", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetIntervalDecimal(IntPtr c, uint* vr, UIntPtr nvr, double* intervals, int* qualifiers) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetIntervalFraction", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetIntervalFraction(IntPtr c, uint* vr, UIntPtr nvr, ulong* counters, ulong* resolutions, int* qualifiers) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetShiftDecimal", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetShiftDecimal(IntPtr c, uint* vr, UIntPtr nvr, double* shifts) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetShiftFraction", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetShiftFraction(IntPtr c, uint* vr, UIntPtr nvr, ulong* counters, ulong* resolutions) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetIntervalDecimal", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetIntervalDecimal(IntPtr c, uint* vr, UIntPtr nvr, double* intervals) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetIntervalFraction", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetIntervalFraction(IntPtr c, uint* vr, UIntPtr nvr, ulong* counters, ulong* resolutions) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetShiftDecimal", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetShiftDecimal(IntPtr c, uint* vr, UIntPtr nvr, double* shifts) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetShiftFraction", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetShiftFraction(IntPtr c, uint* vr, UIntPtr nvr, ulong* counters, ulong* resolutions) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3EvaluateDiscreteStates", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int EvaluateDiscreteStates(IntPtr c) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3UpdateDiscreteStates", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int UpdateDiscreteStates(IntPtr c, byte* discreteStatesNeedUpdate, byte* terminateSimulation, byte* nominalsChanged, byte* valuesChanged, byte* nextEventTimeDefined, double* nextEventTime) => Error;

        // model exchange (not offered)
        [UnmanagedCallersOnly(EntryPoint = "fmi3EnterContinuousTimeMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int EnterContinuousTimeMode(IntPtr c) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3CompletedIntegratorStep", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int CompletedIntegratorStep(IntPtr c, byte noSetFmuStatePriorToCurrentPoint, byte* enterEventMode, byte* terminateSimulation) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetTime", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetTime(IntPtr c, double time) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3SetContinuousStates", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetContinuousStates(IntPtr c, double* states, UIntPtr n) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetContinuousStateDerivatives", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetContinuousStateDerivatives(IntPtr c, double* derivatives, UIntPtr n) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetEventIndicators", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetEventIndicators(IntPtr c, double* indicators, UIntPtr n) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetContinuousStates", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetContinuousStates(IntPtr c, double* states, UIntPtr n) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetNominalsOfContinuousStates", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetNominalsOfContinuousStates(IntPtr c, double* nominals, UIntPtr n) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetNumberOfEventIndicators", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetNumberOfEventIndicators(IntPtr c, UIntPtr* n)
        {
            if (n != null) *n = UIntPtr.Zero;
            return Ok;
        }

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetNumberOfContinuousStates", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetNumberOfContinuousStates(IntPtr c, UIntPtr* n)
        {
            if (n != null) *n = UIntPtr.Zero;
            return Ok;
        }

        // ---------------------------------------------------------------- co-simulation

        [UnmanagedCallersOnly(EntryPoint = "fmi3EnterStepMode", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int EnterStepMode(IntPtr c) => Of(c) == null ? Fatal : Ok;

        [UnmanagedCallersOnly(EntryPoint = "fmi3GetOutputDerivatives", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int GetOutputDerivatives(IntPtr c, uint* vr, UIntPtr nvr, int* orders, double* values, UIntPtr nValues) => Error;

        [UnmanagedCallersOnly(EntryPoint = "fmi3DoStep", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int DoStep(IntPtr c, double currentCommunicationPoint, double communicationStepSize, byte noSetFmuStatePriorToCurrentPoint,
            byte* eventHandlingNeeded, byte* terminateSimulation, byte* earlyReturn, double* lastSuccessfulTime) =>
            Guard(c, "fmi3DoStep", i =>
            {
                if (!i.Initialised) throw new InvalidOperationException("a step was asked before the initialisation");
                i.Model.DoStep(communicationStepSize);
                if (eventHandlingNeeded != null) *eventHandlingNeeded = 0;
                if (terminateSimulation != null) *terminateSimulation = 0;
                if (earlyReturn != null) *earlyReturn = 0;
                if (lastSuccessfulTime != null) *lastSuccessfulTime = currentCommunicationPoint + communicationStepSize;
                return Ok;
            });

        // scheduled execution (not offered)
        [UnmanagedCallersOnly(EntryPoint = "fmi3ActivateModelPartition", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ActivateModelPartition(IntPtr c, uint clockReference, double activationTime) => Error;
    }
}
