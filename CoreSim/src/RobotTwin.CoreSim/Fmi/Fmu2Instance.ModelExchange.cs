using System;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>
    /// [fmi-me] An FMI 2.0 model-exchange FMU solved by our own integrator (<see cref="ModelExchangeSolver"/>, shared with
    /// FMI 3.0): this side gives it the fmi2 functions.
    /// </summary>
    public sealed partial class Fmu2Instance : IModelExchangeModel
    {
        private const int Fmi2ModelExchange = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct EventInfo
        {
            public int NewDiscreteStatesNeeded;
            public int TerminateSimulation;
            public int NominalsOfContinuousStatesChanged;
            public int ValuesOfContinuousStatesChanged;
            public int NextEventTimeDefined;
            public double NextEventTime;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SetTimeFn(IntPtr c, double time);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ArrayFn(IntPtr c, [In, Out] double[] values, UIntPtr n);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NewDiscreteStatesFn(IntPtr c, ref EventInfo info);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CompletedIntegratorStepFn(IntPtr c, int noSetFmuStatePriorToCurrentPoint, out int enterEventMode, out int terminateSimulation);

        private SetTimeFn? _setTime;
        private ArrayFn? _setStates, _getStates, _getDerivatives, _getIndicators, _getNominals;
        private Simple? _enterEventMode, _enterContinuous;
        private NewDiscreteStatesFn? _newDiscreteStates;
        private CompletedIntegratorStepFn? _completedStep;
        private ModelExchangeSolver? _solver;

        /// <summary>[fmi-me] Run by our integrator (model exchange) rather than the FMU's own solver.</summary>
        public bool ModelExchange { get; }

        /// <summary>[fmi-me] The integrator's tolerances (relative; absolute, times each state's nominal value).</summary>
        public double RelativeTolerance { get; set; } = 1e-6;

        public double AbsoluteTolerance { get; set; } = 1e-8;

        /// <summary>[fmi-me] Integrator steps taken and rejected, and the events handled.</summary>
        public long IntegratorSteps => _solver?.IntegratorSteps ?? 0;

        public long RejectedSteps => _solver?.RejectedSteps ?? 0;

        public long StateEvents => _solver?.StateEvents ?? 0;

        public long TimeEvents => _solver?.TimeEvents ?? 0;

        /// <summary>[fmi-me] The continuous states now (a copy).</summary>
        public double[] States => _solver?.States ?? Array.Empty<double>();

        private void BindModelExchange(Func<string, IntPtr> find)
        {
            T Bind<T>(string name) where T : Delegate
            {
                IntPtr p = find(name);
                if (p == IntPtr.Zero) throw new InvalidOperationException($"FMU ikilisinde {name} yok (FMI 2.0 model değişimi arabirimi eksik).");
                return Marshal.GetDelegateForFunctionPointer<T>(p);
            }

            _setTime = Bind<SetTimeFn>("fmi2SetTime");
            _setStates = Bind<ArrayFn>("fmi2SetContinuousStates");
            _getStates = Bind<ArrayFn>("fmi2GetContinuousStates");
            _getDerivatives = Bind<ArrayFn>("fmi2GetDerivatives");
            _getIndicators = Bind<ArrayFn>("fmi2GetEventIndicators");
            _enterEventMode = Bind<Simple>("fmi2EnterEventMode");
            _enterContinuous = Bind<Simple>("fmi2EnterContinuousTimeMode");
            _newDiscreteStates = Bind<NewDiscreteStatesFn>("fmi2NewDiscreteStates");
            _completedStep = Bind<CompletedIntegratorStepFn>("fmi2CompletedIntegratorStep");
            IntPtr nominals = find("fmi2GetNominalsOfContinuousStates");
            _getNominals = nominals == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<ArrayFn>(nominals);
        }

        /// <summary>After initialisation: the first event iteration, continuous-time mode, the states and indicators read.</summary>
        private void StartContinuous()
        {
            _solver = new ModelExchangeSolver(this) { RelativeTolerance = RelativeTolerance, AbsoluteTolerance = AbsoluteTolerance };
            _solver.Start(Description.ContinuousStates, Description.EventIndicators);
        }

        private void IntegrateTo(double end)
        {
            _solver!.RelativeTolerance = RelativeTolerance;
            _solver.AbsoluteTolerance = AbsoluteTolerance;
            _solver.IntegrateTo(Time, end);
            Time = end;
        }

        string IModelExchangeModel.Name => Description.ModelName;

        bool IModelExchangeModel.NeedsCompletedIntegratorStep => !Description.CompletedIntegratorStepNotNeeded;

        void IModelExchangeModel.SetTime(double time) => Check(_setTime!(_component, time), "fmi2SetTime");

        void IModelExchangeModel.SetStates(double[] x) => Check(_setStates!(_component, x, (UIntPtr)x.Length), "fmi2SetContinuousStates");

        void IModelExchangeModel.GetStates(double[] x) => Check(_getStates!(_component, x, (UIntPtr)x.Length), "fmi2GetContinuousStates");

        void IModelExchangeModel.GetDerivatives(double[] dx) => Check(_getDerivatives!(_component, dx, (UIntPtr)dx.Length), "fmi2GetDerivatives");

        void IModelExchangeModel.GetIndicators(double[] z) => Check(_getIndicators!(_component, z, (UIntPtr)z.Length), "fmi2GetEventIndicators");

        bool IModelExchangeModel.GetNominals(double[] nominal) => _getNominals != null && _getNominals(_component, nominal, (UIntPtr)nominal.Length) <= 1;

        void IModelExchangeModel.EnterEventMode() => Check(_enterEventMode!(_component), "fmi2EnterEventMode");

        void IModelExchangeModel.EnterContinuousTimeMode() => Check(_enterContinuous!(_component), "fmi2EnterContinuousTimeMode");

        (bool NeedsMore, bool Terminate, bool NextEventDefined, double NextEvent) IModelExchangeModel.UpdateDiscreteStates()
        {
            var info = default(EventInfo);
            Check(_newDiscreteStates!(_component, ref info), "fmi2NewDiscreteStates");
            return (info.NewDiscreteStatesNeeded != 0, info.TerminateSimulation != 0, info.NextEventTimeDefined != 0, info.NextEventTime);
        }

        (bool EnterEventMode, bool Terminate) IModelExchangeModel.CompletedIntegratorStep()
        {
            Check(_completedStep!(_component, 1, out int enterEvent, out int terminate), "fmi2CompletedIntegratorStep");
            return (enterEvent != 0, terminate != 0);
        }
    }
}
