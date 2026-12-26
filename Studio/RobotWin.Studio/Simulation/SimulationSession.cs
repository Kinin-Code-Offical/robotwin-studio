using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Instruments;
using RobotWin.Studio.Shell;
using Switch = RobotTwin.CoreSim.Analog.Devices.Switch;

namespace RobotWin.Studio.Simulation
{
    public enum SimState
    {
        Stopped,
        Running,
        Paused
    }

    public enum ProbeKind
    {
        Voltage,
        Current
    }

    /// <summary>Samples of one probed net or part current, taken at every accepted solver step.</summary>
    public sealed class ProbeChannel : ISampleSource
    {
        private readonly SampleBuffer _buffer;

        public ProbeChannel(string name, ProbeKind kind, Color color, Func<double> read, int capacity = 200_000)
        {
            Name = name;
            Kind = kind;
            Color = color;
            Read = read;
            _buffer = new SampleBuffer(capacity);
        }

        public string Name { get; }
        public ProbeKind Kind { get; }
        public Color Color { get; }
        public Func<double> Read { get; set; }
        public int Count => _buffer.Count;
        public double Last => _buffer.Last;
        public string Unit => Kind == ProbeKind.Voltage ? "V" : "A";

        /// <summary>Net name (voltage probes) or part designator (current probes).</summary>
        public string Target => Kind == ProbeKind.Voltage ? Name : Name.Substring(0, Math.Max(0, Name.IndexOf(' ')));

        public void Add(double t, double v) => _buffer.Add(t, v);

        public void Clear() => _buffer.Clear();

        public (double T, double V) this[int i] => _buffer[i];

        public int LowerBound(double time) => _buffer.LowerBound(time);

        public (double Min, double Max, double Avg, double Rms, double Freq) Measure(double from, double to)
        {
            int i0 = LowerBound(from), i1 = LowerBound(to);
            if (i1 - i0 < 2) return (double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
            double min = double.PositiveInfinity, max = double.NegativeInfinity, area = 0, area2 = 0;
            for (int i = i0; i < i1; i++)
            {
                var (t, v) = this[i];
                min = Math.Min(min, v);
                max = Math.Max(max, v);
                if (i + 1 < i1)
                {
                    var (t2, v2) = this[i + 1];
                    double dt = t2 - t;
                    area += 0.5 * (v + v2) * dt;
                    area2 += 0.5 * (v * v + v2 * v2) * dt;
                }
            }

            double span = this[i1 - 1].T - this[i0].T;
            double avg = span > 0 ? area / span : this[i0].V;
            double rms = span > 0 ? Math.Sqrt(Math.Max(0, area2 / span)) : Math.Abs(avg);

            // Frequency from rising crossings of the mid level.
            double mid = 0.5 * (min + max), first = double.NaN, last = double.NaN;
            int crossings = 0;
            if (max - min > Math.Max(5e-3, 0.02 * Math.Max(Math.Abs(min), Math.Abs(max))))
            {
                for (int i = i0 + 1; i < i1; i++)
                {
                    var (ta, va) = this[i - 1];
                    var (tb, vb) = this[i];
                    if (va < mid && vb >= mid)
                    {
                        double tc = ta + (mid - va) / (vb - va) * (tb - ta);
                        if (crossings == 0) first = tc;
                        last = tc;
                        crossings++;
                    }
                }
            }

            double freq = crossings >= 2 ? (crossings - 1) / (last - first) : double.NaN;
            return (min, max, avg, rms, freq);
        }
    }

    public sealed class SimLogEntry
    {
        public SimLogEntry(double time, string device, string message, AnalogEventKind kind)
        {
            Time = time;
            Device = device;
            Message = message;
            Kind = kind;
        }

        public double Time { get; }
        public string Device { get; }
        public string Message { get; }
        public AnalogEventKind Kind { get; }
        public string TimeText => SiValue.Shown(Time, "s");
        public string KindText => Kind == AnalogEventKind.Failure ? "Hasar" : Kind == AnalogEventKind.Warning ? "Uyarı" : "Durum";

        /// <summary>[u8] The run's clock as the event list shows it ("1.250 s").</summary>
        public string ClockText => Time.ToString("0.000", System.Globalization.CultureInfo.CurrentCulture) + " s";

        /// <summary>[u8] "failure", "warning" or "info": the event list's colour and filter.</summary>
        public string KindKey => Kind == AnalogEventKind.Failure ? "failure" : Kind == AnalogEventKind.Warning ? "warning" : "info";

        /// <summary>[u8] The object the event is about (a failure's), for selecting it from the list; empty when none.</summary>
        public string ObjectId { get; init; } = string.Empty;
    }

    /// <summary>
    /// Drives the analog simulator in real time from the render loop, samples the
    /// probes at every solver step and exposes live values to the editors.
    /// </summary>
    public sealed partial class SimulationSession : INotifyPropertyChanged, ISimThreadWork
    {
        private static readonly Color[] ProbeColors =
        {
            Color.FromRgb(0xED, 0xED, 0xEF), Color.FromRgb(0x6E, 0x9B, 0xFF), Color.FromRgb(0xD4, 0xA8, 0x4B),   // [palette] the probes' trace colours
            Color.FromRgb(0x8C, 0x8C, 0x94), Color.FromRgb(0xE5, 0x48, 0x4D), Color.FromRgb(0x5B, 0xB9, 0x8B)   // [palette] the probes' trace colours
        };

        private readonly Workspace _workspace;
        private readonly Stopwatch _wall = new Stopwatch();
        private double _lastWall;
        private SimState _state;
        private double _speed = 1.0;
        private double _realtimeFactor = 1.0;
        private string _message = string.Empty;
        private bool _hooked;
        private readonly System.Text.StringBuilder _serial = new System.Text.StringBuilder();

        /// <summary>Everything the firmware printed on Serial during this run.</summary>
        public string SerialText => _serial.ToString();

        /// <summary>Characters ever written to the serial log (keeps growing after the buffer is trimmed).</summary>
        public long SerialTotal { get; private set; }

        public event EventHandler<string>? SerialReceived;

        public SimulationSession(Workspace workspace)
        {
            _workspace = workspace;
        }

        public SimState State
        {
            get => _state;
            private set
            {
                _state = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(StatusText));
            }
        }

        public bool IsActive => State != SimState.Stopped;

        /// <summary>
        /// [devre-hizli] Fast mode (RunnerOptions.Fast, sim.mode): the boards' code runs in slices ten times as long, the circuit stepped less
        /// often meanwhile; each input change still reaches the program at its own cycle, one slice later. From the next slice on.
        /// </summary>
        public bool Fast
        {
            get => _fast;
            set
            {
                if (_fast == value) return;
                using var gate = SimThread.Hold();   // [menu-kilit]
                _fast = value;
                if (_run != null) _run.Fast = value;
            }
        }

        private bool _fast;

        /// <summary>Simulated seconds per wall-clock second.</summary>
        public double Speed
        {
            get => _speed;
            set
            {
                _speed = Math.Max(1e-4, Math.Min(100, value));
                OnPropertyChanged();
            }
        }

        public double Time => Simulator?.Time ?? 0.0;
        public double RealtimeFactor => _realtimeFactor;

        public string StatusText => State switch
        {
            SimState.Running => _realtimeFactor < 0.95 * Speed
                ? $"Çalışıyor · t = {SiValue.Shown(Time, "s")} · gerçek zamanın {_realtimeFactor:P0}'i"
                : $"Çalışıyor · t = {SiValue.Shown(Time, "s")}",
            SimState.Paused => $"Duraklatıldı · t = {SiValue.Shown(Time, "s")}",
            _ => string.IsNullOrEmpty(_message) ? "Simülasyon kapalı" : _message
        };

        public ObservableCollection<ProbeChannel> Probes { get; } = new ObservableCollection<ProbeChannel>();
        public ObservableCollection<SimLogEntry> Log { get; } = new ObservableCollection<SimLogEntry>();

        /// <summary>Raised once per rendered frame while running (and on single steps).</summary>
        public event EventHandler? Updated;

        /// <summary>Raised when a part fails (burns, blows, breaks down).</summary>
        public event EventHandler<SimLogEntry>? Failure;

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>[varyant-her-yerde] The circuit as the run was built from it: its chosen alternative (null: never run).</summary>
        private Schematic? _fitted;

        private void SampleProbes(double time)
        {
            for (int i = 0; i < Probes.Count; i++)
            {
                var p = Probes[i];
                double v = p.Read();
                if (!double.IsNaN(v)) p.Add(time, v);
            }
        }

        // ------------------------------------------------------------------ mechanics

        private readonly List<PoseSample> _trajectory = new List<PoseSample>();
        private double _lastPose = double.NegativeInfinity;

        private void SamplePose()
        {
            var m = Mechanics!;
            if (Time - _lastPose < 0.02 || _trajectory.Count > 300_000) return;
            _lastPose = Time;
            var (roll, pitch, yaw) = m.Body.Orientation.ToEuler();
            var p = m.Body.Position;
            _trajectory.Add(new PoseSample { T = Time, X = p.X, Y = p.Y, Z = p.Z, Roll = roll, Pitch = pitch, Yaw = yaw, Speed = m.Speed });
        }

        /// <summary>Snapshot of this run as a .rwsim recording (probes, log, serial, trajectory, project).</summary>
        public SimulationRecording CreateRecording()
        {
            var rec = new SimulationRecording
            {
                Title = _workspace.Schematic.Title,
                Duration = Time,
                Serial = SerialText,
                Trajectory = new List<PoseSample>(_trajectory)
            };
            foreach (var p in Probes)
            {
                var ch = new RecordedChannel { Name = p.Name, Unit = p.Unit, Color = p.Color.ToString() };
                for (int i = 0; i < p.Count; i++)
                {
                    var (t, v) = p[i];
                    ch.Time.Add(t);
                    ch.Value.Add(v);
                }

                rec.Channels.Add(ch);
            }

            foreach (var e in Log) rec.Events.Add(new RecordedEvent { Time = e.Time, Device = e.Device, Message = e.Message, Kind = e.Kind.ToString() });
            var project = new ProjectPackage
            {
                Schematic = Schematic.FromJson(_workspace.Schematic.ToJson()),
                Firmware = _workspace.Project.Firmware,
                Parts = new List<CustomPart>(_workspace.Project.Parts)
            };
            RobotWin.Studio.Libraries.LibraryManager.EmbedUsedParts(project);   // [parca-yolculugu]
            rec.Project = project;
            return rec;
        }

        /// <summary>Shows a saved recording: waveforms in the scope, events in the log, serial text.</summary>
        public void ShowRecording(SimulationRecording rec)
        {
            Stop();
            for (int i = 0; i < ScopeProbes.Length; i++) DetachScopeChannel(i);
            Probes.Clear();
            Log.Clear();
            foreach (var ch in rec.Channels)
            {
                var color = ProbeColors[Probes.Count % ProbeColors.Length];
                try
                {
                    color = (Color)ColorConverter.ConvertFromString(ch.Color);
                }
                catch (FormatException)
                {
                }

                var probe = new ProbeChannel(ch.Name, ch.Unit == "A" ? ProbeKind.Current : ProbeKind.Voltage, color, () => double.NaN, Math.Max(40000, ch.Time.Count));
                for (int i = 0; i < ch.Time.Count; i++) probe.Add(ch.Time[i], ch.Value[i]);
                Probes.Add(probe);
            }

            foreach (var e in rec.Events)
            {
                Enum.TryParse(e.Kind, out AnalogEventKind kind);
                AddLog(new SimLogEntry(e.Time, e.Device, e.Message, kind));   // [kayit] as the recording has it
            }

            _serial.Clear();
            _serial.Append(rec.Serial);
            SerialTotal = rec.Serial.Length;
            // The first four recorded channels go back onto the scope, frozen at the end of the recording.
            ReplayTime = rec.Duration;
            Scope.ResetAcquisition();
            foreach (var probe in Probes.Take(ScopeProbes.Length).ToList()) AssignToScope(probe, null, null);
            Scope.Acquire(rec.Duration);
            _message = $"Kayıt: {rec.Title} · {SiValue.Shown(rec.Duration, "s")}";
            OnPropertyChanged(nameof(StatusText));
            Updated?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Puts the vehicle back at its start pose (the circuit keeps running).</summary>
        public void ResetVehicle()
        {
            Mechanics?.Reset();
            Updated?.Invoke(this, EventArgs.Empty);
        }

        // ------------------------------------------------------------------ firmware

        /// <summary>Resolves a board's "firmware" parameter: a .hex path or "builtin:name".</summary>
        public static string? ResolveFirmwarePath(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (value!.StartsWith("builtin:", StringComparison.Ordinal))
            {
                string path = System.IO.Path.Combine(AppContext.BaseDirectory, "Firmware", value.Substring(8));
                // [lang] The built-in examples print in the language in use: each Turkish build has an English one beside it
                // (built from the same sketch with the pack's lines), which every other language uses.
                if (Shell.Lang.Current != "tr" && path.EndsWith(".hex", StringComparison.OrdinalIgnoreCase))
                {
                    string english = System.IO.Path.ChangeExtension(path, ".en.hex");
                    if (System.IO.File.Exists(english)) return english;
                }

                return path;
            }

            return value;
        }

        // ------------------------------------------------------------------ probes

        /// <summary>
        /// Clips the scope probe of a channel onto a net (the next free channel, or <paramref name="channel"/>).
        /// <paramref name="at"/> is where on the sheet the probe tip was placed; <paramref name="show"/> false leaves the
        /// panel in front as it is (<see cref="ProbeOnScope"/> is not raised).
        /// </summary>
        public ProbeChannel AddVoltageProbe(string netName, int? channel = null, GridPoint? at = null, bool show = true)
        {
            var probe = Probes.FirstOrDefault(p => p.Kind == ProbeKind.Voltage && p.Name == netName);
            if (probe == null)
            {
                probe = new ProbeChannel(netName, ProbeKind.Voltage, ProbeColors[Probes.Count % ProbeColors.Length], () => double.NaN);
                Probes.Add(probe);
            }

            AssignToScope(probe, channel, at);
            RebindProbes();
            if (show) ProbeOnScope?.Invoke();
            return probe;
        }

        /// <summary>A probe went onto a scope channel: the page brings its scope into view (a folded panel showed nothing).</summary>
        public event Action? ProbeOnScope;

        public ProbeChannel AddCurrentProbe(string refDes, int? channel = null, GridPoint? at = null)
        {
            string name = refDes + " akımı";
            var probe = Probes.FirstOrDefault(p => p.Name == name);
            if (probe == null)
            {
                probe = new ProbeChannel(name, ProbeKind.Current, ProbeColors[Probes.Count % ProbeColors.Length], () => double.NaN);
                Probes.Add(probe);
            }

            AssignToScope(probe, channel, at);
            RebindProbes();
            ProbeOnScope?.Invoke();
            return probe;
        }

        public void RemoveProbe(ProbeChannel probe)
        {
            for (int i = 0; i < ScopeProbes.Length; i++)
            {
                if (ReferenceEquals(ScopeProbes[i], probe)) DetachScopeChannel(i);
            }

            Probes.Remove(probe);
        }

        /// <summary>Removes every probe and detaches all scope channels.</summary>
        public void ClearProbes()
        {
            for (int i = 0; i < ScopeProbes.Length; i++) DetachScopeChannel(i);
            Probes.Clear();
            InstrumentsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void RebindProbes()
        {
            BindScopeLoads();
            foreach (var probe in Probes)
            {
                if (Compiled == null || Simulator == null)
                {
                    probe.Read = () => double.NaN;
                    continue;
                }

                var sim = Simulator;
                if (probe.Kind == ProbeKind.Voltage)
                {
                    int node = Compiled.NodeByNet.TryGetValue(probe.Name, out int n) ? n : -1;
                    probe.Read = node < 0 ? () => double.NaN : () => sim.NodeVoltage(node);
                }
                else
                {
                    string refDes = probe.Name.Substring(0, probe.Name.IndexOf(' '));
                    var device = Compiled.DevicesOf(refDes).FirstOrDefault();
                    probe.Read = device == null ? () => double.NaN : () => DeviceCurrent(device);
                }
            }

            TellLookedAt();
        }

        /// <summary>[bos-uc] The solver ends its steps at the edges of a pin that nothing is wired to only while a probe or a lead is on it.</summary>
        private void TellLookedAt()
        {
            if (Compiled == null || Simulator == null) return;
            var nodes = new List<int>();
            void On(string? net)
            {
                if (net != null && Compiled!.NodeByNet.TryGetValue(net, out int n)) nodes.Add(n);
            }

            foreach (var probe in Probes)
                if (probe.Kind == ProbeKind.Voltage) On(probe.Name);
            On(MeterRedNet);
            On(MeterBlackNet);
            Simulator.LookAt(nodes);
        }

        // ------------------------------------------------------------------ live values

        public static double DeviceCurrent(AnalogDevice device) => device switch
        {
            Resistor r => r.Current,
            Diode d => d.Current,
            Capacitor c => c.Current,
            Inductor l => l.Current,
            Switch s => s.Current,
            Ammeter a => a.Reading,
            VoltageSource v => v.Current,
            CurrentSource c => c.Current,
            DcMotor m => m.Current,
            Bjt q => q.CollectorCurrent,
            Mosfet m => m.DrainCurrent,
            Fuse f => f.Current,
            LinearRegulator reg => reg.Current,
            OpAmp op => op.OutputCurrent,
            Servo s => s.SupplyCurrent,
            DigitalPin p => p.Current,
            _ => double.NaN
        };

        public double NetVoltage(string net)
        {
            if (Compiled == null || Simulator == null) return double.NaN;
            return Compiled.NodeByNet.TryGetValue(net, out int node) ? Simulator.NodeVoltage(node) : double.NaN;
        }

        public double PinVoltage(string refDes, string pin) =>
            Compiled == null || Simulator == null ? double.NaN : Compiled.PinVoltage(Simulator, refDes, pin);

        public AnalogDevice? MainDevice(string refDes) => Compiled?.DevicesOf(refDes).FirstOrDefault();

        public T? Device<T>(string id) where T : AnalogDevice => Compiled?.Device<T>(id);

        // ------------------------------------------------------------------ interaction

        /// <summary>A hand works a button or a switch: its first contact closes or opens, and its others go with it.</summary>
        public void SetSwitch(string refDes, bool closed)
        {
            if (_run?.HandOf(refDes, out _) is { } worked) worked.Hand.Closed = closed;   // [elle-isletme] an emergency stop has two contacts, an RCD two poles
        }

        /// <summary>[elle-isletme] An emergency stop pressed and let go opens and closes both of its contacts, and an RCD's lever both poles; what is wrong, or nothing.</summary>
        internal static string SwitchCheck()
        {
            var work = Shell.Workspace.Current;
            var before = work.Schematic;
            string? path = work.FilePath;
            try
            {
                var circuit = new Schematic();
                foreach (string id in new[] { "estop", "rcd", "button" }) circuit.AddPart(work.Library, id, new GridPoint(0, 20 * circuit.Parts.Count));
                work.Load(circuit, null);
                var session = work.Simulation;
                if (!session.Start()) return "the circuit did not start: " + session._message;
                foreach (var part in circuit.Parts)
                {
                    var contacts = session.Compiled!.DevicesOf(part.RefDes).OfType<Switch>().ToList();
                    bool first = contacts[0].Closed;
                    session.SetSwitch(part.RefDes, !first);
                    if (contacts.Any(c => c.Closed == first)) return part.RefDes + ": a contact stayed as it was";
                    session.SetSwitch(part.RefDes, first);
                    if (contacts.Any(c => c.Closed != first)) return part.RefDes + ": a contact did not come back";
                }

                return string.Empty;
            }
            finally
            {
                work.Simulation.Stop();
                work.Load(before, path);
            }
        }

        public void SetPotPosition(string refDes, double position)
        {
            if (MainDevice(refDes) is Potentiometer p)
            {
                p.Position = position;
                Simulator?.NotifyDiscontinuity();
            }
        }

        public void SetSensorLevel(string refDes, double level)
        {
            if (MainDevice(refDes) is ControlledSource c) c.Level = level;
        }

        public void SetEnvironment(string refDes, double value)
        {
            switch (MainDevice(refDes))
            {
                case Thermistor t:
                    t.SensedTempC = value;
                    break;
                case Photoresistor l:
                    l.Lux = value;
                    break;
                case DcMotor m:
                    m.LoadTorque = value;
                    break;
                default:
                    return;
            }

            Simulator?.NotifyDiscontinuity();
        }

        public DigitalPin? BoardPin(string refDes, string pin) => Device<DigitalPin>(refDes + "." + pin);

        public void SetBoardPin(string refDes, string pin, PinMode mode)
        {
            var p = BoardPin(refDes, pin);
            if (p == null) return;
            p.StopPwm();
            p.Mode = mode;
        }

        public void SetBoardPwm(string refDes, string pin, double duty, double frequency = 490)
        {
            var p = BoardPin(refDes, pin);
            if (p == null) return;
            p.Mode = PinMode.OutputLow;
            p.SetPwm(frequency, duty, Time);
        }

        /// <summary>Restores every damaged part (after the user fixed the circuit).</summary>
        public void RepairAll()
        {
            if (Compiled == null) return;
            foreach (var device in Compiled.Circuit.Devices)
            {
                if (!device.Damaged) continue;
                device.Repair();
                Stress.Forget(device.Id);   // [ariza-api] what the old one bore is not the new one's
            }

            BurnTimes.Clear();
            Simulator?.NotifyDiscontinuity();
            AddLog(new SimLogEntry(Time, "kullanıcı", "Hasarlı parçalar değiştirildi", AnalogEventKind.StateChange));
            Updated?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Replaces one damaged part (all of its devices) with a new one.</summary>
        public void RepairPart(string refDes)
        {
            if (Compiled == null) return;
            foreach (var device in Compiled.DevicesOf(refDes))
            {
                if (!device.Damaged) continue;
                device.Repair();
                Stress.Forget(device.Id);
            }

            BurnTimes.Remove(refDes);
            Simulator?.NotifyDiscontinuity();
            AddLog(new SimLogEntry(Time, refDes, "Parça değiştirildi (onarıldı)", AnalogEventKind.StateChange));
            Updated?.Invoke(this, EventArgs.Empty);
        }

        public bool IsPartFailed(string refDes) =>
            Compiled != null && Compiled.DevicesOf(refDes).Any(d => d.Damaged);

        /// <summary>Part designator a device id belongs to.</summary>
        public string? PartOfDevice(string deviceId)
        {
            if (Compiled == null) return null;
            if (Compiled.DevicesByPart.ContainsKey(deviceId)) return deviceId;
            int cut = deviceId.IndexOfAny(new[] { '.', '#' });
            string head = cut > 0 ? deviceId.Substring(0, cut) : deviceId;
            return Compiled.DevicesByPart.ContainsKey(head) ? head : null;
        }

        // ------------------------------------------------------------------ instruments

        public const string ProbeMeterId = "~DMM";

        /// <summary>End time of a recording shown in the scope (NaN when a live run or nothing is shown).</summary>
        public double ReplayTime { get; private set; } = double.NaN;

        /// <summary>Time the instruments acquire at: the live simulation time or the end of a shown recording.</summary>
        public double InstrumentTime => IsActive ? Time : double.IsNaN(ReplayTime) ? Time : ReplayTime;

        /// <summary>Ambient temperature of the present run.</summary>
        public double AmbientC { get; private set; } = 25.0;

        /// <summary>Peak stresses of every part during this run (for the fault diagnosis): the runner's, which hears every step of the solver.</summary>
        public StressTracker Stress => _run?.Stress ?? _noStress;

        private readonly StressTracker _noStress = new StressTracker();

        /// <summary>Wall-clock seconds at which each part failed (drives the burn animation).</summary>
        public Dictionary<string, double> BurnTimes { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        private readonly Stopwatch _wallClock = Stopwatch.StartNew();

        public double WallTime => _wallClock.Elapsed.TotalSeconds;

        /// <summary>The 4-channel digital oscilloscope.</summary>
        public Oscilloscope Scope { get; } = new Oscilloscope();

        /// <summary>Which probe each scope channel is clipped to.</summary>
        public ProbeChannel?[] ScopeProbes { get; } = new ProbeChannel?[4];

        /// <summary>A probe was just clipped on: scale that channel to the signal once data arrives.</summary>
        public bool[] ScopeAutoScale { get; } = new bool[4];

        /// <summary>Where on the sheet each scope probe tip sits (for drawing the probe flags).</summary>
        public GridPoint?[] ScopeProbePoints { get; } = new GridPoint?[4];

        private readonly ScopeProbeLoad?[] _scopeLoads = new ScopeProbeLoad?[4];

        /// <summary>Scope probes load the circuit like real 1×/10× probes.</summary>
        public bool ProbeLoading { get; set; } = true;

        /// <summary>Raised when probes, leads or instrument settings change.</summary>
        public event EventHandler? InstrumentsChanged;

        public void NotifyInstrumentsChanged() => InstrumentsChanged?.Invoke(this, EventArgs.Empty);

        /// <summary>The scope channel that receives the next probe (selected on the scope panel).</summary>
        public int SelectedScopeChannel { get; set; }

        private void AssignToScope(ProbeChannel probe, int? channel, GridPoint? at)
        {
            int existing = Array.IndexOf(ScopeProbes, probe);
            int target;
            if (channel is int c)
            {
                target = c;
            }
            else if (existing >= 0)
            {
                target = existing;
            }
            else
            {
                target = Array.FindIndex(ScopeProbes, p => p == null);
                if (target < 0) target = Math.Max(0, Math.Min(3, SelectedScopeChannel));
            }

            if (existing >= 0 && existing != target) DetachScopeChannel(existing);
            ScopeProbes[target] = probe;
            if (at != null || ScopeProbePoints[target] == null || existing != target) ScopeProbePoints[target] = at;
            var ch = Scope.Channels[target];
            ch.Source = probe;
            ch.Enabled = true;
            ch.Label = probe.Name;
            bool wasCurrent = ch.IsCurrent;
            ch.Unit = probe.Unit;
            if (wasCurrent != ch.IsCurrent) ch.Scale = ch.IsCurrent ? 0.1 : 1.0;
            SelectedScopeChannel = target;
            ScopeAutoScale[target] = true;
            Scope.ResetTriggerScan();
            InstrumentsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void DetachScopeChannel(int index)
        {
            if (index < 0 || index >= ScopeProbes.Length) return;
            ScopeProbes[index] = null;
            ScopeProbePoints[index] = null;
            Scope.Channels[index].Source = null;
            Scope.Channels[index].Label = string.Empty;
            if (_scopeLoads[index] != null) _scopeLoads[index]!.Node = -1;
            InstrumentsChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Puts the scope probe loads (R ∥ C to ground) on the probed nets.</summary>
        public void BindScopeLoads()
        {
            for (int i = 0; i < _scopeLoads.Length; i++)
            {
                var load = _scopeLoads[i];
                if (load == null) continue;
                var probe = ScopeProbes[i];
                int node = -1;
                if (ProbeLoading && probe != null && probe.Kind == ProbeKind.Voltage && Compiled != null &&
                    Compiled.NodeByNet.TryGetValue(probe.Name, out int n))
                {
                    node = n;
                }

                load.SetProbe(Scope.Channels[i].ProbeAttenuation);
                load.Node = node;
            }
        }

        // ---- multimeter with test leads

        /// <summary>The handheld meter whose red/black leads the user clips onto nets.</summary>
        public Multimeter? ProbeMeter { get; private set; }

        public string? MeterRedNet { get; private set; }
        public string? MeterBlackNet { get; private set; }
        public GridPoint? MeterRedPoint { get; private set; }
        public GridPoint? MeterBlackPoint { get; private set; }
        public MultimeterJack MeterJack { get; private set; } = MultimeterJack.VoltOhm;
        public MultimeterMode MeterMode { get; private set; } = MultimeterMode.DcVoltage;

        /// <summary>Instrument shown on the multimeter panel: null = the lead meter, otherwise a placed meter part.</summary>
        public string? MeterPart { get; set; }

        public Multimeter? ActiveMeter => MeterPart == null ? ProbeMeter : MainDevice(MeterPart) as Multimeter;

        public void SetMeterLead(bool red, string? net, GridPoint? at)
        {
            if (red)
            {
                MeterRedNet = net;
                MeterRedPoint = net == null ? null : at;
            }
            else
            {
                MeterBlackNet = net;
                MeterBlackPoint = net == null ? null : at;
            }

            ConnectProbeMeter();
            InstrumentsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetMeterJack(MultimeterJack jack)
        {
            MeterJack = jack;
            if (jack != MultimeterJack.VoltOhm && !MultimeterSpec.IsCurrent(MeterMode)) SetMeterMode(MultimeterMode.DcCurrent);
            ConnectProbeMeter();
            InstrumentsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetMeterMode(MultimeterMode mode)
        {
            var meter = ActiveMeter;
            if (MeterPart == null) MeterMode = mode;
            if (meter != null) meter.Mode = mode;
            else if (MeterPart != null && _workspace.Schematic.FindPart(MeterPart) is { } part) part.Parameters["mode"] = MultimeterSpec.ModeKey(mode);
            if (meter != null && MeterPart != null && _workspace.Schematic.FindPart(MeterPart) is { } placed) placed.Parameters["mode"] = MultimeterSpec.ModeKey(mode);
            InstrumentsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ConnectProbeMeter() => ConnectProbeMeter(Compiled);

        private void ConnectProbeMeter(CompiledCircuit? compiled)
        {
            if (ProbeMeter == null || compiled == null) return;
            int Node(string? net) => net != null && compiled.NodeByNet.TryGetValue(net, out int n) ? n : -1;
            int red = Node(MeterRedNet), black = Node(MeterBlackNet);
            if (red < 0 || black < 0) ProbeMeter.Connect(-1, -1, MeterJack);
            else ProbeMeter.Connect(red, black, MeterJack);
            Simulator?.NotifyDiscontinuity();
            TellLookedAt();
        }

        /// <summary>The multimeter and the scope probes' loads join the circuit, before its solver starts.</summary>
        private void AttachInstruments(CompiledCircuit compiled)
        {
            ProbeMeter = compiled.Circuit.Add(new Multimeter(ProbeMeterId, -1, -1) { Mode = MeterMode });
            for (int i = 0; i < _scopeLoads.Length; i++)
            {
                _scopeLoads[i] = compiled.Circuit.Add(new ScopeProbeLoad("~CH" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            // Leads and probes left on nets that no longer exist are taken off.
            if (MeterRedNet != null && !compiled.NodeByNet.ContainsKey(MeterRedNet)) MeterRedNet = null;
            if (MeterBlackNet != null && !compiled.NodeByNet.ContainsKey(MeterBlackNet)) MeterBlackNet = null;
            ConnectProbeMeter(compiled);
            if (MeterPart != null && !(compiled.DevicesOf(MeterPart).FirstOrDefault() is Multimeter)) MeterPart = null;
        }

        /// <summary>Runs the fault diagnosis on the present circuit (with live values while simulating).</summary>
        public List<Diagnosis> Diagnose()
        {
            if (Compiled != null && Simulator != null)
            {
                var list = CircuitDiagnostics.Analyze(_fitted!, _workspace.Library, Compiled, Simulator, Stress, AmbientC, _run?.Supply);   // [besleme-araligi]
                if (ProbeMeter != null && (ProbeMeter.MilliAmpFuseBlown || ProbeMeter.AmpFuseBlown))
                {
                    list.Insert(0, new Diagnosis(DiagnosisSeverity.Error, "METER_FUSE", "Multimetre sigortası atık",
                        "Kırmızı prob akım girişindeyken iki nokta arasına (paralel) değdirildi: multimetre kaynağı kısa devre etti ve sigortası attı.",
                        "Gerilim ölçerken kırmızı probu VΩ girişine takın. Akımı ölçmek için multimetre parçasını devreye SERİ bağlayın. Sigortayı 'Hasarlı parçaları onar' ile değiştirin."));
                }

                if (ActiveMeter is { } meter && (meter.Mode == MultimeterMode.Resistance || meter.Mode == MultimeterMode.Continuity ||
                                                 meter.Mode == MultimeterMode.Diode || meter.Mode == MultimeterMode.Capacitance) &&
                    meter.IsConnected && Multimeter.CircuitIsEnergized(Compiled.Circuit))
                {
                    list.Insert(0, new Diagnosis(DiagnosisSeverity.Warning, "METER_POWERED", "Direnç/diyot/kapasite ölçümü enerjili devrede",
                        "Multimetre Ω, diyot ve kapasite ölçerken kendi küçük test akımını kullanır. Devrede çalışan bir kaynak varsa okunan değer anlamsızdır.",
                        "Simülasyonda kaynakları kapatın (veya parçayı devreden ayırıp ölçün), sonra ölçün.", MeterPart ?? string.Empty));
                }

                return list;
            }

            return CircuitDiagnostics.Analyze(Variants.Active(_workspace.Schematic), _workspace.Library);
        }


        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
