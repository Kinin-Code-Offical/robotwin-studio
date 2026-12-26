using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[odom-wheels] A differential drive's wheel encoders: each side's forward shaft angle (rad), the radius and the track (m).</summary>
    public sealed class WheelTravel
    {
        public WheelTravel(double left, double right, double radius, double track)
        {
            Left = left;
            Right = right;
            Radius = radius;
            Track = track;
        }

        public double Left { get; }
        public double Right { get; }
        public double Radius { get; }
        public double Track { get; }
    }

    public enum RunnerEventKind
    {
        Info,
        Warning,
        Failure,
        Impact
    }

    /// <summary>Something that happened during the run (log line, part failure, crash, knock).</summary>
    public sealed class RunnerEvent
    {
        public RunnerEvent(double time, string source, RunnerEventKind kind, string message, double value = double.NaN)
        {
            Time = time;
            Source = source;
            Kind = kind;
            Message = message;
            Value = value;
        }

        public double Time { get; }
        public string Source { get; }
        public RunnerEventKind Kind { get; }
        public string Message { get; }
        public double Value { get; }

        /// <summary>[u8] A failure's area (<see cref="FaultArea"/>); null for anything else.</summary>
        public FaultArea? Area { get; init; }

        /// <summary>[api-olaylar] The event's permanent code (<see cref="EventCodes"/>): what a program keys on.</summary>
        public string Code { get; init; } = string.Empty;

        /// <summary>[api-olaylar] The message in English (what the API gives); <see cref="Message"/> stays the app's Turkish.</summary>
        public string English { get; init; } = string.Empty;

        /// <summary>[per-surec] What the event is about, by its id: a world object, a radio node of one ("O3/U1"), or the circuit's device; empty when it is the run's own.</summary>
        public string ObjectId { get; init; } = string.Empty;

        /// <summary>[per-surec] It comes from the circuit: <see cref="ObjectId"/> names one of its devices (a failure is a part that burnt).</summary>
        public bool OfCircuit { get; init; }

        /// <summary>[h-temas-kuvvet] The event's measured quantities by name (an impact's peak force, duration, impulse …), as JSON fields.</summary>
        public IReadOnlyDictionary<string, double>? Data { get; init; }

        /// <summary>The runners' own source names in English for the API (an object's or a board's name stays as it is).</summary>
        private static readonly Dictionary<string, string> Sources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["derleyici"] = "compiler", ["fizik"] = "physics", ["dünya"] = "world", ["sensör"] = "sensors", ["radyo"] = "radio",
            ["çözücü"] = "solver", ["montaj"] = "assembly",
        };

        /// <summary>[kanal-dili] A source as the API names it.</summary>
        internal static string SourceEnglish(string source) => Sources.TryGetValue(source, out var en) ? en : source;

        public JsonObject ToJson()
        {
            var o = new JsonObject
            {
                ["time"] = J.N(Time),
                ["source"] = SourceEnglish(Source),
                ["kind"] = Kind.ToString().ToLowerInvariant(),
                ["code"] = Code.Length > 0 ? Code : Kind.ToString().ToLowerInvariant(),
                ["message"] = English.Length > 0 ? English : Message,
                ["message_tr"] = Message,
                ["value"] = J.N(Value)
            };
            if (Area is { } area) o["area"] = FaultAreas.Key(area);
            if (Data != null)
                foreach (var kv in Data) o[kv.Key] = J.N(kv.Value);
            return o;
        }
    }

    /// <summary>World-frame state of an object's frame (origin = its pose point).</summary>
    public readonly struct BodyState
    {
        public BodyState(Vec3 position, Quat orientation, Vec3 velocity, Vec3 angularVelocity)
        {
            Position = position;
            Orientation = orientation;
            Velocity = velocity;
            AngularVelocity = angularVelocity;
        }

        public Vec3 Position { get; }
        public Quat Orientation { get; }
        public Vec3 Velocity { get; }
        public Vec3 AngularVelocity { get; }
    }

    /// <summary>Settings shared by the headless runners.</summary>
    public sealed class RunnerOptions
    {
        public PartLibrary Library { get; set; } = PartLibrary.Default;

        /// <summary>Seed of everything random (sensor noise, MPU-6050 noise, ESP32 random(), reset randomisation).</summary>
        public int Seed { get; set; }

        /// <summary>
        /// [per-surec] The date and time the run starts at (Unix time, s): what a world's internet server answers by NTP. Null:
        /// the computer's clock when the run is built. The same clock, seed and commands give the same run to the bit.
        /// </summary>
        public double? Clock { get; set; }

        /// <summary>The computer's clock (Unix time, s, to the millisecond).</summary>
        internal static double Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

        /// <summary>Run the boards' firmware; false = boards are idle and the client drives their pins.</summary>
        public bool Firmware { get; set; } = true;

        /// <summary>
        /// [api-fis] Without the app's baked geometry, plug the cables in at the core's pin places and run them as ropes (sag,
        /// pull, snag): a design board's pins are the app's, a part's laid out from its footprint. Off, they carry current only.
        /// </summary>
        public bool CableRopes { get; set; }

        /// <summary>
        /// [e-modbus-basliksiz] The world's industrial servers on the network while it runs, as in the app: each remote I/O
        /// module's Modbus TCP server and each PLC's OPC UA server, on the address and port its parameters give. Off unless
        /// asked: a headless run opens no port of its own accord.
        /// </summary>
        public bool Network { get; set; }

        /// <summary>
        /// [h13] Fast mode: the boards' firmware runs in slices ten times as long (<see cref="SimRunner.FastFirmwareSlice"/>),
        /// so the circuit and the mechanics are stepped a tenth as often while the firmware runs; the program still runs every
        /// cycle, its inputs replayed at their own cycles one slice later. Off: accurate mode. <see cref="SimRunner.Fast"/>
        /// changes it while the run goes on.
        /// </summary>
        public bool Fast { get; set; }

        /// <summary>
        /// [sakin-adim] A world's bodies take substeps twice as long while nothing in it changes (<see cref="Sandbox.WorldPhysics.LongerSteps"/>), also in the
        /// accurate mode; the fast mode has it on by itself. <see cref="SimRunner.LongerSteps"/> changes it while the run goes on.
        /// </summary>
        public bool LongerSteps { get; set; }

        /// <summary>
        /// [yan-yana] A world's rigid bodies step beside the circuit's and the firmware's next millisecond, on another core
        /// (docs/gelistirici/tasarim/yan-yana-adim.md): what the mechanics give the circuit reaches it a millisecond later, and
        /// the run is as repeatable as before. Off: everything in a row.
        /// </summary>
        public bool SideBySide { get; set; }

        /// <summary>
        /// [halat-yaninda] A world's ropes alone step beside the circuit's and the firmware's next slices (the bodies in a row):
        /// a plug's contact and a plug pulled out reach the circuit a step later, and the run is as repeatable as before.
        /// <see cref="SideBySide"/> comes first when both are on.
        /// </summary>
        public bool RopesBeside { get; set; }

        /// <summary>[e-ayri-surec] The world's C# scripts run in a process of their own (null: as WorldSdkRuntime.ScriptsOutOfProcess says).</summary>
        public bool? IsolateScripts { get; set; }

        /// <summary>[davranis-api] What a world's behaviours, fields and scripts tell is given with the run's events (the app's window has a panel of its own for it).</summary>
        public bool TellsBehaviors { get; set; }

        /// <summary>[per-surec] A broken part's surface is put on when it is ready: neither the run nor a window showing it waits (WorldPhysics.DrawsBreaksAhead).</summary>
        public bool DrawsBreaksAhead { get; set; }

        /// <summary>
        /// [per-surec] The runner draws the frames the boards ask their cameras for. Off: the host draws them from a scene of its
        /// own, as the app's window does, and gives them to the camera (CameraUnit.Submit).
        /// </summary>
        public bool DrawsCameras { get; set; } = true;

        /// <summary>
        /// [per-surec] Where a board's "firmware" parameter lies on the disk, for a host with places of its own (the app's built-in
        /// examples in the language shown); null: <see cref="FirmwareSearchPath"/>.
        /// </summary>
        public Func<string?, string?>? FirmwareFile { get; set; }

        /// <summary>[per-surec] Told the name of each stage of a run's building as it ends (the app's start profile).</summary>
        public Action<string>? Stage { get; set; }

        /// <summary>
        /// [devre-kosucu] What the host puts into a circuit's or a vehicle's circuit before its solver starts: the app's
        /// multimeter and the load of its scope's probes.
        /// </summary>
        public Action<CompiledCircuit>? Instruments { get; set; }

        /// <summary>[devre-kosucu] The room's temperature (°C) for a run whose document gives none of its own: a vehicle in one of the ready arenas.</summary>
        public double AmbientC { get; set; } = 25;

        /// <summary>
        /// [per-surec] Why a board's sketch has no real-chip build, for a host that builds in the background: it is being built, or
        /// it failed (the board, the sketch, and whether the fast mode could not build it either). No answer: no toolchain.
        /// </summary>
        public Func<BoardInfo, string, bool, Told?>? Esp32HardwareMissing { get; set; }

        /// <summary>[liquid] How finely liquids are solved (the live view's settings by default).</summary>
        public Sandbox.WorldPhysics.LiquidQuality Liquid { get; set; } = Sandbox.WorldPhysics.LiquidQuality.Live;

        /// <summary>Largest analog solver step (the app's default, Ayarlar → Simülasyon).</summary>
        public double MaxStep { get; set; } = 2e-4;

        public double RelTol { get; set; } = 1e-3;

        /// <summary>Parts overheat, burn and fail like in the app.</summary>
        public bool EnableDamage { get; set; } = true;

        /// <summary>
        /// [rest-start] The circuit starts discharged and at rest, its supplies switching on at t = 0, as a circuit does when
        /// it is powered up: a capacitor charges from 0 V through its resistor, an inductor's current builds up. Off (the
        /// default): it starts from its DC operating point, its capacitors already charged as they would settle.
        /// </summary>
        public bool StartAtRest { get; set; }

        /// <summary>Tolerance analysis: draw part values from their bands (run index = <see cref="ToleranceRun"/>).</summary>
        public Design.ToleranceSettings? Tolerances { get; set; }

        public int ToleranceRun { get; set; }

        /// <summary>Where "builtin:xxx.hex" firmware references are looked up (the app's Firmware folder).</summary>
        public List<string> FirmwareSearchPath { get; } = new List<string>();

        /// <summary>Native DLL for an ESP32 board (sketch source in, DLL path out); null = ESP32 boards stay idle.</summary>
        public Func<string, string?>? Esp32Builder { get; set; }

        /// <summary>[rp2040] Builds a Raspberry Pi Pico's sketch (the HAL model built as an RP2040's) and returns its DLL, or null.</summary>
        public Func<string, string?>? Rp2040Builder { get; set; }

        /// <summary>
        /// [avr-basliksiz] Builds an Uno's or a Nano's sketch whose code came as source only ((sketch, FQBN) → Intel HEX, or
        /// null), as <see cref="Firmware.AvrSketchCache.Builder"/> does; null: such a board idles, saying so.
        /// </summary>
        public Func<string, string, string?>? AvrBuilder { get; set; }

        /// <summary>
        /// [esp32hw] The real-chip build of an ESP32 sketch for the hardware-compatible mode (source in; the ELF and the
        /// merged flash image out), or null when there is none: such a board then runs as the fast mode, saying why.
        /// </summary>
        public Func<string, (byte[] Elf, byte[]? Image)?>? Esp32HardwareBuilder { get; set; }

        /// <summary>
        /// [esp32hw] Every ESP32 board's run mode for this run: "hardware" (or <see cref="Esp32Parts.HardwareMode"/>) or
        /// "fast" (or <see cref="Esp32Parts.FastMode"/>); null: each board's own setting.
        /// </summary>
        public string? Esp32Mode { get; set; }

        /// <summary>
        /// [order] Each slice moves the mechanics before the firmware and the circuit instead of after them: the order
        /// check's second run (how much a result owes to which of the coupled solvers goes first).
        /// </summary>
        public bool MechanicsFirst { get; set; }

        /// <summary>[calisma-klasoru] The folder a board's program is looked for in and held to (an API session's workspace); null: its path as it is.</summary>
        public string? Workspace { get; set; }

        /// <summary>A board's ESP-IDF program where it is, or null when there is none or it lies outside the workspace (a project's description may name any build folder).</summary>
        internal (string Elf, string? Image)? IdfProgram(string? path) =>
            EspIdfProject.Find(path) is { } idf && WorkFolder.Resolve(Workspace, idf.Elf) != null ? idf : ((string, string?)?)null;

        /// <summary>That a board's program is not where its setting says, in the two languages; null when it is there.</summary>
        internal Told? MissingFirmware(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value!.StartsWith("project", StringComparison.OrdinalIgnoreCase)) return null;
            string? path = ResolveFirmware(value);
            if (path != null && (System.IO.File.Exists(path) || IdfProgram(path) != null)) return null;
            return Workspace == null ? new Told("Yazılım bulunamadı: " + value, "Firmware not found: " + value)
                : new Told("Yazılım API'nin çalışma klasöründe bulunamadı: " + value, "Firmware not found in the API's workspace: " + value);
        }

        /// <summary>[ornek-dili] The built-in programs print in English: each has an English build beside it, made from the same sketch.</summary>
        public bool EnglishPrograms { get; set; }

        /// <summary>A built-in program in a folder, its English build when asked for; null when it is not there.</summary>
        private string? BuiltIn(string folder, string name)
        {
            string path = System.IO.Path.Combine(folder, name);
            string english = System.IO.Path.ChangeExtension(path, ".en.hex");
            if (EnglishPrograms && path.EndsWith(".hex", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(english)) return english;
            return System.IO.File.Exists(path) ? path : null;
        }

        public string? ResolveFirmware(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (FirmwareFile != null) return FirmwareFile(value);
            if (value!.StartsWith("builtin:", StringComparison.Ordinal))
            {
                string name = value.Substring(8);
                foreach (var dir in FirmwareSearchPath)
                    if (BuiltIn(dir, name) is { } p) return p;

                string own = System.IO.Path.Combine(AppContext.BaseDirectory, "Firmware");
                return BuiltIn(own, name) ?? System.IO.Path.Combine(own, name);
            }

            bool elf = value.StartsWith("elf:", StringComparison.OrdinalIgnoreCase);
            string? path = WorkFolder.Resolve(Workspace, elf ? value.Substring(4) : value);
            return path != null && elf ? "elf:" + path : path;
        }
    }

    /// <summary>A board running firmware in the run.</summary>
    public sealed class BoardInfo
    {
        public string ObjectId { get; set; } = string.Empty;
        public string RefDes { get; set; } = string.Empty;

        /// <summary>[nvs] The board's reference inside its world object (its own U1 when it stands alone).</summary>
        public string InnerRefDes { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;

        /// <summary>The world object's own name ("Uno"): a board is found by it too, when the object holds only that board.</summary>
        public string ObjectName { get; set; } = string.Empty;

        public string PartId { get; set; } = string.Empty;
        public string Mcu { get; set; } = string.Empty;
        public string Firmware { get; set; } = string.Empty;
        public bool Running { get; set; }

        /// <summary>
        /// [per-surec] How the board's program fared at the start: running, no_code, build_failed, building (its real-chip build is
        /// under way), load_failed, start_failed, off (the run has no firmware) or hil (a real board stands in for it).
        /// </summary>
        public string State { get; internal set; } = NoCode;

        public const string Runs = "running", NoCode = "no_code", BuildFailed = "build_failed", Building = "building", LoadFailed = "load_failed", StartFailed = "start_failed", Off = "off", Hil = "hil";

        internal void Fared(string state)
        {
            State = state;
            Running = state == Runs;
        }

        /// <summary>[per-surec] What runs on the board, for a debugger: an AVR's Intel HEX, or the source a HAL-model board's sketch was built from.</summary>
        public string? Program { get; internal set; }

        /// <summary>The ATmega328P's co-simulation, on an Uno or a Nano that runs.</summary>
        public FirmwareCoSimulation? Avr { get; internal set; }

        /// <summary>The fast mode's board (the radio medium bridges to it).</summary>
        internal Esp32CoSimulation? Esp;

        /// <summary>The ESP32 board in either mode (fast, or the hardware-compatible one on the Xtensa emulator).</summary>
        public IEsp32Board? Esp32 { get; internal set; }

        /// <summary>[per-surec] Text to the board's serial port, as from the computer it is plugged into; false when it runs no program.</summary>
        public bool Send(string text)
        {
            if (Avr != null) Avr.Mcu.WriteSerial(text);
            else if (Esp32 != null) Esp32.SendSerial(text);
            else return false;
            return true;
        }

        public JsonObject ToJson() => new JsonObject
        {
            ["object"] = ObjectId,
            ["refdes"] = RefDes,
            ["name"] = Name,
            ["part"] = PartId,
            ["mcu"] = Mcu,
            ["firmware"] = Firmware,
            ["running"] = Running,
            ["state"] = State
        };
    }

    /// <summary>
    /// Headless, deterministic stepping of a RobotWin simulation: the analog circuit, the firmware of
    /// every programmable board and the mechanics advance in lockstep with exactly the slicing the app
    /// uses (1 ms chunks, 50 µs with an ATmega328P, 100 µs with an ESP32). No UI, no wall clock: a
    /// step takes as long as the computer needs, so runs can be much faster (or slower) than real time
    /// and two runs with the same seed and the same commands give the same result.
    /// </summary>
    public abstract class SimRunner : IDisposable
    {
        public const double FirmwareSlice = 50e-6;
        public const double Esp32Slice = 100e-6;

        /// <summary>[h13] Fast mode's firmware slices (<see cref="RunnerOptions.Fast"/>).</summary>
        public const double FastFirmwareSlice = 500e-6;
        public const double FastEsp32Slice = 1e-3;

        /// <summary>
        /// [h13] Fast or accurate mode from the next slice on (<see cref="RunnerOptions.Fast"/>): the firmware's slices, the
        /// circuit's PWM by its average (<see cref="AnalogOptions.AveragePwm"/>) and the world's physics (<see cref="ApplyFast"/>).
        /// </summary>
        public bool Fast
        {
            get => Options.Fast;
            set
            {
                Options.Fast = value;
                if (Simulator != null) Simulator.Options.AveragePwm = value;
                ApplyFast();
            }
        }

        /// <summary>[sakin-adim] Whether a world's bodies take longer substeps while nothing changes (<see cref="RunnerOptions.LongerSteps"/>): always in the fast mode.</summary>
        public bool LongerSteps
        {
            get => Options.LongerSteps || Options.Fast;
            set
            {
                Options.LongerSteps = value;
                ApplyFast();
            }
        }

        /// <summary>[h13] The mode's own settings of what a runner adds to the circuit (the world's physics).</summary>
        protected virtual void ApplyFast()
        {
        }

        /// <summary>[yan-yana] A world's rigid bodies step beside the circuit's next millisecond from the next step on (<see cref="RunnerOptions.SideBySide"/>).</summary>
        public bool SideBySide
        {
            get => Options.SideBySide;
            set
            {
                Options.SideBySide = value;
                ApplySideBySide();
            }
        }

        /// <summary>[halat-yaninda] A world's ropes alone step beside the circuit's next slices from the next step on (<see cref="RunnerOptions.RopesBeside"/>).</summary>
        public bool RopesBeside
        {
            get => Options.RopesBeside;
            set
            {
                Options.RopesBeside = value;
                ApplySideBySide();
            }
        }

        protected virtual void ApplySideBySide()
        {
        }

        /// <summary>[h13] The firmware slice the run uses now: the AVR boards', else the ESP32 boards', else none (0).</summary>
        public double FirmwareSliceNow => Avr.Count > 0 ? (Fast ? FastFirmwareSlice : FirmwareSlice) : Esp.Count > 0 ? (Fast ? FastEsp32Slice : Esp32Slice) : 0;

        /// <summary>
        /// [per-surec] The length of a whole slice now: a millisecond, or the boards' slice. A run advanced a whole number of
        /// slices at a time (the app's, by the wall clock) goes through the same states as one advanced in any other pieces.
        /// </summary>
        public double Slice => FirmwareSliceNow is var s && s > 0 ? s : 1e-3;

        // [h13] the last slice's length: an input edge the circuit recorded in it is replayed at least that much later
        private double _lastChunk;

        private const int MaxEvents = 5000;
        private const int MaxSerial = 1_000_000;

        private readonly List<RunnerEvent> _events = new List<RunnerEvent>();
        private readonly Dictionary<string, StringBuilder> _serial = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<DigitalPin, PinCommand> _pinOverrides = new Dictionary<DigitalPin, PinCommand>();
        private readonly Dictionary<AveragedPwmDriver, (double Duty, int Control)> _dutyOverrides = new Dictionary<AveragedPwmDriver, (double, int)>();
        protected readonly List<FirmwareCoSimulation> Avr = new List<FirmwareCoSimulation>();
        protected readonly List<IEsp32Board> Esp = new List<IEsp32Board>();
        protected readonly Dictionary<string, II2cDevice> I2cDevices = new Dictionary<string, II2cDevice>(StringComparer.OrdinalIgnoreCase);
        private readonly SupplyWatch _supplies = new SupplyWatch();
        private readonly SignalLines _signals = new SignalLines();   // [kesme-ucu]

        /// <summary>[havacilik-i2c] The pressure and high-g modules on its buses.</summary>
        private readonly Sandbox.Sensing.FeltModules _felt = new Sandbox.Sensing.FeltModules();

        /// <summary>Firmware replacing a board's own (board refdes or object id → Intel HEX text), applied on reset.</summary>
        public Dictionary<string, string> FirmwareOverrides { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        protected SimRunner(RunnerOptions options)
        {
            Options = options ?? new RunnerOptions();
            Seed = Options.Seed;
            Clock = Options.Clock ?? RunnerOptions.Now;
            Sensors = new SensorRegistry(this);
        }

        public RunnerOptions Options { get; }

        /// <summary>[per-surec] The Unix time (s) this run starts at, at every reset too (<see cref="RunnerOptions.Clock"/>).</summary>
        public double Clock { get; }
        public PartLibrary Library => Options.Library;
        public int Seed { get; protected set; }

        /// <summary>"world" (a .rwworld sandbox) or "vehicle" (a project with a robot car / drone assembly).</summary>
        public abstract string Kind { get; }

        public abstract string Title { get; }
        public AnalogSimulator? Simulator { get; protected set; }
        public CompiledCircuit? Compiled { get; protected set; }
        public double Time => Simulator?.Time ?? 0;
        public SensorRegistry Sensors { get; }
        public List<BoardInfo> Boards { get; } = new List<BoardInfo>();

        /// <summary>Set when the solver gave up (the app pauses); reset to continue.</summary>
        public bool Halted { get; protected set; }

        public string HaltReason { get; protected set; } = string.Empty;

        /// <summary>A step asked of a run that has stopped: nothing here, the error that stopped it where a kind of runner answers with one.</summary>
        protected virtual void StepHalted()
        {
        }

        /// <summary>Objects with a failed (burned, broken) part.</summary>
        public HashSet<string> Failed { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly List<(string Object, RunnerEvent Event)> _faults = new List<(string, RunnerEvent)>();

        /// <summary>
        /// [u8] Every failure of the run in order, each with the object it hit and its area: they stay until the run is reset,
        /// as the failed set does (the events go once drained); the status lists them as "faults".
        /// </summary>
        public IReadOnlyList<(string Object, RunnerEvent Event)> Faults => _faults;

        /// <summary>[u8] A failure: its event, the object it marks as failed, and the fault list.</summary>
        protected void AddFault(RunnerEvent e, string objectId)
        {
            AddEvent(e);
            if (objectId.Length > 0) Failed.Add(objectId);
            if (_faults.Count < 1000) _faults.Add((objectId, e));
        }

        public long StepCalls { get; private set; }
        public double LastStepWall { get; private set; }
        public double LastStepSim { get; private set; }
        public double TotalWall { get; private set; }

        /// <summary>
        /// [perf] Where the wall time of <see cref="Step"/> went, in seconds since loading: the boards' code (AVR and ESP32),
        /// the circuit, the mechanics (with sensors); and the circuit solver's accepted substeps and Newton iterations.
        /// </summary>
        public double FirmwareSeconds { get; private set; }

        public double CircuitSeconds { get; private set; }
        public double MechanicsSeconds { get; private set; }

        /// <summary>[per-surec] The AVR boards' part of <see cref="FirmwareSeconds"/> (the rest is the HAL-model and emulated boards').</summary>
        public double AvrSeconds { get; private set; }

        /// <summary>[per-surec] The radio's part of <see cref="CircuitSeconds"/>, with a real board's and a twin's messages.</summary>
        public double RadioSeconds { get; private set; }

        /// <summary>[per-surec] The sensors' part of <see cref="MechanicsSeconds"/>.</summary>
        public double SensorSeconds { get; protected set; }

        /// <summary>[d13-1] Bytes the boards' code, the circuit and the mechanics allocated on the managed heap since the run began.</summary>
        public long FirmwareBytes { get; private set; }

        /// <summary>[d13-1] See <see cref="FirmwareBytes"/>.</summary>
        public long CircuitBytes { get; private set; }

        /// <summary>[d13-1] See <see cref="FirmwareBytes"/>.</summary>
        public long MechanicsBytes { get; private set; }
        public long CircuitSubsteps { get; private set; }
        public long NewtonIterations { get; private set; }

        /// <summary>
        /// [d6-8] The circuit's accuracy since loading or <see cref="ResetCircuitAccuracy"/>: the accepted steps' worst local
        /// truncation error against its tolerance and in volts, the steps the error control or Newton turned back, and the
        /// steps accepted at the smallest step without converging.
        /// </summary>
        public double CircuitMaxErrorRatio { get; private set; }

        public double CircuitMaxLocalError { get; private set; }
        public long CircuitRejectedSteps { get; private set; }
        public long CircuitForcedSteps { get; private set; }

        /// <summary>[d6-8] Starts the circuit's accuracy figures afresh.</summary>
        public void ResetCircuitAccuracy()
        {
            CircuitMaxErrorRatio = 0;
            CircuitMaxLocalError = 0;
            CircuitRejectedSteps = 0;
            CircuitForcedSteps = 0;
            Simulator?.ResetErrorHeldBy();   // [adimi-tutan]
        }

        public double TotalSim { get; private set; }

        /// <summary>Simulated seconds per wall-clock second of the last step call.</summary>
        public double RealtimeFactor => LastStepWall > 0 ? LastStepSim / LastStepWall : double.NaN;

        public double AverageRealtimeFactor => TotalWall > 0 ? TotalSim / TotalWall : double.NaN;

        /// <summary>
        /// Called after every lockstep slice (dt), for a host that reads anything it likes there. [uc-serit] While somebody listens the
        /// mechanics are stepped in a row (<see cref="Sampled"/>); <see cref="Stepped"/> and <see cref="WhenWhole"/> hold nothing up.
        /// </summary>
        public event Action<double>? Sliced;

        /// <summary>[uc-serit] The same, with the bodies perhaps still on their way to this moment (<see cref="WhenWhole"/> says when they are there).</summary>
        public event Action<double>? AfterSlice;

        /// <summary>
        /// [devre-kosucu] After each step the solver accepts, with its time, for a host that samples the circuit at every one of them
        /// (a scope's probes). Not in a world, whose circuit is solved in parts that step on their own (<see cref="AnalogSimulator.Observe"/>).
        /// </summary>
        public event Action<double>? Substepped;

        /// <summary>
        /// [ornek-serit] After each whole step of the bodies and before the next one begins, with the simulated time it ends at and its
        /// length: forces, contacts and poses of one moment, and nothing running beside the caller. The bodies change at no other time, so
        /// whoever follows them (a virtual IMU, a recording's means, a ROS link) follows them here, whether they run beside the circuit or
        /// not. What it asks of the bodies there takes hold in the step that comes.
        /// </summary>
        public event Action<double, double>? Stepped;

        /// <summary>[uc-serit] Somebody reads the bodies after every slice (<see cref="Sliced"/>): nothing is left running beside the circuit meanwhile.</summary>
        public bool Sampled => Sliced != null;

        // what waits for the bodies, in the order it was asked: a look, or (none) the sensors' reading of a slice
        private readonly List<(Action? Look, double Time, double Slice)> _looks = new List<(Action?, double, double)>();

        /// <summary>[ornek-serit] The mechanics' step that ends at the circuit's present is still running, or held back.</summary>
        protected virtual bool UnderWay => false;

        /// <summary>[ornek-serit] Whether the mechanics say themselves when a step of theirs has ended (<see cref="StepEnded"/>); else each slice is one.</summary>
        protected virtual bool SaysStepped => false;

        /// <summary>
        /// [ornek-serit] <paramref name="look"/> at once where the bodies stand at the present, else as soon as the step that brings them
        /// there has ended (on the thread that steps the run): a sample of the bodies that waits for nobody, and the run is the same with it.
        /// </summary>
        public void WhenWhole(Action look)
        {
            if (UnderWay) _looks.Add((look, 0, 0));
            else look();
        }

        /// <summary>
        /// [algi-serit] The world's sensors read the bodies as they stand at the end of this slice: once the step that brings them there has
        /// ended. Their outputs reach the circuit then, a step later, as a motor's load does; nobody waits for the bodies.
        /// </summary>
        protected void SenseWhenWhole(double time, double slice) => _looks.Add((null, time, slice));

        /// <summary>[algi-serit] The sensors' reading of the slice of this length that ended at this time.</summary>
        protected virtual void Sense(double time, double slice)
        {
        }

        /// <summary>[ornek-serit] A whole step of the mechanics has ended: those who follow them, then the looks that waited for it.</summary>
        protected void StepEnded(double time, double step)
        {
            Stepped?.Invoke(time, step);
            LookNow();
        }

        /// <summary>The looks that waited, at the bodies as they stand.</summary>
        protected void LookNow()
        {
            if (_looks.Count == 0) return;
            try
            {
                for (int i = 0; i < _looks.Count; i++)
                {
                    var (look, time, slice) = _looks[i];
                    if (look != null) look();
                    else Sense(time, slice);
                }
            }
            finally
            {
                _looks.Clear();
            }
        }

        // ================================================================ build / reset

        /// <summary>Rebuilds the run from the loaded document: everything back to its initial state.</summary>
        public void Reset(int? seed = null)
        {
            if (seed.HasValue) Seed = seed.Value;
            Teardown();
            Halted = false;
            HaltReason = string.Empty;
            Failed.Clear();
            _faults.Clear();
            _events.Clear();
            _serial.Clear();
            _pinOverrides.Clear();
            _dutyOverrides.Clear();
            Boards.Clear();
            I2cDevices.Clear();
            _supplies.Clear();
            _signals.Clear();
            _felt.Clear();
            Stress.Clear();
            _shaftFrom = Array.Empty<(AnalogDevice, double)>();
            StepCalls = 0;
            TotalSim = TotalWall = LastStepSim = LastStepWall = 0;
            try
            {
                Build();
                StartSupply();
            }
            catch
            {
                Teardown();   // boards already started (an ESP32's sketch in its own process) do not go on without a run
                throw;
            }

            Sensors.Rebuild();
            Instruments?.Follow(this);   // [alet-api]
        }

        /// <summary>[alet-api] The bench instruments put on the circuit through the API; null until the first one.</summary>
        public RunnerInstruments? Instruments { get; internal set; }

        /// <summary>[tohum] The noise drawn inside the circuit (an HC-SR04's echo) follows the run's seed as the other sensors' does.</summary>
        protected void SeedCircuit(CompiledCircuit compiled)
        {
            foreach (var ranger in compiled.Circuit.Devices.OfType<UltrasonicSensor>()) ranger.NoiseSeed = Seed;
        }

        /// <summary>Compiles the circuit, starts the solver, attaches firmware and mechanics.</summary>
        protected abstract void Build();

        /// <summary>
        /// [supply] The run's power report, as the app's world run keeps it: each rated part's supply pin read after every circuit
        /// step, a brown-out or an over-voltage an event when it happens (headless runs, analyses and the API used to miss them). [besleme-araligi] A
        /// drawing's and a vehicle's parts too: a servo on twelve volts was told of in a world only.
        /// </summary>
        public Sandbox.SupplyMonitor? Supply { get; private set; }

        private void StartSupply()
        {
            Supply = null;
            if (WatchSupplies() is not { Watches.Count: > 0 } monitor) return;
            monitor.Occurred += e =>
            {
                if (e.Kind != Sandbox.SupplyMonitor.EventKind.Ready)
                    AddEvent(new RunnerEvent(e.Time, e.Watch.Name, e.Kind == Sandbox.SupplyMonitor.EventKind.Recovered ? RunnerEventKind.Info : RunnerEventKind.Warning, Sandbox.SupplyMonitor.Describe(e), e.Volts)
                    {
                        Code = e.Kind == Sandbox.SupplyMonitor.EventKind.Recovered ? EventCodes.SupplyRecovered : e.Kind == Sandbox.SupplyMonitor.EventKind.BrownOut ? EventCodes.SupplyLow : EventCodes.SupplyHigh,
                        English = Sandbox.SupplyMonitor.DescribeEnglish(e)
                    });
            };
            Supply = monitor;
        }

        /// <summary>[besleme-araligi] The rated parts' supplies as its circuit has them, or null.</summary>
        private protected abstract Sandbox.SupplyMonitor? WatchSupplies();

        /// <summary>
        /// [cip-besleme] A board as it is told, with whether its chip can run its program now: <c>on</c>, <c>off</c> (less than its
        /// least supply, or held in reset) or <c>burnt</c>; null where nothing runs on it.
        /// </summary>
        private protected JsonObject RowOf(BoardInfo board)
        {
            var row = board.ToJson();
            row["power"] = Compiled != null && Compiled.DevicesOf(board.RefDes).Any(d => d is ChipLoad { IsFailed: true }) ? "burnt"
                : board.Avr is { } avr ? avr.InBrownOut ? "off" : "on"
                : board.Esp32 is { } esp ? esp.State == Firmware.Esp32.Esp32BoardState.Off ? "off" : "on" : null;
            return row;
        }

        /// <summary>[supply] The power-up order, each part's brown-outs and the parts that never got enough, up to now.</summary>
        public List<string> SupplyReport()
        {
            if (Supply == null) return new List<string>();
            Supply.Finish(Time);
            return Supply.Report();
        }


        protected virtual void Teardown()
        {
            foreach (var e in Esp) e.Dispose();
            Esp.Clear();
            Avr.Clear();
            Can = new Firmware.Can.CanNetwork();   // [per-surec] the last run's controllers stayed on the bus after a reset
            foreach (var h in _hil) h.Dispose();   // [hil-seri] a reload lets the real boards go
            _hil.Clear();
            _pumps.Clear();   // [ikiz-ros-canli]
            _looks.Clear();
            _stoodIn.Clear();
            if (Realtime.Locked) LockRealtime(false, Realtime.MaxLagMs);
            if (Simulator != null)
            {
                Simulator.SubstepAccepted = null;
                Simulator.ClearObservers();
            }

            Simulator = null;
            Compiled = null;
        }

        public void Dispose()
        {
            Teardown();
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// [gercek-deger] The values the run's parts have: as an experiment draws them, else as the project's own part-tolerance
        /// setting says. The app's circuit page kept that setting; a run from here took every part at its label.
        /// </summary>
        private protected Design.CompileOptions PartValues(Design.Schematic of, double ambientC) =>
            new Design.CompileOptions { AmbientC = ambientC, Tolerances = Options.Tolerances ?? of.Tolerances, ToleranceRun = Options.ToleranceRun };

        /// <summary>[devre-kosucu] The host's instruments join the circuit (<see cref="RunnerOptions.Instruments"/>).</summary>
        private protected void ConnectInstruments(Design.CompiledCircuit compiled) => Options.Instruments?.Invoke(compiled);

        /// <summary>[gercek-deger] Says that the parts are not at their label values, and which seed drew them.</summary>
        private protected void TellDrawn(Design.Schematic of, Design.CompiledCircuit compiled)
        {
            if ((Options.Tolerances ?? of.Tolerances) is not { Active: true } t) return;
            int values = compiled.ToleranceDraws.Sum(d => d.Value.Count);
            AddEvent(new RunnerEvent(0, "tolerans", RunnerEventKind.Info, $"Gerçekçi parça değerleri (tohum {t.Seed}): {values} değer toleransından çekildi")
            {
                Code = EventCodes.PartValuesDrawn, English = $"Realistic part values (seed {t.Seed}): {values} values drawn from their tolerances"
            });
        }

        /// <param name="split">[split] Solve parts that share only the reference apart, as the app's world does.</param>
        protected AnalogSimulator StartSolver(AnalogCircuit circuit, double ambientC, bool split = false)
        {
            var sim = new AnalogSimulator(circuit, new AnalogOptions
            {
                MaxStep = Options.MaxStep,
                RelTol = Options.RelTol,
                AmbientTempC = ambientC,
                EnableDamage = Options.EnableDamage,
                SplitIndependentParts = split,
                AveragePwm = Options.Fast   // [h13]
            });
            if (Options.StartAtRest) sim.Initialize(InitialState.Zero);   // [rest-start] powered up at t = 0
            else
                try
                {
                    sim.Initialize(InitialState.OperatingPoint);
                }
                catch (AnalogSimulationException)
                {
                    sim.Initialize(InitialState.Zero);
                }

            // split: each board hears the steps of its own pins' part(s) (ObserveBoard)
            if (!split)
                sim.SubstepAccepted = t =>
                {
                    Substepped?.Invoke(t);
                    for (int i = 0; i < Esp.Count; i++) Esp[i].OnSubstep(t);
                };
            return sim;
        }

        /// <summary>
        /// What a board's chip model says (a crash, a dropped supply, memory the real chip does not have, a line wired wrong)
        /// as events. The fast mode's were heard by nobody: a sketch that would not run on the real board looked fine.
        /// </summary>
        private void TellNotes(IEsp32Board esp, BoardInfo board) =>
            esp.Noted += (m, warning) => AddEvent(new RunnerEvent(Simulator?.Time ?? 0, board.Name, warning ? RunnerEventKind.Warning : RunnerEventKind.Info, m.Turkish) { Code = EventCodes.FirmwareLog, English = m.English });

        /// <summary>[split] A board added to a split circuit time-stamps its input edges at its own pins' steps.</summary>
        private void ObserveBoard(IEsp32Board board)
        {
            if (Simulator == null || Compiled == null || !Simulator.Options.SplitIndependentParts) return;
            string prefix = board.BoardRefDes + ".";
            Simulator.Observe(Compiled.NodeByPin.Where(kv => kv.Value > 0 && kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Value), board.OnSubstep);
        }

        // ================================================================ stepping

        /// <summary>
        /// Advances the simulation by <paramref name="seconds"/> of simulated time. Returns the simulated time covered (less only
        /// when the solver halts, or a program stops at a breakpoint).
        /// </summary>
        public double Step(double seconds) => Step(seconds, null);

        /// <summary>[malzeme-oturum] The materials of the world's own that the run was built with; null for none.</summary>
        protected Analysis.Fem.UserMaterials.Table? Materials { get; set; }

        /// <summary>
        /// [per-surec] The same for a host that shares the run with its own work (the app's window): <paramref name="until"/> is
        /// asked after every slice, and the step ends there when it says so. Without <paramref name="settle"/> what runs beside
        /// the circuit (the bodies, the ropes) is left running into the next step; <see cref="Settle"/> ends it.
        /// </summary>
        public double Step(double seconds, Func<bool>? until, bool settle = true)
        {
            var sim = Simulator ?? throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            if (Halted) StepHalted();
            if (Halted || seconds <= 0 || StoppedProgram != null) return 0;
            using var own = Materials?.Enter() ?? default;   // [malzeme-oturum] another world's of the same name are not this one's
            var watch = Stopwatch.StartNew();
            ReadyMechanics();
            double chunk = Math.Min(seconds, Slice);
            if (Avr.Count > 0)
            {
                // [h13] an edge from the last slice is replayed no earlier than the core's present, the mode changed or not
                double latency = Math.Max(Math.Max(chunk, _lastChunk), FirmwareCoSimulation.InputLatency);
                for (int i = 0; i < Avr.Count; i++) Avr[i].Latency = latency;
            }

            _lastChunk = chunk;
            double covered = 0;
            try
            {
                for (long whole = 0; ; whole++)
                {
                    // [per-surec] every slice of a step is the same length to the last bit: a second in one step and in a hundred
                    // are the same run (what was left of a step's length after adding its slices up differed in its last bits)
                    double left = seconds - whole * chunk;
                    if (left <= chunk * 1e-6) break;
                    double dt = left > chunk * (1 - 1e-6) ? chunk : left;
                    long t0 = Stopwatch.GetTimestamp(), b0 = GC.GetAllocatedBytesForCurrentThread();
                    BeginMechanics();   // [uc-serit]
                    bool mechanicsFirst = Options.MechanicsFirst;
                    if (mechanicsFirst) AdvanceMechanics(dt);   // [order] the order check's run
                    long tf = Stopwatch.GetTimestamp(), bf = GC.GetAllocatedBytesForCurrentThread();
                    // [debug] [d8-7] a program stopping at a breakpoint inside the slice stops the circuit at that very instant
                    object? stopped = null;
                    if (BoardsBeside()) AdvanceBeside(dt, sim.Time);
                    else
                        for (int i = 0; i < Avr.Count; i++)
                        {
                            double ran = Avr[i].Advance(dt, sim.Time);
                            if (!Avr[i].Halted || (stopped != null && ran >= dt)) continue;
                            stopped ??= Avr[i];
                            dt = Math.Min(dt, ran);
                        }

                    // [cip-onde] the chips' next slice beside the circuit's this one, when there is a next one
                    if (stopped == null && Avr.Count < ParallelBoardsFrom && seconds - (whole + 1) * chunk > chunk * (1 - 1e-6))
                        for (int i = 0; i < Avr.Count; i++) Avr[i].StartAhead(chunk, sim.Time + dt);
                    long ta = Stopwatch.GetTimestamp();
                    AvrSeconds += (ta - tf) / (double)Stopwatch.Frequency;
                    if (dt > 0)
                    {
                        for (int i = 0; i < Esp.Count; i++) Esp[i].Advance(dt, sim.Time);
                        for (int i = 0; i < Esp.Count; i++)
                        {
                            if (!Esp[i].BreakHalted) continue;
                            stopped ??= Esp[i];
                            dt = Math.Max(0, Math.Min(dt, Esp[i].BreakTime - sim.Time));
                        }
                    }

                    long t1 = Stopwatch.GetTimestamp(), b1 = GC.GetAllocatedBytesForCurrentThread();
                    if (stopped != null && dt <= 1e-15)
                    {
                        FirmwareSeconds += (t1 - tf) / (double)Stopwatch.Frequency;
                        break;
                    }

                    BeforeCircuit(sim, dt);
                    for (int i = 0; i < _hil.Count; i++) _hil[i].Pump(sim.Time);   // [hil-seri] a real board's writes, before the overrides take hold
                    if (_pumps.Count > 0) Pump(sim.Time);   // [ikiz-ros-canli] a live twin's messages
                    _signals.Drive(sim.Time, dt);
                    ApplyOverrides(sim);
                    RadioSeconds += (Stopwatch.GetTimestamp() - t1) / (double)Stopwatch.Frequency;
                    sim.Step(dt);
                    Instruments?.Look(sim.Time);   // [alet-api]
                    _supplies.Look();
                    Stress.Look(sim, AmbientC);   // [ariza-api]
                    Supply?.Sample(sim.Time, sim);   // [supply]
                    long t2 = Stopwatch.GetTimestamp(), b2 = GC.GetAllocatedBytesForCurrentThread();
                    if (!mechanicsFirst) AdvanceMechanics(dt);
                    long t3 = Stopwatch.GetTimestamp(), b3 = GC.GetAllocatedBytesForCurrentThread();
                    FirmwareSeconds += (t1 - tf) / (double)Stopwatch.Frequency;
                    CircuitSeconds += (t2 - t1) / (double)Stopwatch.Frequency;
                    MechanicsSeconds += (t3 - t2 + tf - t0) / (double)Stopwatch.Frequency;
                    FirmwareBytes += b1 - bf;   // [d13-1]
                    CircuitBytes += b2 - b1;
                    MechanicsBytes += b3 - b2 + bf - b0;
                    CircuitSubsteps += sim.Statistics.Substeps;
                    NewtonIterations += sim.Statistics.NewtonIterations;
                    CircuitRejectedSteps += sim.Statistics.RejectedSteps;   // [d6-8]
                    CircuitForcedSteps += sim.Statistics.ForcedSteps;
                    if (sim.Statistics.MaxErrorRatio > CircuitMaxErrorRatio)
                    {
                        CircuitMaxErrorRatio = sim.Statistics.MaxErrorRatio;
                        CircuitMaxLocalError = sim.Statistics.MaxLocalError;
                    }

                    covered = whole * chunk + dt;
                    if (Realtime.Locked) KeepRealtime(sim.Time, t0);   // [hil-zaman]
                    if (!SaysStepped) StepEnded(sim.Time, dt);   // [ornek-serit]
                    AfterSlice?.Invoke(dt);
                    Sliced?.Invoke(dt);
                    DrainSolverEvents(sim);
                    DrainMechanicsEvents();
                    if (stopped != null || (until != null && until())) break;
                }
            }
            catch (AnalogSimulationException ex)
            {
                SolverStopped(ex);
            }
            finally
            {
                for (int i = 0; i < Avr.Count; i++) Avr[i].DropAhead();   // [cip-onde] nobody finds a chip ahead of the circuit after a step
            }

            if (settle) Settle();   // [yan-yana] what was left beside the last slices: the caller sees a whole step
            StepCalls++;
            LastStepWall = watch.Elapsed.TotalSeconds;
            LastStepSim = covered;
            TotalWall += LastStepWall;
            TotalSim += covered;
            return covered;
        }

        /// <summary>[yan-yana] Ends what a step left running beside the circuit (<see cref="Step(double, Func{bool}, bool)"/> without its settling).</summary>
        public void Settle()
        {
            try
            {
                SettleMechanics();
                DrainMechanicsEvents();   // what the step that ends here had to say
            }
            catch (AnalogSimulationException ex)
            {
                SolverStopped(ex);
            }
        }

        /// <summary>[per-surec] A run the solver stopped may try to go on from where it stands (Continue in the app).</summary>
        public void Retry()
        {
            Halted = false;
            HaltReason = string.Empty;
        }

        private void SolverStopped(AnalogSimulationException ex)
        {
            Halted = true;
            HaltReason = ex.Message;
            AddFault(new RunnerEvent(Time, "çözücü", RunnerEventKind.Failure, "Simülasyon durdu: " + Told.Of(ex).Turkish) { Area = FaultArea.Solver, Code = EventCodes.SolverStopped, English = "The simulation stopped: " + Told.Of(ex).English }, string.Empty);
        }

        // ================================================================ [bigscene] many AVR boards, side by side

        /// <summary>[bigscene] From how many Unos their slices run side by side (below it, the hand-over costs more than it saves).</summary>
        public const int ParallelBoardsFrom = 4;

        // What the boards running side by side said in a slice, each board's by itself: told in the boards' order when all have run
        private readonly List<List<(BoardInfo? Board, string? Text, RunnerEvent? Event)>> _beside = new List<List<(BoardInfo?, string?, RunnerEvent?)>>();

        [ThreadStatic]
        private static List<(BoardInfo? Board, string? Text, RunnerEvent? Event)>? _saidBeside;

        /// <summary>
        /// [bigscene] Each Uno runs its own chip on its own pins and only reads the circuit, so within a slice they are independent:
        /// they may share the cores when there are enough of them, unless one can stop at a breakpoint (the world stops at that
        /// instant with it, which only the one-by-one loop can do) or two can talk within the slice (a CAN bus of the world's).
        /// </summary>
        private bool BoardsBeside()
        {
            if (Avr.Count < ParallelBoardsFrom || Environment.ProcessorCount < 2 || Can.Buses.Count > 0) return false;
            for (int i = 0; i < Avr.Count; i++)
                if (Avr[i].Halted || Avr[i].Mcu.DebugHook != null) return false;
            return true;
        }

        private void AdvanceBeside(double dt, double time)
        {
            while (_beside.Count < Avr.Count) _beside.Add(new List<(BoardInfo?, string?, RunnerEvent?)>());
            Mechanics.WorkTeam.Each(Avr.Count, i =>
            {
                _saidBeside = _beside[i];
                try
                {
                    Avr[i].Advance(dt, time);
                }
                finally
                {
                    _saidBeside = null;
                }
            });
            for (int i = 0; i < Avr.Count; i++)
            {
                var said = _beside[i];
                if (said.Count == 0) continue;
                foreach (var (board, text, e) in said)
                    if (e != null) AddEvent(e);
                    else AppendSerial(board!, text!);
                said.Clear();
            }
        }

        // ================================================================ [hil-seri] a real board in the loop

        private readonly List<Hil.HilLink> _hil = new List<Hil.HilLink>();
        private readonly List<Action<double>> _pumps = new List<Action<double>>();

        /// <summary>[ikiz-ros-canli] Work done with each step slice at its simulated time (a live twin taking its messages); a reload drops it.</summary>
        public void AddPump(Action<double> pump) => _pumps.Add(pump);

        public bool RemovePump(Action<double> pump) => _pumps.Remove(pump);

        /// <summary>[ornek-serit] They look at the bodies (a film's picture, a twin's joints): each slice's once the bodies are there.</summary>
        private void Pump(double time) => WhenWhole(() =>
        {
            for (int i = 0; i < _pumps.Count; i++) _pumps[i](time);
        });

        private readonly Dictionary<BoardInfo, (FirmwareCoSimulation? Avr, IEsp32Board? Esp, string State, string Firmware)> _stoodIn =
            new Dictionary<BoardInfo, (FirmwareCoSimulation?, IEsp32Board?, string, string)>();

        public IReadOnlyList<Hil.HilLink> HilLinks => _hil;

        /// <summary>
        /// A real board stands in for a world board: the world board's firmware stops, its pins follow the real board's
        /// writes, its inputs go to the real board. The wall clock lock comes on with it (the real board lives in real time).
        /// </summary>
        public Hil.HilLink ConnectHil(string? board, Hil.IHilTransport line, double slowMs = 50, bool lockRealtime = true)
        {
            if (Simulator == null || Compiled == null) throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            var b = ResolveBoard(board);
            if (_hil.Any(h => h.Board == b)) throw new ApiException(ApiException.InvalidParams, b.RefDes + " is already connected to a real board", "already_connected");
            var link = new Hil.HilLink(this, b, line, slowMs);
            _stoodIn[b] = (b.Avr, b.Esp32, b.State, b.Firmware);
            if (b.Avr != null) Avr.Remove(b.Avr);
            if (b.Esp32 != null) Esp.Remove(b.Esp32);
            b.Fared(BoardInfo.Hil);
            b.Firmware = "(HIL " + line.Describe + ")";
            link.StoodIn = true;
            _hil.Add(link);
            if (lockRealtime && !Realtime.Locked) LockRealtime(true, Realtime.MaxLagMs);
            return link;
        }

        /// <summary>The real board leaves: the world board's pins are let go and its own firmware runs again.</summary>
        public bool DisconnectHil(string? board)
        {
            var b = ResolveBoard(board);
            var link = _hil.FirstOrDefault(h => h.Board == b);
            if (link == null) return false;
            _hil.Remove(link);
            link.Dispose();
            foreach (var name in Compiled!.DevicesOf(b.RefDes).OfType<DigitalPin>().Where(p => _pinOverrides.ContainsKey(p)).ToList())
            {
                name.StopPwm();
                _pinOverrides.Remove(name);
            }

            if (_stoodIn.TryGetValue(b, out var was))
            {
                if (was.Avr != null && !Avr.Contains(was.Avr)) Avr.Add(was.Avr);
                if (was.Esp != null && !Esp.Contains(was.Esp)) Esp.Add(was.Esp);
                b.Fared(was.State);
                b.Firmware = was.Firmware;
                _stoodIn.Remove(b);
            }

            if (_hil.Count == 0 && Realtime.Locked) LockRealtime(false, Realtime.MaxLagMs);
            return true;
        }

        // ================================================================ [hil-zaman] the wall clock lock

        public sealed class RealtimeState
        {
            public bool Locked { get; internal set; }
            public double MaxLagMs { get; internal set; } = 50;
            public double LagMs { get; internal set; }
            public double WorstLagMs { get; internal set; }
            public bool Behind { get; internal set; }
            public double BehindSeconds { get; internal set; }
            internal long StartTicks;
            internal double StartSim;
            internal double LastCheck;
            internal double Firmware0, Circuit0, Mechanics0;
        }

        public RealtimeState Realtime { get; } = new RealtimeState();

        public void LockRealtime(bool on, double maxLagMs)
        {
            Realtime.Locked = on;
            Realtime.MaxLagMs = maxLagMs > 0 ? maxLagMs : 50;
            Realtime.StartTicks = Stopwatch.GetTimestamp();
            Realtime.StartSim = Time;
            Realtime.LagMs = 0;
            Realtime.WorstLagMs = 0;
            Realtime.Behind = false;
            Realtime.BehindSeconds = 0;
            Realtime.Firmware0 = FirmwareSeconds;
            Realtime.Circuit0 = CircuitSeconds;
            Realtime.Mechanics0 = MechanicsSeconds;
        }

        /// <summary>Waits while the run is ahead of the wall clock; when it is behind, it keeps going and says by how much.</summary>
        private void KeepRealtime(double simTime, long sliceStart)
        {
            var rt = Realtime;
            double wall = (Stopwatch.GetTimestamp() - rt.StartTicks) / (double)Stopwatch.Frequency;
            double ahead = simTime - rt.StartSim - wall;
            if (ahead > 0)
            {
                if (ahead > 0.002) System.Threading.Thread.Sleep((int)(ahead * 1000) - 1);
                long until = rt.StartTicks + (long)((simTime - rt.StartSim) * Stopwatch.Frequency);
                while (Stopwatch.GetTimestamp() < until) System.Threading.Thread.SpinWait(50);
                rt.LagMs = 0;
            }
            else rt.LagMs = -ahead * 1000;

            if (rt.LagMs > rt.WorstLagMs) rt.WorstLagMs = rt.LagMs;
            if (rt.LagMs > rt.MaxLagMs)
            {
                if (!rt.Behind)
                {
                    rt.Behind = true;
                    var slow = Slowest();
                    AddEvent(new RunnerEvent(simTime, "gerçek zaman", RunnerEventKind.Warning,
                        string.Format(CultureInfo.InvariantCulture, "Simülasyon duvar saatinin {0:0} ms gerisinde (en yavaş: {1})", rt.LagMs, slow.Subsystem), rt.LagMs)
                        { Code = EventCodes.RealtimeBehind, English = string.Format(CultureInfo.InvariantCulture, "The run is {0:0} ms behind the wall clock (slowest: {1})", rt.LagMs, slow.Subsystem) });
                }
            }
            else if (rt.Behind && rt.LagMs < rt.MaxLagMs / 2)
            {
                rt.Behind = false;
                AddEvent(new RunnerEvent(simTime, "gerçek zaman", RunnerEventKind.Info, "Simülasyon duvar saatine yetişti")
                    { Code = EventCodes.RealtimeCaughtUp, English = "The run caught up with the wall clock" });
            }

            if (rt.Behind) rt.BehindSeconds += Math.Max(0, simTime - rt.LastCheck);
            rt.LastCheck = simTime;
        }

        /// <summary>Which part of the step took the most wall time since the lock came on, in ms per simulated second.</summary>
        public (string Subsystem, double MsPerSimSecond) Slowest()
        {
            double sim = Math.Max(1e-9, Time - Realtime.StartSim);
            var parts = new[]
            {
                ("firmware", FirmwareSeconds - Realtime.Firmware0),
                ("circuit", CircuitSeconds - Realtime.Circuit0),
                ("mechanics", MechanicsSeconds - Realtime.Mechanics0)
            };
            var worst = parts.OrderByDescending(p => p.Item2).First();
            return (worst.Item1, worst.Item2 / sim * 1000);
        }

        public JsonObject RealtimeJson()
        {
            var slow = Slowest();
            return new JsonObject
            {
                ["locked"] = Realtime.Locked,
                ["lag_ms"] = Math.Round(Realtime.LagMs, 2),
                ["worst_lag_ms"] = Math.Round(Realtime.WorstLagMs, 2),
                ["max_lag_ms"] = Realtime.MaxLagMs,
                ["behind"] = Realtime.Behind,
                ["behind_s"] = Math.Round(Realtime.BehindSeconds, 4),
                ["slowest"] = new JsonObject { ["subsystem"] = slow.Subsystem, ["ms_per_sim_s"] = Math.Round(slow.MsPerSimSecond, 2) }
            };
        }

        /// <summary>[d8-7] The board whose sketch stands at a breakpoint (the run waits for it), or null.</summary>
        public IEsp32Board? BreakBoard
        {
            get
            {
                for (int i = 0; i < Esp.Count; i++)
                    if (Esp[i].BreakHalted) return Esp[i];
                return null;
            }
        }

        /// <summary>[per-surec] What stands at a breakpoint and holds the run: an AVR's co-simulation or an ESP32 (<see cref="BreakBoard"/>), or null.</summary>
        public object? StoppedProgram
        {
            get
            {
                for (int i = 0; i < Avr.Count; i++)
                    if (Avr[i].Halted) return Avr[i];
                return BreakBoard;
            }
        }

        protected abstract void AdvanceMechanics(double dt);

        /// <summary>[uc-serit] A step begins: whether its mechanics may run beside the circuit (<see cref="Sampled"/>).</summary>
        protected virtual void ReadyMechanics()
        {
        }

        /// <summary>[uc-serit] A slice begins: a mechanics step held back since the last one goes on beside it.</summary>
        protected virtual void BeginMechanics()
        {
        }

        /// <summary>
        /// What drives the circuit's inputs in this slice, before the circuit steps (the radio's receivers): the app's world
        /// session does it in the same place.
        /// </summary>
        protected virtual void BeforeCircuit(AnalogSimulator sim, double dt)
        {
        }

        /// <summary>[yan-yana] Ends a mechanics step left under way beside the circuit (a world's bodies), at the end of a call to Step.</summary>
        protected virtual void SettleMechanics()
        {
        }

        protected virtual void DrainMechanicsEvents()
        {
        }

        private void DrainSolverEvents(AnalogSimulator sim)
        {
            if (sim.Events.Count == 0) return;
            foreach (var e in sim.DrainEvents())
            {
                string obj = ObjectOfDevice(e.DeviceId);
                var kind = e.Kind == AnalogEventKind.Failure ? RunnerEventKind.Failure : e.Kind == AnalogEventKind.Warning ? RunnerEventKind.Warning : RunnerEventKind.Info;
                if (kind == RunnerEventKind.Failure) AddFault(new RunnerEvent(e.Time, e.DeviceId, kind, e.Message) { Area = FaultAreas.OfDevice(e.DeviceId), Code = e.Code, English = e.English, ObjectId = e.DeviceId, OfCircuit = true }, obj);
                else AddEvent(new RunnerEvent(e.Time, e.DeviceId, kind, e.Message) { Code = e.Code, English = e.English, ObjectId = e.DeviceId, OfCircuit = true });
            }
        }

        /// <summary>Object (world) or part (vehicle) a device belongs to.</summary>
        protected virtual string ObjectOfDevice(string deviceId)
        {
            int dot = deviceId.IndexOf('.');
            return dot > 0 ? deviceId.Substring(0, dot) : deviceId;
        }

        public void AddEvent(RunnerEvent e)
        {
            if (_saidBeside is { } later)
            {
                later.Add((null, null, e));
                return;
            }

            EventCount++;
            _events.Add(e);
            if (_events.Count <= MaxEvents) return;
            DroppedEvents += _events.Count - MaxEvents;
            _events.RemoveRange(0, _events.Count - MaxEvents);
        }

        /// <summary>[machine-events] Events the full queue let go (the oldest first), so a client knows it missed some.</summary>
        public long DroppedEvents { get; private set; }

        public List<RunnerEvent> DrainEvents(int max = int.MaxValue)
        {
            int n = Math.Min(max, _events.Count);
            var list = _events.GetRange(0, n);
            _events.RemoveRange(0, n);
            return list;
        }

        public int PendingEvents => _events.Count;

        /// <summary>[api-anlik] Every event raised so far, drained or not: a subscriber's mark.</summary>
        public long EventCount { get; private set; }

        /// <summary>[api-anlik] The events raised after the <paramref name="count"/>th that are still queued (a push to subscribers).</summary>
        public List<RunnerEvent> EventsSince(long count)
        {
            long fresh = EventCount - count;
            if (fresh <= 0) return new List<RunnerEvent>();
            int n = (int)Math.Min(fresh, _events.Count);
            return _events.GetRange(_events.Count - n, n);
        }

        // ================================================================ firmware

        /// <summary>[kart-topragi] Its chip runs from its 5 V line against its own ground: one whose ground wire was forgotten has no supply, whatever its line stands at against another's.</summary>
        protected FirmwareCoSimulation? AttachAvr(BoardInfo board, string hex)
        {
            try
            {
                var mcu = new Atmega328P();
                mcu.LoadHex(hex);
                var cosim = new FirmwareCoSimulation(mcu, Compiled!, board.RefDes, () => Simulator == null ? 0 : Compiled!.PinVoltage(Simulator, board.RefDes, "5V") - Compiled.PinVoltage(Simulator, board.RefDes, "GND1"))
                {
                    // [isi-etken] its clock's source at its board's temperature (the world's; the room's in a circuit alone)
                    ClockSource = FirmwareCoSimulation.ClockSourceOf(board.PartId), BoardTemperature = () => TemperatureOf(board.RefDes)
                };
                cosim.SerialOutput += text => AppendSerial(board, text);
                Avr.Add(cosim);
                board.Avr = cosim;
                board.Program = hex;
                board.Fared(BoardInfo.Runs);
                board.Mcu = "atmega328p";
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Info, $"Yazılım çalışıyor: {board.Firmware} (ATmega328P @ 16 MHz)") { Code = EventCodes.FirmwareRunning, English = $"Firmware running: {board.Firmware} (ATmega328P @ 16 MHz)" });
                return cosim;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is FormatException || ex is UnauthorizedAccessException)
            {
                board.Fared(BoardInfo.LoadFailed);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, "Yazılım yüklenemedi: " + Told.Of(ex).Turkish) { Code = EventCodes.FirmwareLoadFailed, English = "The firmware could not be loaded: " + Told.Of(ex).English });
                return null;
            }
        }

        /// <param name="parameters">The board part's parameters (its run mode), unless <see cref="RunnerOptions.Esp32Mode"/> sets every board's.</param>
        protected IEsp32Board? AttachEsp32(BoardInfo board, string? source, IReadOnlyDictionary<string, string>? parameters = null)
        {
            bool rp2040 = Rp2040Parts.IsRp2040Part(board.PartId);   // [rp2040] a Pico: the same model, built as an RP2040
            var stm32Board = Stm32Parts.Board(board.PartId);         // [stm32] a Blue Pill or a Nucleo: built as that STM32
            bool stm32 = stm32Board != null;
            board.Mcu = rp2040 ? "rp2040" : stm32Board?.Mcu ?? "esp32";
            if (string.IsNullOrWhiteSpace(source))
            {
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, rp2040 ? "Pico'da kod yok." : stm32 ? "STM32'de kod yok." : "ESP32'de kod yok.")
                    { Code = EventCodes.FirmwareMissing, English = (rp2040 ? "The Pico" : stm32 ? "The STM32" : "The ESP32") + " has no code." });
                return null;
            }

            if (rp2040) return AttachRp2040(board, source!);
            if (stm32Board != null) return AttachStm32(board, source!, stm32Board);

            bool hardware = Options.Esp32Mode != null
                ? Options.Esp32Mode == Esp32Parts.HardwareMode || string.Equals(Options.Esp32Mode, "hardware", StringComparison.OrdinalIgnoreCase)
                : Esp32Parts.IsHardwareMode(parameters);
            if (hardware && AttachEmulatedEsp32(board, source!) is { } emulated) return emulated;

            string? dll = Options.Esp32Builder?.Invoke(source!);
            if (dll == null)
            {
                // [esp32hw] a sketch the fast mode cannot build (a library it lacks, no compiler here) runs its real-chip build
                if (!hardware && Options.Esp32HardwareBuilder is { } chipBuilder && Esp32Parts.EmulatorGap(source!) == null)
                {
                    if (chipBuilder(source!) is { } chip)
                    {
                        AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning,
                            string.Format(System.Globalization.CultureInfo.InvariantCulture, Esp32Parts.FastModeFallback, Esp32SketchCache.LastError ?? "derleme hatası"))
                        { Code = EventCodes.Esp32ModeFallback, English = "Fast mode cannot build this sketch (" + (Esp32SketchCache.LastError ?? "a build error") + "); the board runs in hardware-compatible mode on the real chip's build." });
                        return AttachChipBuild(board, chip.Elf, chip.Image);
                    }

                    if (Options.Esp32HardwareMissing?.Invoke(board, source!, true) is { } wait)
                    {
                        board.Fared(BoardInfo.Building);
                        AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, wait.Turkish) { Code = EventCodes.Esp32ModeFallback, English = wait.English });
                        return null;
                    }
                }

                board.Fared(BoardInfo.BuildFailed);
                AddEvent(BuildFailed(board, "ESP32", Options.Esp32Builder != null));
                return null;
            }

            try
            {
                var cosim = new Esp32CoSimulation(dll, Compiled!, board.RefDes, null, new Esp32Options { RandomSeed = (ulong)(uint)Seed * 2654435761UL + 1 });
                RestoreFlash(board, cosim);   // [nvs]
                HalBoardRuns(board, cosim, source!);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Info, "Yazılım çalışıyor (ESP32 HAL modeli)") { Code = EventCodes.FirmwareRunning, English = "Firmware running (the ESP32 HAL model)" });
                return cosim;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is BadImageFormatException || ex is InvalidOperationException || ex is System.IO.IOException)
            {
                board.Fared(BoardInfo.StartFailed);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, "ESP32 başlatılamadı: " + Told.Of(ex).Turkish) { Code = EventCodes.FirmwareStartFailed, English = "The ESP32 could not start: " + Told.Of(ex).English });
                return null;
            }
        }

        /// <summary>A board whose sketch runs on the HAL model joins the run.</summary>
        private void HalBoardRuns(BoardInfo board, Esp32CoSimulation cosim, string source)
        {
            Runs(board, cosim);
            board.Esp = cosim;
            board.Program = source;
        }

        private void Runs(BoardInfo board, IEsp32Board esp)
        {
            esp.SerialOutput += text => AppendSerial(board, text);
            TellNotes(esp, board);
            Esp.Add(esp);
            ObserveBoard(esp);
            board.Esp32 = esp;
            board.Fared(BoardInfo.Runs);
        }

        /// <summary>[d8-3] An ESP32 running a program built outside (ESP-IDF's ELF and its merged flash image) on the Xtensa emulator.</summary>
        protected IEsp32Board? AttachEsp32Elf(BoardInfo board, string elf, string? image)
        {
            board.Mcu = "esp32 (emulator)";
            try
            {
                var emulated = new Esp32EmulatedBoard(System.IO.File.ReadAllBytes(elf), image != null ? System.IO.File.ReadAllBytes(image) : null, Compiled!, board.RefDes);
                RestoreFlash(board, emulated);   // [nvs]
                Runs(board, emulated);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Info, "Yazılım çalışıyor: " + System.IO.Path.GetFileName(elf) + " (RobotWin Xtensa emülatörü)")
                    { Code = EventCodes.FirmwareRunning, English = "Firmware running: " + System.IO.Path.GetFileName(elf) + " (the RobotWin Xtensa emulator)" });
                return emulated;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                board.Fared(BoardInfo.StartFailed);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, "ESP32 emülatörü başlatılamadı: " + Told.Of(ex).Turkish) { Code = EventCodes.FirmwareStartFailed, English = "The ESP32 emulator could not start: " + Told.Of(ex).English });
                return null;
            }
        }

        /// <summary>
        /// [esp32hw] A hardware-compatible ESP32: the sketch's real-chip build on the Xtensa emulator, as the app runs it. Null
        /// (after saying why) when the sketch needs what the emulator lacks or there is no build: the board runs as the fast mode.
        /// </summary>
        private IEsp32Board? AttachEmulatedEsp32(BoardInfo board, string source)
        {
            if (Esp32Parts.EmulatorGap(source) is { } gap)
            {
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, string.Format(System.Globalization.CultureInfo.InvariantCulture, Esp32Parts.HardwareModeGapNotice, gap))
                { Code = EventCodes.Esp32HardwareGap, English = "Hardware-compatible mode: this sketch uses " + gap + ", which the Xtensa emulator does not have yet; this board runs in fast mode." });
                return null;
            }

            if (Options.Esp32HardwareBuilder?.Invoke(source) is { } build) return AttachChipBuild(board, build.Elf, build.Image);
            if (Options.Esp32HardwareMissing?.Invoke(board, source, false) is { } why)
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, why.Turkish) { Code = EventCodes.Esp32ModeFallback, English = why.English });
            else
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, Esp32Parts.HardwareModeNoToolchain)
                { Code = EventCodes.ToolchainMissing, English = "Hardware-compatible mode needs the ESP32 toolchain (Code → Real board → install the toolchain); until then this board runs in fast mode." });
            return null;
        }

        /// <summary>[esp32hw] A sketch's real-chip build on the Xtensa emulator.</summary>
        private IEsp32Board? AttachChipBuild(BoardInfo board, byte[] elf, byte[]? image)
        {
            try
            {
                var emulated = new Esp32EmulatedBoard(elf, image, Compiled!, board.RefDes);
                RestoreFlash(board, emulated);   // [nvs]
                Runs(board, emulated);
                board.Mcu = "esp32 (emulator)";
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Info, "Yazılım çalışıyor (gerçek yonga yazılımı, RobotWin Xtensa emülatörü)") { Code = EventCodes.FirmwareRunning, English = "Firmware running (the real chip's build on the RobotWin Xtensa emulator)" });
                return emulated;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is ArgumentException)
            {
                board.Fared(BoardInfo.StartFailed);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, "ESP32 emülatörü başlatılamadı: " + Told.Of(ex).Turkish) { Code = EventCodes.FirmwareStartFailed, English = "The ESP32 emulator could not start: " + Told.Of(ex).English });
                return null;
            }
        }

        /// <summary>[nvs] An ESP32 starts with the flash its world kept for it (none outside a world).</summary>
        protected virtual void RestoreFlash(BoardInfo board, IEsp32Board esp)
        {
        }

        public static bool IsEsp32Part(string partId) => partId.StartsWith("esp32", StringComparison.OrdinalIgnoreCase);

        /// <summary>[rp2040] A board whose sketch runs on the Arduino HAL model: an ESP32 or a Raspberry Pi Pico.</summary>
        public static bool IsHalModelPart(string partId) => IsEsp32Part(partId) || Rp2040Parts.IsRp2040Part(partId) || Stm32Parts.IsStm32Part(partId);

        /// <summary>
        /// [esp32-headless] Why a HAL-model board idles, said so it can be mended: the host has no build for the fast mode
        /// (a program of its own gives ApiHostOptions.Esp32Builder, as the app and RobotWin.Headless do), this computer has no
        /// MSVC, or the sketch's first error. It said "did not build" for all three, even where nothing had been tried.
        /// </summary>
        private static RunnerEvent BuildFailed(BoardInfo board, string chip, bool hasBuilder)
        {
            string tr, en;
            if (!hasBuilder)
            {
                tr = chip + " çizimi derlenmedi: bu ana bilgisayarda hızlı mod derleyicisi tanımlı değil (uygulama ve RobotWin.Headless tanımlar; kendi programınızda ApiHostOptions.Esp32Builder) — kart boşta.";
                en = "The " + chip + " sketch was not built: this host has no fast-mode build (the app and RobotWin.Headless have one; a program of its own sets ApiHostOptions.Esp32Builder); the board idles.";
            }
            else if (Esp32SketchCache.LastError is { } why && why != Esp32SketchCompiler.MissingToolchain.English)
            {
                // (the builder's own reason first: a host's builder need not be the one this computer lacks)
                tr = chip + " çizimi derlenemedi: " + why + " — kart boşta.";
                en = "The " + chip + " sketch did not build: " + why + "; the board idles.";
            }
            else if (!Esp32SketchCompiler.IsToolchainAvailable)
            {
                tr = chip + " çizimi bu bilgisayarda derlenemiyor (" + Esp32SketchCompiler.MissingToolchain.Turkish + ") — kart boşta.";
                en = "The " + chip + " sketch cannot build on this computer (" + Esp32SketchCompiler.MissingToolchain.English + "); the board idles.";
            }
            else
            {
                tr = chip + " çizimi derlenemedi — kart boşta.";
                en = "The " + chip + " sketch did not build; the board idles.";
            }

            return new RunnerEvent(0, board.Name, RunnerEventKind.Warning, tr) { Code = EventCodes.FirmwareBuildFailed, English = en };
        }

        /// <summary>[avr-basliksiz] A firmware file that is a sketch's source (built for the run), not its HEX.</summary>
        protected static bool IsSketchFile(string path) =>
            path.EndsWith(".ino", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// [avr-basliksiz] An Uno's or a Nano's sketch that came without its build, built for the run; null (the board idles)
        /// with an event saying why: no builder on this host, no arduino-cli, or the sketch's first error.
        /// </summary>
        protected string? BuildAvrSketch(BoardInfo board, string source)
        {
            string? fqbn = Firmware.ArduinoCli.FqbnFor(board.PartId);
            if (fqbn == null) return null;
            string? hex = Options.AvrBuilder?.Invoke(source, fqbn);
            if (hex != null)
            {
                board.Firmware = string.IsNullOrEmpty(board.Firmware) ? "sketch.ino" : board.Firmware;
                return hex;
            }

            string tr, en;
            if (Options.AvrBuilder == null)
            {
                tr = "Arduino çizimi derlenmedi: bu ana bilgisayarda AVR derleyicisi tanımlı değil (uygulama ve RobotWin.Headless tanımlar; kendi programınızda ApiHostOptions.AvrBuilder) — kart boşta.";
                en = "The Arduino sketch was not built: this host has no AVR build (the app and RobotWin.Headless have one; a program of its own sets ApiHostOptions.AvrBuilder); the board idles.";
            }
            else if (Firmware.AvrSketchCache.LastError is { } why)
            {
                tr = "Arduino çizimi derlenemedi: " + why + " — kart boşta.";
                en = "The Arduino sketch did not build: " + why + "; the board idles.";
            }
            else
            {
                tr = "Arduino çizimi derlenemedi — kart boşta.";
                en = "The Arduino sketch did not build; the board idles.";
            }

            board.Fared(BoardInfo.BuildFailed);
            AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, tr) { Code = EventCodes.FirmwareBuildFailed, English = en });
            return null;
        }

        /// <summary>[rp2040] A Raspberry Pi Pico: its sketch built as an RP2040's, run by the HAL model with the Pico's pins.</summary>
        private IEsp32Board? AttachRp2040(BoardInfo board, string source)
        {
            bool wireless = Rp2040Parts.IsPicoW(board.PartId);
            string? dll = Options.Rp2040Builder?.Invoke(wireless ? Rp2040Parts.PicoWMarker + source : source);   // [pico-w] built with its names
            if (dll == null)
            {
                board.Fared(BoardInfo.BuildFailed);
                AddEvent(BuildFailed(board, "Pico", Options.Rp2040Builder != null));
                return null;
            }

            try
            {
                var cosim = new Esp32CoSimulation(dll, Compiled!, board.RefDes, null,
                    new Esp32Options
                    {
                        RandomSeed = (ulong)(uint)Seed * 2654435761UL + 1, Rp2040 = true, BootMessages = false, BootDelay = Rp2040Parts.BootDelay,
                        WifiExtraCurrent = wireless ? Rp2040Parts.WifiCurrent : 0, BtExtraCurrent = 0, HasRadio = wireless   // [pico-w] its CYW43439; a Pico has no radio
                    });
                HalBoardRuns(board, cosim, source);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Info, "Yazılım çalışıyor (RP2040, Arduino modeli)") { Code = EventCodes.FirmwareRunning, English = "Firmware running (RP2040, the Arduino model)" });
                return cosim;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is BadImageFormatException || ex is InvalidOperationException || ex is System.IO.IOException)
            {
                board.Fared(BoardInfo.StartFailed);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, "Pico başlatılamadı: " + Told.Of(ex).Turkish) { Code = EventCodes.FirmwareStartFailed, English = "The Pico could not start: " + Told.Of(ex).English });
                return null;
            }
        }

        /// <summary>
        /// [stm32] An STM32 board (a Blue Pill, a Nucleo-F401RE): its sketch built as that STM32's (its marker on the first line,
        /// through the HAL model's builder of the Pico or the ESP32), run by the HAL model with the board's pins.
        /// </summary>
        private IEsp32Board? AttachStm32(BoardInfo board, string source, Stm32Board stm)
        {
            var builder = Options.Rp2040Builder ?? Options.Esp32Builder;
            string? dll = builder?.Invoke(stm.Marker + source);
            if (dll == null)
            {
                board.Fared(BoardInfo.BuildFailed);
                AddEvent(BuildFailed(board, "STM32", builder != null));
                return null;
            }

            try
            {
                var cosim = new Esp32CoSimulation(dll, Compiled!, board.RefDes, null,
                    new Esp32Options
                    {
                        RandomSeed = (ulong)(uint)Seed * 2654435761UL + 1, Stm32 = true, Stm32Board = stm, BootMessages = false, BootDelay = stm.BootDelay,
                        AppStartTime = 0, CostScale = stm.CostScale, WifiExtraCurrent = 0, BtExtraCurrent = 0, HasRadio = false
                    });
                HalBoardRuns(board, cosim, source);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Info, "Yazılım çalışıyor (" + stm.Mcu.ToUpperInvariant() + ", Arduino modeli)") { Code = EventCodes.FirmwareRunning, English = "Firmware running (" + stm.Mcu.ToUpperInvariant() + ", the Arduino model)" });
                return cosim;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is BadImageFormatException || ex is InvalidOperationException || ex is System.IO.IOException)
            {
                board.Fared(BoardInfo.StartFailed);
                AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, "STM32 başlatılamadı: " + Told.Of(ex).Turkish) { Code = EventCodes.FirmwareStartFailed, English = "The STM32 could not start: " + Told.Of(ex).English });
                return null;
            }
        }

        /// <summary>Every part of the run with its full designator (for I²C discovery and part queries).</summary>
        protected abstract IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> AllParts();

        /// <summary>[elle-isletme] What a hand works of the running circuit, by the part's designator; what the run itself gives is not among it.</summary>
        public IEnumerable<(string Id, PartDefinition Part, HandWorked Hand)> Hands()
        {
            if (Compiled == null) yield break;
            foreach (var (id, def, parameters) in AllParts())
                if (HandWorked.Of(def, parameters, Compiled.DevicesOf(id)) is { } hand && GivenBy(def, hand) == null) yield return (id, def, hand);
        }

        /// <summary>What of the run gives a value a hand would give on a bench; null: nothing does.</summary>
        protected virtual string? GivenBy(PartDefinition def, HandWorked hand) => null;

        /// <summary>[elle-isletme] What a hand works by its designator, or null; <paramref name="why"/> tells of a part that is there and is not worked by hand.</summary>
        public (string Id, PartDefinition Part, HandWorked Hand)? HandOf(string id, out string? why)
        {
            why = null;
            if (Compiled == null) return null;
            foreach (var (r, def, parameters) in AllParts())
            {
                if (!string.Equals(r, id, StringComparison.OrdinalIgnoreCase)) continue;
                var hand = HandWorked.Of(def, parameters, Compiled.DevicesOf(r));
                if (hand != null && GivenBy(def, hand) is not { } by) return (r, def, hand);
                why = hand == null ? "nothing of a " + def.Id + " is" : (hand.TwoState ? "it is worked by " : "its " + hand.Kind + " is given by ") + GivenBy(def, hand);
                return null;
            }

            return null;
        }

        /// <summary>The shortest name a part is found by: its object's in a world where it stands by itself.</summary>
        internal virtual string ShortRef(string id) => id;

        /// <summary>Whether a part's first contact is closed, whoever moves it; null: it has none.</summary>
        internal bool? ContactOf(string id) => Compiled?.DevicesOf(id).Select(d => d is Analog.Devices.Switch s ? s.Closed : d is Relay r ? r.Energized : (bool?)null).FirstOrDefault(c => c != null);

        /// <summary>[elle-isletme] A hand gives a part its value; it stays so until it is given another.</summary>
        public virtual void Work(string id, HandWorked hand, double value)
        {
            if (DryRun) return;
            hand.Value = value;
            Simulator?.NotifyDiscontinuity();
        }

        /// <summary>[parca-degistir] Whether a new part has to be put in for a part: something of it has failed.</summary>
        public bool IsDamaged(string id) => Compiled?.DevicesOf(id).Any(d => d.Damaged) == true;

        /// <summary>[parca-degistir] The parts new ones have to be put in for.</summary>
        public IReadOnlyList<string> DamagedParts => Compiled == null ? Array.Empty<string>() : Designators.Where(IsDamaged).ToList();

        /// <summary>[parca-degistir] A new part in place of a damaged one; false: it is whole.</summary>
        public bool PutInNew(string id)
        {
            if (!IsDamaged(id)) return false;
            foreach (var device in Compiled!.DevicesOf(id))
            {
                if (!device.Damaged) continue;
                device.Repair();
                Stress.Forget(device.Id);
            }

            Simulator?.NotifyDiscontinuity();
            return true;
        }

        /// <summary>[ariza-api] What its parts have borne against their ratings, at most.</summary>
        public StressTracker Stress { get; } = new StressTracker();

        private readonly Sandbox.CircuitBooks _books = new Sandbox.CircuitBooks();

        /// <summary>[devre-enerjisi] What each of its circuit's devices gave and lost, over every step the solver took: a world's physics keeps them for its parts' heat.</summary>
        private protected virtual Sandbox.CircuitBooks? Books => _books;

        /// <summary>[devre-enerjisi] The cables that are parts of its circuit, by their ids (a world's).</summary>
        private protected virtual IEnumerable<KeyValuePair<string, Resistor>> CableDevices => Enumerable.Empty<KeyValuePair<string, Resistor>>();

        /// <summary>[devre-enerjisi] When <see cref="CircuitEnergy"/> began to count (s).</summary>
        public double EnergySince => Books?.Since ?? 0;

        /// <summary>[devre-enerjisi] The heat its motors' and servos' shafts have made in the mechanism's solve (J), which their own models do not have.</summary>
        private protected virtual IEnumerable<(AnalogDevice Device, double Joules)> ShaftHeat => Enumerable.Empty<(AnalogDevice, double)>();

        private (AnalogDevice Device, double Joules)[] _shaftFrom = Array.Empty<(AnalogDevice, double)>();   // as the count began

        /// <summary>[devre-enerjisi] <see cref="CircuitEnergy"/> counts from now on.</summary>
        public void RestartEnergy()
        {
            Books?.Restart();
            _shaftFrom = ShaftHeat.ToArray();
        }

        /// <summary>[devre-enerjisi] Its circuit's energy since the run or <see cref="RestartEnergy"/>, part by part, then a world's cables.</summary>
        public IReadOnlyList<PartEnergy> CircuitEnergy()
        {
            var list = new List<PartEnergy>();
            if (Compiled == null || Books is not { } books) return list;
            var at = new Dictionary<AnalogDevice, PartEnergy>();
            var wires = new HashSet<AnalogDevice>(CableDevices.Select(x => (AnalogDevice)x.Value));
            foreach (var kv in Compiled.DevicesByPart)
            {
                if (kv.Value.Count == 0 || kv.Value.All(wires.Contains)) continue;
                var part = new PartEnergy(kv.Key, false);
                list.Add(part);
                foreach (var d in kv.Value) at[d] = part;
            }

            foreach (var kv in CableDevices)
            {
                var cable = new PartEnergy(kv.Key, true);
                list.Add(cable);
                at[kv.Value] = cable;
            }

            foreach (var (device, given, heat, work, held) in books.All())
            {
                // what a part made for itself inside (a relay's coil and contacts) tells its heat through it, and holds its own
                bool own = at.TryGetValue(device, out var part);
                if (!own && !(held != 0 && Compiled.PartOf(device) is { } id && (part = list.Find(x => !x.Cable && x.Part == id)) != null)) continue;
                part!.Held += held;
                if (!own) continue;
                part.Given += given;
                part.Heat += heat;
                part.Work += work;
                if (device is Battery cell) part.Left = (double.IsNaN(part.Left) ? 0 : part.Left) + cell.EnergyLeft;
            }

            foreach (var (device, joules) in ShaftHeat.Concat(_shaftFrom.Select(x => (x.Device, -x.Joules))))
            {
                if (!at.TryGetValue(device, out var part)) continue;
                part.Heat += joules;
                part.Work -= joules;
            }

            return list;
        }

        /// <summary>[ariza-api] What is wrong with its circuit, by its drawing and by what its parts bear.</summary>
        public List<Diagnosis> Diagnose() => Compiled == null || Simulator == null
            ? new List<Diagnosis>()
            : CircuitDiagnostics.Analyze(AllParts(), WiredNets(), Compiled, Simulator, Stress, AmbientC, Cabled, Supply);

        /// <summary>The nets as they are now: a world's cables join its parts' own.</summary>
        private protected virtual IReadOnlyList<Net> WiredNets() => Compiled!.Netlist.Nets;

        /// <summary>Whether cables wire it, not a drawing.</summary>
        private protected virtual bool Cabled => false;

        /// <summary>[arac-okuma] The designators of its parts.</summary>
        internal IEnumerable<string> Designators => AllParts().Select(p => p.FullRef);

        /// <summary>Nodes electrically joined to <paramref name="node"/> by wires (cables in a world).</summary>
        protected virtual HashSet<int> Reach(int node) => new HashSet<int> { node };

        /// <summary>Whether pins joined at the start still are (a world's cables come out and its boards break).</summary>
        protected virtual Func<bool> StillJoined(params (Func<int> A, Func<int> B)[] pairs) => () => true;

        /// <summary>Puts the I²C modules wired to a board's SDA/SCL on its bus (same rules as the app).</summary>
        protected void AttachI2c(I2cBus bus, string boardRef, double gravity)
        {
            var c = Compiled!;
            // an Uno's A4/A5, an ESP32's IO21/IO22, [rp2040] a Pico's GP4/GP5 (Arduino-Pico's Wire)
            // [stm32] the board's PIN_WIRE_SDA/SCL: a Blue Pill's PB7/PB6, a Nucleo's PB9/PB8 (D14/D15)
            var stm = Stm32Parts.BoardByPins(n => c.PinNode(boardRef, n) >= 0);   // [topraktaki-uc] (0: wired to the ground)
            int Sda() => NodeOfAny(boardRef, "SDA", "A4", "IO21", "GP4", stm?.Sda ?? "PB7");
            int Scl() => NodeOfAny(boardRef, "SCL", "A5", "IO22", "GP5", stm?.Scl ?? "PB6");
            int sda = Sda(), scl = Scl();
            if (sda <= 0 || scl <= 0) return;
            var sdaReach = Reach(sda);
            var sclReach = Reach(scl);
            int index = 0;
            foreach (var (fullRef, def, parameters) in AllParts())
            {
                if (def.FindPin("SDA") == null || def.FindPin("SCL") == null || def.Symbol == SymbolKind.Board) continue;
                int a = c.PinNode(fullRef, "SDA"), b = c.PinNode(fullRef, "SCL");
                if (!sdaReach.Contains(a) || !sclReach.Contains(b)) continue;
                byte address = ParseAddress(parameters.TryGetValue("address", out var ad) ? ad : null);
                II2cDevice? device = def.Id switch
                {
                    "oled-ssd1306" => new Firmware.Devices.Ssd1306(parameters.TryGetValue("height", out var h) && h == "32" ? 32 : 64, address == 0 ? (byte)0x3C : address),
                    "lcd-i2c" => new Firmware.Devices.Pcf8574Lcd(
                        int.TryParse(parameters.TryGetValue("columns", out var cs) ? cs : "16", out var cc) ? cc : 16,
                        int.TryParse(parameters.TryGetValue("rows", out var rs) ? rs : "2", out var rr) ? rr : 2, address == 0 ? (byte)0x27 : address),
                    "mpu6050" => SeededMpu(fullRef, address == 0 ? (byte)0x68 : address, gravity, J.StableHash(fullRef) ^ (Seed * 7919 + ++index), TemperatureOf(fullRef)),
                    "bmp280" => Firmware.SpiWiring.Barometer(fullRef, parameters, new Firmware.SpiWiring.Context { AmbientC = () => AmbientC, AltitudeOf = AltitudeOf, PressureOf = PressureOf, TemperatureOf = TemperatureOf, Seed = Seed * 7919 + 17 }),
                    AvionicsParts.Ms5611Id or AvionicsParts.Ms5837Id => Firmware.SpiWiring.PressureModule(fullRef, def, parameters, BusContext()),
                    AvionicsParts.Adxl375Id => new Firmware.Devices.Adxl375(address == 0 ? (byte)0x53 : address, J.StableHash(fullRef) ^ (Seed * 7919 + 375))
                        { Clock = () => Simulator?.Time ?? 0, Noise = !(parameters.TryGetValue("noise", out var heard) && heard == "false") },
                    SensingParts.CompassId => new Sandbox.Sensing.Hmc5883l(address == 0 ? (byte)0x1E : address, J.StableHash(fullRef) ^ (Seed * 7919 + 5883)) { HardIron = parameters.TryGetValue(SensingParts.HardIronKey, out var iron) ? iron : null, Clock = () => Simulator?.Time ?? 0 },
                    _ => null
                };
                if (device == null) continue;
                string r = fullRef;
                var wired = StillJoined((Sda, () => c.PinNode(r, "SDA")), (Scl, () => c.PinNode(r, "SCL")));
                bool Powered() => Simulator != null && c.SupplyVoltage(Simulator, r) > 2.7;
                bus.Devices.Add(new GatedI2cDevice(device, () => wired() && Powered()));
                _supplies.Add(device, Powered);
                AttachSignal(r, def.Id, device, Powered, boardRef);
                _felt.Add(r, device, J.StableHash(r) ^ (Seed * 375));
                I2cDevices[r] = device;
                AddEvent(new RunnerEvent(0, r, RunnerEventKind.Info, $"I²C veri yoluna bağlandı ({boardRef}, 0x{device.Address:X2})") { Code = EventCodes.I2cAttached, English = $"Attached to the I2C bus ({boardRef}, 0x{device.Address:X2})" });
            }
        }

        /// <summary>Ambient temperature for sensor models (°C).</summary>
        protected virtual double AmbientC => Options.AmbientC;

        /// <summary>Height above sea level of the part with this designator (m), for barometers.</summary>
        protected virtual double AltitudeOf(string fullRef) => 0;

        /// <summary>[hava-basinci] The air's pressure (Pa) at the part with this designator, for barometers.</summary>
        protected internal virtual double PressureOf(string fullRef) => Firmware.Devices.Bmp280.PressureAt(AltitudeOf(fullRef));

        /// <summary>[havacilik-i2c] The pressure (Pa) round a depth sensor: under a liquid's surface the liquid's too.</summary>
        protected virtual double PressureRound(string fullRef) => PressureOf(fullRef);

        /// <summary>[havacilik-i2c] What the pressure and high-g modules on the buses feel, once what carries them has moved at <paramref name="moved"/> (s).</summary>
        protected void Feel(double moved, Func<string, Sandbox.Sensing.CarriedSensors.Motion>? motion = null) =>
            _felt.Advance(moved, Gravity, motion ?? (_ => Sandbox.Sensing.CarriedSensors.Motion.None), PressureRound, TemperatureOf);

        /// <summary>[ambient] Temperature of the part with this designator (°C): the object it is on; the ambient air here.</summary>
        protected virtual double TemperatureOf(string fullRef) => AmbientC;

        /// <summary>What an ESP32's GPIOs reach: the SPI devices on its SPI master, its CAN controller's bus and its LED strips (same rules as the app).</summary>
        protected void AttachSpi(Firmware.Esp32.IEsp32Board esp, string boardRef)
        {
            AttachSpi(esp.Spi, boardRef, g => GpioPin(boardRef, g));
            if (esp is Firmware.Esp32.Esp32CoSimulation fast)   // [d8-8] its TWAI controller on the bus of the transceiver its TX pin drives
            {
                var c = Compiled!;
                fast.CanBusOf = (tx, rx) => Firmware.SpiWiring.TransceiverBus(AllParts(), c.PinNode, g => GpioPin(boardRef, g) is { } pin ? c.PinNode(boardRef, pin) : -1, Reach, Can, tx);
            }
            AttachLedStrips(esp, boardRef);
        }

        /// <summary>[rp2040] A HAL-model board's pin for a GPIO number: an ESP32's IOn, a Pico's GPn.</summary>
        protected string GpioPin(string boardRef, int gpio) =>
            Compiled!.PinNode(boardRef, "GP0") >= 0 ? "GP" + gpio
            : Stm32Parts.BoardByPins(n => Compiled.PinNode(boardRef, n) >= 0) is { } stm ? stm.PinName(gpio) ?? "-"   // [stm32] the variant's digital pin
            : "IO" + gpio;

        /// <summary>[spi] An AVR board's pin by its Arduino number (D0–D13, A0–A5), for its SPI bus.</summary>
        protected static string? AvrPin(int number) => number < Firmware.Atmega328P.PinCount ? Firmware.AvrRegisters.PinName(number) : null;

        /// <summary>
        /// Puts the SPI devices wired to a board's pins on its SPI master (same rules as the app); <paramref name="gpioPin"/>
        /// names the board pin of a bus GPIO number (null: the board has none).
        /// </summary>
        /// <summary>[d8-8] The circuit's CAN buses (every board's CAN controllers on them).</summary>
        public Firmware.Can.CanNetwork Can { get; private set; } = new Firmware.Can.CanNetwork();

        protected void AttachSpi(Firmware.SpiBus bus, string boardRef, Func<int, string?> gpioPin)
        {
            var c = Compiled!;
            var ctx = BusContext();
            var slaves = Firmware.SpiWiring.AttachTold(AllParts(), c.PinNode, g => gpioPin(g) is { } pin ? c.PinNode(boardRef, pin) : -1, Reach,
                r =>
                {
                    if (Simulator == null) return false;
                    double vcc = c.PinNode(r, "VDD") >= 0 ? c.SupplyVoltage(Simulator, r, "VDD", "DGND") : c.SupplyVoltage(Simulator, r);
                    return vcc > 2.5;
                },
                ctx, m => AddEvent(new RunnerEvent(0, boardRef, RunnerEventKind.Info, m.Turkish) { Code = EventCodes.DeviceAttached, English = m.English }), gpioPin);
            bus.Slaves.AddRange(slaves);
            foreach (var slave in slaves)
            {
                _supplies.Add(slave.Device, slave.Powered);
                AttachSignal(slave.RefDes, AllParts().First(p => p.FullRef == slave.RefDes).Def.Id, slave.Device, slave.Powered, boardRef);
                _felt.Add(slave.RefDes, slave.Device, 0);
            }
        }

        /// <summary>
        /// [kesme-ucu] A module's interrupt output into the circuit; a pin of the board that talks to the module, wired to it, also hears at once
        /// what the board itself does to it.
        /// </summary>
        private void AttachSignal(string refDes, string partId, object device, Func<bool> powered, string boardRef)
        {
            var c = Compiled!;
            if (device is not ISignalsBoard chip || SignalLines.PinOf(partId) is not { } name ||
                c.Circuit.Find<Analog.Devices.DigitalPin>(refDes + "." + name) is not { } output) return;   // (nothing is wired to it)
            _signals.Add(output, chip, powered);
            if (Boards.FirstOrDefault(b => b.RefDes == boardRef) is not { } board) return;
            int Node() => c.PinNode(refDes, name);
            var reach = Reach(Node());
            for (int g = 0; g < Firmware.SpiWiring.Gpios; g++)
            {
                if ((board.Avr != null ? AvrPin(g) : GpioPin(boardRef, g)) is not { } at || c.PinNode(boardRef, at) is not (> 0 and var node) || !reach.Contains(node)) continue;
                var joined = StillJoined((() => c.PinNode(boardRef, at), Node));
                if (board.Avr is { } avr) avr.AttachSignal(g, chip, joined);
                else board.Esp32?.AttachSignal(g, chip, joined);
            }
        }

        /// <summary>What the models of the modules on a bus read of the run.</summary>
        private Firmware.SpiWiring.Context BusContext()
        {
            var c = Compiled!;
            return new Firmware.SpiWiring.Context
            {
                PinVolts = (r, p) => Simulator == null ? 0 : c.PinVoltage(Simulator, r, p),
                AmbientC = () => AmbientC,
                AltitudeOf = AltitudeOf,
                PressureOf = PressureOf,
                TemperatureOf = TemperatureOf,
                Seed = Seed * 7919 + 17,
                Now = () => Simulator?.Time ?? 0,   // [d8-8]
                Can = Can
            };
        }

        /// <summary>The boards of a schematic with their code (the project's own, a file, or an API override), and what they reach.</summary>
        protected void AttachBoards(IEnumerable<SchematicPart> parts, Formats.ProjectPackage? package)
        {
            foreach (var part in parts)
            {
                var def = Library.Find(part.PartId);
                if (def?.Symbol != SymbolKind.Board) continue;
                bool esp = IsHalModelPart(def.Id);   // [rp2040] a Pico runs as the ESP32's fast mode does
                if (!esp && def.Id != "arduino-uno" && def.Id != "arduino-nano") continue;
                var board = new BoardInfo { ObjectId = part.RefDes, RefDes = part.RefDes, Name = part.RefDes, PartId = def.Id, Mcu = esp ? "esp32" : "atmega328p" };
                Boards.Add(board);
                if (!Options.Firmware)
                {
                    board.Firmware = "(off)";
                    board.Fared(BoardInfo.Off);
                    continue;
                }

                part.Parameters.TryGetValue("firmware", out var fw);
                var embedded = package?.FirmwareFor(part.RefDes);
                bool useProject = string.IsNullOrEmpty(fw) || fw!.StartsWith("project", StringComparison.OrdinalIgnoreCase);
                if (esp)
                {
                    // [d8-3] a program built with ESP-IDF (its .elf, its project folder): the real chip's build on the emulator
                    string? outside = FirmwareOverrides.TryGetValue(part.RefDes, out var given) && given.StartsWith("elf:", StringComparison.OrdinalIgnoreCase) ? given
                        : !string.IsNullOrEmpty(fw) && !useProject ? Options.ResolveFirmware(fw) : null;
                    if (!Rp2040Parts.IsRp2040Part(def.Id) && Stm32Parts.Board(def.Id) == null && Options.IdfProgram(outside) is { } idf)
                    {
                        board.Firmware = System.IO.Path.GetFileName(idf.Elf);
                        if (AttachEsp32Elf(board, idf.Elf, idf.Image) is { } built)
                        {
                            AttachI2c(built.I2c, part.RefDes, Gravity.Length);
                            AttachSpi(built, part.RefDes);
                        }

                        continue;
                    }

                    string? source = useProject ? embedded?.Bundle() : null;   // every file of the sketch, as in a world
                    if (string.IsNullOrWhiteSpace(source) && !string.IsNullOrEmpty(fw))
                    {
                        var path = Options.ResolveFirmware(fw);
                        if (path != null && System.IO.File.Exists(path)) source = System.IO.File.ReadAllText(path);
                    }

                    if (Options.MissingFirmware(outside ?? fw) is { } gone) SayMissing(part.RefDes, gone, string.IsNullOrWhiteSpace(source));   // [esp-elf] it idled, or ran its old sketch, without a word
                    board.Firmware = embedded?.FileName ?? fw ?? string.Empty;
                    if (AttachEsp32(board, source, part.Parameters) is { } e)
                    {
                        AttachI2c(e.I2c, part.RefDes, Gravity.Length);
                        AttachSpi(e, part.RefDes);
                    }
                    continue;
                }

                string? hex = FirmwareOverrides.TryGetValue(part.RefDes, out var o) ? o : null;
                board.Firmware = hex != null ? "(API)" : string.Empty;
                if (hex == null && useProject && embedded?.Hex != null)
                {
                    hex = embedded.Hex;
                    board.Firmware = embedded.FileName;
                }
                else if (hex == null && useProject && embedded != null && !string.IsNullOrWhiteSpace(embedded.Source))
                {
                    board.Firmware = embedded.FileName;
                    hex = BuildAvrSketch(board, embedded.Bundle());   // [avr-basliksiz] its code came without its build
                }
                else if (hex == null && !string.IsNullOrEmpty(fw))
                {
                    var path = Options.ResolveFirmware(fw);
                    if (path != null && System.IO.File.Exists(path))
                    {
                        board.Firmware = System.IO.Path.GetFileName(path);
                        hex = IsSketchFile(path) ? BuildAvrSketch(board, System.IO.File.ReadAllText(path)) : System.IO.File.ReadAllText(path);
                    }
                    else
                    {
                        SayMissing(part.RefDes, Options.MissingFirmware(fw)!.Value, true);
                    }
                }

                if (hex == null) continue;
                var cosim = AttachAvr(board, hex);
                if (cosim == null) continue;
                AttachI2c(cosim.I2c, part.RefDes, Gravity.Length);
                AttachSpi(cosim.Spi, part.RefDes, AvrPin);
                AttachLedStrips(cosim, part.RefDes);   // [neopixel-avr]
            }
        }

        /// <summary>That a board's program is not where its setting says, and what the board does instead.</summary>
        protected void SayMissing(string board, Told missing, bool idles) =>
            AddEvent(new RunnerEvent(0, board, RunnerEventKind.Warning, missing.Turkish + (idles ? " (kart boşta)." : " (kart kendi çizimini çalıştırıyor)."))
            { Code = EventCodes.FirmwareMissing, English = missing.English + (idles ? " (the board idles)." : " (the board runs its own sketch).") });

        /// <summary>[neopixel-avr] The WS2812B strips whose DIN one of an AVR board's pins drives (Adafruit_NeoPixel's bit-bang).</summary>
        protected void AttachLedStrips(Firmware.FirmwareCoSimulation cosim, string boardRef)
        {
            var c = Compiled!;
            var strips = Firmware.LedStripWiring.Attach(AllParts().Select(p => (p.FullRef, p.Def)), c.PinNode,
                g => AvrPin(g) is { } pin ? c.PinNode(boardRef, pin) : -1, Reach,
                r => c.DevicesOf(r).OfType<Firmware.Devices.Ws2812Load>().FirstOrDefault());
            foreach (var (pin, strip) in strips)
            {
                cosim.AttachLedStrip(pin, strip);
                AddEvent(new RunnerEvent(0, strip.Id, RunnerEventKind.Info, $"LED şeridi {boardRef} {AvrPin(pin)} hattına bağlandı ({strip.Strip.Count} LED)") { Code = EventCodes.LedStripAttached, English = $"LED strip attached to {boardRef} {AvrPin(pin)} ({strip.Strip.Count} LEDs)" });
            }

            cosim.Noted += m => AddEvent(new RunnerEvent(Simulator?.Time ?? 0, boardRef, RunnerEventKind.Warning, m.Turkish) { Code = EventCodes.DeviceWarning, English = m.English });
        }

        /// <summary>[neopixel] The WS2812B strips whose DIN one of an ESP32's GPIOs drives (same rules as the app).</summary>
        protected void AttachLedStrips(Firmware.Esp32.IEsp32Board esp, string boardRef)
        {
            var c = Compiled!;
            var strips = Firmware.LedStripWiring.Attach(AllParts().Select(p => (p.FullRef, p.Def)), c.PinNode, g => c.PinNode(boardRef, GpioPin(boardRef, g)), Reach,
                r => c.DevicesOf(r).OfType<Firmware.Devices.Ws2812Load>().FirstOrDefault());
            foreach (var (gpio, strip) in strips)
            {
                esp.AttachLedStrip(gpio, strip);
                AddEvent(new RunnerEvent(0, strip.Id, RunnerEventKind.Info, $"LED şeridi {boardRef} {GpioPin(boardRef, gpio)} hattına bağlandı ({strip.Strip.Count} LED)") { Code = EventCodes.LedStripAttached, English = $"LED strip attached to {boardRef} {GpioPin(boardRef, gpio)} ({strip.Strip.Count} LEDs)" });
            }
        }

        private Firmware.Devices.Mpu6050 SeededMpu(string refDes, byte address, double gravity, int seed, double celsius)
        {
            var c = Compiled!;
            var m = new Firmware.Devices.Mpu6050(address) { AccelNoise = 0.02, GyroNoise = 0.002, NoiseSeed = seed, Clock = () => Simulator?.Time ?? 0 };
            if (c.Circuit.Find(refDes + ".RAD0") != null)   // [kesme-ucu] AD0 is wired: its level is the address's last bit
                m.Ad0 = () => Simulator == null ? Reach(c.PinNode(refDes, "AD0")).Contains(c.PinNode(refDes, "VCC")) : c.PinVoltage(Simulator, refDes, "AD0") - c.PinVoltage(Simulator, refDes, "GND") > 0.5 * 3.3;
            m.Reset();
            m.AccelZ = gravity;
            m.TemperatureC = celsius;   // [arac-hava] TEMP_OUT was 25 °C in every room
            return m;
        }

        public II2cDevice? I2cDevice(string fullRef) => I2cDevices.TryGetValue(fullRef, out var d) ? d : null;

        public IReadOnlyDictionary<string, II2cDevice> I2cDeviceMap => I2cDevices;

        private int NodeOfAny(string refDes, params string[] pins)
        {
            foreach (var p in pins)
            {
                int n = Compiled!.PinNode(refDes, p);
                if (n > 0) return n;
            }

            return -1;
        }

        private static byte ParseAddress(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            string t = text!.Trim();
            try
            {
                return t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToByte(t.Substring(2), 16) : byte.Parse(t, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException)
            {
                return 0;
            }
        }

        // ================================================================ serial

        /// <summary>[per-surec] A board wrote to its serial port (in the boards' order within a slice, on the thread that steps the run).</summary>
        public event Action<BoardInfo, string>? SerialWritten;

        private void AppendSerial(BoardInfo board, string text)
        {
            if (_saidBeside is { } later)
            {
                later.Add((board, text, null));
                return;
            }

            if (!_serial.TryGetValue(board.RefDes, out var sb)) _serial[board.RefDes] = sb = new StringBuilder();
            sb.Append(text);
            if (sb.Length > MaxSerial) sb.Remove(0, sb.Length - MaxSerial);
            SerialWritten?.Invoke(board, text);
        }

        /// <summary>Serial output since the last read (one board, or every board as "refdes" → text).</summary>
        public Dictionary<string, string> ReadSerial(string? board, bool clear)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _serial)
            {
                if (board != null && !string.Equals(kv.Key, ResolveBoard(board).RefDes, StringComparison.OrdinalIgnoreCase)) continue;
                result[kv.Key] = kv.Value.ToString();
                if (clear) kv.Value.Clear();
            }

            return result;
        }

        /// <summary>
        /// [api-atomic] While set, commands are checked but change nothing: sim.step tries all its actions this way
        /// before it applies the first one, so a request that answers with an error has changed nothing.
        /// </summary>
        public bool DryRun { get; set; }

        public void WriteSerial(string text, string? board)
        {
            if (DryRun)
            {
                var target = board != null ? ResolveBoard(board) : null;
                if (!Boards.Any(b => (target == null || b == target) && (b.Avr != null || b.Esp32 != null)))
                    throw new ApiException(ApiException.NotFound, "No board is running firmware", "no_firmware");
                return;
            }

            int sent = 0;
            foreach (var b in Boards)
            {
                if (board != null && b != ResolveBoard(board)) continue;
                if (b.Avr != null)
                {
                    b.Avr.Mcu.WriteSerial(text);
                    sent++;
                }
                else if (b.Esp32 != null)
                {
                    b.Esp32.SendSerial(text);
                    sent++;
                }
            }

            if (sent == 0) throw new ApiException(ApiException.NotFound, "No board is running firmware", "no_firmware");
        }

        /// <summary>A board by object id, object name, refdes (full or inner) — or the only board.</summary>
        public BoardInfo ResolveBoard(string? key)
        {
            if (string.IsNullOrEmpty(key))
            {
                if (Boards.Count == 1) return Boards[0];
                throw ApiException.BadParam("board", Boards.Count == 0 ? "there is no programmable board" : "there are several boards: name one");
            }

            foreach (var b in Boards)
            {
                if (string.Equals(b.RefDes, key, StringComparison.OrdinalIgnoreCase) || string.Equals(b.ObjectId, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(b.Name, key, StringComparison.OrdinalIgnoreCase) || b.RefDes.EndsWith("/" + key, StringComparison.OrdinalIgnoreCase))
                    return b;
            }

            // the object's own name ("Uno", as world.edit takes it), when that object holds one board
            var named = Boards.Where(b => b.ObjectName.Length > 0 && string.Equals(b.ObjectName, key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 1) return named[0];
            if (named.Count > 1)
                throw ApiException.BadParam("board", "'" + key + "' holds several boards: name one (" + string.Join(", ", named.Select(b => b.RefDes)) + ")");
            throw ApiException.Missing("board", key, Boards.SelectMany(b => new[] { b.RefDes, b.Name }));
        }

        // ================================================================ pins and drivers (electrical actuation)

        private sealed class PinCommand
        {
            public PinMode Mode;
            public double Frequency;
            public double Duty;
        }

        /// <summary>The pin device of a board pin ("D5", "A0", "IO21" …); boards without that pin throw.</summary>
        public DigitalPin PinDevice(string? board, string pin)
        {
            var b = ResolveBoard(board);
            var dev = Compiled!.Device<DigitalPin>(b.RefDes + "." + pin) ?? Compiled.Device<DigitalPin>(b.RefDes + "." + pin.ToUpperInvariant());
            return dev ?? throw ApiException.Missing("pin", pin, b.RefDes);
        }

        /// <summary>
        /// Holds a board pin at a level / PWM regardless of the firmware (re-applied every slice).
        /// mode: high, low, input, pullup, pwm (duty 0–1, frequency Hz), servo (angle 0–180°, 50 Hz), release.
        /// </summary>
        public void WritePin(string? board, string pin, string mode, double duty = 0, double frequency = 490, double angle = 90)
        {
            var dev = PinDevice(board, pin);
            PinCommand? cmd;
            switch ((mode ?? string.Empty).ToLowerInvariant())
            {
                case "release":
                case "none":
                    cmd = null;
                    break;
                case "high":
                case "1":
                case "true":
                    cmd = new PinCommand { Mode = PinMode.OutputHigh };
                    break;
                case "low":
                case "0":
                case "false":
                    cmd = new PinCommand { Mode = PinMode.OutputLow };
                    break;
                case "input":
                    cmd = new PinCommand { Mode = PinMode.Input };
                    break;
                case "pullup":
                case "input_pullup":
                    cmd = new PinCommand { Mode = PinMode.InputPullup };
                    break;
                case "pwm":
                    cmd = new PinCommand { Mode = PinMode.OutputLow, Frequency = Math.Max(1, frequency), Duty = Math.Max(0, Math.Min(1, duty)) };
                    break;
                case "servo":
                    // Arduino Servo library: 544–2400 µs over 0–180°, 50 Hz.
                    double pulse = 544e-6 + (2400e-6 - 544e-6) * Math.Max(0, Math.Min(180, angle)) / 180.0;
                    cmd = new PinCommand { Mode = PinMode.OutputLow, Frequency = 50, Duty = pulse * 50 };
                    break;
                default:
                    throw ApiException.BadParam("mode", "one of high | low | input | pullup | pwm | servo | release");
            }

            if (DryRun) return;
            if (cmd == null)
            {
                _pinOverrides.Remove(dev);
                dev.StopPwm();
                return;
            }

            _pinOverrides[dev] = cmd;
            if (Simulator != null) ApplyOverrides(Simulator);
        }

        public JsonObject ReadPin(string? board, string pin)
        {
            var dev = PinDevice(board, pin);
            return Observations.Pin(Observations.PinState(dev, PinOverridden(dev)));   // [ai-gorev-kalan] shared with the app
        }

        /// <summary>Whether a hand holds a pin in its firmware's place.</summary>
        public bool PinOverridden(DigitalPin pin) => _pinOverrides.ContainsKey(pin);

        /// <summary>Holds a PWM switch (motor driver channel, ESC, FC MOSFET) at a duty, ignoring its logic input.</summary>
        public void SetDriverDuty(AveragedPwmDriver driver, double duty)
        {
            if (DryRun) return;
            int control = _dutyOverrides.TryGetValue(driver, out var old) ? old.Control : driver.ControlNode;
            _dutyOverrides[driver] = (Math.Max(0, Math.Min(1, duty)), control);
            driver.ControlNode = -1;
            driver.Duty = _dutyOverrides[driver].Duty;
        }

        public void ReleaseDriver(AveragedPwmDriver driver)
        {
            if (DryRun) return;
            if (!_dutyOverrides.TryGetValue(driver, out var old)) return;
            driver.ControlNode = old.Control;
            _dutyOverrides.Remove(driver);
        }

        public bool DriverOverridden(AveragedPwmDriver driver) => _dutyOverrides.ContainsKey(driver);

        public virtual void ReleaseAll()
        {
            if (DryRun) return;
            foreach (var d in _dutyOverrides.Keys.ToList()) ReleaseDriver(d);
            foreach (var p in _pinOverrides.Keys.ToList())
            {
                p.StopPwm();
                _pinOverrides.Remove(p);
            }
        }

        private void ApplyOverrides(AnalogSimulator sim)
        {
            if (_pinOverrides.Count > 0)
            {
                foreach (var kv in _pinOverrides)
                {
                    var pin = kv.Key;
                    var cmd = kv.Value;
                    if (cmd.Frequency > 0)
                    {
                        if (!pin.PwmActive || Math.Abs(pin.PwmFrequency - cmd.Frequency) > 1e-9 || Math.Abs(pin.PwmDuty - cmd.Duty) > 1e-9)
                            pin.SetPwm(cmd.Frequency, cmd.Duty, sim.Time);
                        pin.Mode = PinMode.OutputLow;
                    }
                    else
                    {
                        if (pin.PwmActive) pin.StopPwm();
                        pin.Mode = cmd.Mode;
                    }
                }
            }

            foreach (var kv in _dutyOverrides)
            {
                kv.Key.ControlNode = -1;
                kv.Key.Duty = kv.Value.Duty;
            }
        }

        // ================================================================ circuit readouts

        /// <summary>Voltage of a net/node by name (or "object:pin" in a world).</summary>
        public double NodeVoltage(string node)
        {
            int index = NodeIndex(node);
            return Simulator!.NodeVoltage(index);
        }

        /// <summary>[alet-api] The solver's node a net's or a pin's name stands for ("OUT", "R1:2"; "object:pin" in a world); an unknown one is refused.</summary>
        public virtual int NodeIndex(string node)
        {
            var sim = Simulator ?? throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            if (sim.Circuit.TryGetNode(node, out int index)) return index;
            int cut = node.LastIndexOf(':');
            if (cut < 0) cut = node.LastIndexOf('.');
            if (cut > 0 && Compiled!.PinNode(node.Substring(0, cut), node.Substring(cut + 1)) is var pin && pin >= 0) return pin;
            throw UnknownNode(sim, node);
        }

        /// <summary>[alet-api] A part's full designator, as <see cref="PartState"/> and the instruments know it.</summary>
        public virtual string PartRef(string key) => key;

        /// <summary>
        /// [api-node] A node's voltage, a name the circuit has not refused as a client's slip: "Node 'VCC' not found — did you
        /// mean 'VCC5'?" with the nets there are, not an internal error. A pin left unconnected has no net either.
        /// </summary>
        private static ApiException UnknownNode(AnalogSimulator sim, string node)
        {
            var names = sim.Circuit.NodeNames.Where(n => n != "0" && n.IndexOf('#') < 0)
                .OrderBy(n => n.IndexOf(':') >= 0 || n.IndexOf('/') >= 0 ? 1 : 0).ToList();
            return ApiException.Missing("node", node, names);
        }

        /// <summary>Devices of a part (full refdes) with their live signals (current, voltage, temperature …).</summary>
        public JsonObject PartState(string fullRef)
        {
            var sim = Simulator ?? throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            var devices = Compiled!.DevicesOf(fullRef);
            if (devices.Count == 0) throw ApiException.Missing("part", fullRef);
            var list = new JsonArray();
            double hottest = double.NaN;
            foreach (var d in devices)
            {
                var signals = new JsonObject();
                string prefix = d.Id + ":";
                foreach (var kv in sim.Signals)
                {
                    if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    signals[kv.Key.Substring(prefix.Length)] = J.N(kv.Value);
                    if (kv.Key.EndsWith(":T", StringComparison.Ordinal) && J.IsFinite(kv.Value) && (double.IsNaN(hottest) || kv.Value > hottest)) hottest = kv.Value;
                }

                var ratings = new JsonArray();
                var lasting = CircuitDiagnostics.Loads(d).Where(l => l.Lasting).ToDictionary(l => l.Key);
                foreach (var s in d.IsFailed ? Enumerable.Empty<DeviceStress>() : Stress.Now(d, AmbientC))
                {
                    var peak = Stress.PeaksOf(d.Id).FirstOrDefault(x => x.Stress.Key == s.Key);
                    var one = new JsonObject   // [ariza-api]
                    {
                        ["quantity"] = CatalogueEnglish.Say(s.Quantity), ["unit"] = s.Unit, ["value"] = J.N(s.Value), ["rating"] = J.N(s.Rating), ["used"] = J.N(s.Ratio),
                        ["peak_used"] = J.N(Math.Max(s.Ratio, peak?.Stress.Ratio ?? 0))
                    };
                    if (lasting.TryGetValue(s.Key, out var load) && Stress.Counted(d, load) is { } counted) one["lasting_used"] = J.N(counted.Ratio);   // [surekli-yuk]
                    ratings.Add(one);
                }

                list.Add(new JsonObject
                {
                    ["id"] = d.Id,
                    ["type"] = d.GetType().Name,
                    ["failed"] = d.IsFailed,
                    ["failure"] = d.IsFailed ? d.Failure.ToString().ToLowerInvariant() + ": " + d.FailureReasonEnglish : null,   // [parca-degistir] (it was the Turkish text alone)
                    ["failure_tr"] = d.IsFailed ? d.FailureReason : null,
                    ["ratings"] = ratings,
                    ["signals"] = signals
                });
            }

            return new JsonObject { ["refdes"] = fullRef, ["temperature"] = J.N(hottest), ["failed"] = devices.Any(d => d.Damaged), ["devices"] = list };
        }

        /// <summary>Raw solver signals whose key starts with a prefix (device id) — up to <paramref name="max"/>.</summary>
        public JsonObject Signals(string prefix, int max)
        {
            var sim = Simulator ?? throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            var o = new JsonObject();
            int n = 0;
            foreach (var kv in sim.Signals.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                if (!kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                o[kv.Key] = J.N(kv.Value);
                if (++n >= max) break;
            }

            return o;
        }

        // ================================================================ bodies (for sensors and poses)

        /// <summary>Movable things a client can query (world objects; the vehicle and arena objects).</summary>
        public abstract IEnumerable<string> ObjectIds();

        public abstract bool TryGetBody(string objectId, out BodyState state);

        /// <summary>First hit along a ray (ground, bodies, obstacles); <paramref name="ignoreObject"/>'s whole assembly is skipped.</summary>
        public abstract bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, string? ignoreObject, out SceneRayHit hit);

        /// <summary>
        /// [d20-9] A ray of light: through clear bodies (glass, clear acrylic) to the first opaque surface, or a clear one hit
        /// within <paramref name="returnAngle"/> of square on; <paramref name="transmitted"/> the share of light that got
        /// through on the way (Mechanics/PhysicsScene.Optics.cs). Where nothing is clear, the plain ray.
        /// </summary>
        public virtual bool RaycastOptical(Vec3 origin, Vec3 direction, double maxDistance, string? ignoreObject, double returnAngle, out SceneRayHit hit, out double transmitted)
        {
            transmitted = 1;
            return Raycast(origin, direction, maxDistance, ignoreObject, out hit);
        }

        /// <summary>
        /// [yanki-konisi] The echo a sonar of this range hears first, its distance and what sent it back ("": no object); false when
        /// it hears none. A world's sound leaves in the module's beam; elsewhere the ray stands for it.
        /// </summary>
        public virtual bool Echo(Vec3 origin, Vec3 direction, double range, string? ignoreObject, out double distance, out string? objectId)
        {
            bool met = Raycast(origin, direction, range, ignoreObject, out var hit);
            distance = met ? hit.Distance : double.PositiveInfinity;
            objectId = met && hit.Body != null ? LabelOf(hit.Body).Id : null;
            return met;
        }

        /// <summary>[isin-kumas] The first cloth along a ray within <paramref name="maxDistance"/>, and its object.</summary>
        public virtual bool RaycastCloth(Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit, out string objectId)
        {
            hit = default;
            objectId = string.Empty;
            return false;
        }

        /// <summary>
        /// [d19-11] How much older the bodies' state (<see cref="TryGetBody"/>) is than <see cref="Time"/>: a world's physics
        /// runs in whole steps and keeps the rest for the next; 0 where the bodies move with the clock.
        /// </summary>
        public virtual double StateLag => 0;

        public abstract Vec3 Gravity { get; }

        /// <summary>Floor appearance (line tracks) for cameras; null = plain floor.</summary>
        public virtual RunnerFloor? Floor => null;

        /// <summary>Colour (0–1 RGB) a camera sees on a body.</summary>
        public virtual (double R, double G, double B) ColorOf(SceneBody? body) => (0.6, 0.6, 0.62);

        /// <summary>[d11-9] A body's class (RayCamera.Classes), the object it belongs to and that object's name, for masks.</summary>
        public virtual (string Class, string Id, string Name) LabelOf(SceneBody body) => ("object", body.Id, body.Id);

        /// <summary>[arac-alani] What the object with an id is called, and the id of the one object called so (null: none, or more than one).</summary>
        internal virtual string NameOf(string objectId) => objectId;

        internal virtual string? IdByName(string name) => null;

        /// <summary>[arac-temas] The solids' contacts over the last step, the forces averaged over it; false where the runner has no solids.</summary>
        internal virtual bool StepContacts(List<ContactSample> into) => false;

        /// <summary>[arac-temas] The solids' contacts now, in the last substep: how many there are before those of the bodies asleep.</summary>
        internal virtual int ContactsNow(List<ContactSample> into) => 0;

        /// <summary>
        /// [basliksiz-render-kumas] What a camera sees besides the bodies, built for one frame as the app draws it: cloths,
        /// liquids, open water. None for a runner without them.
        /// </summary>
        public virtual IReadOnlyList<VisualSurface> VisualSurfaces(bool lifelike = false) => Array.Empty<VisualSurface>();

        /// <summary>What the displays of a part's model show now, by the number of their glass's material; null while all are dark.</summary>
        /// <param name="refOf">The circuit's part a glass is of, by the reference the model gives it.</param>
        private protected Dictionary<int, (PaintedPicture Picture, bool Lit)>? ScreensOf(LookMesh look, Func<string, string?> refOf)
        {
            Dictionary<int, (PaintedPicture, bool)>? shown = null;
            for (int i = 0; i < look.Materials.Count; i++)
            {
                if (look.Materials[i] is not { Screen: { } part } glass) continue;
                if (refOf(part) is not { } r || I2cDevice(r) is not Firmware.ISuppliedDevice { Supplied: true } device) continue;
                if (!_screens.TryGetValue(r, out var last)) last = (-1, null, false);
                if (Firmware.Devices.DisplayFrame.Of(device, last.Version) is { } frame)
                    _screens[r] = last = (frame.Version, PaintedPicture.Of(Firmware.Devices.DisplayPicture.SizeOf(frame), Firmware.Devices.DisplayPicture.Draw(frame, glass.ScreenStyle)), frame.Light > 0 || frame.Kind == Firmware.Devices.DisplayKind.Graphic);
                if (last.Picture != null) (shown ??= new Dictionary<int, (PaintedPicture, bool)>())[i] = (last.Picture, last.Lit);
            }

            return shown;
        }

        private protected readonly Dictionary<string, (int Version, PaintedPicture? Picture, bool Lit)> _screens = new Dictionary<string, (int, PaintedPicture?, bool)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[basliksiz-render-kumas] A ray among the bodies <paramref name="keep"/> keeps (past a part's hull, to its own mesh).</summary>
        public virtual bool RaycastWhere(Vec3 origin, Vec3 direction, double maxDistance, Func<SceneBody, bool> keep, out SceneRayHit hit) =>
            Raycast(origin, direction, maxDistance, null, out hit);

        // ================================================================ describe / actuators (per mode)

        public abstract JsonObject Describe();

        public abstract JsonArray ListActuators();

        /// <summary>Commands an actuator: see docs/API.md (actuator.set).</summary>
        public abstract JsonObject SetActuator(string name, JsonObject p);

        public abstract void ReleaseActuator(string name);

        /// <summary>Differential-drive helper: forward speed (m/s) and turn rate (rad/s).</summary>
        public abstract JsonObject DriveDifferential(double v, double w, JsonObject p);

        /// <summary>[api-sinir] What a call was given and the drive had no use for, told in its answer.</summary>
        protected static void NoteUnused(JsonObject answer, JsonObject p, string why, params string[] names)
        {
            var given = names.Where(n => J.Has(p, n)).Select(n => "'" + n + "' was not used: " + why).ToList();
            if (given.Count > 0) answer["warnings"] = J.Strs(given);
        }

        /// <summary>[api-secenek] How a drive is held: any word but these drove it by speed.</summary>
        protected static string DriveMode(JsonObject p) =>
            (J.Str(p, "mode") ?? "speed") is var mode && mode is "speed" or "voltage" ? mode : throw ApiException.BadParam("mode", "one of speed | voltage");

        public abstract void SetPose(string objectId, Vec3? position, Quat? orientation, bool zeroVelocity);

        /// <summary>
        /// [set-velocity] Sets an object's (and what it carries) velocity as one rigid body: each part moves at v + ω × r about
        /// the object; a velocity not given is kept. Experiments need it: a projectile, a crash, a body thrown at a thin wall.
        /// </summary>
        /// <summary>
        /// [odom-wheels] What a differential drive's wheel encoders read under an object: each side's mean shaft angle turned
        /// forward (rad, at the wheel), the wheels' radius and the track; null where nothing drives it on wheels.
        /// </summary>
        public virtual WheelTravel? DriveWheelTravel(string objectId) => null;

        public virtual void SetVelocity(string objectId, Vec3? linear, Vec3? angular) =>
            throw new ApiException(ApiException.Unsupported, "This run has no bodies to set moving", "unsupported", null);

        /// <summary>Small random perturbation of the starting state on reset (domain randomisation).</summary>
        public abstract void Randomize(NoiseSource noise, double positionSigma, double yawSigmaRad);

        public JsonObject Status()
        {
            var s = StatusCore();
            StatusMore(s);
            return s;
        }

        /// <summary>What a kind of runner adds to its status (a world: how its cables and geometry are simulated).</summary>
        protected virtual void StatusMore(JsonObject status)
        {
        }

        private JsonObject StatusCore() => new JsonObject
        {
            ["kind"] = Kind,
            ["title"] = Title,
            ["time"] = J.N(Time),
            ["seed"] = Seed,
            ["halted"] = Halted,
            ["halt_reason"] = HaltReason,
            ["failed"] = J.Strs(Failed.OrderBy(x => x, StringComparer.Ordinal)),
            // [u8] every failure of the run, kept until a reset: when, what, the area and why
            ["faults"] = new JsonArray(_faults.Select(f => (JsonNode)new JsonObject
            {
                ["time"] = J.N(f.Event.Time),
                ["object"] = f.Object,
                ["source"] = f.Event.Source,
                ["area"] = FaultAreas.Key(f.Event.Area ?? FaultArea.Circuit),
                ["code"] = f.Event.Code.Length > 0 ? f.Event.Code : "failure",
                ["message"] = f.Event.English.Length > 0 ? f.Event.English : f.Event.Message,   // [iki-dil] as the fault's own event says it
                ["message_tr"] = f.Event.Message
            }).ToArray()),
            ["rtf"] = J.N(RealtimeFactor),
            ["rtf_average"] = J.N(AverageRealtimeFactor),
            ["wall_time"] = J.N(TotalWall),
            ["step_calls"] = StepCalls,
            ["events_pending"] = PendingEvents,
            ["events_dropped"] = DroppedEvents,
            ["boards"] = new JsonArray(Boards.Select(b => (JsonNode)RowOf(b)).ToArray())
        };
    }
}
