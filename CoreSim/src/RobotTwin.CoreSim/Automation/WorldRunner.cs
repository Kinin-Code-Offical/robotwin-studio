using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>Physical shape of world objects and cable lengths (the app takes them from its 3D models).</summary>
    public interface IWorldGeometry
    {
        WorldBodyGeometry GeometryOf(WorldObject o);
        double CableLength(WorldCable cable);

        /// <summary>[route] Where a cable's two plugs sit, each in its object's frame (the app's 3D model pins), or null.</summary>
        CablePins? PinsOf(WorldCable cable) => null;

        /// <summary>[holes] The object's own surface in its frame (metres), for what needs its true shape (its holes); null: none.</summary>
        MeshModel? MeshOf(WorldObject o) => GeometryOf(o).Mesh;
    }

    /// <summary>
    /// Headless run of a <see cref="WorldDocument"/> (.rwworld): the same compiled circuit, ATmega328P /
    /// ESP32 firmware co-simulation, I²C modules and <see cref="WorldPhysics"/> the app's world page runs,
    /// stepped deterministically, its radio (Wi-Fi, Bluetooth, controllers) and infrared links with them. Sounds and the
    /// USB-cable serial gating of the app are not part of the headless run.
    /// </summary>
    public sealed partial class WorldRunner : SimRunner, RobotTwin.CoreSim.Analysis.Recording.IProbeSource, RobotTwin.CoreSim.Ros.ITwinHost   // [ikiz-golge]
    {
        // [unified-timeline] the probe's view of the run's boards: one ProbeBoard for each, kept
        private readonly Dictionary<BoardInfo, RobotTwin.CoreSim.Analysis.Recording.ProbeBoard> _probeBoards =
            new Dictionary<BoardInfo, RobotTwin.CoreSim.Analysis.Recording.ProbeBoard>();

        IReadOnlyList<RobotTwin.CoreSim.Analysis.Recording.ProbeBoard> RobotTwin.CoreSim.Analysis.Recording.IProbeSource.ProbeBoards
        {
            get
            {
                var list = new List<RobotTwin.CoreSim.Analysis.Recording.ProbeBoard>(Boards.Count);
                foreach (var b in Boards)
                {
                    if (!_probeBoards.TryGetValue(b, out var p)) _probeBoards[b] = p = new RobotTwin.CoreSim.Analysis.Recording.ProbeBoard();
                    p.ObjectId = b.ObjectId;
                    p.RefDes = b.RefDes;
                    p.Name = b.Name;
                    p.Running = b.Running;
                    p.Avr = b.Avr;
                    p.Esp32 = b.Esp32;
                    list.Add(p);
                }

                return list;
            }
        }

        // [ornek-serit] a probe reads the bodies when they are whole (Stepped, WhenWhole), so its slices hold nothing up
        event Action<double>? RobotTwin.CoreSim.Analysis.Recording.IProbeSource.Sliced
        {
            add => AfterSlice += value;
            remove => AfterSlice -= value;
        }

        IReadOnlyDictionary<string, string> RobotTwin.CoreSim.Analysis.Recording.IProbeSource.TakeSerial() => ReadSerial(null, true);

        IReadOnlyList<RunnerEvent> RobotTwin.CoreSim.Analysis.Recording.IProbeSource.TakeEvents() => DrainEvents();

        private enum PortMode
        {
            Voltage,
            Speed,
            Torque,
            Angle
        }

        private sealed class PortCommand
        {
            public PortMode Mode;
            public double Value;
            public double MaxTorque = double.PositiveInfinity;
            public DcMotor? Motor;
            public ServoMotor? Servo;
            public SceneJoint? Joint;

            /// <summary>[pid] Voltage mode: the motor's rotor is in the joint (<see cref="SceneJoint.DriveInertia"/>) and has begun where the shaft was.</summary>
            public bool Turning;

            /// <summary>[actuator-state] Voltage mode: the winding's current at the rotor's speed, (V − k·ω·G) / R (A).</summary>
            public double Current => Motor == null || Joint == null || Motor.Failure == FailureMode.Open ? 0
                : (Value - Motor.HotConstant * (Turning ? Joint.DriveRun : Joint.Speed) * Motor.GearRatio) / Math.Max(1e-9, Motor.HotResistance);
        }

        private readonly Dictionary<string, PortCommand> _ports = new Dictionary<string, PortCommand>(StringComparer.OrdinalIgnoreCase);
        private RunnerFloor? _floor;
        private bool _floorKnown;

        public WorldRunner(WorldDocument world, RunnerOptions? options = null, IWorldGeometry? geometry = null)
            : base(options ?? new RunnerOptions())
        {
            World = world ?? throw new ArgumentNullException(nameof(world));
            world.Workspace = Options.Workspace ??= world.Workspace;   // [calisma-klasoru] one for the run and the copies made of its world
            using var own = OwnMaterials().Enter();
            _behaviorTypes = RobotTwin.CoreSim.Sdk.Scripting.ScriptTypes.Of(world);   // [davranis-api] for every start of it
            if (world.Objects.Any(o => DriveParts.Of(o) != null)) Mechanism = DriveAssembly.Assemble(world);   // [drive]
            Geometry = geometry ?? new ApproximateGeometry(world, Library);
            if (Geometry is ApproximateGeometry approx && Options.CableRopes) approx.Pins = true;   // [api-fis]
            Reset();
        }

        public WorldDocument World { get; }

        private readonly RobotTwin.CoreSim.Sdk.BehaviorRegistry? _behaviorTypes;   // [davranis-api] null: the process's

        private Analysis.Fem.UserMaterials.Table OwnMaterials() => Analysis.Fem.UserMaterials.Own(World.Materials);   // [malzeme-oturum]

        /// <summary>
        /// [drive] How the machine parts in it (shafts, bearings, couplers, gears, screws, belts) were joined by where they stand,
        /// as the app joins them when a run starts; null for a world without any. Left apart, the Z axis' coupler and motor shaft
        /// pressed into each other with 700 N and nothing turned the screw.
        /// </summary>
        public DriveAssembly.Report? Mechanism { get; }

        public IWorldGeometry Geometry { get; }
        public WorldCircuit? Circuit { get; private set; }
        public WorldPhysics? Physics { get; private set; }

        IWorldState? RobotTwin.CoreSim.Ros.ITwinHost.State => Physics;

        /// <summary>[esc] Sensors that read the world's motion (IMUs on a board's I²C bus feel the body they ride on).</summary>
        public Sandbox.Sensing.WorldSensing? Sensing { get; private set; }

        /// <summary>[radio] Wireless links: ESP32 Wi-Fi/Bluetooth, bonded game controllers (set their <c>Input</c>), IR.</summary>
        public RadioMedium? Radio { get; private set; }
        public override string Kind => "world";
        public override string Title => World.Title;

        protected override void Build()
        {
            Materials = World.Materials is { Count: > 0 } ? OwnMaterials() : null;   // as they are at this start
            using var own = Materials?.Enter() ?? default;
            _ports.Clear();
            _floor = null;
            _floorKnown = false;
            // [bas-isik] a part's colour, a board or a cable may have been changed since the last run
            _laid = null;
            _looks.Clear();
            _screens.Clear();
            _pieces = null;
            _cableLooks.Clear();
            try
            {
                Circuit = WorldCompiler.Compile(World, Library, Geometry.CableLength, Options.Tolerances, Options.ToleranceRun);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is AnalogSimulationException)
            {
                throw new ApiException(ApiException.InvalidParams, "The world's circuit could not be built: " + Told.Of(ex).English) { Turkish = "Dünya devresi kurulamadı: " + Told.Of(ex).Turkish };
            }

            Options.Stage?.Invoke("devre");
            Compiled = Circuit.Compiled;
            SeedCircuit(Compiled);
            foreach (var w in Compiled.WarningsTold) AddEvent(new RunnerEvent(0, "derleyici", RunnerEventKind.Warning, w.Turkish) { Code = EventCodes.CompilerWarning, English = w.English });
            Simulator = StartSolver(Compiled.Circuit, World.Environment.AmbientC, split: true);   // [split] as the app's world
            Options.Stage?.Invoke("çalışma noktası");
            AttachFirmware();
            Options.Stage?.Invoke("yazılım");
            try
            {
                using (RobotTwin.CoreSim.Sdk.Scripting.ScriptTypes.Give(_behaviorTypes))
                using (RobotTwin.CoreSim.Sdk.WorldSdkRuntime.IsolationScope(Options.IsolateScripts ?? RobotTwin.CoreSim.Sdk.WorldSdkRuntime.IsolatesHere))   // [e-ayri-surec]
                    Physics = WorldPhysics.Build(World, Geometry.GeometryOf, Circuit, Options.Liquid);
                    Physics.FollowCircuit(Simulator);   // [devre-defteri]
                Physics.HoldGround();   // [zemin-kosunun]
                ApplyFast();   // [h13]
                Physics.DrawsBreaksAhead = Options.DrawsBreaksAhead;   // [kirik-yuzey]
                ApplySideBySide();   // [yan-yana]
                Options.Stage?.Invoke("fizik");
                // [route] With the app's pin positions (a baked geometry file) the cables are the same physical ropes as in
                // the app: routed, laid, settled, colliding and pulling on their plugs.
                if (World.Cables.Any(c => Geometry.PinsOf(c) != null)) Physics.AttachCables(World, Geometry.PinsOf, WorldPhysics.StartRelaxSteps);
                Options.Stage?.Invoke("kablolar");
                NoteCables();
                NoteFit();
                Options.Stage?.Invoke("denetim");
                Physics.DriveOverride = DrivePort;
                BindMotionSensors();
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                Physics = null;
                AddEvent(new RunnerEvent(0, "fizik", RunnerEventKind.Warning, "Fizik sahnesi kurulamadı: " + Told.Of(ex).Turkish) { Code = EventCodes.PhysicsSetupFailed, English = "The physics scene could not be built: " + Told.Of(ex).English });
            }

            StartRadio();
            Pictures.Attach();   // [esp-kamera] in front of the radio's link: esp_camera.h's requests go to the world's cameras
            StartNetwork();
            Options.Stage?.Invoke("sensörler");

            AddEvent(new RunnerEvent(0, "dünya", RunnerEventKind.Info,
                $"{World.Objects.Count} nesne, {World.Cables.Count} kablo, {Compiled.DevicesByPart.Count} parça tek devrede çözülüyor")
            {
                Code = EventCodes.WorldStarted,
                English = $"{World.Objects.Count} objects, {World.Cables.Count} cables, {Compiled.DevicesByPart.Count} parts solved as one circuit"
            });
        }

        /// <summary>
        /// The sensors that read the world — line modules on the floor, cameras, LiDAR, GPS, encoders, and the IMUs a
        /// firmware reads over I²C — sampled as in the app. (They used to be built only when an IMU was present, so a
        /// headless run or a render of a line follower had blind sensors while the app's run had working ones.)
        /// </summary>
        private void BindMotionSensors()
        {
            Sensing = null;
            if (Circuit == null || Physics == null) return;
            try
            {
                Sensing = Sandbox.Sensing.WorldSensing.Build(World, Circuit, Physics);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is NullReferenceException)
            {
                AddEvent(new RunnerEvent(0, "sensör", RunnerEventKind.Warning, "Sensörler kurulamadı: " + Told.Of(ex).Turkish) { Code = EventCodes.SensorsSetupFailed, English = "The sensors could not be built: " + Told.Of(ex).English });
                return;
            }

            Sensing.BindModules(I2cDevices);
        }

        /// <summary>[radio] The world's radio medium with every running ESP32 attached (as the app's world session does).</summary>
        private void StartRadio()
        {
            Radio = null;
            try
            {
                Radio = WorldRadio.Build(World, Circuit, Library, o => RadioPose(o).Position, o => RadioPose(o).Orientation, Physics, Clock);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                AddEvent(new RunnerEvent(0, "radyo", RunnerEventKind.Warning, "Radyo ortamı kurulamadı: " + Told.Of(ex).Turkish) { Code = EventCodes.RadioSetupFailed, English = "The radio medium could not be built: " + Told.Of(ex).English });
                return;
            }

            Radio.Ir.PowerFrom(node => Simulator?.NodeVoltage(node) ?? 0);   // [api-ir] as in the app: a receiver without its supply sees nothing
            foreach (var prog in Circuit!.Programmables)
            {
                var board = Boards.FirstOrDefault(b => b.ObjectId == prog.ObjectId && b.RefDes == prog.RefDes);
                if (board?.Esp != null && WorldRadio.NodeOf(Radio, prog, World) is { } node) Esp32RadioBridge.Attach(Radio, node, board.Esp);
                else if (board?.Esp32 is Esp32EmulatedBoard emulated && WorldRadio.NodeOf(Radio, prog, World) is { } chipNode) MediumWifiNetwork.Attach(Radio, chipNode, emulated);
            }

            int nodes = Radio.Nodes.Count, senders = Radio.Ir.Emitters.Count, eyes = Radio.Ir.Receivers.Count;
            if (nodes + senders + eyes == 0) return;
            int pads = Radio.Nodes.OfType<GamepadNode>().Count(), walls = Radio.Propagation.Obstacles.Count;
            AddEvent(new RunnerEvent(0, "radyo", RunnerEventKind.Info,
                $"Radyo ortamı: {nodes} verici/alıcı ({pads} kumanda), {senders} IR verici, {eyes} IR alıcı, {walls} engel")
            {
                Code = EventCodes.RadioStarted, English = $"Radio: {nodes} transceivers ({pads} controllers), {senders} IR senders, {eyes} IR receivers, {walls} obstacles"
            });
        }

        /// <summary>[nvs] The flash its world object kept (see <see cref="Esp32FlashKeeping"/>), said in the events.</summary>
        protected override void RestoreFlash(BoardInfo board, IEsp32Board esp)
        {
            if (World.Find(board.ObjectId)?.Flash is not { } kept || !kept.TryGetValue(board.InnerRefDes, out var flash)) return;
            if (esp is Esp32CoSimulation fast) Esp32FlashKeeping.Restore(fast, flash);
            else if (esp is Esp32EmulatedBoard emulated) Esp32FlashKeeping.Restore(emulated, flash);
            AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Info, "Flash önceki çalışmadan: " + flash.Summary()) { Code = EventCodes.FlashRestored, English = "Flash from the previous run: " + string.Join(", ", flash.SummaryParts(true)) });
        }

        /// <summary>
        /// [per-surec] The last end of the run left the boards' or the radio modules' flash other than the world had it: the
        /// document changed (a host with an open file marks it).
        /// </summary>
        public bool FlashChanged { get; private set; }

        private static bool Same(BoardFlash? a, BoardFlash? b)
        {
            if (a == null || b == null) return a == null && b == null;
            bool fast = (a.Fast == null && b.Fast == null) || (a.Fast != null && b.Fast != null && a.Fast.Count == b.Fast.Count && a.Fast.All(kv => b.Fast.TryGetValue(kv.Key, out var v) && v == kv.Value));
            return fast && a.Sectors == b.Sectors && a.WifiSta == b.WifiSta && a.WifiAp == b.WifiAp;
        }

        /// <summary>[nvs] At the end of the run each ESP32's flash goes back into its world object, as through a power cut.</summary>
        private void KeepFlash()
        {
            foreach (var board in Boards)
            {
                if (World.Find(board.ObjectId) is not { } obj) continue;
                BoardFlash? now = board.Esp32 switch
                {
                    Esp32CoSimulation fast => Esp32FlashKeeping.Capture(fast),
                    Esp32EmulatedBoard emulated => Esp32FlashKeeping.Capture(emulated),
                    _ => null,
                };
                if (board.Esp32 == null) continue;
                var before = obj.Flash != null && obj.Flash.TryGetValue(board.InnerRefDes, out var b) ? b : null;
                if (now == null)
                {
                    if (before == null) continue;
                    // the mode that ran left nothing: what the other mode kept stays
                    bool fastRan = board.Esp32 is Esp32CoSimulation;
                    FlashChanged |= fastRan ? before.Fast != null : before.Sectors != null || before.WifiSta != null || before.WifiAp != null;
                    if (fastRan) before.Fast = null;
                    else before.Sectors = before.WifiSta = before.WifiAp = null;
                    if (before.IsEmpty) obj.Flash!.Remove(board.InnerRefDes);
                    if (obj.Flash is { Count: 0 }) obj.Flash = null;
                    continue;
                }

                if (before != null)
                {
                    if (now.Fast == null) now.Fast = before.Fast;
                    if (now.Sectors == null && now.WifiSta == null && now.WifiAp == null)
                    {
                        now.Sectors = before.Sectors;
                        now.WifiSta = before.WifiSta;
                        now.WifiAp = before.WifiAp;
                    }
                }

                if (Same(before, now)) continue;
                FlashChanged = true;
                obj.Flash ??= new Dictionary<string, BoardFlash>(StringComparer.Ordinal);
                obj.Flash[board.InnerRefDes] = now;
            }
        }

        /// <summary>[e-modbus-basliksiz] The open Modbus TCP and OPC UA servers of this run (with <see cref="RunnerOptions.Network"/>).</summary>
        public Industrial.ModbusHost? Modbus { get; private set; }

        public Industrial.OpcUa.OpcUaHost? OpcUa { get; private set; }

        /// <summary>[e-modbus-basliksiz] The world's remote I/O modules and PLCs on the network, as the app's world session opens them.</summary>
        private void StartNetwork()
        {
            StopNetwork();
            if (!Options.Network || Physics == null) return;
            if (Physics.OpcUaImages.Count > 0)
            {
                OpcUa = new Industrial.OpcUa.OpcUaHost(Physics.OpcUaImages);
                foreach (var where in OpcUa.ListeningTold) AddEvent(new RunnerEvent(0, "OPC UA", RunnerEventKind.Info, "OPC UA dinleniyor: " + where.Turkish) { Code = EventCodes.OpcUaListening, English = "OPC UA listening: " + where.English });
                foreach (var problem in OpcUa.ProblemsTold) AddEvent(new RunnerEvent(0, "OPC UA", RunnerEventKind.Warning, problem.Turkish) { Code = EventCodes.OpcUaProblem, English = problem.English });
            }

            if (Physics.ModbusDevices.Count == 0) return;
            Modbus = new Industrial.ModbusHost(Physics.ModbusDevices);
            foreach (string where in Modbus.Listening) AddEvent(new RunnerEvent(0, "Modbus", RunnerEventKind.Info, "Modbus TCP dinleniyor: " + where) { Code = EventCodes.ModbusListening, English = "Modbus TCP listening: " + where });
            foreach (var problem in Modbus.ProblemsTold) AddEvent(new RunnerEvent(0, "Modbus", RunnerEventKind.Warning, problem.Turkish) { Code = EventCodes.ModbusProblem, English = problem.English });
        }

        private void StopNetwork()
        {
            OpcUa?.Dispose();
            OpcUa = null;
            Modbus?.Dispose();
            Modbus = null;
        }

        protected override void Teardown()
        {
            FlashChanged = false;
            KeepFlash();   // [nvs] before the boards are disposed
            if (Radio != null && WorldRadio.KeepModuleSettings(Radio, World)) FlashChanged = true;   // [hc05-at] what AT commands set in an HC-05's flash
            StopNetwork();   // [e-modbus-basliksiz] the ports close with the run
            base.Teardown();
            Radio = null;
            Sensing = null;
            Physics?.EndRun();   // [e-toprak] the ground is the document's again
            Physics?.Sdk?.ReleaseScripts();   // [e-ayri-surec] the scripts' process ends with the run
            if (World.Terrain is { } ground) ground.Run = null;
            Physics = null;
            Circuit = null;
        }

        private void AttachFirmware()
        {
            foreach (var prog in Circuit!.Programmables)
            {
                var o = World.Find(prog.ObjectId);
                var board = new BoardInfo
                {
                    ObjectId = prog.ObjectId,
                    RefDes = prog.RefDes,
                    InnerRefDes = prog.InnerRefDes ?? string.Empty,
                    Name = (o?.Name ?? prog.ObjectId) + " " + prog.InnerRefDes,
                    ObjectName = o?.Name ?? string.Empty,
                    PartId = prog.Definition.Id,
                    Mcu = IsHalModelPart(prog.Definition.Id) ? "esp32" : "atmega328p"
                };
                Boards.Add(board);
                if (!Options.Firmware)
                {
                    board.Firmware = "(off)";
                    board.Fared(BoardInfo.Off);
                    continue;
                }

                prog.Parameters.TryGetValue("firmware", out var fw);
                if (IsHalModelPart(prog.Definition.Id))
                {
                    // [d8-3] a program built with ESP-IDF (its .elf, its project folder): the real chip's build on the emulator
                    string? outside = OverrideHex(prog.RefDes, prog.ObjectId) is { } given && given.StartsWith("elf:", StringComparison.OrdinalIgnoreCase) ? given   // [esp-elf] firmware.set's
                        : !string.IsNullOrEmpty(fw) && !fw!.StartsWith("project", StringComparison.OrdinalIgnoreCase) ? Options.ResolveFirmware(fw) : null;
                    if (IsEsp32Part(prog.Definition.Id) && Options.IdfProgram(outside) is { } idf)
                    {
                        board.Firmware = System.IO.Path.GetFileName(idf.Elf);
                        if (AttachEsp32Elf(board, idf.Elf, idf.Image) is { } built)
                        {
                            AttachI2c(built.I2c, prog.RefDes, World.Environment.RunGravity);
                            AttachSpi(built, prog.RefDes);
                        }

                        continue;
                    }

                    string? source = prog.Firmware?.Bundle();   // [code] every file of the sketch
                    if (string.IsNullOrWhiteSpace(source) && !string.IsNullOrEmpty(fw))
                    {
                        var path = Options.ResolveFirmware(fw);
                        if (path != null && System.IO.File.Exists(path)) source = System.IO.File.ReadAllText(path);
                    }

                    if (Options.MissingFirmware(outside ?? fw) is { } gone) SayMissing(board.Name, gone, string.IsNullOrWhiteSpace(source));   // [esp-elf] it idled, or ran its old sketch, without a word
                    board.Firmware = prog.Firmware?.FileName ?? fw ?? string.Empty;
                    if (AttachEsp32(board, source, prog.Parameters) is { } esp)
                    {
                        AttachI2c(esp.I2c, prog.RefDes, World.Environment.RunGravity);
                        AttachSpi(esp, prog.RefDes);
                    }
                    continue;
                }

                string? hex = OverrideHex(prog.RefDes, prog.ObjectId) ?? prog.Firmware?.Hex;
                board.Firmware = FirmwareOverrides.Count > 0 && OverrideHex(prog.RefDes, prog.ObjectId) != null ? "(API)" : prog.Firmware?.FileName ?? string.Empty;
                bool told = false;
                if (hex == null && prog.Firmware != null && !string.IsNullOrWhiteSpace(prog.Firmware.Source))
                {
                    hex = BuildAvrSketch(board, prog.Firmware.Bundle());   // [avr-basliksiz] its code came without its build
                    told = hex == null;
                }
                else if (hex == null && !string.IsNullOrEmpty(fw))
                {
                    var path = Options.ResolveFirmware(fw);
                    if (path != null && System.IO.File.Exists(path) && path.EndsWith(".hex", StringComparison.OrdinalIgnoreCase))
                    {
                        hex = System.IO.File.ReadAllText(path);
                        board.Firmware = System.IO.Path.GetFileName(path);
                    }
                    else if (path != null && System.IO.File.Exists(path) && IsSketchFile(path))
                    {
                        board.Firmware = System.IO.Path.GetFileName(path);
                        hex = BuildAvrSketch(board, System.IO.File.ReadAllText(path));
                        told = hex == null;
                    }
                    else
                    {
                        // [avr-basliksiz] which file was looked for, not only that there is none
                        SayMissing(board.Name, Options.MissingFirmware(fw) ?? new Told("Yazılım bir HEX ya da çizim değil: " + fw, "The firmware is neither a HEX nor a sketch: " + fw), true);
                        told = true;
                    }
                }

                if (hex == null)
                {
                    if (!told)
                        AddEvent(new RunnerEvent(0, board.Name, RunnerEventKind.Warning, "Yüklü yazılım yok (kart boşta).") { Code = EventCodes.FirmwareMissing, English = "No firmware loaded (the board idles)." });
                    continue;
                }

                var cosim = AttachAvr(board, hex);
                if (cosim == null) continue;
                AttachI2c(cosim.I2c, prog.RefDes, World.Environment.RunGravity);
                AttachSpi(cosim.Spi, prog.RefDes, AvrPin);
                AttachLedStrips(cosim, prog.RefDes);   // [neopixel-avr]
            }
        }

        private string? OverrideHex(string refDes, string objectId) =>
            FirmwareOverrides.TryGetValue(refDes, out var h) ? h : FirmwareOverrides.TryGetValue(objectId, out h) ? h : null;

        protected override IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> AllParts()
        {
            foreach (var o in World.Objects)
            {
                if (o.Kind == WorldObjectKind.Board)
                {
                    var sch = World.CircuitOf(o);   // [varyant-her-yerde]
                    if (sch == null) continue;
                    foreach (var p in sch.Parts)
                    {
                        var def = Library.Find(p.PartId);
                        if (def != null) yield return (WorldCircuit.Prefix(o.Id) + p.RefDes, def, sch.ResolveParameters(Library, p));
                    }
                }
                else if (o.Kind == WorldObjectKind.Component && o.PartId != null)
                {
                    var def = Library.Find(o.PartId);
                    var r = Circuit!.ComponentRef(o.Id);
                    if (def == null || r == null) continue;
                    var preset = o.PresetId != null ? Library.FindPreset(o.PresetId) : null;
                    yield return (r, def, Library.ResolveParameters(def, preset, o.Parameters));
                }
            }
        }

        private protected override bool Cabled => true;

        /// <summary>[ariza-api] The nets its cables make of its boards' and parts' own; one that broke or came out joins nothing.</summary>
        private protected override IReadOnlyList<Net> WiredNets()
        {
            var nets = Compiled!.Netlist.Nets;
            var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var to = new int[nets.Count];
            for (int i = 0; i < nets.Count; i++)
            {
                to[i] = i;
                foreach (var c in nets[i].Connections) at[c.RefDes + "." + c.Pin] = i;
            }

            int Root(int i)
            {
                while (to[i] != i) i = to[i];
                return i;
            }

            foreach (var cable in World.Cables)
            {
                if (!Circuit!.CableDevices.TryGetValue(cable.Id, out var wire) || wire.IsFailed || wire.Resistance > 1e9) continue;
                var (a, pinA) = WorldCompiler.Resolve(Circuit, cable.A);
                var (b, pinB) = WorldCompiler.Resolve(Circuit, cable.B);
                if (at.TryGetValue(a + "." + pinA, out int from) && at.TryGetValue(b + "." + pinB, out int into)) to[Root(from)] = Root(into);
            }

            return Enumerable.Range(0, nets.Count).GroupBy(Root).Select(group =>
            {
                var own = group.Select(i => nets[i]).ToList();
                var named = own.FirstOrDefault(n => n.IsGround) ?? own.FirstOrDefault(n => !n.IsAutoNamed) ?? own[0];
                var joined = new Net { Name = named.Name, IsGround = named.IsGround, IsAutoNamed = named.IsAutoNamed };
                foreach (var n in own) joined.Connections.AddRange(n.Connections);
                return joined;
            }).ToList();
        }

        /// <summary>[elle-isletme] A world has its own light, warmth, distances and loads; a roller or a tongue is pressed by what is there.</summary>
        protected override string? GivenBy(PartDefinition def, HandWorked hand) =>
            hand.Kind is HandWorked.Plug ? def.Id == WirelessParts.UsbHostId || WorldUsb.HostFor(World, ObjectOfDevice(hand.Device.Id)) is not { } pc ? null : pc.Name + " (" + pc.Id + "), whose USB cable feeds it" :
            hand.Kind is HandWorked.Knob || hand.Kind is HandWorked.Level && hand.Quantity.Length == 0
            || hand.TwoState && def.Id != CellParts.LimitId && def.Id != CellParts.DoorSwitchId ? null : "what is around it in the world";

        /// <summary>[usb-tak] A computer's USB cable is plugged in and pulled out by its own object, at the board or the pack it goes to.</summary>
        private protected override HandWorked? HandAt(string id, PartDefinition def, IReadOnlyDictionary<string, string> parameters)
        {
            if (def.Id != WirelessParts.UsbHostId) return base.HandAt(id, def, parameters);
            string pc = ObjectOfDevice(id);
            foreach (var (host, target, part, _) in WorldUsb.Hosts(World))
                if (host.Id == pc) return ReferenceEquals(WorldUsb.HostFor(World, target, part), host) ? HandWorked.UsbPlug(WorldUsb.Contacts(Circuit!, target)) : null;
            return null;
        }

        private protected override Sandbox.CircuitBooks? Books => Physics?.CircuitBooks;

        private protected override IEnumerable<(AnalogDevice Device, double Joules)> ShaftHeat =>
            Physics?.Shafts().Select(x => (x.Device, x.Shaft.FrictionHeat)) ?? base.ShaftHeat;

        private protected override IEnumerable<KeyValuePair<string, Resistor>> CableDevices => Circuit?.CableDevices ?? Enumerable.Empty<KeyValuePair<string, Resistor>>();

        internal override string ShortRef(string id) => World.Find(ObjectOfDevice(id)) is { Kind: WorldObjectKind.Component } o ? o.Id : id;

        public override void Work(string id, HandWorked hand, double value)
        {
            base.Work(id, hand, value);
            if (!DryRun && hand.Kind != HandWorked.Plug && hand.Closed is { } closed) Physics?.SetSwitch(ObjectOfDevice(id), closed);   // (its close.at / open.at no longer moves it)
        }

        protected override HashSet<int> Reach(int node) => Circuit!.Joined(node);

        protected override Func<bool> StillJoined(params (Func<int> A, Func<int> B)[] pairs) => Circuit!.StillJoined(pairs);

        protected override string ObjectOfDevice(string deviceId)
        {
            if (deviceId.StartsWith("cable:", StringComparison.Ordinal)) return deviceId;
            int slash = deviceId.IndexOf('/');
            return slash > 0 ? deviceId.Substring(0, slash) : deviceId;
        }

        private protected override SupplyMonitor? WatchSupplies() => Circuit == null ? null : SupplyMonitor.Build(World, Circuit);

        protected override void StepHalted()
        {
            if (Physics?.Halted is { } state) throw new ApiException(ApiException.InternalError, state.English, EventCodes.InvalidState) { Time = state.Time };
        }

        // [yan-yana] where the radio's parts stood when the bodies' last whole step ended (Sandbox/BesidePoses.cs)
        private BesidePoses? _radioPoses;

        private (Vec3 Position, Quat Orientation) RadioPose(WorldObject o) => (_radioPoses ??= new BesidePoses(() => Physics)).Of(o);

        protected override void ApplySideBySide()
        {
            if (Physics == null) return;
            SettleMechanics();   // what runs beside the circuit now ends first
            bool beside = Options.SideBySide && !Sampled;
            Physics.SideBySide = beside;
            Physics.RopesBeside = Options.RopesBeside;   // [halat-yaninda]
            _radioPoses ??= new BesidePoses(() => Physics);
            Physics.StepDone = PhysicsStepped;
            if (!beside) _radioPoses.Clear();
        }

        private void PhysicsStepped()
        {
            if (Physics is not { } physics || Simulator == null) return;
            if (physics.SideBySide) _radioPoses?.Keep();
            StepEnded(physics.StepEndsAt + (Options.MechanicsFirst ? _lastSlice : 0), physics.Step);   // [ornek-serit]
        }

        private double _lastSlice;

        protected override bool UnderWay => Physics is { UnderWay: true };

        protected override bool SaysStepped => Physics != null;

        protected override void ReadyMechanics()
        {
            if (Options.SideBySide && Physics is { } physics && physics.SideBySide == Sampled) ApplySideBySide();
        }

        protected override void SettleMechanics()
        {
            if (Physics == null || !(Physics.RopesRunning || Physics.StepOwed)) return;   // (the bodies, or the ropes alone, or a step held back)
            try
            {
                Physics.Finish();
            }
            catch (WorldPhysics.InvalidStateException ex)
            {
                Halted = true;
                HaltReason = ex.Message;
                LookNow();   // [ornek-serit] (the samples that waited have the bodies as they stopped)
                StepHalted();
            }
        }

        protected override void BeginMechanics()
        {
            if (Physics is not { StepOwed: true }) return;
            try
            {
                Physics.Go();
            }
            catch (WorldPhysics.InvalidStateException ex)
            {
                Halted = true;
                HaltReason = ex.Message;
                LookNow();   // [ornek-serit] (the samples that waited have the bodies as they stopped)
                StepHalted();
            }
        }

        protected override void AdvanceMechanics(double dt)
        {
            _lastSlice = dt;
            try
            {
                Physics?.Advance(dt, Simulator);
            }
            catch (WorldPhysics.InvalidStateException ex)
            {
                // [dr-gecersiz-durum] the step answers it; the bodies stay where the last good step left them
                Halted = true;   // and whoever asks after it hears that the run has stopped
                HaltReason = ex.Message;
                LookNow();   // [ornek-serit] (the samples that waited have the bodies as they stopped)
                StepHalted();
            }

            if (Sensing != null && Simulator != null)
            {
                if (Physics is { } bodies && (bodies.BodiesRunning || bodies.StepOwed)) SenseWhenWhole(Simulator.Time, dt);   // [algi-serit]
                else Sense(Simulator.Time, dt);
                Pictures.Draw();   // [esp-kamera]
            }
        }

        protected override void Sense(double time, double slice)
        {
            if (Sensing == null || Simulator == null) return;
            long since = System.Diagnostics.Stopwatch.GetTimestamp();
            Sensing.Advance(time, slice, Simulator);   // [esc] IMU readings follow the motion
            Feel(time, r => World.Find(CarrierOf(r)) is { } o ? Sensing.FullMotion(o, r) : Sandbox.Sensing.CarriedSensors.Motion.None);   // [havacilik-i2c]
            PublishFelt();
            SensorSeconds += (System.Diagnostics.Stopwatch.GetTimestamp() - since) / (double)System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>
        /// [radio] The receivers' outputs (an IR receiver's pin) before the circuit steps, so the circuit hears them in the
        /// same slice, as in the app's world session (they came one slice late here).
        /// </summary>
        protected override void BeforeCircuit(AnalogSimulator sim, double dt) => Radio?.Advance(sim.Time, dt);

        protected override void DrainMechanicsEvents()
        {
            // [ekransiz-telsiz] what happens on the air, as the app's log shows it: a run without a window never heard that a
            // board was refused by its network, or that a link broke
            if (Radio is { HasEvents: true } radio)
                foreach (var said in radio.DrainEvents())
                    AddEvent(new RunnerEvent(said.Time, World.Find(said.NodeId)?.Name ?? radio.Find(said.NodeId)?.Name ?? said.NodeId, said.Warning ? RunnerEventKind.Warning : RunnerEventKind.Info, said.Message)
                    {
                        Code = said.Code, English = said.English, ObjectId = said.NodeId
                    });

            if (Physics == null || Physics.BodiesRunning) return;   // [yan-yana] a step under way says what it has to say when it ends
            // [machine-events] What the machines say (a PLC in STOP, a compile error, an injected fault, a cylinder with no
            // unit), as the app's run log shows it: a fault is a failure event and its object is failed. They stayed in the
            // physics' own list here, so an API client or a batch run never heard of a PLC in STOP (H2 of the 0.8.0 review).
            // [api-olaylar] each with its own code and English (a cylinder at its end, a PLC in STOP, a light curtain broken)
            foreach (var m in Physics.DrainMachineMessages())
            {
                if (m.Fault) AddFault(new RunnerEvent(m.Time, m.ObjectId, RunnerEventKind.Failure, m.Text) { Area = FaultArea.Machine, Code = m.Code, English = m.English, ObjectId = m.ObjectId }, World.Find(m.ObjectId) != null ? m.ObjectId : string.Empty);
                else AddEvent(new RunnerEvent(m.Time, m.ObjectId, m.Warning ? RunnerEventKind.Warning : RunnerEventKind.Info, m.Text) { Code = m.Code, English = m.English, ObjectId = m.ObjectId });
            }

            // [opcua-sec] a client the servers turned away: the app's log had it, a run without a window never said it
            if (OpcUa != null)
                foreach (var said in OpcUa.TakeNoticesTold())
                    AddEvent(new RunnerEvent(Physics.Scene.Time, "OPC UA", RunnerEventKind.Warning, said.Turkish) { Code = EventCodes.OpcUaRefused, English = said.English });

            // [e-ayri-surec] the behaviours' events that carry a code (the scripts' process that could not be had)
            if (Physics.Sdk is { } sdk && (Options.TellsBehaviors ? sdk.HasEvents : sdk.HasCodedEvents))
                foreach (var se in Options.TellsBehaviors ? sdk.DrainEvents() : sdk.DrainCodedEvents())
                    AddEvent(new RunnerEvent(se.Time, se.Source, se.Level == RobotTwin.CoreSim.Sdk.SdkEventLevel.Error || Options.TellsBehaviors && se.Level == RobotTwin.CoreSim.Sdk.SdkEventLevel.Warning ? RunnerEventKind.Warning : RunnerEventKind.Info, se.Message) { Code = se.Code ?? se.Topic, English = se.English });

            foreach (var pe in Physics.DrainEvents())
            {
                bool trigger = pe.Kind is PhysicsEventKind.TriggerEnter or PhysicsEventKind.TriggerExit or PhysicsEventKind.Information;   // [trigger] information, never a failure
                bool broke = !trigger && pe.Kind != PhysicsEventKind.Impact;
                if (pe.Code == EventCodes.ModelLimit)
                {
                    // [gecerlilik] past where a model was checked: a warning (Sandbox/WorldPhysics.Limits.cs)
                    AddEvent(new RunnerEvent(pe.Time, pe.Source, RunnerEventKind.Warning, pe.Message, pe.Value) { Code = pe.Code, English = pe.English, Data = pe.Data, ObjectId = pe.Source });
                    continue;
                }

                if (broke) AddFault(new RunnerEvent(pe.Time, pe.Source, RunnerEventKind.Failure, pe.Message, pe.Value) { Area = FaultAreas.OfPhysics(pe.Source), Code = pe.Code, English = pe.English, Data = pe.Data, ObjectId = pe.Source }, World.Find(pe.Source) != null ? pe.Source : string.Empty);
                else AddEvent(new RunnerEvent(pe.Time, pe.Source, trigger ? RunnerEventKind.Info : RunnerEventKind.Impact, pe.Message, pe.Value) { Code = pe.Code, English = pe.English, Data = pe.Data, ObjectId = pe.Source });
            }
        }

        // ================================================================ objects and bodies

        public WorldObject ResolveObject(string key) =>
            World.Find(key) ?? World.Objects.FirstOrDefault(o => string.Equals(o.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.Missing("object", key, World.Objects.SelectMany(o => new[] { o.Id, o.Name }));

        public override IEnumerable<string> ObjectIds() => World.Objects.Select(o => o.Id);

        protected override double AmbientC => World.Environment.AmbientC;

        /// <summary>Height of the object carrying a part ("O4/U1" → O4; a component object is its own part).</summary>
        protected override double AltitudeOf(string fullRef)
        {
            int slash = fullRef.IndexOf('/');
            string id = slash > 0 ? fullRef.Substring(0, slash) : fullRef;
            if (slash > 0 && Sensing?.Seated(fullRef) is { } part) return Sensing.PoseOf(part).Position.Z;   // [kart-algilayici]
            if (TryGetBody(id, out var b)) return b.Position.Z;
            return World.Find(id)?.Pose.Z ?? 0;
        }

        /// <summary>[hava-basinci] The world's own air, at the part's height above its floor.</summary>
        protected internal override double PressureOf(string fullRef) => Sdk.Atmosphere.PressureIn(World.Sdk?.Atmosphere, AltitudeOf(fullRef));

        /// <summary>The object a part is on ("O4/U1" → O4; a component object is its own part).</summary>
        private static string CarrierOf(string fullRef)
        {
            int slash = fullRef.IndexOf('/');
            return slash > 0 ? fullRef.Substring(0, slash) : fullRef;
        }

        /// <summary>[basinc-oku] What the pressure and high-g modules have measured anew, among the world's readings.</summary>
        private void PublishFelt()
        {
            foreach (string r in _felt.Asked)
            {
                if ((World.Find(CarrierOf(r)) is { Kind: WorldObjectKind.Component } own ? own : Sensing!.Seated(r)) is not { } o) continue;
                var last = Sensing!.Sensors.Own(o.Id);
                if (_felt.Latest(r, o.Id, o.Name) is not { } now || last != null && last.Powered == now.Powered && last.Time.Equals(now.Time)) continue;
                Sensing.Sensors.Publish(now);
            }
        }

        /// <summary>[havacilik-i2c] Under water the water's too.</summary>
        protected override double PressureRound(string fullRef)
        {
            string id = CarrierOf(fullRef);
            if (Physics == null) return PressureOf(fullRef);
            if (Sensing?.Seated(fullRef) is { } part) return Physics.PressureAround(id, Sensing.PoseOf(part).Position);   // [kart-algilayici]
            return Physics.PressureAround(id, TryGetBody(id, out var b) ? b.Position : World.Find(id)?.Pose.Position ?? Vec3.Zero);
        }

        /// <summary>[ambient] Temperature of the object carrying a part: its thermal node, warmed by what is near it.</summary>
        protected override double TemperatureOf(string fullRef)
        {
            int slash = fullRef.IndexOf('/');
            return Physics?.TemperatureOf(slash > 0 ? fullRef.Substring(0, slash) : fullRef) ?? AmbientC;
        }

        /// <summary>[d19-11] How much older the bodies' state is than <see cref="SimRunner.Time"/> (the physics' unstepped rest).</summary>
        public override double StateLag => Physics?.Lag ?? 0;

        /// <summary>[h13] The world's physics in the run's mode.</summary>
        protected override void ApplyFast()
        {
            if (Physics == null) return;
            SettleMechanics();   // what runs beside the circuit now ends first
            Physics.Fast = Options.Fast;
            Physics.LongerSteps = Options.LongerSteps;   // [sakin-adim]
        }

        public override bool TryGetBody(string objectId, out BodyState state)
        {
            state = default;
            if (Physics == null) return false;
            if (Observations.TryGetBody(Physics, objectId, out state)) return true;   // [ai-gorev-kalan] shared with the app
            // [arazi-api] a fixed course piece (a wall, stairs, a tree) collides as its convex pieces, with no body under its own name: it stands where it was put
            if (!(World.Find(objectId) is { IsStatic: true } o) || !WorldBuilding.IsProp(o)) return false;
            state = new BodyState(new Vec3(o.Pose.X, o.Pose.Y, o.Pose.Z), o.Pose.Orientation, Vec3.Zero, Vec3.Zero);
            return true;
        }

        /// <summary>Bodies rigidly or jointly connected to an object's body (its assembly).</summary>
        public HashSet<SceneBody> AssemblyOf(string objectId)
        {
            var set = new HashSet<SceneBody>();
            if (Physics == null) return set;
            var start = Physics.Scene.FindBody(objectId);
            if (start == null) return set;
            set.Add(start);
            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (var j in Physics.Scene.Joints)
                {
                    if (j.B == null) continue;
                    if (set.Contains(j.A) && set.Add(j.B)) grew = true;
                    if (set.Contains(j.B) && set.Add(j.A)) grew = true;
                }
            }

            return set;
        }

        public override bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, string? ignoreObject, out SceneRayHit hit)
        {
            hit = default;
            if (Physics == null) return false;
            Physics.WaitBodies();   // [yan-yana]
            return Physics.Scene.Raycast(origin, direction, maxDistance, out hit, RayFilter(ignoreObject));
        }

        /// <summary>The bodies a ray that ignores <paramref name="ignoreObject"/> (and what is fastened to it) still meets; null: all.</summary>
        public Func<SceneBody, bool>? RayFilter(string? ignoreObject)
        {
            var ignore = ignoreObject != null ? AssemblyOf(ignoreObject) : null;
            return ignore == null || ignore.Count == 0 ? null : b => !ignore.Contains(b);
        }

        public override bool RaycastOptical(Vec3 origin, Vec3 direction, double maxDistance, string? ignoreObject, double returnAngle, out SceneRayHit hit, out double transmitted)
        {
            hit = default;
            transmitted = 1;
            if (Physics == null) return false;
            var ignore = ignoreObject != null ? AssemblyOf(ignoreObject) : null;
            return Physics.Settled().Scene.RaycastOptical(origin, direction, maxDistance, out hit, out transmitted,
                ignore == null || ignore.Count == 0 ? null : b => !ignore.Contains(b), true, returnAngle);
        }

        public override bool Echo(Vec3 origin, Vec3 direction, double range, string? ignoreObject, out double distance, out string? objectId)
        {
            distance = double.PositiveInfinity;
            objectId = null;
            if (Physics == null) return false;
            var (r, _, body, sheet) = Physics.Settled().Echo(origin, direction, range, RayFilter(ignoreObject) ?? (_ => true));
            (distance, objectId) = (r, sheet ?? (body?.Tag as WorldObject)?.Id ?? body?.Id);
            return !double.IsPositiveInfinity(r);
        }

        public override bool RaycastCloth(Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit, out string objectId)
        {
            hit = default;
            objectId = string.Empty;
            if (Physics == null || !Physics.Settled().ClothAlong(origin, direction, maxDistance, out hit, out var sheet)) return false;
            objectId = sheet.Id;
            return true;
        }

        public override Vec3 Gravity => new Vec3(0, 0, -World.Environment.RunGravity);

        public override RunnerFloor? Floor
        {
            get
            {
                if (!_floorKnown)
                {
                    _floorKnown = true;
                    try
                    {
                        _floor = RunnerFloor.Of(World.Environment);   // [zemin-bant]
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
                    {
                        _floor = null;
                    }
                }

                return _floor;
            }
        }

        /// <summary>[api-render] The world's object a scene body belongs to (a piece of a flexible body too), or null.</summary>
        public WorldObject? ObjectOf(SceneBody? body) => body == null ? null : body.Tag as WorldObject ?? World.Find(body.Id.Split(':')[0]);

        public override (string Class, string Id, string Name) LabelOf(SceneBody body) =>
            body.Tag is SpawnedPart ? ("object", body.Id, body.Id) :   // [hucre-model] a feeder's carton is itself, not the conveyor it came from
            ObjectOf(body) is { } o ? (o.Kind.ToString().ToLowerInvariant(), o.Id, o.Name) : ("object", body.Id, body.Id);

        internal override bool StepContacts(List<ContactSample> into)
        {
            if (Physics == null) return false;
            Physics.Settled();
            Physics.LastStepContacts(into);
            return true;
        }

        internal override int ContactsNow(List<ContactSample> into)
        {
            Physics?.Scene.CopyContacts(into);
            int awake = into.Count;
            if (Physics != null) into.AddRange(Physics.RestingContacts());   // [cizge-eksik] a body asleep still rests on what held it
            return awake;
        }

        /// <summary>
        /// [basliksiz-render-kumas] The world's cloths, liquids and open water as the app draws them this moment: a cloth by
        /// its particles, a liquid's surface (the app's live cell, half its particle spacing), the water's waves.
        /// </summary>
        /// <summary>[basliksiz-render-kumas] A recording's moment this world is replaying (analysis.frame, analysis.video), or null for the live world.</summary>
        public ReplayMoment? Replay { get; set; }

        /// <param name="lifelike">[bas-isik] Parts, boards and ready wheels by their own models (<see cref="WorldModels"/>), where a plain picture shows their bodies.</param>
        public override IReadOnlyList<VisualSurface> VisualSurfaces(bool lifelike = false)
        {
            var list = new List<VisualSurface>();
            if (Physics == null) return list;
            if (Replay is { } replay)
            {
                ReplaySurfaces(replay, list, lifelike);
                return list;
            }

            foreach (var sheet in Physics.Cloths)
            {
                var o = World.Find(sheet.Id);
                list.Add(new VisualSurface(sheet.Id, o?.Name ?? sheet.Id, (o?.Kind ?? WorldObjectKind.Body).ToString().ToLowerInvariant(),
                    o != null ? ColorOfObject(o) : (0.86, 0.86, 0.84), 1, VisualMeshes.Cloth(sheet)));
            }

            // [canli-kirilma] a broken part as its pieces stand now
            foreach (var o in World.Objects)
            {
                if (Physics.PiecesShown(o.Id) is { } pieces) InPieces(o, pieces, list, lifelike);
            }

            foreach (string id in Physics.CrackedIds)
            {
                // [catlak-kayit] the cracks that stopped in a part, as lines on it
                if (World.Find(id) is not { } o || Physics.PoseOf(id) is not { } pose || Physics.CracksLocal(id) is not { } cracks) continue;
                foreach (var (lines, depth, at, turn) in cracks) Crack(o, lines, depth, pose.Position + pose.Orientation.Rotate(at), (pose.Orientation * turn).Normalized(), list);
            }

            foreach (var (first, xyz, velocities) in LiquidSurface.Joined(Physics.Liquids.Select(l => (l.Body.Kind.Id, l.Body.Spacing, l.Body.Snapshot(), (float[]?)l.Body.VelocitySnapshot())).ToList()))
            {
                var l = Physics.Liquids[first];   // [sivi-karismaz] with those of its kind it lies against
                if (xyz.Length < 3) continue;
                var surface = LiquidSurface.Build(xyz, l.Body.Spacing, 0.5, 2_000_000, velocities);
                list.Add(new VisualSurface(l.Object.Id, l.Object.Name, l.Object.Kind.ToString().ToLowerInvariant(),
                    VisualMeshes.LiquidColour(l.Body.Kind), VisualMeshes.LiquidAlpha(l.Body.Kind), VisualMeshes.Liquid(surface, 0.55 * l.Body.Spacing)));
            }

            ModelSurfaces(list, lifelike);
            foreach (var o in World.Objects)
            {
                // [kanat-model] what bends is drawn by its pieces' own shapes where a box or a hull is not it: a wing's skin, a bent part's arc
                if ((WorldPhysics.IsFlexWing(o) || WorldPhysics.FlexCurve(o) != null) && Physics.PiecesOf(o.Id) == null && Physics.FlexPiecesLocal(o.Id) is { } bends) Bending(o, bends, list);
            }

            if (lifelike)
            {
                var cartons = new List<CellScene.Carton>();
                CellScene.Take(Physics, cartons, null);
                CartonSurfaces(list, cartons, true);
                CableSurfaces(list, id => Physics.CablePoints(id));
                UsbSurfaces(list);
            }

            foreach (var w in Physics.Waters)
            {
                var o = World.Find(w.Id);
                var kind = LiquidKind.Find(o != null && WorldPhysics.IsOpenWater(o) ? o.Parameters[WorldPhysics.WaterKey] : "water");
                list.Add(new VisualSurface(w.Id, o?.Name ?? w.Id, (o?.Kind ?? WorldObjectKind.Body).ToString().ToLowerInvariant(),
                    VisualMeshes.LiquidColour(kind), VisualMeshes.LiquidAlpha(kind), VisualMeshes.Water(w, Physics.Scene.Time)));
            }

            return list;
        }

        private void Crack(WorldObject o, IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> lines, double depth, Vec3 at, Quat turn, List<VisualSurface> list) =>
            list.Add(new VisualSurface(o.Id, o.Name, o.Kind.ToString().ToLowerInvariant(), VisualMeshes.CrackColour(ColorOfObject(o)), 1, VisualMeshes.Placed(VisualMeshes.Crack(lines, depth), at, turn)));

        private void InPieces(WorldObject o, List<(MeshModel Mesh, Vec3 Position, Quat Orientation)> pieces, List<VisualSurface> list, bool lifelike)
        {
            if (lifelike && BoardInPieces(o, pieces, list)) return;
            if (pieces.All(p => p.Mesh.Look != null))
            {
                list.Add(Coloured(o, pieces.Select(p => (p.Mesh.Look!.Value, p.Position, p.Orientation))));
                return;
            }

            var all = new MeshModel();
            foreach (var (mesh, position, orientation) in pieces) all.Append(VisualMeshes.Placed(mesh, position, orientation));
            list.Add(new VisualSurface(o.Id, o.Name, o.Kind.ToString().ToLowerInvariant(), ColorOfObject(o), 1, all, replacesBody: true));
        }

        /// <summary>[parca-kopma] A board in pieces as it is made: each with its laminate and the parts on it in their own models, one that came off by itself. False where the pieces do not say what is on them.</summary>
        private bool BoardInPieces(WorldObject o, List<(MeshModel Mesh, Vec3 Position, Quat Orientation)> pieces, List<VisualSurface> list)
        {
            if (o.Kind != WorldObjectKind.Board || pieces.Count == 0 || pieces.Any(p => p.Mesh.InWhole == null || p.Mesh.Carries == null)) return false;
            if (!_brokenLooks.TryGetValue(o.Id, out var looks))
                _brokenLooks[o.Id] = looks = World.FindDesign(o.DesignId)?.Package.Schematic is { } design && PinPlaces.BoardOf(design, Library) is { Width: > 0, Height: > 0 } board
                    ? new BoardLook.Broken(board, Variants.Active(design, Library), Library) : null;
            if (looks == null) return false;
            foreach (var (mesh, position, turned) in pieces)
            {
                var at = position - turned.Rotate(mesh.InWhole!.Value);
                void Put(LookMesh look) => list.Add(new VisualSurface(o.Id, o.Name, "board", ColorOfObject(o), look, at, turned, null, ScreensOf(o, look)));
                if (!mesh.IsPart) Put(looks.Piece(mesh));
                foreach (string name in mesh.Carries!)
                    if (looks.Part(name) is { } part) Put(part);
            }

            return true;
        }

        private readonly Dictionary<string, BoardLook.Broken?> _brokenLooks = new Dictionary<string, BoardLook.Broken?>(StringComparer.Ordinal);

        /// <summary>[basliksiz-render-kumas] What a recording kept at its moment: cloths, flexible bodies, liquids, the water's waves then.</summary>
        private void ReplaySurfaces(ReplayMoment replay, List<VisualSurface> list, bool lifelike)
        {
            ModelSurfaces(list, lifelike);
            var cartons = new List<CellScene.Carton>();
            CellScene.Take(World.Objects, replay.Spawned, replay.Value, id => Physics.PoseOf(id) is { } at ? new Transform3(at.Position, at.Orientation) : (Transform3?)null, cartons, null);
            CartonSurfaces(list, cartons, lifelike);
            if (lifelike) CableSurfaces(list, replay.Cable);
            foreach (var o in World.Objects)
            {
                string cls = o.Kind.ToString().ToLowerInvariant();
                if (replay.Broken(o.Id) is { } broken)
                {
                    list.RemoveAll(s => s.Key == o.Id);
                    InPieces(o, broken, list, lifelike);   // [canli-kirilma]
                }
                else if (WorldPhysics.IsCloth(o) && replay.Cloth(o.Id) is { } cloth)
                    list.Add(new VisualSurface(o.Id, o.Name, cls, ColorOfObject(o), 1, VisualMeshes.ClothGrid(cloth.Positions, cloth.Nx, cloth.Ny)));
                else if (replay.FlexPieces(o.Id) is { } pieces) Bending(o, pieces, list);
                if (Physics!.PoseOf(o.Id) is { } stands && replay.Cracks(o.Id, stands) is { } cracks)
                    foreach (var (lines, depth, at, turn) in cracks) Crack(o, lines, depth, at, turn, list);   // [catlak-kayit]
            }

            foreach (var o in World.Objects)
            {
                // [render-olay] a solved part bent by its displacement, magnified, in its body's place
                if (replay.Deformed(o.Id) is not { } bent || Physics!.PoseOf(o.Id) is not { } at) continue;
                list.RemoveAll(s => s.Key == o.Id && s.ReplacesBody);
                list.Add(new VisualSurface(o.Id, o.Name, o.Kind.ToString().ToLowerInvariant(), bent.Colour ?? ColorOfObject(o), 1, VisualMeshes.Placed(bent.Mesh, at.Position, at.Orientation), replacesBody: true,
                    vertexColours: bent.VertexColours));
            }

            var replayed = replay.Liquids.ToList();
            foreach (var (first, positions, _) in LiquidSurface.Joined(replayed.Select(l => (l.Kind, l.Spacing, l.Positions, (float[]?)null)).ToList()))
            {
                var l = replayed[first];
                if (positions.Length < 3) continue;
                var kind = LiquidKind.Find(l.Kind);
                var o = World.Find(l.ObjectId);
                list.Add(new VisualSurface(l.ObjectId, l.Name, (o?.Kind ?? WorldObjectKind.Body).ToString().ToLowerInvariant(), VisualMeshes.LiquidColour(kind), VisualMeshes.LiquidAlpha(kind),
                    VisualMeshes.Liquid(LiquidSurface.Build(positions, l.Spacing, 0.5, 2_000_000), 0.55 * l.Spacing)));
            }

            foreach (var w in Physics!.Waters)
            {
                var o = World.Find(w.Id);
                var kind = LiquidKind.Find(o != null && WorldPhysics.IsOpenWater(o) ? o.Parameters[WorldPhysics.WaterKey] : "water");
                list.Add(new VisualSurface(w.Id, o?.Name ?? w.Id, (o?.Kind ?? WorldObjectKind.Body).ToString().ToLowerInvariant(),
                    VisualMeshes.LiquidColour(kind), VisualMeshes.LiquidAlpha(kind), VisualMeshes.Water(w, replay.Time)));
            }
        }

        /// <summary>[kanat-model] A flexible body by its pieces' shapes (<see cref="FlexShape"/>) where they are in its frame, a wing's control surfaces turned on them.</summary>
        private void Bending(WorldObject o, List<(Vec3 Position, Quat Orientation, double Length)> pieces, List<VisualSurface> list)
        {
            if (Physics!.PoseOf(o.Id) is not { } pose) return;
            if (!_bends.TryGetValue(o.Id, out var looks) || looks.Count != pieces.Count)
            {
                if (WorldPhysics.FlexPieceSizes(o, pieces.Count) is not { } sizes) return;
                _bends[o.Id] = looks = FlexShape.Pieces(o, sizes).Select(p => OwnLooks(p.Mesh, p.Flaps)).ToList();
            }

            double flap = WorldPhysics.IsWing(o) ? DeflectionOf(o) : 0;
            for (int k = 0; k < pieces.Count; k++)
                PutOwn(o, looks[k], pose.Position + pose.Orientation.Rotate(pieces[k].Position), pose.Orientation * pieces[k].Orientation, flap, list);
        }

        /// <summary>[kanat-model] A shape in the object's own material: its still faces, then each control surface on its hinge.</summary>
        private static List<LookPart> OwnLooks(MeshBuilder still, IEnumerable<WingShape.Flap> flaps)
        {
            var parts = new List<LookPart>();
            void Add(MeshBuilder faces, Vec3 hinge, Vec3? axis)
            {
                var look = new LookMesh.Builder();
                look.Add(faces, new LookMaterial { Own = true }, Mx.T(0, 0, 0));
                if (!look.IsEmpty) parts.Add(new LookPart(look.Build(), hinge, axis));
            }

            Add(still, Vec3.Zero, null);
            foreach (var f in flaps) Add(f.Mesh, f.Hinge, f.Axis);
            return parts;
        }

        private void PutOwn(WorldObject o, List<LookPart> parts, Vec3 position, Quat orientation, double degrees, List<VisualSurface> list)
        {
            foreach (var part in parts)
            {
                var (at, turned) = (position, orientation);
                if (part.Axis is { } hinge)
                {
                    var turn = Quat.FromAxisAngle(hinge, degrees * Math.PI / 180);
                    at += turned.Rotate(part.Pivot - turn.Rotate(part.Pivot));
                    turned *= turn;
                }

                list.Add(new VisualSurface(o.Id, o.Name, o.Kind.ToString().ToLowerInvariant(), ColorOfObject(o), part.Look, at, turned));
            }
        }

        /// <summary>A wing's control surface now, or as recorded (degrees).</summary>
        private double DeflectionOf(WorldObject o) =>
            Replay is { } then ? (then.Value("aero/" + o.Id + "/delta") is var d && double.IsNaN(d) ? 0 : d) : Physics!.WingDeflection(o.Id);

        private readonly Dictionary<string, List<List<LookPart>>> _bends = new Dictionary<string, List<List<LookPart>>>(StringComparer.Ordinal);

        private readonly Dictionary<string, List<LookPart>> _wingLooks = new Dictionary<string, List<LookPart>>(StringComparer.Ordinal);

        /// <summary>[basliksiz-render-kumas] Each CAD part by its own mesh where it stands.</summary>
        private void ModelSurfaces(List<VisualSurface> list, bool lifelike)
        {
            foreach (var o in World.Objects)
            {
                if (lifelike && Lifelike(o, list)) continue;
                if (WorldPhysics.IsWing(o) && !WorldPhysics.IsFlexible(o) && Physics.PoseOf(o.Id) is { } wing && Physics.PiecesOf(o.Id) == null)
                {
                    // [kanat-model] a wing by its own section, its control surfaces where they are turned to
                    if (!_wingLooks.TryGetValue(o.Id, out var parts))
                    {
                        var (skin, flaps) = WingShape.Drawn(o);
                        _wingLooks[o.Id] = parts = OwnLooks(skin, flaps);
                    }

                    PutOwn(o, parts, wing.Position, wing.Orientation, DeflectionOf(o), list);
                    continue;
                }

                if (o.Kind == WorldObjectKind.Board && Physics.PoseOf(o.Id) is { } place && Physics.PiecesOf(o.Id) == null && BoardMeshOf(o) is { } board)
                {
                    list.Add(Coloured(o, new[] { (board, place.Position, place.Orientation) }));   // [video-olay]
                    continue;
                }

                // a CAD part's own mesh, where the physics holds it by its hull: its pockets, holes and fillets
                if (o.Kind != WorldObjectKind.Model || o.Mesh == null || Physics.PoseOf(o.Id) is not { } pose || Physics.PiecesOf(o.Id) != null) continue;
                if (!_modelTrees.TryGetValue(o.Id, out var local))
                {
                    try
                    {
                        local = new MeshBvh(VisualMeshes.Centred(MeshModel.FromEmbedded(o.Mesh)));
                    }
                    catch (Exception ex) when (ex is FormatException || ex is System.IO.InvalidDataException)
                    {
                        local = null;
                    }

                    _modelTrees[o.Id] = local;
                }

                if (local == null || local.TriangleCount == 0) continue;
                list.Add(new VisualSurface(o.Id, o.Name, o.Kind.ToString().ToLowerInvariant(), ColorOfObject(o), local, pose.Position, pose.Orientation));
            }
        }

        /// <summary>[hucre-model] The cartons the feeders brought in: a picture as they are, or their plain boxes where the world has no bodies of them (a recording).</summary>
        private static void CartonSurfaces(List<VisualSurface> list, IReadOnlyList<CellScene.Carton> cartons, bool lifelike)
        {
            foreach (var c in cartons)
                if (lifelike)
                    foreach (var part in LookParts(new StandingModel(WorldModels.Carton(c.Size.X * 1000, c.Size.Y * 1000, c.Size.Z * 1000))))
                        list.Add(new VisualSurface(c.Id, c.Id, "object", Cardboard, part.Look, c.At.P, c.At.Q));
                else list.Add(new VisualSurface(c.Id, c.Id, "object", Cardboard, 1, VisualMeshes.Boxes(new[] { (c.At.P, c.At.Q, c.Size) }), replacesBody: true));
        }

        /// <summary>[bas-isik] Each cable along its rope, or hanging between its pins where the run gave it none.</summary>
        private void CableSurfaces(List<VisualSurface> list, Func<string, IReadOnlyList<Vec3>?> rope)
        {
            foreach (var c in World.Cables)
            {
                List<Vec3> path;
                if (rope(c.Id) is { Count: > 1 } points) path = CableLook.Smooth(points);
                else if (Replay == null && Laid(c) is { } laid) path = CableLook.Smooth(laid);
                else if (PinOf(c.A) is { } a && PinOf(c.B) is { } b && (b - a).Length > 1e-6) path = CableLook.Hanging(a, b);
                else continue;
                var wire = Replay == null && Circuit != null && Circuit.CableDevices.TryGetValue(c.Id, out var r) ? r : null;
                var own = TryParseColor(c.Color, out var colour) ? colour : (1, 0.27, 0);
                var covering = CableLook.Covering(own, wire as Analog.Devices.HeatedWire, wire is { IsFailed: true });
                // (one that lies as it lay is the tube it was)
                if (!_cableLooks.TryGetValue(c.Id, out var last) || last.Colour != covering.Colour || last.Glow != covering.Glow || !last.Path.SequenceEqual(path))
                    _cableLooks[c.Id] = last = (path, covering.Colour, covering.Glow, CableLook.Of(path, CableLook.Radius(c.Awg), covering));
                list.Add(new VisualSurface(c.Id, c.Name, "cable", covering.Colour, last.Look, Vec3.Zero, Quat.Identity));
            }
        }

        private static readonly LookMaterial UsbSheath = new LookMaterial { Colour = LookMaterial.Share(Models3D.Shapes.Color.FromRgb(0x24, 0x24, 0x28)), Rough = 0.55 };

        /// <summary>[bas-isik] A computer's USB cable, from its port to the jack of the board it is plugged into; pulled out, it lies beside the port.</summary>
        private void UsbSurfaces(List<VisualSurface> list)
        {
            foreach (var (host, targetId, _, plugged) in WorldUsb.Hosts(World))
            {
                if (Physics.PoseOf(host.Id) is not { } at || WorldModels.Of(host, Library).Select(m => m.Model).FirstOrDefault() is not { } pc) continue;
                var port = pc.Anchors.Where(a => a.Pad == Gen.UsbPort).Select(a => new Vec3(a.Position.X, a.Position.Y, a.Position.Z) * 1e-3).DefaultIfEmpty(new Vec3(0, 0, 0.01)).First();
                var from = at.Position + at.Orientation.Rotate(port);
                Vec3 to;
                if (plugged && World.Find(targetId) is { } board && Physics.PoseOf(targetId) is { } there)
                {
                    // (Arduino and ESP32 boards have their jack in the middle of their short −X side)
                    var body = CorePins.GeometryOf(board);
                    to = there.Position + there.Orientation.Rotate(new Vec3(body.Min.X - 0.006, (body.Min.Y + body.Max.Y) / 2, 0.004));
                }
                else
                {
                    var aside = from + at.Orientation.Rotate(new Vec3(0.12, 0, 0));
                    to = new Vec3(aside.X, aside.Y, 0.004);
                }

                list.Add(new VisualSurface(host.Id + "/usb", host.Name, "cable", UsbSheath.Colour, CableLook.Of(CableLook.Hanging(from, to), 0.0018, UsbSheath, new Vec3(12, 12, 7)), Vec3.Zero, Quat.Identity));
            }
        }

        private readonly Dictionary<string, (List<Vec3> Path, (double, double, double) Colour, (double, double, double) Glow, LookMesh Look)> _cableLooks =
            new Dictionary<string, (List<Vec3>, (double, double, double), (double, double, double), LookMesh)>(StringComparer.Ordinal);

        /// <summary>
        /// A cable the run has no rope for, as it lies in the world as it was set up (round its parts and over them, laid once as the
        /// editor lays it), each point carried by the parts at its two ends by how near it is to each.
        /// </summary>
        private IReadOnlyList<Vec3>? Laid(WorldCable cable)
        {
            if (!Lying().Ways.TryGetValue(cable.Id, out var lies) || PlugFrame(cable.A) is not { } from || PlugFrame(cable.B) is not { } to) return null;
            var points = new Vec3[lies.Along.Length];
            for (int i = 0; i < points.Length; i++)
                points[i] = (from.Position + from.Orientation.Rotate(lies.InA[i])) * (1 - lies.Along[i]) + (to.Position + to.Orientation.Rotate(lies.InB[i])) * lies.Along[i];
            return points;
        }

        /// <summary>
        /// [tel-kose] The cables that cannot lie where they are: through a part, with no way between their plugs, or shorter than
        /// their way. Those the run has ropes for as they lie now, the rest as the world was set up (a run without ropes said of
        /// every world that its cables were in order).
        /// </summary>
        internal (IReadOnlyList<ConsistencyIssue> Crossings, IReadOnlyList<(string CableId, double Span, double Length)> Short) CableFaults()
        {
            var ph = Physics!;
            if (World.Cables.All(c => c.ElectricalOnly || ph.RopeOf(c.Id) != null)) return (ph.CableCrossings(), ph.ShortCables);
            var lying = Lying();
            return (ph.CableCrossings().Concat(lying.Crossings.Where(c => ph.RopeOf(c.A) == null)).ToList(), ph.ShortCables.Concat(lying.Short.Where(c => ph.RopeOf(c.CableId) == null)).ToList());
        }

        /// <summary>The world's cables as they lie before it runs, laid once.</summary>
        private LyingCables Lying()
        {
            if (_laid == null)
            {
                _laid = new LyingCables();
                try
                {
                    var still = WorldPhysics.Build(World, Geometry.GeometryOf, null, new WorldPhysics.LiquidQuality { Particles = 0 });
                    CablePins? Plugs(WorldCable c) => Geometry.PinsOf(c) ?? (World.Find(c.A.ObjectId) is { } a && World.Find(c.B.ObjectId) is { } b ? new CablePins(CorePins.PinPlace(a, c.A.Pin), CorePins.PinPlace(b, c.B.Pin)) : (CablePins?)null);
                    still.AttachCables(World, Plugs, 320);
                    foreach (var c in World.Cables)
                    {
                        if (still.CablePoints(c.Id) is not { Count: > 1 } way || still.PoseOf(c.A.ObjectId) is not { } a || still.PoseOf(c.B.ObjectId) is not { } b) continue;
                        double run = 0;
                        var along = new double[way.Count];
                        for (int i = 1; i < along.Length; i++) along[i] = run += (way[i] - way[i - 1]).Length;
                        _laid.Ways[c.Id] = (way.Select(p => a.Orientation.InverseRotate(p - a.Position)).ToArray(), way.Select(p => b.Orientation.InverseRotate(p - b.Position)).ToArray(), along.Select(l => run > 0 ? l / run : 0).ToArray());
                    }

                    _laid.Crossings = still.CableCrossings();
                    _laid.Short = still.ShortCables;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
                {
                    // (a world its cables cannot be laid in: they hang between their pins)
                }
            }

            return _laid;
        }

        /// <summary>How the cables lie in the world as it was set up: each one's points in the frames of the parts at its two ends, and what is wrong with it.</summary>
        private sealed class LyingCables
        {
            public readonly Dictionary<string, (Vec3[] InA, Vec3[] InB, double[] Along)> Ways = new Dictionary<string, (Vec3[], Vec3[], double[])>(StringComparer.Ordinal);
            public IReadOnlyList<ConsistencyIssue> Crossings = Array.Empty<ConsistencyIssue>();
            public IReadOnlyList<(string CableId, double Span, double Length)> Short = Array.Empty<(string, double, double)>();
        }

        private LyingCables? _laid;

        /// <summary>Where a cable's end is plugged in, in the world.</summary>
        private Vec3? PinOf(CableEnd end) =>
            World.Find(end.ObjectId) is { } o && PlugFrame(end) is { } pose ? pose.Position + pose.Orientation.Rotate(CorePins.PinPlace(o, end.Pin)) : (Vec3?)null;

        /// <summary>[parca-kopma] An object's frame as the part a cable's end is plugged into has it: on a broken board the piece it is on, or the part itself.</summary>
        private (Vec3 Position, Quat Orientation)? PlugFrame(CableEnd end)
        {
            string? name = WorldPhysics.PartOf(end);
            if (name != null && Replay?.Broken(end.ObjectId) is { } pieces)
                foreach (var (mesh, position, turned) in pieces)
                    if (mesh.InWhole is { } at && mesh.Carries?.Contains(name, StringComparer.OrdinalIgnoreCase) == true) return (position - turned.Rotate(at), turned);
            return Physics.PoseOfPart(end.ObjectId, name);
        }

        private ApproximateGeometry CorePins => _pinPlaces ??= Geometry as ApproximateGeometry ?? new ApproximateGeometry(World, Library);

        private ApproximateGeometry? _pinPlaces;

        /// <summary>[bas-isik] An object by its own model, each face of what it is made of; false where it has none (its body or its CAD mesh is drawn).</summary>
        private bool Lifelike(WorldObject o, List<VisualSurface> list)
        {
            if (Physics.PiecesOf(o.Id) != null || Physics.PoseOf(o.Id) is not { } pose) return false;   // (broken: its pieces are drawn)
            string cls = o.Kind.ToString().ToLowerInvariant();
            if (!_looks.TryGetValue(o.Id, out var parts)) _looks[o.Id] = parts = LooksOf(o);
            var cell = parts.Count == 0 ? null : Replay is { } then ? CellState.Recorded(o, key => then.Value("machine/" + o.Id + "/" + key)) : CellState.Of(o, Physics);   // [hucre-model]
            foreach (var part in parts)
            {
                var (at, turned) = (pose.Position, pose.Orientation);
                if (cell != null && part.Piece.Length > 0)
                {
                    var moved = cell.Of(part.Piece);
                    at += turned.Rotate(moved.P);
                    turned *= moved.Q;
                }
                else if (part.Axis is { } about)
                {
                    // what turns on it: its shaft, a servo's horn
                    double turns = Replay is { } recorded ? recorded.Value("pose/" + o.Id + "/port") : Physics.PortAngle(o.Id);
                    var turn = Quat.FromAxisAngle(about, double.IsNaN(turns) ? 0 : turns);
                    at += turned.Rotate(part.Pivot - turn.Rotate(part.Pivot));
                    turned *= turn;
                }

                list.Add(new VisualSurface(o.Id, o.Name, cls, ColorOfObject(o), part.Look, at, turned, LampsOf(o, part.Lamps, cell), ScreensOf(o, part.Look)));
            }

            return parts.Count > 0;
        }

        /// <summary>[bas-isik] The colours its model's lamps shine in now; null while all are dark.</summary>
        private (byte R, byte G, byte B)[]? LampsOf(WorldObject o, IReadOnlyList<PartLamp> lamps, CellState? cell)
        {
            if (lamps.Count == 0) return null;
            if (cell != null) return cell.Lamp == (0, 0, 0) ? null : lamps.Select(_ => cell.Lamp).ToArray();
            var colours = new (byte, byte, byte)[lamps.Count];
            return LampsOf(o, lamps.Select(l => l.Name).ToList(), colours) ? colours : null;
        }

        /// <summary>Writes the colours of the named lamps of a part's model into <paramref name="colours"/>; false while all are dark.</summary>
        internal bool LampsOf(WorldObject o, IReadOnlyList<string> lamps, (byte R, byte G, byte B)[] colours) =>
            PartLamps.Read(o.PartId, lamps, Circuit?.ComponentRef(o.Id) is { } r ? Compiled?.DevicesOf(r) : null, Radio?.Find(o.Id), Radio?.Time ?? 0, colours);

        /// <summary>What the displays of an object's model show now, by the number of their glass's material; null while all are dark.</summary>
        private Dictionary<int, (PaintedPicture Picture, bool Lit)>? ScreensOf(WorldObject o, LookMesh look) =>
            Circuit is { } circuit ? ScreensOf(look, part => part.Length > 0 ? circuit.FullRefDes(o.Id, part) : circuit.ComponentRef(o.Id)) : null;

        /// <summary>[bas-isik] A piece of a part's model: what it looks like, what it turns about and what lamps are on it.</summary>
        private sealed class LookPart
        {
            public LookPart(LookMesh look, Vec3 pivot = default, Vec3? axis = null, IReadOnlyList<PartLamp>? lamps = null, string piece = "") => (Look, Pivot, Axis, Lamps, Piece) = (look, pivot, axis, lamps ?? Array.Empty<PartLamp>(), piece);

            public LookMesh Look { get; }

            public Vec3 Pivot { get; }

            /// <summary>What it turns about with the object's shaft; null for what stands still.</summary>
            public Vec3? Axis { get; }

            public IReadOnlyList<PartLamp> Lamps { get; }

            /// <summary>Its name in the model, empty for the still part (<see cref="CellState.Of(string)"/> places a machine's by it).</summary>
            public string Piece { get; }
        }

        private List<LookPart> LooksOf(WorldObject o)
        {
            var parts = new List<LookPart>();
            if (o.Kind == WorldObjectKind.Board)
            {
                if (World.FindDesign(o.DesignId)?.Package.Schematic is { } design && PinPlaces.BoardOf(design, Library) is { } board && BoardLook.Of(board, Variants.Active(design), Library, Variants.LeftOff(design)) is { } look)
                    parts.Add(new LookPart(look));
                return parts;
            }

            foreach (var standing in WorldModels.Of(o, Library)) parts.AddRange(LookParts(standing));
            if (parts.Count == 0 && o.Kind == WorldObjectKind.Body && o.Shape == "wheel" && o.SizeX > 0 && o.SizeZ > 0)
            {
                var (r, g, b) = ColorOfObject(o);
                uint rgb = (uint)Math.Round(r * 255) << 16 | (uint)Math.Round(g * 255) << 8 | (uint)Math.Round(b * 255);
                parts.AddRange(LookParts(new StandingModel(WorldModels.PlainWheel(o.SizeX * 1000, o.SizeZ * 1000, rgb), o.SizeX * 500)));
            }

            return parts;
        }

        /// <summary>[bas-isik] A model's still faces as one mesh and each part that turns as its own, made once for every place it stands in.</summary>
        private static IReadOnlyList<LookPart> LookParts(StandingModel standing)
        {
            var place = Mx.T(0, 0, standing.Lift);
            List<LookPart> Make(PartModel model)
            {
                var parts = new List<LookPart>();
                var still = new LookMesh.Builder();
                still.Add(model, place, string.Empty);
                if (!still.IsEmpty) parts.Add(new LookPart(still.Build(), Vec3.Zero, null, model.Lamps));
                // the first of these turns with the object's shaft; a knob or a lever stands as it was made
                int spins = Math.Max(0, model.Moving.FindIndex(m => m.Name is "horn" or "shaft"));
                for (int i = 0; i < model.Moving.Count; i++)
                {
                    var m = model.Moving[i];
                    var turning = new LookMesh.Builder();
                    turning.Add(m.Faces, place);
                    if (turning.IsEmpty) continue;
                    parts.Add(new LookPart(turning.Build(), new Vec3(m.Pivot.X, m.Pivot.Y, m.Pivot.Z + standing.Lift) * 1e-3, i == spins ? new Vec3(m.Axis.X, m.Axis.Y, m.Axis.Z) * (m.Axis.Y < -0.9 ? -1 : 1) : null, piece: m.Name));   // (a gearbox's shaft comes out both ends: its +Y one is the port)
                }

                return parts;
            }

            return standing.Lift == 0 ? KnownLooks.GetValue(standing.Model, Make) : Make(standing.Model);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartModel, List<LookPart>> KnownLooks =
            new System.Runtime.CompilerServices.ConditionalWeakTable<PartModel, List<LookPart>>();

        private readonly Dictionary<string, List<LookPart>> _looks = new Dictionary<string, List<LookPart>>(StringComparer.Ordinal);

        /// <summary>[bas-isik] Each CAD part's mesh in its own frame, its tree built once.</summary>
        private readonly Dictionary<string, MeshBvh?> _modelTrees = new Dictionary<string, MeshBvh?>(StringComparer.Ordinal);

        /// <summary>[video-olay] A board as it is made: its outline, copper, print and parts, not the box the physics holds it by.</summary>
        private MeshModel? BoardMeshOf(WorldObject o)
        {
            if (_visualMeshes.TryGetValue(o.Id, out var known)) return known;
            var design = World.FindDesign(o.DesignId)?.Package.Schematic;
            return _visualMeshes[o.Id] = design?.Board is { Width: > 0, Height: > 0 } board ? Pcb.BoardMesh.Build(board, Variants.LeftOff(design)).Coloured() : null;
        }

        private static VisualSurface Coloured(WorldObject o, IEnumerable<(MeshModel Mesh, Vec3 Position, Quat Orientation)> parts)
        {
            var all = new MeshModel();
            var colours = new List<(double R, double G, double B)>();
            foreach (var (mesh, position, orientation) in parts)
            {
                all.Append(VisualMeshes.Placed(mesh, position, orientation));
                colours.AddRange(mesh.VertexColors!.Select(c => (c.R / 255.0, c.G / 255.0, c.B / 255.0)));
            }

            return new VisualSurface(o.Id, o.Name, o.Kind.ToString().ToLowerInvariant(), ColorOfObject(o), 1, all, replacesBody: true, vertexColours: colours.ToArray());
        }

        /// <summary>[basliksiz-render-kumas] Each model's mesh in its own frame, decoded once.</summary>
        private readonly Dictionary<string, MeshModel?> _visualMeshes = new Dictionary<string, MeshModel?>(StringComparer.Ordinal);

        public override bool RaycastWhere(Vec3 origin, Vec3 direction, double maxDistance, Func<SceneBody, bool> keep, out SceneRayHit hit)
        {
            hit = default;
            return Physics != null && Physics.Settled().Scene.Raycast(origin, direction, maxDistance, out hit, keep);
        }

        public override (double R, double G, double B) ColorOf(SceneBody? body)
        {
            if (body == null) return (0.55, 0.55, 0.57);
            if (body.Tag is SpawnedPart) return Cardboard;
            var o = body.Tag as WorldObject ?? World.Find(body.Id.Split(':')[0]);
            if (o == null) return body.Id == "obstacle" ? (0.62, 0.36, 0.25) : body.Id == WorldPhysics.WallId ? (0.30, 0.31, 0.33) : (0.6, 0.6, 0.62);
            return ColorOfObject(o);
        }

        private static readonly (double R, double G, double B) Cardboard = (0.72, 0.54, 0.34);

        private static (double R, double G, double B) ColorOfObject(WorldObject o)
        {
            if (TryParseColor(o.Color, out var c)) return c;
            if (o.Kind == WorldObjectKind.Board) return (0.12, 0.34, 0.19);
            if (o.Kind == WorldObjectKind.Component) return (0.22, 0.24, 0.30);
            switch (Analysis.Fem.StructuralMaterial.KeyOf(o.Material))   // [malzeme-api] by any of its names ("steel" was drawn as an unknown one)
            {
                case "KAUÇUK":
                case "KAUCUK":
                    return (0.14, 0.14, 0.15);
                case "AHŞAP":
                case "AHSAP":
                case "MDF":
                case "KONTRPLAK":
                    return (0.78, 0.63, 0.43);
                case "ALÜMİNYUM":
                case "ALUMINYUM":
                case "ÇELİK":
                case "CELIK":
                    return (0.7, 0.72, 0.75);
                case "FR4":
                    return (0.12, 0.34, 0.19);
                default:
                    return (0.86, 0.86, 0.84);
            }
        }

        private static bool TryParseColor(string? hex, out (double, double, double) c)
        {
            c = default;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string h = hex!.Trim().TrimStart('#');
            if (h.Length == 8) h = h.Substring(2);
            if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
            c = (((v >> 16) & 255) / 255.0, ((v >> 8) & 255) / 255.0, (v & 255) / 255.0);
            return true;
        }

        public override void SetPose(string objectId, Vec3? position, Quat? orientation, bool zeroVelocity)
        {
            var o = ResolveObject(objectId);
            if (Physics == null) throw new ApiException(ApiException.Unsupported, "The world has no physics");
            var current = Physics.PoseOf(o.Id) ?? throw ApiException.Missing("body", o.Id);
            if (DryRun) return;
            var p = position ?? current.Position;
            var q = orientation ?? current.Orientation;
            var turn = (q * current.Orientation.Conjugate).Normalized();
            var assembly = AssemblyOf(o.Id).ToList();
            Physics.ForgetContacts(assembly);   // [cizge-eksik]
            foreach (var b in assembly)
            {
                b.Position = p + turn.Rotate(b.Position - current.Position);
                b.Orientation = (turn * b.Orientation).Normalized();
                if (zeroVelocity)
                {
                    b.Velocity = Vec3.Zero;
                    b.AngularVelocity = Vec3.Zero;
                }
            }
        }

        /// <summary>
        /// [hucre-model] Every object where a recording had it, and a machine's moving pieces (an arm's links, a gripper's fingers, a
        /// piston's rod) where its channels have them: <paramref name="poseOf"/> an object's pose, <paramref name="value"/> a channel's value.
        /// </summary>
        public void PlaceRecorded(Func<string, (Vec3 Position, Quat Orientation)?> poseOf, Func<string, double> value)
        {
            _pieces ??= World.Objects.Where(o => o.Kind == WorldObjectKind.Component && CellParts.IsCellPart(o.PartId)).SelectMany(PiecesAsBuilt).ToList();
            var placed = World.Objects.Where(o => TryGetBody(o.Id, out _)).Select(o => (o.Id, At: poseOf(o.Id))).Where(p => p.At != null).Select(p => (p.Id, At: p.At!.Value)).ToList();
            // what is fastened to an object and is no object of its own goes where it goes …
            foreach (var (id, at) in placed) SetPose(id, at.Position, at.Orientation, true);
            // … and then each is where it was recorded: the arm a tool hangs on stood still while the tool moved
            foreach (var (id, at) in placed)
            {
                if (Physics.PoseOf(id) is not { } now || ((now.Position - at.Position).Length < 1e-12 && now.Orientation.Equals(at.Orientation))) continue;
                var turn = (at.Orientation * now.Orientation.Conjugate).Normalized();
                foreach (var b in Physics.BodiesOf(id))
                {
                    b.Position = at.Position + turn.Rotate(b.Position - now.Position);
                    b.Orientation = (turn * b.Orientation).Normalized();
                }
            }

            foreach (var machine in _pieces.GroupBy(p => p.Machine))
            {
                if (Physics.PoseOf(machine.Key.Id) is not { } at || CellState.Recorded(machine.Key, key => value("machine/" + machine.Key.Id + "/" + key)) is not { } state) continue;
                foreach (var p in machine)
                {
                    var there = new Transform3(at.Position, at.Orientation) * state.Of(p.Piece) * p.Own;
                    (p.Body.Position, p.Body.Orientation, p.Body.Velocity, p.Body.AngularVelocity) = (there.P, there.Q, Vec3.Zero, Vec3.Zero);
                }
            }
        }

        private List<(WorldObject Machine, string Piece, SceneBody Body, Transform3 Own)>? _pieces;

        /// <summary>A machine's moving bodies as the world was built, each in its piece's own frame.</summary>
        private IEnumerable<(WorldObject, string, SceneBody, Transform3)> PiecesAsBuilt(WorldObject o)
        {
            if (Physics.PoseOf(o.Id) is not { } at || CellState.Of(o, Physics) is not { } state) yield break;
            var from = new Transform3(at.Position, at.Orientation);
            foreach (var (piece, body) in Physics.MachinePieces(o.Id))
                yield return (o, piece, body, (from * state.Of(piece)).Inverse() * new Transform3(body.Position, body.Orientation));
        }

        public override void SetVelocity(string objectId, Vec3? linear, Vec3? angular)
        {
            var o = ResolveObject(objectId);
            if (Physics == null) throw new ApiException(ApiException.Unsupported, "The world has no physics");
            var current = Physics.PoseOf(o.Id) ?? throw ApiException.Missing("body", o.Id);
            if (o.IsStatic) throw ApiException.BadParam("id", o.Name + " is fixed: it cannot be set moving");
            if (DryRun) return;
            var root = Physics.Scene.FindBody(o.Id);
            var v = linear ?? root?.Velocity ?? Vec3.Zero;
            var w = angular ?? root?.AngularVelocity ?? Vec3.Zero;
            foreach (var b in AssemblyOf(o.Id))
            {
                if (b.IsStatic) continue;   // [eklem-api] the post a wheel turns on stands still, whatever its wheel is given
                b.Velocity = v + w.Cross(b.Position - current.Position);
                b.AngularVelocity = w;
            }
        }

        public override void Randomize(NoiseSource noise, double positionSigma, double yawSigmaRad)
        {
            if (Physics == null) return;
            var done = new HashSet<SceneBody>();
            foreach (var o in World.Objects)
            {
                if (o.IsStatic) continue;
                var body = Physics.Scene.FindBody(o.Id);
                if (body == null || done.Contains(body)) continue;
                var group = AssemblyOf(o.Id);
                foreach (var b in group) done.Add(b);
                var pose = Physics.PoseOf(o.Id)!.Value;
                double dx = noise.Gaussian(positionSigma), dy = noise.Gaussian(positionSigma), dyaw = noise.Gaussian(yawSigmaRad);
                SetPose(o.Id, pose.Position + new Vec3(dx, dy, 0), Quat.FromAxisAngle(Vec3.UnitZ, dyaw) * pose.Orientation, true);
            }
        }

        // ================================================================ actuators

        private (WorldObject Object, DcMotor? Motor, Servo? Servo) Actuated(WorldObject o)
        {
            if (Circuit == null || o.Kind != WorldObjectKind.Component) return (o, null, null);
            var r = Circuit.ComponentRef(o.Id);
            if (r == null) return (o, null, null);
            var devices = Compiled!.DevicesOf(r);
            return (o, devices.OfType<DcMotor>().FirstOrDefault(), devices.OfType<Servo>().FirstOrDefault());
        }

        public override JsonArray ListActuators()
        {
            var list = new JsonArray();
            foreach (var o in World.Objects)
            {
                var g = SafeGeometry(o);
                if (g?.PortName == null) continue;
                var (_, motor, servo) = Actuated(o);
                var a = new JsonObject
                {
                    ["name"] = o.Id,
                    ["label"] = o.Name,
                    ["object"] = o.Id,
                    ["type"] = motor != null ? "motor" : servo != null ? "servo" : "joint",
                    ["port"] = g.PortName,
                    ["modes"] = motor != null ? J.Strs(new[] { "voltage", "speed", "duty", "torque", "release" })
                        : servo != null ? J.Strs(new[] { "angle", "release" }) : J.Strs(new[] { "speed", "torque", "angle", "release" }),
                    ["commanded"] = _ports.ContainsKey(o.Id)
                };
                if (motor != null)
                {
                    a["gear_ratio"] = J.N(motor.GearRatio);
                    a["gear_efficiency"] = J.N(motor.GearEfficiency);   // [disli-verim] a stall holds η·k·I·G
                    a["motor_constant"] = J.N(motor.MotorConstant);
                    a["resistance"] = J.N(motor.Resistance);
                }

                // [actuator-state] what it is doing now, so a client can close a loop on it without an encoder of its own
                if (PortState(o.Id) is { } ps)
                {
                    a["angle_rad"] = J.N(ps.Angle);
                    a["speed_rad_s"] = J.N(ps.Speed);
                    a["speed_rpm"] = J.N(ps.Speed * 60 / (2 * Math.PI));
                }

                if (motor != null && _ports.TryGetValue(o.Id, out var bench) && bench.Mode == PortMode.Voltage)
                {
                    a["voltage_v"] = J.N(bench.Value);   // driven by the API as on a bench supply
                    a["current_a"] = J.N(bench.Current);
                    a["winding_c"] = J.N(motor.Thermal.TemperatureC);
                    a["jammed"] = motor.Jammed;
                }
                else if (motor != null)
                {
                    a["voltage_v"] = J.N(motor.Voltage);
                    a["current_a"] = J.N(motor.Current);
                    a["winding_c"] = J.N(motor.Thermal.TemperatureC);
                    a["jammed"] = motor.Jammed;
                }

                if (_ports.TryGetValue(o.Id, out var held) && held.Mode == PortMode.Angle && held.Servo != null && PortState(o.Id) is { } horn)
                {
                    // driven by the API: the horn's own angle and the commanded one, on the servo's 0 … 180° scale
                    a["angle_deg"] = J.N(horn.Angle * 180 / Math.PI + 90);
                    a["target_deg"] = J.N(held.Servo.CommandAngle * 180 / Math.PI + 90);
                }
                else if (servo != null)
                {
                    a["angle_deg"] = J.N(servo.AngleDeg);
                    a["target_deg"] = double.IsNaN(servo.TargetAngleDeg) ? null : J.N(servo.TargetAngleDeg);
                    a["current_a"] = J.N(servo.SupplyCurrent);
                }

                list.Add(a);
            }

            if (Compiled != null)
            {
                foreach (var d in Compiled.Circuit.Devices.OfType<AveragedPwmDriver>())
                {
                    list.Add(new JsonObject
                    {
                        ["name"] = d.Id,
                        ["label"] = d.Id,
                        ["object"] = ObjectOfDevice(d.Id),
                        ["type"] = "driver",
                        ["modes"] = J.Strs(new[] { "duty", "release" }),
                        ["commanded"] = DriverOverridden(d),
                        ["duty"] = J.N(d.HighShare)
                    });
                }
            }

            return list;
        }

        private WorldBodyGeometry? SafeGeometry(WorldObject o)
        {
            try
            {
                return Geometry.GeometryOf(o);
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException || ex is ArgumentException)
            {
                return null;
            }
        }

        public override JsonObject SetActuator(string name, JsonObject p)
        {
            string mode = (J.Str(p, "mode") ?? string.Empty).ToLowerInvariant();
            var driver = Compiled?.Circuit.Devices.OfType<AveragedPwmDriver>().FirstOrDefault(d => string.Equals(d.Id, name, StringComparison.OrdinalIgnoreCase));
            if (driver != null)
            {
                if (mode == "release" || mode == "none")
                {
                    ReleaseDriver(driver);
                    return new JsonObject { ["name"] = driver.Id, ["released"] = true };
                }

                // [api-secenek] 6 "voltage" was held at full duty
                if (mode.Length > 0 && mode != "duty") throw ApiException.BadParam("mode", "one of duty | release on a driver's channel");
                double duty = J.Num(p, "value") ?? J.ReqNum(p, "duty");
                SetDriverDuty(driver, duty);
                return new JsonObject { ["name"] = driver.Id, ["type"] = "driver", ["duty"] = J.N(driver.Duty) };
            }

            var o = ResolveObject(name);
            if (mode == "release" || mode == "none")
            {
                ReleaseActuator(o.Id);
                return new JsonObject { ["name"] = o.Id, ["released"] = true };
            }

            var (_, motor, servo) = Actuated(o);
            double value = J.Num(p, "value") ?? double.NaN;
            var cmd = new PortCommand { Motor = motor };
            if (_ports.TryGetValue(o.Id, out var old)) cmd.Joint = old.Joint;
            if (string.IsNullOrEmpty(mode)) mode = servo != null ? "angle" : "voltage";
            double supply = J.Num(p, "supply", 0, 1000) ?? 6.0;
            switch (mode)
            {
                case "voltage":
                    if (motor == null) throw new ApiException(ApiException.Unsupported, o.Name + ": not a DC motor");
                    cmd.Mode = PortMode.Voltage;
                    cmd.Value = Need(value, "value", 1000);
                    break;
                case "duty":
                    if (motor == null) throw new ApiException(ApiException.Unsupported, o.Name + ": not a DC motor");
                    cmd.Mode = PortMode.Voltage;
                    cmd.Value = Math.Max(-1, Math.Min(1, J.Num(p, "value") ?? J.ReqNum(p, "duty"))) * supply;
                    break;
                case "speed":
                    cmd.Mode = PortMode.Speed;
                    cmd.Value = Need(value, "value", 1e5);
                    cmd.MaxTorque = J.Num(p, "max_torque", 0, 1e6) ?? (motor != null ? StallTorque(motor, supply) : 1.0);
                    break;
                case "torque":
                    cmd.Mode = PortMode.Torque;
                    cmd.Value = Need(value, "value", 1e6);
                    break;
                case "angle":
                    cmd.Mode = PortMode.Angle;
                    double deg = J.Num(p, "value", -3600, 3600) ?? J.ReqNum(p, "angle", -3600, 3600);
                    cmd.Value = (deg - 90.0) * Math.PI / 180.0;
                    o.Parameters.TryGetValue("model", out var model);
                    cmd.Servo = ServoMotor.ForModel(model ?? o.PresetId);
                    if (servo == null) cmd.Servo.StallTorque = J.Num(p, "max_torque", 0, 1e6) ?? 1.0;
                    cmd.Servo.SupplyVoltage = cmd.Servo.RatedVoltage;
                    cmd.Servo.CommandAngle = cmd.Value;
                    break;
                default:
                    throw ApiException.BadParam("mode", "one of voltage | duty | speed | torque | angle | release");
            }

            if (SafeGeometry(o)?.PortName == null) throw new ApiException(ApiException.Unsupported, o.Name + ": has no moving output");
            if (DryRun) return new JsonObject { ["name"] = o.Id, ["mode"] = mode };
            _ports[o.Id] = cmd;
            return new JsonObject { ["name"] = o.Id, ["type"] = motor != null ? "motor" : servo != null ? "servo" : "joint", ["mode"] = mode, ["value"] = J.N(cmd.Value) };
        }

        /// <summary>[api-errors] A command value that was given, within ±limit (a 1e300 V supply is the client's mistake, not physics).</summary>
        private static double Need(double v, string name, double limit = double.MaxValue) =>
            double.IsNaN(v) ? throw ApiException.BadParam(name, "required")
            : Math.Abs(v) > limit ? throw ApiException.BadParam(name, "must be within ±" + limit.ToString("G6", System.Globalization.CultureInfo.InvariantCulture)) : v;

        /// <summary>Output-shaft stall torque of a DC motor at a supply voltage (N·m).</summary>
        public static double StallTorque(DcMotor m, double volts) =>
            Math.Abs(m.MotorConstant * volts / Math.Max(1e-6, m.Resistance) * m.GearRatio * m.GearEfficiency);

        public override void ReleaseActuator(string name)
        {
            var driver = Compiled?.Circuit.Devices.OfType<AveragedPwmDriver>().FirstOrDefault(d => string.Equals(d.Id, name, StringComparison.OrdinalIgnoreCase));
            if (driver != null)
            {
                ReleaseDriver(driver);
                return;
            }

            var o = ResolveObject(name);
            if (DryRun) return;
            if (_ports.TryGetValue(o.Id, out var cmd) && cmd.Joint != null)
            {
                cmd.Joint.MotorTorque = 0;
                cmd.Joint.Drive = JointDrive.None;
            }

            _ports.Remove(o.Id);
        }

        public override void ReleaseAll()
        {
            if (DryRun) return;
            base.ReleaseAll();
            foreach (var id in _ports.Keys.ToList()) ReleaseActuator(id);
        }

        /// <summary>WorldPhysics hook: drives a port the client commands.</summary>
        private bool DrivePort(string objectId, SceneJoint joint)
        {
            if (!_ports.TryGetValue(objectId, out var cmd)) return false;
            cmd.Joint = joint;
            joint.MotorTorque = 0;
            switch (cmd.Mode)
            {
                case PortMode.Voltage:
                {
                    // [pid] A DC motor on a bench supply, as the circuit's motor model drives its shaft: the torque–speed line at
                    // this voltage (no-load speed V/k, stall torque k·V/R through the ratio) accelerates the rotor, whose inertia
                    // the gearbox multiplies by the ratio squared. [rotor-satir] The rotor is solved with the bodies, as a
                    // circuit's is; its line's slope and its viscous friction over the step are as more of its inertia (implicit:
                    // stable for any step however light the rotor), and its dry friction and its gears' loss are the shaft's.
                    // [sicak-sargi] Its winding and its magnets are as warm as they are, as in a circuit.
                    var m = cmd.Motor!;
                    m.Bench = cmd.Value;   // [surulen-motor]
                    double h = Physics?.Step ?? 1e-3, g = m.GearRatio, k = m.Failure == FailureMode.Open ? 0 : m.HotConstant * g, ohms = Math.Max(1e-6, m.HotResistance);
                    if (!cmd.Turning) joint.DriveRun = joint.SpinGiven = joint.Speed;
                    cmd.Turning = true;
                    double rotor = Math.Max(1e-12, m.Inertia * g * g), slope = k * k / ohms;
                    joint.DriveInertia = rotor + h * (slope + m.ViscousFriction * g * g);
                    joint.DriveSpin = m.OutputSpin;
                    joint.Drive = JointDrive.Velocity;
                    joint.TargetSpeed = (rotor * joint.DriveRun + h * k * cmd.Value / ohms) / joint.DriveInertia;
                    joint.Damping = 0;
                    joint.MaxTorque = double.PositiveInfinity;
                    joint.Friction = Physics?.Scene.GearFriction(joint, m.GearEfficiency, m.CoulombFriction * g) ?? 0;   // [disli-verim]
                    break;
                }

                case PortMode.Speed:
                    joint.Drive = JointDrive.Velocity;
                    joint.TargetSpeed = cmd.Value;
                    joint.Damping = 0;
                    joint.MaxTorque = cmd.MaxTorque;
                    joint.Friction = 0;
                    break;
                case PortMode.Torque:
                    joint.Drive = JointDrive.None;
                    joint.MotorTorque = cmd.Value;
                    joint.Friction = 0;
                    break;
                case PortMode.Angle:
                    cmd.Servo!.Drive(joint);
                    break;
            }

            return true;
        }

        /// <summary>Angle (rad) and speed (rad/s) of an object's moving port.</summary>
        public (double Angle, double Speed)? PortState(string objectId)
        {
            if (Physics == null) return null;
            var g = SafeGeometry(World.Find(objectId)!);
            if (g?.PortName == null) return null;
            var joint = Physics.Scene.Joints.FirstOrDefault(j => j.Id == objectId + ":" + g.PortName);
            return joint == null ? ((double, double)?)null : (joint.Angle, joint.Speed);
        }

        // ================================================================ differential drive

        public override JsonObject DriveDifferential(double v, double w, JsonObject p)
        {
            if (Physics == null) throw new ApiException(ApiException.Unsupported, "The world has no physics");
            var left = J.StrList(p, "left").Select(x => ResolveObject(x).Id).ToList();
            var right = J.StrList(p, "right").Select(x => ResolveObject(x).Id).ToList();
            string mode = DriveMode(p);
            if (left.FirstOrDefault(right.Contains) is { } twice) throw ApiException.BadParam("right", World.Find(twice)!.Name + " is given on both sides");
            var (baseId, wheels, measuredTrack) = DriveWheels(left, right, J.Str(p, "base") is { } carrier ? ResolveObject(carrier).Id : null, J.Num(p, "wheel_radius", 1e-4, 100));
            // [api-secenek] a part named among the wheels that turns none was left out, and the rest driven without it
            foreach (var (side, ids) in new[] { ("left", left), ("right", right) })
                if (ids.FirstOrDefault(id => wheels.All(x => x.Motor != id)) is { } idle)
                    throw ApiException.BadParam(side, World.Find(idle)!.Name + " turns no wheel: motors with a sideways axle are driven");
            double track = J.Num(p, "track", 1e-4, 1000) ?? measuredTrack;
            double supply = J.Num(p, "supply", 0, 1000) ?? 6.0;
            var result = new JsonArray();
            foreach (var wh in wheels)
            {
                double side = wh.Lateral > 0 ? v - w * track / 2 : v + w * track / 2;
                double omega = wh.Sign * side / wh.Radius;
                var m = Actuated(World.Find(wh.Motor)!).Motor!;
                var cmd = new JsonObject();
                if (mode == "voltage")
                {
                    cmd["mode"] = "voltage";
                    cmd["value"] = omega * m.GearRatio * m.MotorConstant;
                }
                else
                {
                    cmd["mode"] = "speed";
                    cmd["value"] = omega;
                    cmd["max_torque"] = J.Num(p, "max_torque", 0, 1e6) ?? StallTorque(m, supply);
                }

                SetActuator(wh.Motor, cmd);
                result.Add(new JsonObject { ["motor"] = wh.Motor, ["side"] = wh.Lateral > 0 ? "left" : "right", ["wheel_speed"] = J.N(omega), ["radius"] = J.N(wh.Radius) });
            }

            var driven = new JsonObject { ["base"] = baseId, ["track"] = J.N(track), ["wheels"] = result };
            NoteUnused(driven, p, "a world's wheels turn as fast as v and w ask", "max_speed");
            return driven;
        }

        /// <summary>
        /// [odom-wheels] A differential drive's wheels as drive.differential and the wheel odometry find them: motors with a
        /// sideways axle, each with its lateral offset from the base (+ = left), the sign that makes its shaft turn forward,
        /// and its wheel's radius; the track is the spacing of the two sides' mean wheel centres.
        /// </summary>
        private (string Base, List<(string Motor, double Lateral, double Sign, double Radius)> Wheels, double Track) DriveWheels(
            IReadOnlyList<string> left, IReadOnlyList<string> right, string? baseId, double? wheelRadius, bool onBaseOnly = false)
        {
            var wheels = new List<(string Motor, double Lateral, double Sign, double Radius)>();
            var motors = World.Objects.Where(o => Actuated(o).Motor != null && SafeGeometry(o)?.PortName != null).ToList();
            if (left.Count > 0 || right.Count > 0) motors = motors.Where(o => left.Contains(o.Id) || right.Contains(o.Id)).ToList();
            if (onBaseOnly && baseId != null) motors = motors.Where(o => BaseOf(o.Id) == baseId).ToList();
            if (motors.Count == 0) throw new ApiException(ApiException.Unsupported, "No wheel motor found");
            baseId ??= BaseOf(motors[0].Id);
            var basePose = Physics!.PoseOf(baseId) ?? throw ApiException.Missing("base", baseId);
            var fwd = basePose.Orientation.Rotate(Vec3.UnitX);
            var leftAxis = basePose.Orientation.Rotate(Vec3.UnitY);
            foreach (var m in motors)
            {
                var g = SafeGeometry(m)!;
                var pose = Physics!.PoseOf(m.Id)!.Value;
                var axis = pose.Orientation.Rotate(g.PortAxis).Normalized();
                var pivot = pose.Position + pose.Orientation.Rotate(g.PortPivot);
                // Track from the wheel centres when a wheel hangs on the shaft (contact points), else the shaft pivots.
                var wheelOn = WheelOn(m.Id);
                var centre = wheelOn != null && Physics!.Scene.FindBody(wheelOn.Id) is { } wb ? wb.Position : pivot;
                double lateral = (centre - basePose.Position).Dot(leftAxis);
                if (left.Contains(m.Id)) lateral = Math.Abs(lateral) + 1e-6;
                if (right.Contains(m.Id)) lateral = -Math.Abs(lateral) - 1e-6;
                double s = axis.Cross(Vec3.UnitZ).Dot(fwd);
                if (Math.Abs(s) < 0.3) continue;   // not a wheel axle (a vertical or forward shaft)
                double radius = wheelRadius ?? WheelRadiusOn(m.Id) ?? 0.0325;
                wheels.Add((m.Id, lateral, Math.Sign(s), radius));
            }

            if (wheels.Count == 0) throw new ApiException(ApiException.Unsupported, "No motor with a horizontal axle");
            var lefts = wheels.Where(x => x.Lateral > 0).ToList();
            var rights = wheels.Where(x => x.Lateral <= 0).ToList();
            double track = lefts.Count > 0 && rights.Count > 0 ? lefts.Average(x => x.Lateral) - rights.Average(x => x.Lateral) : 0.12;
            return (baseId, wheels, track);
        }

        /// <summary>[odom-wheels] The drive wheels' shaft angles turned forward, per side, under the object the odometry rides on.</summary>
        public override WheelTravel? DriveWheelTravel(string objectId)
        {
            if (Physics == null) return null;
            try
            {
                var (_, wheels, track) = DriveWheels(Array.Empty<string>(), Array.Empty<string>(), ResolveObject(objectId).Id, null, onBaseOnly: true);
                var lefts = wheels.Where(x => x.Lateral > 0).ToList();
                var rights = wheels.Where(x => x.Lateral <= 0).ToList();
                if (lefts.Count == 0 || rights.Count == 0) return null;
                double Angle((string Motor, double Lateral, double Sign, double Radius) w) => w.Sign * (PortState(w.Motor)?.Angle ?? 0);
                return new WheelTravel(lefts.Average(Angle), rights.Average(Angle), wheels.Average(w => w.Radius), track);
            }
            catch (ApiException)
            {
                return null;
            }
        }

        /// <summary>The object a motor is fixed to (the chassis), following fixed joints.</summary>
        private string BaseOf(string motorId)
        {
            var j = World.Joints.FirstOrDefault(x => x.ObjectA == motorId && x.ObjectB != null && string.IsNullOrEmpty(x.PortB));
            return j?.ObjectB ?? motorId;
        }

        private WorldObject? WheelOn(string motorId)
        {
            foreach (var j in World.Joints)
            {
                if (j.ObjectB != motorId || string.IsNullOrEmpty(j.PortB)) continue;
                if (World.Find(j.ObjectA) is { } w) return w;
            }

            return null;
        }

        private double? WheelRadiusOn(string motorId)
        {
            foreach (var j in World.Joints)
            {
                if (j.ObjectB != motorId || string.IsNullOrEmpty(j.PortB)) continue;
                var w = World.Find(j.ObjectA);
                if (w == null) continue;
                if (w.Kind == WorldObjectKind.Body && (w.Shape == "wheel" || w.Shape == "cylinder" || w.Shape == "sphere")) return w.SizeX / 2;
                var g = SafeGeometry(w);
                if (g != null) return Math.Max(g.Max.X - g.Min.X, g.Max.Z - g.Min.Z) / 2;
            }

            return null;
        }

        // ================================================================ circuit

        /// <summary>
        /// [h12] A cable now, as the app's inspector shows it: its ends, gauge and length; in the circuit its current (A, from
        /// end A to end B), the voltage across it, the power it turns to heat, its resistance (copper and both contacts) and
        /// whether it burnt; physically whether each plug is still in its pin and the rope's pull at each end (N).
        /// </summary>
        public JsonObject CableState(WorldCable c)
        {
            var rope = Physics?.RopeOf(c.Id);
            var o = new JsonObject
            {
                ["id"] = c.Id,
                ["name"] = c.Name,
                ["a"] = c.A.ObjectId + ":" + c.A.Pin,
                ["b"] = c.B.ObjectId + ":" + c.B.Pin,
                ["awg"] = J.N(c.Awg),
                ["length_m"] = J.N(rope?.Length ?? c.Length),
            };
            if (c.ElectricalOnly) o["electrical_only"] = true;   // [yalniz-elektrik]
            if (Circuit != null && Simulator != null && Circuit.CableDevices.TryGetValue(c.Id, out var r))
            {
                // [tel-isinma] the current the circuit solved (an arc's too), the copper's temperature and its insulation
                var hw = r as Analog.Devices.HeatedWire;
                bool open = r.IsFailed && !(hw?.Arcing ?? false);
                double v = open ? 0 : Simulator.NodeVoltage(r.A) - Simulator.NodeVoltage(r.B);
                double i = open ? 0 : hw != null ? hw.Current : v / Math.Max(1e-9, r.Resistance);
                o["current_a"] = J.N(i);
                o["drop_v"] = J.N(v);
                o["power_w"] = J.N(Math.Abs(v * i));
                o["resistance_ohm"] = J.N(r.EffectiveResistance);
                if (hw != null)
                {
                    o["temperature_c"] = J.N(hw.TemperatureC);
                    o["insulation"] = hw.InsulationState switch { 0 => "sound", 1 => "softened", 2 => "smoking", _ => "burnt" };
                    o["melted"] = hw.IsFailed;
                    o["arcing"] = hw.Arcing;
                }

                // burnt: its insulation burnt off, or its copper melted through
                o["burnt"] = r.IsFailed || (hw != null && hw.Insulation > 0 && hw.InsulationState >= 3);
                if (r.IsFailed) (o["failure"], o["failure_tr"]) = (r.FailureReasonEnglish, r.FailureReason);
            }

            if (rope != null)
            {
                o["plug_a"] = rope.A.Attached;
                o["plug_b"] = rope.B.Attached;
                o["tension_a_n"] = J.N(rope.A.Tension);
                o["tension_b_n"] = J.N(rope.B.Tension);
                o["slid_a_m"] = J.N(rope.A.Slid);
                o["slid_b_m"] = J.N(rope.B.Slid);
            }

            o["physics"] = rope != null;   // false: the cable has no rope here (cable physics off or not placed)
            return o;
        }

        public override int NodeIndex(string node)
        {
            // "object:pin" by the object's id or its name, as everywhere else in the API: by its id alone, an outside tester's
            // "Secondary:1" was "not found" and the second winding's induced voltage could not be read at all
            int colon = node.LastIndexOf(':');
            string key = colon > 0 ? node.Substring(0, colon) : string.Empty;
            if (colon > 0 && Circuit != null
                && (World.Find(key) ?? World.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))) is { } o)
            {
                int index = Circuit.NodeOf(new CableEnd { ObjectId = o.Id, Pin = node.Substring(colon + 1) });
                if (index >= 0) return index;
            }

            return base.NodeIndex(node);
        }

        /// <summary>Full refdes of a part: "object" (component), "object/R1" or "object R1" (part on a board).</summary>
        public override string PartRef(string key)
        {
            if (Circuit == null) throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            if (Compiled!.DevicesOf(key).Count > 0) return key;
            WorldObject? Named(string k) => World.Find(k) ?? World.Objects.FirstOrDefault(x => string.Equals(x.Name, k, StringComparison.OrdinalIgnoreCase));
            // the whole key first: an object's name may have spaces in it ("Emniyet rölesi", "Shoulder servo"), and splitting
            // at the first space looked for an object called "Emniyet"
            if (Named(key) is { } whole && Circuit.ComponentRef(whole.Id) is { } wholeRef) return wholeRef;
            // then an object and a part inside it: "O3/R2", or "Uno U1" (split at the last space: "Shoulder servo U1")
            int cut = key.IndexOf('/');
            if (cut < 0) cut = key.LastIndexOf(' ');
            if (cut > 0 && Named(key.Substring(0, cut)) is { } o)
            {
                string inner = key.Substring(cut + 1);
                if (inner.Length > 0) return Circuit.FullRefDes(o.Id, inner);
                if (Circuit.ComponentRef(o.Id) is { } r) return r;
            }

            return key;
        }

        // ================================================================ describe

        /// <summary>
        /// [h11] How the cables are simulated: none (the world has none), on (every one a rope), partial, off. A cable
        /// is a rope only with its plugs' places, which come from the app's models (a baked geometry file beside the world,
        /// --bake-geometry); without them it carries its current but no physics (no sag, no pull, no snag).
        /// </summary>
        public string CablePhysics { get; private set; } = "none";

        /// <summary>[h11] The cables that run without physics (no plug positions in the geometry).</summary>
        public int CablesWithoutPhysics { get; private set; }

        /// <summary>[h11] baked, stale (a baked file made from another state of the world), approximate or app.</summary>
        public string GeometrySource { get; private set; } = "app";

        /// <summary>[h11] Says when cables run without physics and when the geometry is older than the world, once at the start.</summary>
        private void NoteCables()
        {
            var changed = Geometry is BakedGeometry file ? World.Objects.Where(file.Changed).ToList() : new List<WorldObject>();   // [bayat-govde]
            GeometrySource = Geometry is BakedGeometry b ? (changed.Count > 0 || b.WorldKey != null && b.WorldKey != BakedGeometry.KeyOf(World) ? "stale" : "baked")
                : Geometry is ApproximateGeometry ? "approximate" : "app";
            // [yalniz-elektrik] a cable told to carry its current alone has no rope by choice: counted as off, and no warning for it
            int total = World.Cables.Count, placed = World.Cables.Count(c => !c.ElectricalOnly && Geometry.PinsOf(c) != null);
            CablesWithoutPhysics = World.Cables.Count(c => !c.ElectricalOnly && Geometry.PinsOf(c) == null);
            CablePhysics = total == 0 ? "none" : placed == total ? "on" : placed == 0 ? "off" : "partial";
            if (CablesWithoutPhysics > 0)
                AddEvent(new RunnerEvent(0, "cables", RunnerEventKind.Warning,
                    $"{total} kablonun {CablesWithoutPhysics} tanesinin fiş yeri yok, fiziksiz çalışıyor (sarkmaz, çekmez, takılmaz): " +
                    "dünyanın gövdelerini uygulamada yazdırın (--bake-geometry) ya da kabloları çekirdeğin pin yerlerine taktırın (cable_ropes)")
                {
                    Code = EventCodes.CablesWithoutPhysics,
                    English = $"{CablesWithoutPhysics} of {total} cables have no plug positions and run without physics (no sag, pull or snag): " +
                              "bake the world's geometry in the app (--bake-geometry) to give them their places, or plug them in at the core's pin places (cable_ropes)"
                });
            // [d19-9] the values the physics had to replace (a NaN or absurd size, mass, place, joint), said once at the start
            foreach (var issue in Physics?.InputIssuesTold ?? (IReadOnlyList<Told>)Array.Empty<Told>())
                AddEvent(new RunnerEvent(0, "inputs", RunnerEventKind.Warning, issue.Turkish) { Code = EventCodes.InputReplaced, English = issue.English });
            // [kilit] hinges holding the same two parts on axes off each other's line: the mechanism cannot move
            foreach (var locked in Physics?.LockedJoints() ?? (IReadOnlyList<ConsistencyIssue>)Array.Empty<ConsistencyIssue>())
                AddEvent(new RunnerEvent(0, "joints", RunnerEventKind.Warning, locked.Message, locked.Amount) { Code = EventCodes.JointsLocked, English = locked.English ?? string.Empty });
            if (GeometrySource == "stale")
            {
                string names = string.Join(", ", changed.Take(5).Select(o => o.Name is { Length: > 0 } name ? name : o.Id));
                int more = changed.Count - 5;
                AddEvent(new RunnerEvent(0, "geometry", RunnerEventKind.Warning,
                    "Gövde dosyası dünyanın başka bir hâlinden yazılmış (nesneler ya da kablolar sonradan değişmiş): yeniden yazdırın" +
                    (changed.Count == 0 ? string.Empty : $". Sonradan değişen ve çekirdeğin gövdesiyle çalışan: {names}{(more > 0 ? $" ve {more} tane daha" : string.Empty)}"))
                {
                    Code = EventCodes.GeometryStale,
                    English = "The baked geometry was made from another state of this world (objects or cables changed since): bake it again" +
                              (changed.Count == 0 ? string.Empty : $". Changed since, and run with the core's body: {names}{(more > 0 ? $" and {more} more" : string.Empty)}")
                });
            }
        }

        /// <summary>
        /// [baslangic-denetimi] What could not be built as it stands, said once at the start as the app says it: parts that
        /// start inside each other (free ones fly apart in the first step, and a program saw only that), cables shorter than
        /// their way or run through a part. The deepest twenty of a kind; world.check lists them all.
        /// </summary>
        private void NoteFit()
        {
            if (Physics == null) return;
            string Named(string id) => World.Find(id)?.Name is { Length: > 0 } name ? name : id;
            void Tell(string source, string code, List<(Told Text, double Amount)> found)
            {
                foreach (var (text, amount) in found.OrderByDescending(x => x.Amount).Take(20))
                    AddEvent(new RunnerEvent(0, source, RunnerEventKind.Warning, text.Turkish, amount) { Code = code, English = text.English });
                if (found.Count > 20)
                    AddEvent(new RunnerEvent(0, source, RunnerEventKind.Warning, $"… ve {found.Count - 20} tane daha", found.Count - 20) { Code = code, English = $"... and {found.Count - 20} more (world.check lists them all)" });
            }

            var parts = Physics.FindInterpenetrations(0.001).Select(o => (new Told(
                $"{Named(o.A)} ile {Named(o.B)} iç içe başlıyor ({o.Depth * 1000:F1} mm); konumlarını ayırın.",
                FormattableString.Invariant($"{Named(o.A)} and {Named(o.B)} start {o.Depth * 1000:F1} mm inside each other and are pushed apart: move them apart")), o.Depth)).ToList();
            foreach (var i in Physics.JoinedOverlaps()) parts.Add((new Told(i.Message, i.English ?? i.Message), i.Amount));
            Tell("fizik", EventCodes.PartsOverlap, parts);
            var cables = Physics.ShortCables.Select(c => (ShortCable(c.CableId, c.Span, c.Length), c.Span - c.Length)).ToList();
            foreach (var i in Physics.CableCrossings()) cables.Add((new Told(i.Message, i.English ?? i.Message), i.Amount));
            Tell("cables", EventCodes.CableMisfit, cables);
        }

        /// <summary>A cable shorter than its way between its plugs, in words.</summary>
        internal Told ShortCable(string cableId, double way, double length)
        {
            var c = World.Cables.FirstOrDefault(x => x.Id == cableId);
            string End(CableEnd e) => $"{World.Find(e.ObjectId)?.Name ?? e.ObjectId} {e.Pin}";
            string ends = c == null ? cableId : $"{End(c.A)} – {End(c.B)}";
            return new Told($"Kablo kısa: {ends} {length * 1000:F0} mm, parçaların arasından geçen yolu {way * 1000:F0} mm. Gerçekte takılamaz; gergin başlar ve parçaları çeker. Uzunluğu artırın ya da boş bırakın (otomatik).",
                FormattableString.Invariant($"cable {ends} is {length * 1000:F0} mm long and its way between the parts is {way * 1000:F0} mm: it could not be plugged in, so it starts taut and pulls on the parts; make it longer or leave its length out"));
        }

        protected override void StatusMore(JsonObject status)
        {
            status["cable_physics"] = CablePhysics;
            if (CablesWithoutPhysics > 0) status["cables_without_physics"] = CablesWithoutPhysics;
            status["geometry"] = GeometrySource;
            if (Physics?.InputIssuesTold is { Count: > 0 } issues) status["input_issues"] = J.Strs(issues.Select(i => i.English));   // [d19-9]
            if (Physics?.ModelLimits is { Count: > 0 } limits) status["model_limits"] = J.Strs(limits);   // [gecerlilik]
            // [d1-4] the poses are the mechanics' last whole 1 ms step: the rest of a call's dt waits for the next call
            status["mechanics_time"] = J.N(Physics?.Scene.Time ?? double.NaN);
        }

        /// <summary>[nesne-api] A layer's name, or its number where it has none.</summary>
        private JsonNode LayerName(int layer) =>
            World.LayerNames is { } names && layer < names.Count && !string.IsNullOrWhiteSpace(names[layer]) ? JsonValue.Create(names[layer])! : JsonValue.Create(layer)!;

        /// <summary>The layers in use or named, and those their parts pass through; null when every part is in the one everything touches.</summary>
        private JsonArray? DescribeLayers()
        {
            var used = WorldLayers.Used(World).Where(l => l > 0 || Enumerable.Range(0, WorldLayers.Count).Any(k => !WorldLayers.Collide(World, 0, k))).ToList();
            if (used.Count == 0) return null;
            return new JsonArray(used.Select(l => (JsonNode)new JsonObject
            {
                ["layer"] = l, ["name"] = l == 0 ? null : LayerName(l) is var n && n.GetValueKind() == System.Text.Json.JsonValueKind.String ? n : null,
                ["passes"] = new JsonArray(Enumerable.Range(0, WorldLayers.Count).Where(k => !WorldLayers.Collide(World, l, k)).Select(k => k == 0 ? JsonValue.Create(0)! : LayerName(k)).ToArray())
            }).ToArray());
        }

        public override JsonObject Describe()
        {
            var objects = new JsonArray();
            foreach (var o in World.Objects)
            {
                var g = SafeGeometry(o);
                var j = new JsonObject
                {
                    ["id"] = o.Id,
                    ["name"] = o.Name,
                    ["kind"] = o.Kind.ToString().ToLowerInvariant(),
                    ["part"] = o.PartId,
                    ["preset"] = o.PresetId,
                    ["static"] = o.IsStatic,
                    ["material"] = o.Material,
                    ["material_en"] = World.OwnMaterial(o.Material) != null ? o.Material : CatalogueEnglish.Of(o.Material),   // [malzeme-api]
                    ["color"] = o.Color,
                    ["failed"] = Failed.Contains(o.Id)
                };
                // [nesne-api] what world.edit's set takes back
                if (o.Infill < 1 && MechatronicSystem.IsPrinted(o.Material) && o.Kind is WorldObjectKind.Body or WorldObjectKind.Model) j["infill"] = J.N(o.Infill);
                if (o.Kind is WorldObjectKind.Body or WorldObjectKind.Model && Geometry.GeometryOf(o) is var solid && WorldPhysics.GrainOf(o, solid.Max - solid.Min) is { } grain)   // [katman-dayanimi]
                    (j["grain"], j["grain_axis"]) = (WorldPhysics.GrainGiven(o) == null ? "auto" : WorldPhysics.GrainName(grain), WorldPhysics.GrainName(grain));
                if (WorldLayers.LayerOf(o) is > 0 and var layer) j["layer"] = LayerName(layer);
                if (o.Drawing != null) j["drawing"] = ApiSession.SheetJson(o.Drawing);   // [kesit-gorunus]
                if (o.Parameters.Any(p => p.Key != WorldLayers.LayerKey && p.Key != WorldPhysics.GrainKey))
                    j["params"] = new JsonObject(o.Parameters.Where(p => p.Key != WorldLayers.LayerKey && p.Key != WorldPhysics.GrainKey).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)JsonValue.Create(p.Value))));
                if (o.Kind == WorldObjectKind.Body)
                {
                    j["shape"] = o.Shape;
                    j["size"] = J.V(new Vec3(o.SizeX, o.SizeY, o.SizeZ));
                }

                if (TryGetBody(o.Id, out var s))
                {
                    j["position"] = J.V(s.Position);
                    j["orientation"] = J.Q(s.Orientation);
                }

                if (g != null)
                {
                    var geo = new JsonObject { ["shape"] = g.Shape, ["min"] = J.V(g.Min), ["max"] = J.V(g.Max), ["mass"] = J.N(o.MassOr(g.MassKg)) };
                    if (g.PortName != null) geo["port"] = new JsonObject { ["name"] = g.PortName, ["pivot"] = J.V(g.PortPivot), ["axis"] = J.V(g.PortAxis) };
                    if (g.SensorOrigin is { } so) geo["sensor"] = new JsonObject { ["origin"] = J.V(so), ["axis"] = J.V(g.SensorAxis) };
                    j["geometry"] = geo;
                }

                if (WorldComponents.Has(o, Sandbox.Sensing.WorldLights.LightKey))   // [isik] a scene light: what it gives
                {
                    var l = Sandbox.Sensing.WorldLights.Read(o);
                    bool spot = l.Kind == Sandbox.Sensing.SceneKind.Spot;
                    j["light"] = new JsonObject
                    {
                        ["kind"] = l.Kind.ToString().ToLowerInvariant(),
                        [l.Kind == Sandbox.Sensing.SceneKind.Directional ? "lux" : "lumens"] = J.N(l.Flux),
                        ["kelvin"] = J.N(l.Kelvin),
                        ["range_m"] = J.N(l.Range),
                        ["angle_deg"] = spot ? J.N(l.Angle) : null,
                        ["inner_pct"] = spot ? J.N(l.Inner) : null,
                        ["on"] = Sandbox.Sensing.WorldLights.IsSceneLight(o)
                    };
                }

                objects.Add(j);
            }

            var joints = new JsonArray();
            foreach (var jt in World.Joints)
            {
                joints.Add(JointSettings.Read(jt));   // [eklem-api] everything it is set to
            }

            // [api-bag] what couples the joints, with each coupling's ratio as the engine takes it: joint_b's speed over joint_a's,
            // each positive right-handed about (or along) its own joint's axis
            var couplings = new JsonArray();
            foreach (var c in World.Couplings ?? new List<WorldCoupling>())
            {
                var ja = World.Joints.FirstOrDefault(j => j.Id == c.JointA);
                var jb = World.Joints.FirstOrDefault(j => j.Id == c.JointB);
                var coupled = new JsonObject
                {
                    ["id"] = c.Id, ["kind"] = c.Kind, ["joint_a"] = c.JointA, ["joint_b"] = c.JointB, ["size_a"] = J.N(c.SizeA), ["size_b"] = J.N(c.SizeB),
                    ["reverse"] = c.Reverse,
                    ["ratio"] = ja != null && jb != null && c.Ratio(ja.Kind, jb.Kind) is double ratio ? J.N(ratio) : null,
                    ["efficiency"] = ja != null && jb != null ? J.N(c.EfficiencyFor(ja.Kind, jb.Kind)) : null,
                    ["backlash"] = J.N(c.Backlash)
                };
                if (c.BeltStiffness > 0) coupled["belt_stiffness"] = J.N(c.BeltStiffness);
                if (c.PulleyA != null && c.PulleyB != null) (coupled["part_a"], coupled["part_b"]) = (c.PulleyA, c.PulleyB);
                couplings.Add(coupled);
            }

            var cables = new JsonArray();
            foreach (var c in World.Cables)
            {
                var listed = new JsonObject { ["id"] = c.Id, ["name"] = c.Name, ["a"] = c.A.ToString(), ["b"] = c.B.ToString(), ["awg"] = J.N(c.Awg), ["color"] = c.Color };
                if (c.Length > 0) listed["length"] = J.N(c.Length);
                if (c.Tied) listed["tied"] = true;
                if (c.SolderedA) listed["soldered_a"] = true;
                if (c.SolderedB) listed["soldered_b"] = true;
                if (c.ElectricalOnly) listed["electrical_only"] = true;   // [yalniz-elektrik]
                cables.Add(listed);
            }

            var env = World.Environment;
            var described = new JsonObject
            {
                ["kind"] = Kind,
                ["title"] = Title,
                ["description"] = World.Description,
                ["environment"] = new JsonObject
                {
                    ["start"] = Floor != null && env.ToArena() is { } a ? J.Arr(new[] { a.StartX, a.StartY, a.StartYaw }) : null
                },
                ["objects"] = objects,
                ["joints"] = joints,
                ["couplings"] = couplings,
                ["cables"] = cables,
                ["layers"] = DescribeLayers(),
                ["mechanism"] = Mechanism == null ? null : new JsonObject { ["joints"] = Mechanism.Joints, ["couplings"] = Mechanism.Couplings, ["problems"] = Mechanism.Problems.Count },   // [drive]
                ["boards"] = new JsonArray(Boards.Select(b => (JsonNode)RowOf(b)).ToArray()),
                ["actuators"] = ListActuators(),
                ["sensors"] = Sensors.List()
            };
            ApiSession.DescribeSettings(env, (JsonObject)described["environment"]!, vehicle: false);   // [arac-alani]
            WorldSurroundings.Describe(World, (JsonObject)described["environment"]!);   // [cevre-api] the light, the place, the floor's look, the tapes
            if (World.Mates is { Count: > 0 } mates) described["mates"] = new JsonArray(mates.Select(m => (JsonNode)ApiSession.DescribeMate(m)).ToArray());   // [montaj-api]
            if (World.ToleranceChains is { Count: > 0 } chains) described["tolerance_chains"] = new JsonArray(chains.Select(c => (JsonNode)ApiSession.DescribeChain(c)).ToArray());   // [tolerans-zinciri]
            if (World.Terrain is { } ground) described["terrain"] = TerrainEditing.Describe(ground);   // [arazi-api]
            if (World.Cfd is { } flow) described["flow_box"] = ApiSession.DescribeFlow(flow);   // [akis-kutusu]
            if (World.Explode is { Count: > 0 } apart) described["explode"] = new JsonArray(apart.Select(s => (JsonNode)ApiSession.DescribeStep(s)).ToArray());
            return described;
        }
    }
}
