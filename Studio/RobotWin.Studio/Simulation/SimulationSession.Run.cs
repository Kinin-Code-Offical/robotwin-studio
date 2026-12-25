using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Mechanics;
using RobotWin.Studio.Firmware;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// The run of a project's circuit. [devre-kosucu] The run itself is the core's <see cref="CircuitRunner"/>, or its
    /// <see cref="VehicleRunner"/> for a project with a robot car or a drone: the ones the API, Python, MCP and the analyses use, with
    /// the circuit, the boards and what is on their buses, the vehicle and its sensors set up in one place and advanced by the same
    /// slices. Here is what only a window needs: the wall clock's pace on the simulation thread, the probes at every solver step, the
    /// log, sounds, the debugger.
    /// </summary>
    public sealed partial class SimulationSession
    {
        private SimRunner? _run;
        private List<FirmwareCoSimulation> _firmware = new List<FirmwareCoSimulation>();
        private List<IEsp32Board> _esp32 = new List<IEsp32Board>();

        public CompiledCircuit? Compiled => _run?.Compiled;
        public AnalogSimulator? Simulator => _run?.Simulator;

        /// <summary>Rigid-body world the circuit drives (robot or drone), when the project has an assembly.</summary>
        public MechatronicSystem? Mechanics => (_run as VehicleRunner)?.Mechanics;

        /// <summary>The Uno and Nano boards that run a program.</summary>
        public IReadOnlyList<FirmwareCoSimulation> Firmware => _firmware;

        /// <summary>The ESP32, Pico and STM32 boards that run a program.</summary>
        public IReadOnlyList<IEsp32Board> Esp32Boards => _esp32;

        /// <summary>Protocol models of I²C modules on a running board's bus (by module RefDes).</summary>
        public II2cDevice? I2cDeviceOf(string refDes) => _run?.I2cDevice(refDes);

        /// <summary>[devre-kosucu] The run's own objects, for the check that it is the one a run without a window makes (--run-parity).</summary>
        internal SimRunner? Run => _run;

        // ================================================================ start / stop

        private bool _building, _givenUp;   // sketches are being built for a start; it is not wanted any more

        /// <summary>
        /// [k17] <see cref="Start"/> once the boards' sketches that have no build yet are built, off the window's thread, with the
        /// progress in the status bar. False when it does not run (or was given up meanwhile: <see cref="Stop"/>).
        /// </summary>
        public async Task<bool> StartBuilt()
        {
            if (_building) return false;
            if (IsActive) Stop();
            if (Unbuilt() is not { Count: > 0 } unbuilt) return Start();
            // [trust] asked before the files' code reaches a compiler; the start then has the answer
            if (!Confirmed()) return false;
            (_building, _givenUp) = (true, false);
            try
            {
                for (int k = 0; k < unbuilt.Count && !_givenUp; k++)
                {
                    _workspace.Status = $"Çizim derleniyor: {unbuilt[k].Where} ({k + 1}/{unbuilt.Count})…";
                    await Task.Run(unbuilt[k].Build);
                }
            }
            finally
            {
                _building = false;
            }

            return !_givenUp && Start();
        }

        /// <summary><see cref="StartBuilt"/> for a command that has nothing to do after it.</summary>
        public async void Begin() => await StartBuilt();

        private List<(string Where, Action Build)> Unbuilt()
        {
            var list = new List<(string, Action)>();
            foreach (var part in Variants.Active(_workspace.Schematic).Parts)
                if (_workspace.Library.Find(part.PartId) is { Symbol: SymbolKind.Board } board && RunBuilds.Unbuilt(board, part.Parameters, _workspace.Project.FirmwareFor(part.RefDes)) is { } build)
                    list.Add((part.RefDes, build));
            return list;
        }

        /// <summary>[trust] Code from a file that came from elsewhere runs only once the user trusts it.</summary>
        private bool Confirmed()
        {
            if (CodeTrust.Confirm(null, _workspace.FilePath, CodeTrust.CodeIn(_workspace.Schematic)))
            {
                CodeTrust.BeforeRun(_workspace.FilePath);   // [isolation] an untrusted file's sketches never run unsandboxed
                return true;
            }

            _workspace.Status = "Simülasyon başlamadı: dosyadaki kod onaylanmadı";
            return false;
        }

        public bool Start()
        {
            if (!Confirmed()) return false;   // (asked before the gate)
            using var gate = SimThread.Hold();
            Stop();
            Log.Clear();
            _serial.Clear();
            SerialTotal = 0;
            var schematic = _workspace.Schematic;
            var settings = AppSettings.Current;
            AmbientC = schematic.Assembly is { Arena: "custom", World: { } world } ? world.AmbientC : settings.AmbientTempC;
            _fitted = Variants.Active(schematic);
            string? noVehicle = null;
            try
            {
                _run = Build(schematic, out noVehicle);
            }
            catch (AnalogSimulationException ex)
            {
                Fail(Told.Of(ex).Turkish);
                return false;
            }
            catch (ApiException ex)
            {
                Fail(Lang.Of(ex));
                return false;
            }

            ReplayTime = double.NaN;
            Stress.Clear();
            _lastStressSample = double.NegativeInfinity;
            Scope.ResetAcquisition();
            BurnTimes.Clear();
            _trajectory.Clear();
            _lastPose = double.NegativeInfinity;
            _message = string.Empty;
            StoppedByFailure = false;
            _run.SerialWritten += OnSerial;
            _run.Substepped += SampleProbes;
            _run.AfterSlice += OnSliced;
            FollowBoards();
            foreach (var probe in Probes) probe.Clear();
            RebindProbes();
            if (Mechanics is { } m)
                AddLog(new SimLogEntry(0, "montaj", $"{(schematic.Assembly!.Kind == VehicleKind.Quadcopter ? "Quadcopter" : "Robot araba")} · {m.TotalMass * 1000:F0} g · {m.Arena.Name}", AnalogEventKind.StateChange));
            if (noVehicle != null) AddLog(new SimLogEntry(0, "montaj", "Mekanik model kurulamadı: " + noVehicle, AnalogEventKind.Warning));
            TakeEvents();   // what the building said

            State = SimState.Running;
            _wall.Restart();
            _lastWall = 0;
            _threaded = SimThread.Enabled;
            RestartClock();
            Hook(true);
            SampleProbes(0);
            if (_threaded) SimThread.Add(this);
            Updated?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>The project's run; its circuit alone where the vehicle cannot be built (<paramref name="noVehicle"/>: why).</summary>
        private SimRunner Build(Schematic schematic, out string? noVehicle)
        {
            noVehicle = null;
            RunnerOptions Options()
            {
                var o = RunBuilds.Options(_workspace.Library, AddLog, () => Time);
                o.StartAtRest = AppSettings.Current.StartAtRest;
                o.AmbientC = AmbientC;
                o.Fast = _fast;
                o.Instruments = AttachInstruments;
                return o;
            }

            if (schematic.Assembly is { } assembly && assembly.Kind != VehicleKind.None)
            {
                try
                {
                    return new VehicleRunner(schematic, _workspace.Project, Options());
                }
                catch (Exception ex) when (ex is not (AnalogSimulationException or ApiException))
                {
                    noVehicle = Told.Of(ex).Turkish;
                }
            }

            return new CircuitRunner(schematic, _workspace.Project, Options(), AmbientC);
        }

        /// <summary>The boards that run a program, theirs and the debugger's.</summary>
        private void FollowBoards()
        {
            foreach (var board in _run!.Boards)
            {
                string key = "p:" + board.RefDes;
                if (board.Avr is { } avr)
                {
                    _firmware.Add(avr);
                    FirmwareDebugger.Register(this, key, board.RefDes, avr, board.Program!, () => Time, Resume);   // [debug]
                }
                else if (board.Esp32 is { } esp)
                {
                    _esp32.Add(esp);
                    if (esp is Esp32CoSimulation fast) FirmwareDebugger.RegisterFast(this, key, board.RefDes, fast, board.Program!, () => Time, Resume);   // [d8-7]
                    else if (esp is Esp32EmulatedBoard chip)
                    {
                        FirmwareDebugger.RegisterChip(this, key, board.RefDes, chip, () => Time, Resume);   // [d8-9]
                        AddLog(new SimLogEntry(0, board.RefDes, Esp32Parts.HardwareModeRunning, AnalogEventKind.StateChange));
                    }
                }
            }
        }

        public void Pause()
        {
            using var gate = SimThread.Hold();
            if (State != SimState.Running) return;
            State = SimState.Paused;
            Hook(false);
            _sounds.Silence();
        }

        public void Resume()
        {
            using var gate = SimThread.Hold();
            if (State != SimState.Paused) return;
            StoppedByFailure = false;
            FirmwareDebugger.ReleaseHalts(this);   // [debug] a program stopped at a breakpoint goes on too
            State = SimState.Running;
            _wall.Restart();
            _lastWall = 0;
            RestartClock();
            Hook(true);
            if (_threaded) SimThread.Add(this);
        }

        public void Stop()
        {
            using var gate = SimThread.Hold();
            _givenUp = true;
            EndRun();
            State = SimState.Stopped;
            Updated?.Invoke(this, EventArgs.Empty);
        }

        private void EndRun()
        {
            SimThread.Remove(this);
            Hook(false);
            FirmwareDebugger.Unregister(this);   // [debug]
            _sounds.Reset();
            // (new lists: a page may be going through the old ones)
            _firmware = new List<FirmwareCoSimulation>();
            _esp32 = new List<IEsp32Board>();
            ProbeMeter = null;
            Array.Clear(_scopeLoads, 0, _scopeLoads.Length);
            if (_run is not { } run) return;
            _run = null;
            run.SerialWritten -= OnSerial;
            run.Substepped -= SampleProbes;
            run.AfterSlice -= OnSliced;
            run.Dispose();
        }

        /// <summary>The run cannot be built, or its solver gave up: it ends, and the status says why.</summary>
        private void Fail(string message, bool logged = false)
        {
            if (!logged) AddLog(new SimLogEntry(Time, "çözücü", message, AnalogEventKind.Failure));
            EndRun();
            _message = message;
            State = SimState.Stopped;
            Updated?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Advances by a fixed interval (used by the step button and tests).</summary>
        public void StepOnce(double seconds = 1e-3)
        {
            using var gate = SimThread.Hold();
            if (Simulator == null && !Start()) return;
            if (State == SimState.Running) Pause();
            Advance(seconds, double.PositiveInfinity);
            FlushFromThread();
            Updated?.Invoke(this, EventArgs.Empty);
            OnPropertyChanged(nameof(StatusText));
        }

        private void Hook(bool on)
        {
            if (on && !_hooked)
            {
                CompositionTarget.Rendering += OnFrame;
                _hooked = true;
            }
            else if (!on && _hooked)
            {
                CompositionTarget.Rendering -= OnFrame;
                _hooked = false;
            }
        }

        // ================================================================ [perf] the simulation thread (Simulation/SimThread.cs)

        private bool _threaded;                          // this run advances on the simulation thread
        private double _owed;                            // simulated seconds it is behind the wall clock (simulation thread)
        private double _threadWall;                      // wall clock at its last turn
        private double _frameWall, _frameSim;            // wall clock and simulated time at the last frame (UI)
        private object? _haltedOnThread;   // a program stopped at a breakpoint there (an MCU or [d8-7] a sketch built for this computer); the UI pauses and shows it
        private bool _stopOnThread;                      // a part failed there with "pause on failure" on, or the solver gave up
        private int _faultsSeen;                         // the run's failures already looked at (whoever advances it)
        private readonly List<SimLogEntry> _logFromThread = new List<SimLogEntry>();   // the log lines written off the UI's thread, for the UI
        private readonly object _logGate = new object();
        private readonly System.Text.StringBuilder _serialFromThread = new System.Text.StringBuilder();   // serial text it received

        private void RestartClock()
        {
            _owed = 0;
            _threadWall = _frameWall = _wall.Elapsed.TotalSeconds;
            _frameSim = Time;
            _haltedOnThread = null;
            _stopOnThread = false;
        }

        /// <summary>A log line from wherever the run is advancing: off the UI's thread (a build that ended too) it waits for the next frame.</summary>
        private void AddLog(SimLogEntry entry)
        {
            if (SimThread.OnSimThread || Task.CurrentId != null)
            {
                lock (_logGate) _logFromThread.Add(entry);
            }
            else Log.Add(entry);
        }

        /// <summary>What the simulation thread left for the UI: log lines and serial text (UI thread, gate held).</summary>
        private void FlushFromThread()
        {
            lock (_logGate)
            {
                foreach (var entry in _logFromThread) Log.Add(entry);
                _logFromThread.Clear();
            }

            if (_serialFromThread.Length == 0) return;
            string text = _serialFromThread.ToString();
            _serialFromThread.Clear();
            SerialReceived?.Invoke(this, text);
        }

        /// <summary>
        /// The run's slice at the pace it is shown at: a whole one, so that it goes through the same states whatever the clock and the frames
        /// were, and the same as a run without a window; in slow motion, where a whole one takes a while to see, a part of it.
        /// </summary>
        private double Piece => Math.Min(_run!.Slice, Math.Max(1e-5, Speed * 1e-3));

        bool ISimThreadWork.AdvanceOnSimThread(double maxWall)
        {
            if (!_threaded || State != SimState.Running || Simulator == null || _haltedOnThread != null || _stopOnThread) return false;
            double now = _wall.Elapsed.TotalSeconds, piece = Piece;
            // Never more than 50 ms of the wall clock behind: a circuit the computer cannot keep up with runs as fast as it can.
            _owed = Math.Min(_owed + (now - _threadWall) * Speed, Math.Max(0.05 * Speed, piece));
            _threadWall = now;
            if (_owed < piece) return false;
            _owed -= Advance(Math.Floor(_owed / piece) * piece, piece, Stopwatch.GetTimestamp(), maxWall);
            return _owed >= piece && _haltedOnThread == null && !_stopOnThread;
        }

        void ISimThreadWork.FailedOnSimThread(Exception error)
        {
            Fail("Simülasyon durdu: " + Told.Of(error).Turkish);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();   // recorded like any other error
        }

        /// <summary>One frame of a window, for a check that has none.</summary>
        internal void Frame() => OnFrame(null, EventArgs.Empty);

        /// <summary>It stands where a part failed ("pause on failure").</summary>
        internal bool StoppedByFailure { get; private set; }

        private void OnFrame(object? sender, EventArgs e)
        {
            // [perf] A frame handler runs beside the simulation thread: hold it off while this one reads the run.
            using var gate = SimThread.Hold();
            if (State != SimState.Running || Simulator == null) return;
            if (_threaded)
            {
                FlushFromThread();
                TakeEvents();
                if (State != SimState.Running) return;   // the solver gave up
                if (_haltedOnThread is { } halted)
                {
                    _haltedOnThread = null;
                    Pause();
                    FirmwareDebugger.OnHalted(halted);
                }
                else if (_stopOnThread)
                {
                    _stopOnThread = false;
                    Pause();
                }

                double wallNow = _wall.Elapsed.TotalSeconds, sim = Time;
                if (wallNow - _frameWall >= 0.02)
                {
                    _realtimeFactor = 0.85 * _realtimeFactor + 0.15 * ((sim - _frameSim) / (wallNow - _frameWall));
                    _frameWall = wallNow;
                    _frameSim = sim;
                }

                SimThread.Kick();
                FrameEnd();
                return;
            }

            double now = _wall.Elapsed.TotalSeconds;
            double wallDt = Math.Min(0.05, now - _lastWall);
            _lastWall = now;
            if (wallDt <= 0) return;

            double done;
            using (Perf.Measure("devre")) done = Advance(wallDt * Speed, Piece, Stopwatch.GetTimestamp(), UiHeadroom.SimulationBudget(0.022));   // room for the rest of the UI
            _realtimeFactor = 0.85 * _realtimeFactor + 0.15 * (done / wallDt);
            FlushFromThread();
            FrameEnd();
        }

        private void FrameEnd()
        {
            Updated?.Invoke(this, EventArgs.Empty);
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(Time));
            if (Compiled != null && State == SimState.Running) _sounds.Update(Compiled.Circuit.Devices, Speed);
        }

        private readonly Audio.SimSounds _sounds = new Audio.SimSounds("sch:");

        // What ends a piece of the run (AfterSlice): since when it has been advancing, how long it may
        private long _pieceSince;
        private double _pieceWall;
        private bool _pieceEnds;
        private Func<bool>? _afterSlice;

        /// <summary>
        /// Simulates up to <paramref name="seconds"/>, in pieces of <paramref name="piece"/> where that is shorter than the run's own slice;
        /// returns the simulated time actually covered. On the simulation thread the UI does what only it may (the log, the debugger,
        /// pausing) at its next frame.
        /// </summary>
        private double Advance(double seconds, double piece, long since = 0, double maxWall = double.PositiveInfinity)
        {
            if (_run is not { Simulator: not null } run) return 0;
            bool onThread = SimThread.OnSimThread;
            _pieceSince = since;
            _pieceWall = maxWall;
            _pieceEnds = false;
            _faultsSeen = run.Faults.Count;
            _afterSlice ??= AfterSlice;
            double covered = 0;
            if (piece >= run.Slice) covered = run.Step(seconds, _afterSlice);
            else
                while (!_pieceEnds && covered < seconds - 1e-15)
                {
                    double dt = Math.Min(piece, seconds - covered), ran = run.Step(dt, _afterSlice);
                    covered += ran;
                    if (ran < dt - 1e-15) break;   // a breakpoint, or the solver gave up
                }

            if (onThread)
            {
                _haltedOnThread = run.StoppedProgram;
                if (run.Halted) _stopOnThread = true;
                return covered;
            }

            TakeEvents();
            if (run.StoppedProgram is { } halted)
            {
                Pause();
                FirmwareDebugger.OnHalted(halted);
            }

            return covered;
        }

        /// <summary>After each slice of the run: whether the piece ends here.</summary>
        private bool AfterSlice() => _pieceEnds = EndsHere();

        private bool EndsHere()
        {
            if (_run!.Faults.Count != _faultsSeen)
            {
                _faultsSeen = _run.Faults.Count;
                if (AppSettings.Current.PauseOnFailure)   // something failed and the run pauses at it: the UI says it and pauses
                {
                    if (SimThread.OnSimThread) _stopOnThread = true;
                    return true;
                }
            }

            if (SimThread.OnSimThread && SimThread.UiWaiting) return true;
            return (Stopwatch.GetTimestamp() - _pieceSince) / (double)Stopwatch.Frequency > _pieceWall;
        }

        /// <summary>After each slice, on the thread that steps the run.</summary>
        private void OnSliced(double dt)
        {
            if (Time - _lastStressSample >= 2e-3 || Time < _lastStressSample)
            {
                Stress.Sample(Simulator!.Circuit, Time, AmbientC);
                _lastStressSample = Time;
            }

            if (Mechanics != null) SamplePose();
        }

        // ================================================================ what the run says

        /// <summary>The run's events since the last look, in the log (UI thread, the run held).</summary>
        private void TakeEvents()
        {
            if (_run is not { } run) return;
            string? gaveUp = null;
            if (run.PendingEvents > 0)
                foreach (var e in run.DrainEvents())
                {
                    // a board without a program: where its program is written, which the engine does not know
                    string text = e.Code == EventCodes.FirmwareMissing ? Lang.T(e.Message.TrimEnd('.') + ": Kod sayfasından yazıp yükleyin.") : World.WorldSession.TextOf(e);
                    var kind = e.Kind == RunnerEventKind.Failure ? AnalogEventKind.Failure : e.Kind == RunnerEventKind.Warning ? AnalogEventKind.Warning : AnalogEventKind.StateChange;
                    var entry = new SimLogEntry(e.Time, e.Source == ProbeMeterId ? "Multimetre" : e.Source, text, kind);
                    AddLog(entry);
                    if (Log.Count > 500) Log.RemoveAt(0);
                    if (e.Kind != RunnerEventKind.Failure) continue;
                    if (e.Code == EventCodes.SolverStopped)
                    {
                        gaveUp = text;
                        continue;
                    }

                    if (e.OfCircuit)
                    {
                        if (PartOfDevice(e.ObjectId) is { } part) BurnTimes[part] = _wallClock.Elapsed.TotalSeconds;
                        _sounds.OnEvent(AnalogEventKind.Failure, e.ObjectId, e.Message, Simulator?.Circuit.Devices.FirstOrDefault(d => d.Id == e.ObjectId));
                    }

                    Failure?.Invoke(this, entry);
                    if (!AppSettings.Current.PauseOnFailure) continue;
                    StoppedByFailure = true;
                    if (State == SimState.Running) Pause();
                }

            if (gaveUp != null) Fail(gaveUp, logged: true);
        }

        private void OnSerial(BoardInfo board, string text)
        {
            _serial.Append(text);
            SerialTotal += text.Length;
            if (_serial.Length > 200_000) _serial.Remove(0, _serial.Length - 200_000);
            if (SimThread.OnSimThread) _serialFromThread.Append(text);   // [perf] the pages hear it at the next frame
            else SerialReceived?.Invoke(this, text);
        }

        public FirmwareCoSimulation? FirmwareOf(string boardRefDes) =>
            _firmware.FirstOrDefault(f => string.Equals(f.BoardRefDes, boardRefDes, StringComparison.OrdinalIgnoreCase));

        public void SendSerial(string text)
        {
            if (_run is not { } run) return;
            foreach (var board in run.Boards) board.Send(text);
        }

        public void ResetBoard(string boardRefDes)
        {
            FirmwareOf(boardRefDes)?.Mcu.Reset();
            _esp32.FirstOrDefault(e => string.Equals(e.BoardRefDes, boardRefDes, StringComparison.OrdinalIgnoreCase))?.Reset();
            AddLog(new SimLogEntry(Time, boardRefDes, "Reset", AnalogEventKind.StateChange));
        }
    }
}
