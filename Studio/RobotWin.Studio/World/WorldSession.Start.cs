using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// The start of a run, in three parts: what the window has to say of it is taken (<see cref="Prepare"/>), the run is built
    /// (<see cref="Starting.Build"/>: the circuit, the boards, the bodies, liquids and cables come to rest; from a few
    /// milliseconds to some seconds), and it begins (<see cref="Begin"/>). [baslat-arkada] For the page the middle part is done
    /// beside the window, which goes on drawing. Nobody else knows of the run until it begins, so nothing is held for it; the
    /// document may change meanwhile, and the page then gives the start up and makes another.
    /// </summary>
    public sealed partial class WorldSession
    {
        /// <summary>[perf] Where the last start went, step by step (ms), for --bench and the event log.</summary>
        public string LastStartProfile { get; private set; } = string.Empty;

        /// <summary>[baslat-arkada] How often the last run's build asked for a shape that had not been taken for it.</summary>
        internal int ShapesAskedLate { get; private set; }

        private Starting? _starting;   // [baslat-arkada] the start under way that is still wanted

        /// <summary>A run being made, from the asking to its first step.</summary>
        private sealed class Starting
        {
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private WorldRunner? _run;

            public Starting(WorldDocument world, IWorldGeometry geometry)
            {
                World = world;
                Geometry = geometry;
            }

            public WorldDocument World { get; }
            public IWorldGeometry Geometry { get; }
            public RunnerOptions? Options { get; set; }
            public List<(string Name, double Ms)> Steps { get; } = new List<(string, double)>();

            /// <summary>Why the world's circuit could not be built.</summary>
            public ApiException? Error { get; private set; }

            public void Mark(string step)
            {
                Steps.Add((step, _clock.Elapsed.TotalMilliseconds));
                _clock.Restart();
            }

            public void Build()
            {
                try
                {
                    _run = new WorldRunner(World, Options, Geometry);
                }
                catch (ApiException ex)
                {
                    Error = ex;
                    return;
                }

                // [basta-topla] One full pass of the collector now, before the run's first step, the large objects moved together
                // too: what opening the world and building its physics left behind goes. Left to itself the collector found the
                // heap too full of holes some seconds into the run (30 MB of them among a car's 125 MB of large objects, where
                // the loading's buffers had been) and took a full pass with every thread stopped, moving the heap: 85 to 97 ms,
                // the longest stop of a drive, in five runs of six. After a pass made here the full passes of a run are made in
                // the background.
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                Mark("bellek");
            }

            /// <summary>The run built, from here on its taker's.</summary>
            public WorldRunner? Take()
            {
                var run = _run;
                _run = null;
                return run;
            }
        }

        /// <summary>
        /// Builds the world's run with the shapes and plug places the scene draws, and starts it; false with why when its circuit
        /// cannot be built. <paramref name="beside"/>: built on another thread as <see cref="StartBeside"/> does, waited for here.
        /// </summary>
        public bool Start(WorldDocument world, IWorldGeometry geometry, out string message, bool beside = false)
        {
            using var gate = SimThread.Hold();
            var start = Prepare(world, geometry, beside);
            if (beside) Task.Run(start.Build).GetAwaiter().GetResult();
            else start.Build();
            return Begin(start, out message);
        }

        /// <summary>
        /// [baslat-arkada] <see cref="Start"/> with the window going on while the run is built. Whether it runs, and why not;
        /// neither when the start was given up meanwhile (<see cref="Stop"/>). Called on the UI thread, which it comes back to:
        /// <paramref name="began"/> is done there as the run begins, before its first step.
        /// </summary>
        public async Task<(bool Runs, string? Why)> StartBeside(WorldDocument world, IWorldGeometry geometry, Action? began = null)
        {
            Starting start;
            using (SimThread.Hold()) _starting = start = Prepare(world, geometry, true);
            try
            {
                await Task.Run(start.Build);
            }
            catch
            {
                if (_starting != start) return (false, null);   // the document changed under a build that was given up for it
                _starting = null;
                throw;
            }

            using var gate = SimThread.Hold();
            if (_starting != start)
            {
                Drop(start);
                return (false, null);
            }

            _starting = null;
            if (!Begin(start, out string why)) return (false, why);
            began?.Invoke();
            return (true, null);
        }

        /// <summary>[baslat-arkada] The start under way is not wanted any more: what is being built goes when it is done.</summary>
        public void GiveUpStart() => _starting = null;

        /// <summary>What the run is built from, as the window has it now; the last run ends.</summary>
        private Starting Prepare(WorldDocument world, IWorldGeometry geometry, bool beside)
        {
            Stop();
            Log.Clear();
            _serial.Clear();
            _serialSource = string.Empty;
            SerialTotal = 0;
            ResetEvents();
            ProbeReset();   // [unified-timeline]
            ClearFaults();   // [u8]
            world = world.ForRun();   // [active] [empty] switched-off objects (and what rides on them) are not in the run
            World = world;
            var start = new Starting(world, beside ? new CapturedGeometry(world, geometry) : geometry);
            if (beside) start.Mark("biçimler");
            PrepareSdk(world);   // [sdk] World/WorldSession.Sdk.cs: plugins, scripts
            if (world.Sdk.Scripts.Count > 0) start.Mark("betikler");
            start.Options = OptionsOf(world, start.Mark);
            return start;
        }

        /// <summary>The run that was built becomes the session's and goes; false with why when it could not be built.</summary>
        private bool Begin(Starting start, out string message)
        {
            if (start.Error is { } error)
            {
                message = error.Turkish is { } said ? Lang.T(said) : Lang.Of(error);
                return false;
            }

            var run = _run = start.Take()!;
            start.Mark("başlangıç");
            run.SerialWritten += OnSerial;
            run.AfterSlice += OnSliced;
            run.Samples = () => _rosLink != null || Sliced != null;
            TakeEvents();
            FollowBoards();   // World/WorldSession.Code.cs: their states, the debugger
            // [flex] each flexible body and the substep its pieces need (a finer beam costs more steps)
            if (Engine is { } engine)
                foreach (var o in start.World.Objects)
                    if (engine.View.FlexPiecesLocal(o.Id) is { } pieces)
                        AddLog(new SimLogEntry(0, o.Name, string.Format(System.Globalization.CultureInfo.CurrentCulture,
                            Lang.T("Esnek gövde: {0} parça; fizik alt adımı {1:0.###} ms"), pieces.Count, engine.Telemetry.Step.MaxSubstep * 1000), AnalogEventKind.StateChange));
            SensingBegins();   // [sense] World/WorldSession.Sense.cs
            AttachRos();   // [ros] a connection made before the run: its link to this physics
            IndexHeat();
            start.Mark("oturum");
            ShapesAskedLate = (start.Geometry as CapturedGeometry)?.AskedLate ?? 0;
            LastStartProfile = string.Join(" · ", start.Steps.Select(s => $"{s.Name} {s.Ms:0}" + (s.Name == "kablolar" && Engine?.Telemetry.CableStart is var (exits, routes, laying, relaxing)
                ? $" [çıkış {exits:0} · yol {routes:0} · serme {laying:0} · gevşetme {relaxing:0}]" : string.Empty))) + " ms";
            EngineWarmUp.End();   // [akicilik-olcum]
            State = SimState.Running;
            _wall.Restart();
            _lastWall = 0;
            Perf.Solvers = this;   // [perf] the performance indicator shows this run's solvers
            _threaded = SimThread.Enabled;
            if (Physics is { } steps) steps.HoldBetween = _threaded ? () => SimThread.UiWaiting : null;   // [uc-serit] a frame that wants to look finds a whole step
            _framesShown = 0;
            RestartClock();
            if (_threaded) SimThread.Add(this);
            message = string.Empty;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>A run that was built and is not wanted any more goes as one that ends does.</summary>
        private void Drop(Starting start)
        {
            if (start.Take() is not { } run) return;
            run.Dispose();
            if (run.FlashChanged) FlashKept?.Invoke();
        }
    }
}
