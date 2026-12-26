using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [variants-code] A circuit run headless with its boards' code, as the Circuit page runs it: the schematic compiled,
    /// the solver started, each Uno / Nano / ESP32 given its code (the project's own, a file, or an override) with its I²C,
    /// SPI and LED-strip devices, then stepped in lockstep. No mechanics: there is nothing to move.
    /// </summary>
    public sealed class CircuitRunner : SimRunner, ICameraCarrier
    {
        public CircuitRunner(Schematic schematic, ProjectPackage? package = null, RunnerOptions? options = null, double ambientC = 25.0, bool asGiven = false)
            : base(options ?? new RunnerOptions())
        {
            Schematic = schematic ?? throw new ArgumentNullException(nameof(schematic));
            Package = package;
            package?.RegisterParts(Library);   // [parca-al-api] as a world's are when it is built
            Ambient = ambientC;
            AsGiven = asGiven;
            Reset();
        }

        public Schematic Schematic { get; }
        public ProjectPackage? Package { get; }
        public double Ambient { get; }

        /// <summary>Run the schematic exactly as given, not its active alternative (a comparison resolves each alternative itself).</summary>
        public bool AsGiven { get; }

        private Schematic Effective => AsGiven ? Schematic : Variants.Active(Schematic, Library);
        public override string Kind => "circuit";
        public override string Title => Schematic.Title;
        protected override double AmbientC => Ambient;

        protected override void Build()
        {
            try
            {
                Compiled = CircuitCompiler.Compile(Effective, Library, PartValues(Effective, Ambient));
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                throw new ApiException(ApiException.InvalidParams, "The circuit does not compile: " + Told.Of(ex).English, "circuit_error") { Turkish = "Devre kurulamadı: " + Told.Of(ex).Turkish };
            }

            SeedCircuit(Compiled);
            TellDrawn(Effective, Compiled);
            foreach (var w in Compiled.WarningsTold) AddEvent(new RunnerEvent(0, "derleyici", RunnerEventKind.Warning, w.Turkish) { Code = EventCodes.CompilerWarning, English = w.English });
            ConnectInstruments(Compiled);
            Simulator = StartSolver(Compiled.Circuit, Ambient);
            Books!.Follow(Simulator);   // [devre-enerjisi]
            AttachBoards(Effective.Parts, Package);
            Carried = new Sandbox.Sensing.CarriedSensors(Compiled, AllParts(), I2cDevices, Seed);
            Pictures.Attach();   // [arac-kamera]
        }

        /// <summary>[arac-pusula] Its compasses, IMUs, GPS receivers, LiDARs and cameras: the modules lie on the bench, their X to the east.</summary>
        public Sandbox.Sensing.CarriedSensors? Carried { get; private set; }

        private RunnerCameras? _pictures;

        /// <summary>[arac-kamera] Its cameras' pictures: nothing stands about a circuit, they show an empty sky.</summary>
        internal RunnerCameras Pictures => _pictures ??= new RunnerCameras(this, this);

        IReadOnlyList<Sandbox.Sensing.CameraUnit> ICameraCarrier.Cameras => Carried?.Cameras ?? Array.Empty<Sandbox.Sensing.CameraUnit>();

        Sandbox.Sensing.CameraUnit? ICameraCarrier.CameraFor(string board) => Sandbox.Sensing.CameraUnit.For(((ICameraCarrier)this).Cameras, board);

        (Vec3 Eye, Quat Turned) ICameraCarrier.LensOf(Sandbox.Sensing.CameraUnit camera) => (camera.Lens, Quat.Identity);

        void ICameraCarrier.Take(Sandbox.Sensing.CameraUnit camera, byte[] bgra, double time) => Carried!.Take(camera, bgra, time, camera.Lens, Quat.Identity, Vec3.Zero, null);

        string? ICameraCarrier.CarrierOf(Sandbox.Sensing.CameraUnit camera) => null;

        protected override IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> AllParts()
        {
            var active = Effective;
            foreach (var p in active.Parts)
            {
                var def = Library.Find(p.PartId);
                if (def != null) yield return (p.RefDes, def, active.ResolveParameters(Library, p));
            }
        }

        private protected override Sandbox.SupplyMonitor? WatchSupplies() => Compiled == null ? null : Sandbox.SupplyMonitor.Build(Effective.Parts, Compiled);

        protected override void AdvanceMechanics(double dt)
        {
            if (Simulator == null || Carried == null) return;
            Carried.Advance(Simulator, Simulator.Time, new Vec3(0, 0, -9.80665), Ambient);
            Feel(Simulator.Time);   // [havacilik-i2c]
            Carried.Scan(Simulator, dt);   // [arac-lidar] nothing is around it: its points come with no return
            Pictures.Draw();
        }

        public override IEnumerable<string> ObjectIds() => Enumerable.Empty<string>();

        public override bool TryGetBody(string objectId, out BodyState state)
        {
            state = default!;
            return false;
        }

        public override bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, string? ignoreObject, out SceneRayHit hit)
        {
            hit = default!;
            return false;
        }

        public override Vec3 Gravity => new Vec3(0, 0, -9.81);

        public override JsonObject Describe()
        {
            var boards = new JsonArray();
            foreach (var b in Boards) boards.Add(new JsonObject { ["refdes"] = b.RefDes, ["mcu"] = b.Mcu, ["firmware"] = b.Firmware });
            return new JsonObject { ["kind"] = Kind, ["title"] = Title, ["boards"] = boards };
        }

        public override JsonArray ListActuators() => new JsonArray();

        public override JsonObject SetActuator(string name, JsonObject p) => throw new ApiException(ApiException.Unsupported, "A circuit has no mechanics to drive");

        public override void ReleaseActuator(string name)
        {
        }

        public override JsonObject DriveDifferential(double v, double w, JsonObject p) => throw new ApiException(ApiException.Unsupported, "A circuit has no vehicle");

        public override void SetPose(string objectId, Vec3? position, Quat? orientation, bool zeroVelocity)
        {
        }

        public override void Randomize(NoiseSource noise, double positionSigma, double yawSigmaRad)
        {
        }
    }
}
