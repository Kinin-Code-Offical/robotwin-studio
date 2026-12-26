using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// Headless run of a project with a vehicle assembly (robot car or quadcopter on the Montaj page):
    /// circuit + firmware + <see cref="MechatronicSystem"/> (wheels, tyres, propellers, flight
    /// controller, arena), stepped like the app's schematic simulation.
    /// </summary>
    public sealed class VehicleRunner : SimRunner, ICameraCarrier
    {
        public const string VehicleId = "vehicle";

        /// <summary>[arac-pusula] Its compasses, IMUs, GPS receivers, LiDARs and cameras.</summary>
        public Sandbox.Sensing.CarriedSensors? Carried { get; private set; }

        private RunnerCameras? _pictures;

        /// <summary>[arac-kamera] Its cameras' pictures, for the sketches and for who reads them from outside.</summary>
        internal RunnerCameras Pictures => _pictures ??= new RunnerCameras(this, this);

        IReadOnlyList<Sandbox.Sensing.CameraUnit> ICameraCarrier.Cameras => Carried?.Cameras ?? Array.Empty<Sandbox.Sensing.CameraUnit>();

        Sandbox.Sensing.CameraUnit? ICameraCarrier.CameraFor(string board) => Sandbox.Sensing.CameraUnit.For(((ICameraCarrier)this).Cameras, board);

        public (Vec3 Eye, Quat Turned) LensOf(Sandbox.Sensing.CameraUnit camera)
        {
            var (foot, q) = Mechanics!.FootOf(camera.RefDes);
            return (foot + q.Rotate(camera.Lens), q);
        }

        void ICameraCarrier.Take(Sandbox.Sensing.CameraUnit camera, byte[] bgra, double time)
        {
            var (eye, q) = LensOf(camera);
            Carried!.Take(camera, bgra, time, eye, q, Mechanics!.Body.AngularVelocity, (from, dir, far) => Mechanics.CastLight(from, dir, far).Distance);
        }

        string? ICameraCarrier.CarrierOf(Sandbox.Sensing.CameraUnit camera) => VehicleId;


        public VehicleRunner(Schematic schematic, ProjectPackage? package = null, RunnerOptions? options = null)
            : base(options ?? new RunnerOptions())
        {
            Schematic = schematic ?? throw new ArgumentNullException(nameof(schematic));
            Package = package;
            if (schematic.Assembly == null || schematic.Assembly.Kind == VehicleKind.None)
                throw new ApiException(ApiException.Unsupported, "The project has no vehicle assembly");
            Reset();
        }

        /// <summary>Built-in vehicles: line-follower, obstacle-avoider, quadcopter.</summary>
        public static Schematic? Template(string name, PartLibrary lib)
        {
            using (Schematic.NamedUids("ornek/" + name.ToLowerInvariant())) return Made(name, lib);   // [ayni-ozet]
        }

        private static Schematic? Made(string name, PartLibrary lib) => name.ToLowerInvariant() switch
        {
            "line-follower" or "linefollower" or "cizgi-izleyen" => VehicleTemplates.LineFollower(lib),
            "obstacle-avoider" or "engelden-kacan" => VehicleTemplates.ObstacleAvoider(lib),
            "quadcopter" or "drone" or "uav" or "iha" => VehicleTemplates.MicroQuadcopter(lib),
            _ => null
        };

        public Schematic Schematic { get; }

        /// <summary>The schematic as the run was built from it: its chosen alternative.</summary>
        private Schematic _parts = null!;

        public ProjectPackage? Package { get; }
        public MechatronicSystem? Mechanics { get; private set; }

        private protected override IEnumerable<(AnalogDevice Device, double Joules)> ShaftHeat => Mechanics == null
            ? base.ShaftHeat : Mechanics.Links.Where(l => l.Servo != null).Select(l => ((AnalogDevice)l.Servo!, l.Joint.FrictionHeat));
        public override string Kind => "vehicle";
        public override string Title => Schematic.Title;

        protected override void Build()
        {
            var active = Variants.Active(Schematic, Library);   // [varyant-her-yerde] its parts are the chosen alternative's: solved, weighed, driven
            _parts = active;
            try
            {
                Compiled = CircuitCompiler.Compile(active, Library, PartValues(Schematic, AmbientC));   // [variants]
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                throw new ApiException(ApiException.InvalidParams, "The circuit does not compile: " + Told.Of(ex).English, "circuit_error") { Turkish = "Devre kurulamadı: " + Told.Of(ex).Turkish };
            }

            _held.Clear();
            SeedCircuit(Compiled);
            TellDrawn(Schematic, Compiled);
            foreach (var w in Compiled.WarningsTold) AddEvent(new RunnerEvent(0, "derleyici", RunnerEventKind.Warning, w.Turkish) { Code = EventCodes.CompilerWarning, English = w.English });
            ConnectInstruments(Compiled);
            Simulator = StartSolver(Compiled.Circuit, AmbientC);
            Books!.Follow(Simulator);   // [devre-enerjisi]
            AttachBoards(active.Parts, Package);
            Mechanics = new MechatronicSystem(Schematic.Assembly!, active, Library, Compiled, Simulator, Seed, AmbientC);
            if (Mechanics.Flight is { } flight) flight.NoiseSeed = Seed;
            Carried = new Sandbox.Sensing.CarriedSensors(Compiled, AllParts(), I2cDevices, Seed,
                Schematic.Assembly is { Arena: "custom", World: { } own } ? own.Sensing : null);   // [cizgi-arac] a custom arena's own place on Earth and light
            Pictures.Attach();   // [arac-kamera]
            foreach (var l in Carried.Lidars)
            {
                // [arac-lidar] a level beam over the walls comes back from nothing
                double plane = (Mechanics.FootOf(l.RefDes).Position.Z + l.Centre.Z) * 100, wall = Mechanics.Arena.WallHeight * 100;
                if (!Mechanics.Arena.Walls || l.Scanner.Spec.ChannelElevationsDeg.Length > 1 || plane <= wall) continue;
                AddEvent(new RunnerEvent(0, l.RefDes, RunnerEventKind.Warning,
                    string.Format(TextCulture.Turkish, "LiDAR'ın ışınları yerden {0:0.#} cm yüksekte, duvarlar {1:0.#} cm: duvarları görmez", plane, wall))
                {
                    Code = EventCodes.LidarOverWalls,
                    English = string.Format(System.Globalization.CultureInfo.InvariantCulture, "The LiDAR's beams pass {0:0.#} cm above the floor and the walls are {1:0.#} cm high: it does not see them", plane, wall)
                });
            }
            AddEvent(new RunnerEvent(0, "montaj", RunnerEventKind.Info,
                $"{(Mechanics.Kind == VehicleKind.Quadcopter ? "Quadcopter" : "Robot araba")} · {Mechanics.TotalMass * 1000:F0} g · {Mechanics.Arena.Name}")
            {
                Code = EventCodes.AssemblyStarted,
                English = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} · {1:F0} g · {2}", Mechanics.Kind == VehicleKind.Quadcopter ? "Quadcopter" : "Robot car", Mechanics.TotalMass * 1000, EventCodes.En(Mechanics.Arena.Name))
            });
        }

        protected override void Teardown()
        {
            base.Teardown();
            Mechanics = null;
            _look = null;
            _ground = null;
            _labels = null;
        }

        protected override IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> AllParts()
        {
            foreach (var p in _parts.Parts)
            {
                var def = Library.Find(p.PartId);
                if (def != null) yield return (p.RefDes, def, _parts.ResolveParameters(Library, p));
            }
        }

        protected override string? GivenBy(PartDefinition def, HandWorked hand)
        {
            if (Mechanics == null) return null;
            if (Mechanics.Sensors.Any(s => s.Source == hand.Device || s.Ranger == hand.Device)) return "what stands before it on the vehicle";
            return Mechanics.Wheels.Any(w => w.Motor == hand.Device) || Mechanics.Props.Any(p => p.Motor == hand.Device) ? "what it turns on the vehicle" : null;
        }

        private protected override Sandbox.SupplyMonitor? WatchSupplies() => Compiled == null ? null : Sandbox.SupplyMonitor.Build(_parts.Parts, Compiled);

        protected override void AdvanceMechanics(double dt)
        {
            if (Mechanics == null) return;
            Mechanics.AirTemperatureC = AmbientC;   // [arac-yanki]
            Mechanics.Advance(dt);
            HoldSpeeds();
            if (Simulator == null || Carried == null) return;
            Carried.Advance(Simulator, Mechanics.Time, Gravity, AmbientC, Mechanics.MotionOf);
            Feel(Mechanics.Time, Mechanics.MotionOf);   // [havacilik-i2c]
            Carried.Scan(Simulator, dt, l => Mechanics.FootOf(l.RefDes), Mechanics.CastLight);   // [arac-lidar]
            Pictures.Draw();   // [arac-kamera]
        }

        /// <summary>[d1-4] The poses are the mechanics' last whole 1 ms step.</summary>
        protected override void StatusMore(JsonObject status) => status["mechanics_time"] = J.N(Mechanics?.Time ?? double.NaN);

        protected override void DrainMechanicsEvents()
        {
            if (Mechanics == null) return;
            foreach (var m in Mechanics.DrainEvents())
            {
                if (m.Severe) AddFault(new RunnerEvent(m.Time, m.Source, RunnerEventKind.Failure, m.Message) { Area = FaultArea.Vehicle, Code = m.Code, English = m.English }, VehicleId);
                else AddEvent(new RunnerEvent(m.Time, m.Source, RunnerEventKind.Info, m.Message) { Code = m.Code, English = m.English });
            }
        }

        // ================================================================ bodies

        public override IEnumerable<string> ObjectIds()
        {
            yield return VehicleId;
            if (Mechanics == null) yield break;
            foreach (var l in Mechanics.Links) yield return "link:" + l.Mount.Name;
            for (int i = 0; i < Mechanics.World.Movables.Count; i++) yield return "movable:" + i;
        }

        private SceneBody? BodyOf(string id)
        {
            if (Mechanics == null) return null;
            if (id == VehicleId) return Mechanics.World.VehicleBody;
            if (id.StartsWith("link:", StringComparison.Ordinal)) return Mechanics.Links.FirstOrDefault(l => l.Mount.Name == id.Substring(5))?.Body;
            if (id.StartsWith("movable:", StringComparison.Ordinal) && int.TryParse(id.Substring(8), out int i) && i >= 0 && i < Mechanics.World.Movables.Count)
                return Mechanics.World.Movables[i];
            return null;
        }

        internal override string NameOf(string objectId) => BodyOf(objectId) is { } b ? LabelOf(b).Name : objectId;

        internal override string? IdByName(string name)
        {
            var called = ObjectIds().Where(id => string.Equals(NameOf(id), name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            return called.Count == 1 ? called[0] : null;
        }

        public override bool TryGetBody(string objectId, out BodyState state)
        {
            state = default;
            var b = BodyOf(objectId);
            if (b == null) return false;
            var origin = objectId == VehicleId ? b.ToWorld(Vec3.Zero - Mechanics!.CenterOfMass) : b.Position;
            var w = b.AngularVelocity;
            state = new BodyState(origin, b.Orientation, b.Velocity + w.Cross(origin - b.Position), w);
            return true;
        }

        /// <summary>[arac-resmi] The names a body is known by everywhere else: a picture called the vehicle by the physics' own word.</summary>
        public override (string Class, string Id, string Name) LabelOf(SceneBody body)
        {
            if (Mechanics is not { } m) return base.LabelOf(body);
            if (body == m.World.VehicleBody) return ("object", VehicleId, Title);
            var known = _labels;   // (a picture asks it of every ray, on several threads)
            if (known == null || known.Length != m.World.Scene.Bodies.Count) _labels = known = m.World.Scene.Bodies.Select(b => (b, Named(m, b))).ToArray();
            foreach (var (b, label) in known)
                if (b == body) return label;
            return Named(m, body);
        }

        private (SceneBody Body, (string Class, string Id, string Name) Label)[]? _labels;

        private static (string Class, string Id, string Name) Named(MechatronicSystem m, SceneBody body)
        {
            foreach (var l in m.Links)
                if (l.Body == body) return ("object", "link:" + l.Mount.Name, l.Mount.Name);
            for (int i = 0; i < m.World.Movables.Count; i++)
                if (m.World.Movables[i] == body) return ("object", "movable:" + i, Thing(body.Id));
            string id = Thing(body.Id);
            if (Equals(body.Tag, World3D.LegacyArenaTag)) id = id.StartsWith("duvar", StringComparison.Ordinal) ? "wall" + id.Substring(5) : id.StartsWith("engel", StringComparison.Ordinal) ? "obstacle" + id.Substring(5) : id;
            return ("object", id, id);
        }

        /// <summary>[arac-alani] The arenas' own things by their English names; one that was given a name keeps it.</summary>
        private static string Thing(string id) => id switch
        {
            "rampa" => "ramp",
            "kutu" => "box",
            "top" => "ball",
            _ => id.StartsWith("nesne", StringComparison.Ordinal) && int.TryParse(id.Substring(5), out _) ? "thing" + id.Substring(5) : id
        };

        /// <summary>[arac-temas] What the vehicle, its bars and the arena's things touch; its wheels stand on the floor by <see cref="WheelContacts"/>.</summary>
        internal override bool StepContacts(List<ContactSample> into)
        {
            if (Mechanics?.World.Scene is not { } scene) return false;
            if (scene.HasStepContacts) scene.CopyStepContacts(into);
            else
            {
                scene.CopyContacts(into);
                scene.KeepStepContacts = true;   // (from now on over the whole step)
            }

            return true;
        }

        internal override int ContactsNow(List<ContactSample> into)
        {
            Mechanics?.World.Scene.CopyContacts(into);
            return into.Count;
        }

        /// <summary>[arac-temas] Where each wheel stands and what presses on it, by the wheel's place (L, R, LF …).</summary>
        internal IEnumerable<(string Role, ContactSample Contact)> WheelContacts()
        {
            if (Mechanics is not { } m) yield break;
            for (int i = 0; i < m.Wheels.Count && i < m.Assembly.WheelRoles.Count; i++)
            {
                var w = m.Wheels[i].Wheel;
                if (m.Wheels[i].Detached || !w.InContact) continue;
                yield return (m.Assembly.WheelRoles[i], new ContactSample(m.World.VehicleBody, w.ContactBody, w.ContactPoint, w.ContactNormal, w.ContactForce,
                    w.NormalForce, Math.Sqrt(w.DriveForce * w.DriveForce + w.LateralForce * w.LateralForce), w.SlipSpeed, w.Pressed));
            }
        }

        /// <summary>[arac-resmi] The vehicle by its parts' own models in a realistic picture, each where it is now; a plain one shows its body.</summary>
        public override IReadOnlyList<VisualSurface> VisualSurfaces(bool lifelike = false)
        {
            if (!lifelike || Mechanics is not { } m) return base.VisualSurfaces(lifelike);
            var look = _look ??= VehicleLook.Of(m.Assembly, Schematic, Library);
            var body = m.World.VehicleBody;
            var list = new List<VisualSurface>();
            Vec3 On(Vec3 p) => body.ToWorld(p - m.CenterOfMass);
            if (look.Chassis is { } chassis) list.Add(new VisualSurface(VehicleId, Title, "object", chassis.Colour, chassis.Mesh, On(Vec3.Zero), body.Orientation));
            foreach (var p in look.Pieces)
            {
                var (key, name, at, turned) = (VehicleId, Title, On(p.At), body.Orientation);
                if (p.Wheel >= 0)
                {
                    if (p.Wheel >= m.Wheels.Count || m.Wheels[p.Wheel].Detached) continue;
                    turned *= Quat.FromAxisAngle(Vec3.UnitY, m.Wheels[p.Wheel].Wheel.Angle);
                }
                else if (p.Propeller >= 0)
                {
                    if (p.Propeller >= m.Props.Count || m.Props[p.Propeller].Broken) continue;
                    turned *= Quat.FromAxisAngle(Vec3.UnitZ, m.Props[p.Propeller].Prop.Angle);
                }
                else if (p.RefDes.Length > 0 && m.DetachedModules.FirstOrDefault(d => string.Equals(d.Mount.RefDes, p.RefDes, StringComparison.OrdinalIgnoreCase)) is { } off)
                    (key, name, at, turned) = (LabelOf(off.Body).Id, p.RefDes, off.Body.ToWorld(-off.At), off.Body.Orientation);   // where it fell
                list.Add(new VisualSurface(key, name, "object", (0.22, 0.24, 0.30), p.Look, at, turned, null, ScreensOf(p.Look, r => r)));
            }

            return list;
        }

        private VehicleLook? _look;

        /// <summary>[arac-resmi] Past the bodies a picture leaves out or draws by their models: they stood in every ray's way.</summary>
        public override bool RaycastWhere(Vec3 origin, Vec3 direction, double maxDistance, Func<SceneBody, bool> keep, out SceneRayHit hit)
        {
            hit = default;
            return Mechanics != null && Mechanics.World.Cast(origin, direction.Normalized(), maxDistance, out hit, out _, b => !keep(b));
        }

        private bool IsOwn(SceneBody b) => Mechanics != null && (b == Mechanics.World.VehicleBody || Mechanics.Links.Any(l => l.Body == b));

        /// <summary>[arac-lidar] The arena as it stands: a flat ray to walls without a top saw them where there was only air, and none from above.</summary>
        public override bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, string? ignoreObject, out SceneRayHit hit)
        {
            hit = default;
            return Mechanics != null && Mechanics.World.Cast(origin, direction.Normalized(), maxDistance, out hit, out _, b => ignoreObject != null && IsOwn(b));
        }

        public override bool RaycastOptical(Vec3 origin, Vec3 direction, double maxDistance, string? ignoreObject, double returnAngle, out SceneRayHit hit, out double transmitted)
        {
            hit = default;
            transmitted = 1;
            return Mechanics != null && Mechanics.World.Cast(origin, direction.Normalized(), maxDistance, out hit, out transmitted, b => ignoreObject != null && IsOwn(b), true, returnAngle);
        }

        public override Vec3 Gravity => Mechanics?.World.Gravity ?? new Vec3(0, 0, -9.81);

        /// <summary>[arac-hava] A custom arena's own air temperature; the ready arenas are as warm as the room (<see cref="RunnerOptions.AmbientC"/>).</summary>
        protected override double AmbientC => Schematic.Assembly is { Arena: "custom", World: { } world } ? world.AmbientC : base.AmbientC;

        /// <summary>[arac-hava] Its parts ride on it: a barometer climbs with the aircraft.</summary>
        protected override double AltitudeOf(string fullRef) => Mechanics?.Body.Position.Z ?? 0;

        /// <summary>[arac-alani] The floor its pictures show, with the tapes its line sensors read.</summary>
        public override RunnerFloor? Floor => Mechanics?.Arena is not { } arena ? null
            : _ground ??= (Schematic.Assembly is { Arena: "custom", World: { } own } ? RunnerFloor.Of(own) : null) ?? RunnerFloor.Of(arena);

        private RunnerFloor? _ground;

        public override (double R, double G, double B) ColorOf(SceneBody? body)
        {
            if (body == null || Equals(body.Tag, World3D.LegacyArenaTag)) return (0.62, 0.36, 0.25);   // the arena's walls and obstacles
            if (Mechanics != null && body == Mechanics.World.VehicleBody) return (0.16, 0.18, 0.22);
            if (Mechanics != null && Mechanics.Links.Any(l => l.Body == body)) return (0.85, 0.55, 0.2);
            return Sandbox.SurfacePattern.MaterialColour(body.Material);   // [arac-alani] the arena's things by what they are of: a steel can and a rubber ball were one orange
        }

        public override void SetPose(string objectId, Vec3? position, Quat? orientation, bool zeroVelocity)
        {
            var b = BodyOf(objectId) ?? throw ApiException.Missing("object", objectId);
            TryGetBody(objectId, out var current);
            if (DryRun) return;
            var p = position ?? current.Position;
            var q = orientation ?? current.Orientation;
            var turn = (q * current.Orientation.Conjugate).Normalized();
            var bodies = new List<SceneBody> { b };
            if (objectId == VehicleId) bodies.AddRange(Mechanics!.Links.Select(l => l.Body));
            foreach (var x in bodies)
            {
                x.Position = p + turn.Rotate(x.Position - current.Position);
                x.Orientation = (turn * x.Orientation).Normalized();
                if (zeroVelocity)
                {
                    x.Velocity = Vec3.Zero;
                    x.AngularVelocity = Vec3.Zero;
                }
            }
        }

        public override void Randomize(NoiseSource noise, double positionSigma, double yawSigmaRad)
        {
            if (!TryGetBody(VehicleId, out var s)) return;
            SetPose(VehicleId, s.Position + new Vec3(noise.Gaussian(positionSigma), noise.Gaussian(positionSigma), 0),
                Quat.FromAxisAngle(Vec3.UnitZ, noise.Gaussian(yawSigmaRad)) * s.Orientation, true);
        }

        // ================================================================ actuators

        /// <summary>The PWM switch (driver channel / FC MOSFET) whose output feeds a motor, if any.</summary>
        /// <summary>
        /// [arac-geri] What turns a motor: one switched output, or the two of an H-bridge with the motor between them, which turn it both
        /// ways. <c>Sign</c> is +1 where the first one high turns the motor forwards.
        /// </summary>
        private sealed class MotorDrive
        {
            public AveragedPwmDriver First = null!;
            public AveragedPwmDriver? Second;
            public int Sign = 1;

            /// <summary>The share of the supply on the motor now, + where it turns the motor forwards.</summary>
            public double Share => Second == null ? First.HighShare : Sign * (First.HighShare - Second.HighShare);
        }

        /// <summary>The motor's drive; an H-bridge's two outputs in the circuit's order, whichever way round the motor hangs on them.</summary>
        private MotorDrive? DriveOf(DcMotor m)
        {
            var on = (Compiled?.Circuit.Devices.OfType<AveragedPwmDriver>() ?? Enumerable.Empty<AveragedPwmDriver>()).Where(d => d.Output == m.A || d.Output == m.B).ToList();
            if (on.Count == 0) return null;
            var other = on.FirstOrDefault(d => d.Output != on[0].Output);
            return new MotorDrive { First = on[0], Second = other, Sign = other != null && on[0].Output == m.B ? -1 : 1 };
        }

        /// <summary>[arac-geri] A wheel's drive: forwards is the way the wheel rolls the vehicle ahead.</summary>
        private MotorDrive? DriveOf(WheelLink wheel)
        {
            var d = wheel.Motor != null ? DriveOf(wheel.Motor) : null;
            if (d?.Second != null && wheel.Mount.Reverse) d.Sign = -d.Sign;
            return d;
        }

        /// <summary>[arac-geri] Holds a drive at a share of its supply, below nought backwards where it can; what it does of it.</summary>
        private double SetShare(MotorDrive d, double share)
        {
            if (d.Second == null)
            {
                SetDriverDuty(d.First, share);
                return d.First.Duty;
            }

            SetDriverDuty(d.First, d.Sign * share);
            SetDriverDuty(d.Second, -d.Sign * share);
            return d.Share;
        }

        private void LetGo(AveragedPwmDriver driver)
        {
            foreach (var held in _held.Where(h => h.Key == driver || h.Value.Drive.Second == driver).Select(h => h.Key).ToList()) _held.Remove(held);
        }

        public override JsonArray ListActuators()
        {
            var list = new JsonArray();
            if (Mechanics == null) return list;
            foreach (var w in Mechanics.Wheels)
            {
                var d = DriveOf(w);
                var item = new JsonObject
                {
                    ["name"] = w.Mount.RefDes,
                    ["type"] = "wheel-motor",
                    ["role"] = w.Mount.Role,
                    ["driver"] = d?.First.Id,
                    ["two_way"] = d?.Second != null,
                    ["modes"] = J.Strs(d != null ? new[] { "duty", "speed", "release" } : new[] { "release" }),
                    ["commanded"] = d != null && DriverOverridden(d.First)
                };
                AddMotorState(item, w.Motor, d);
                item["detached"] = w.Detached;
                list.Add(item);
            }

            foreach (var p in Mechanics.Props)
            {
                var d = p.Motor != null ? DriveOf(p.Motor) : null;
                var item = new JsonObject
                {
                    ["name"] = p.Mount?.RefDes ?? "M" + (p.Index + 1),
                    ["type"] = "prop-motor",
                    ["index"] = p.Index,
                    ["driver"] = d?.First.Id,
                    ["two_way"] = d?.Second != null,
                    ["modes"] = J.Strs(new[] { "duty", "release" }),
                    ["commanded"] = d != null && DriverOverridden(d.First)
                };
                AddMotorState(item, p.Motor, d);
                item["broken"] = p.Broken;
                list.Add(item);
            }

            foreach (var d in Compiled!.Circuit.Devices.OfType<AveragedPwmDriver>())
                list.Add(new JsonObject { ["name"] = d.Id, ["type"] = "driver", ["modes"] = J.Strs(new[] { "duty", "release" }), ["commanded"] = DriverOverridden(d), ["duty"] = J.N(d.HighShare) });
            return list;
        }

        /// <summary>
        /// [vehicle-motor-state] A vehicle's motor as a bench meter reads it, as a world's motors already said: the driver's
        /// duty, the terminal voltage and current, the output shaft's speed, the winding's temperature and a stall. The
        /// wheel and propeller motors gave only their name and driver, so a script could not tell a stalled wheel from a
        /// spinning one, or why the rover drove at 0.29 m/s on half duty.
        /// </summary>
        private static void AddMotorState(JsonObject item, DcMotor? m, MotorDrive? d)
        {
            if (d != null) item["duty"] = J.N(d.Share);
            if (m == null) return;
            item["voltage_v"] = J.N(m.Voltage);
            item["current_a"] = J.N(m.Current);
            item["speed_rpm"] = J.N(m.OutputRpm);
            item["winding_c"] = J.N(m.Thermal.TemperatureC);
            item["jammed"] = m.Jammed;
        }

        /// <summary>
        /// [vehicle-motor-state] The spacing of the driven wheels' contact patches across the body, the track a
        /// differential drive turns about. drive.differential took the body's width: on the line follower 0.13 m where
        /// its wheels stand wider, so every asked turn rate came out slower than asked.
        /// </summary>
        private double? WheelTrack()
        {
            if (Mechanics == null) return null;
            var ys = Mechanics.Wheels.Where(w => w.Motor != null && !w.Detached).Select(w => w.Wheel.Mount.Y).ToList();
            if (ys.Count < 2) return null;
            double track = ys.Max() - ys.Min();
            return track > 1e-3 ? track : (double?)null;
        }

        /// <summary>[odom-wheels] The rover's wheel encoders: the motors' output shafts per side (a wheel that slips still turns them).</summary>
        public override WheelTravel? DriveWheelTravel(string objectId)
        {
            if (Mechanics == null || Mechanics.Kind != VehicleKind.Rover || !string.Equals(objectId, VehicleId, StringComparison.OrdinalIgnoreCase)) return null;
            var driven = Mechanics.Wheels.Where(w => w.Motor != null && !w.Detached).ToList();
            var lefts = driven.Where(w => w.Mount.Role.StartsWith("L", StringComparison.OrdinalIgnoreCase)).ToList();
            var rights = driven.Where(w => w.Mount.Role.StartsWith("R", StringComparison.OrdinalIgnoreCase)).ToList();
            if (lefts.Count == 0 || rights.Count == 0 || WheelTrack() is not { } track) return null;
            return new WheelTravel(lefts.Average(w => w.Motor!.OutputAngle), rights.Average(w => w.Motor!.OutputAngle),
                driven.Average(w => w.Wheel.Radius), track);
        }

        private MotorDrive ResolveDrive(string name)
        {
            var dev = Compiled?.Circuit.Devices.OfType<AveragedPwmDriver>().FirstOrDefault(d => string.Equals(d.Id, name, StringComparison.OrdinalIgnoreCase));
            if (dev != null) return new MotorDrive { First = dev };
            if (Mechanics != null)
            {
                var wheel = Mechanics.Wheels.FirstOrDefault(w => w.Motor != null && string.Equals(w.Mount.RefDes, name, StringComparison.OrdinalIgnoreCase));
                DcMotor? motor = wheel?.Motor ?? Mechanics.Props.FirstOrDefault(p => string.Equals(p.Mount?.RefDes ?? "M" + (p.Index + 1), name, StringComparison.OrdinalIgnoreCase))?.Motor;
                if (motor != null) return (wheel != null ? DriveOf(wheel) : DriveOf(motor)) ?? throw new ApiException(ApiException.Unsupported, name + ": no PWM driver drives this motor");
            }

            throw ApiException.Missing("actuator", name);
        }

        public override JsonObject SetActuator(string name, JsonObject p)
        {
            var drive = ResolveDrive(name);
            string mode = (J.Str(p, "mode") ?? "duty").ToLowerInvariant();
            var wheel = Mechanics?.Wheels.FirstOrDefault(w => string.Equals(w.Mount.RefDes, name, StringComparison.OrdinalIgnoreCase));
            if (mode == "speed" && wheel?.Motor != null)
            {
                double speed = J.ReqNum(p, "value");
                bool clipped = drive.Second == null && speed < 0;
                Hold(drive, wheel, speed);
                return new JsonObject { ["name"] = name, ["driver"] = drive.First.Id, ["speed"] = J.N(clipped ? 0 : speed), ["clipped"] = clipped };
            }
            if (mode == "release")
            {
                Release(drive);
                return new JsonObject { ["name"] = name, ["released"] = true };
            }

            if (mode != "duty") throw ApiException.BadParam("mode", "one of duty | release on a vehicle, on its wheel motors speed too");
            double duty = J.Num(p, "value") ?? J.ReqNum(p, "duty");
            LetGo(drive.First);
            return new JsonObject { ["name"] = name, ["driver"] = drive.First.Id, ["duty"] = J.N(SetShare(drive, duty)) };
        }

        public override void ReleaseActuator(string name) => Release(ResolveDrive(name));

        private void Release(MotorDrive drive)
        {
            ReleaseDriver(drive.First);
            if (drive.Second != null) ReleaseDriver(drive.Second);
        }

        /// <summary>[arac-hiz] A wheel motor held at a speed.</summary>
        private sealed class HeldSpeed
        {
            public DcMotor Motor = null!;
            public MotorDrive Drive = null!;
            public double Target, Share, At, Pace;
        }

        private readonly Dictionary<AveragedPwmDriver, HeldSpeed> _held = new Dictionary<AveragedPwmDriver, HeldSpeed>();

        /// <summary>
        /// [arac-hiz] Holds a wheel motor's output at <paramref name="speed"/> (rad/s) through its driver's duty, as a robot's
        /// speed loop does from its encoder. A one-way driver only drives: slower than it rolls, it lets it coast. [arac-geri] An H-bridge
        /// turns it backwards too. A second motor on the same outputs, whichever way round, follows the first.
        /// </summary>
        private void Hold(MotorDrive drive, WheelLink wheel, double speed)
        {
            if (DryRun) return;
            if (!_held.TryGetValue(drive.First, out var h) || !DriverOverridden(drive.First))
                _held[drive.First] = h = new HeldSpeed { Motor = wheel.Motor!, Drive = drive, Share = ShareNow(drive, wheel.Motor!), At = Mechanics!.Time, Pace = UsualSpeed / Math.Max(1e-3, wheel.Wheel.Radius) };
            h.Target = drive.Second == null ? Math.Max(0, speed) : speed * drive.Sign * h.Drive.Sign;
            if (h.Target == 0) h.Share = 0;
            SetShare(h.Drive, h.Share);
        }

        /// <summary>
        /// [koprunun-payi] The share a speed loop takes over at, so that the motor does not feel it: what stands on its leads, with what the
        /// bridge drops, of the supply. A bridge that lets its motor coast in the pauses turns it faster at the same share than one held.
        /// </summary>
        private double ShareNow(MotorDrive d, DcMotor m)
        {
            double supply = DriverOverridden(d.First) || Simulator == null ? 0 : Simulator.NodeVoltage(d.First.Input) - Simulator.NodeVoltage(d.First.Ground);
            if (supply < 0.5) return d.Share;
            double drop = m.Voltage * m.Current > 1e-3 ? (d.Second != null && d.First.DropsBothWays ? 2 : 1) * d.First.SaturationVoltage : 0;
            double volts = (d.First.Output == m.A ? 1 : -1) * (m.Voltage + Math.Sign(m.Voltage) * drop);
            return d.Second == null ? Math.Max(0, Math.Min(1, volts / supply)) : d.Sign * Math.Max(-1, Math.Min(1, volts / supply));
        }

        /// <summary>How fast the motor held turns its wheel (rad/s), + ahead; a one-way driver's, however fast it turns.</summary>
        private static double TurnsAt(HeldSpeed h)
        {
            double speed = h.Motor.OutputRpm * 2 * Math.PI / 60;
            return h.Drive.Second == null ? Math.Abs(speed) : (h.Drive.First.Output == h.Motor.A ? 1 : -1) * h.Drive.Sign * speed;
        }

        /// <summary>The top speed a small rover is taken to have where nothing says it (m/s).</summary>
        private const double UsualSpeed = 0.6;

        private void HoldSpeeds()
        {
            if (_held.Count == 0) return;
            foreach (var (driver, h) in _held.ToList())
            {
                if (!DriverOverridden(driver))
                {
                    LetGo(driver);
                    continue;
                }

                double dt = Mechanics!.Time - h.At;
                if (dt < 1e-3 * 0.999) continue;   // its speed changes with the mechanics' steps
                h.At = Mechanics.Time;
                if (h.Target == 0) continue;
                double off = (h.Target - TurnsAt(h)) / h.Pace, least = h.Drive.Second == null ? 0 : -1;
                double share = h.Share + off * dt / 0.1, duty = share + 1.5 * off;
                if (duty > least && duty < 1 || (duty >= 1 ? off < 0 : off > 0)) h.Share = Math.Max(least, Math.Min(1, share));   // at its end it does not wind up
                SetShare(h.Drive, Math.Max(least, Math.Min(1, duty)));
            }
        }

        public override JsonObject DriveDifferential(double v, double w, JsonObject p)
        {
            if (Mechanics == null || Mechanics.Kind != VehicleKind.Rover) throw new ApiException(ApiException.Unsupported, "Not a ground vehicle");
            var a = Mechanics.Assembly;
            double track = J.Num(p, "track", 1e-4, 1000) ?? WheelTrack() ?? a.Width;
            double? most = J.Num(p, "max_speed", 1e-3, 1e4);
            bool hold = DriveMode(p) == "speed" && most == null;   // [arac-hiz] the speed asked for, not a share of a guessed top one
            double vmax = most ?? UsualSpeed;
            var result = new JsonArray();
            int i = 0;
            bool oneWay = false;
            foreach (var wl in Mechanics.Wheels)
            {
                bool left = wl.Mount.Role.StartsWith("L", StringComparison.OrdinalIgnoreCase) || (string.IsNullOrEmpty(wl.Mount.Role) && i % 2 == 0);
                i++;
                var d = DriveOf(wl);
                if (d == null) continue;
                bool back = d.Second != null;
                oneWay |= !back;
                double side = left ? v - w * track / 2 : v + w * track / 2;
                if (hold)
                {
                    double speed = side / wl.Wheel.Radius;
                    Hold(d, wl, speed);
                    result.Add(new JsonObject
                    {
                        ["motor"] = wl.Mount.RefDes, ["side"] = left ? "left" : "right", ["driver"] = d.First.Id, ["wheel_speed"] = J.N(back ? speed : Math.Max(0, speed)), ["radius"] = J.N(wl.Wheel.Radius),
                        ["clipped"] = side < 0 && !back
                    });
                    continue;
                }

                double duty = Math.Max(back ? -1 : 0, Math.Min(1, side / vmax));
                LetGo(d.First);
                SetShare(d, duty);
                result.Add(new JsonObject
                {
                    ["motor"] = wl.Mount.RefDes, ["side"] = left ? "left" : "right", ["driver"] = d.First.Id, ["duty"] = J.N(duty),
                    ["clipped"] = back ? Math.Abs(side) > vmax : side < 0 || side > vmax
                });
            }

            if (result.Count == 0) throw new ApiException(ApiException.Unsupported, "No PWM driver drives the wheel motors");
            var driven = new JsonObject { ["track"] = J.N(track), ["wheels"] = result };
            if (oneWay) driven["note"] = "one-way drivers: no reverse";
            if (!hold) driven["max_speed"] = J.N(vmax);
            NoteUnused(driven, p, hold ? "a vehicle's driven wheels are held at the speeds v and w ask, all of them" : "a vehicle's drivers are set to a share of max_speed, all of them", "left", "right", "base", "wheel_radius", "max_torque", "supply");
            return driven;
        }

        // ================================================================ flight

        public FlightController Flight => Mechanics?.Flight ?? throw new ApiException(ApiException.Unsupported, "No flight controller");

        public JsonObject FlightStatus()
        {
            var m = Mechanics!;
            var fc = m.Flight;
            var o = new JsonObject
            {
                ["available"] = fc != null,
                ["altitude"] = J.N(m.Altitude),
                ["speed"] = J.N(m.Speed),
                ["distance"] = J.N(m.Distance),
                ["mass"] = J.N(m.TotalMass)
            };
            if (fc == null) return o;
            o["armed"] = fc.Armed;
            o["powered"] = fc.Powered;
            o["mode"] = fc.Mode == FlightMode.Angle ? "angle" : "altitude";
            o["throttle"] = J.N(fc.Throttle);
            o["roll_input"] = J.N(fc.RollInput);
            o["pitch_input"] = J.N(fc.PitchInput);
            o["yaw_input"] = J.N(fc.YawInput);
            o["target_altitude"] = J.N(fc.TargetAltitude);
            o["roll"] = J.N(fc.Roll);
            o["pitch"] = J.N(fc.Pitch);
            o["yaw"] = J.N(fc.Yaw);
            o["motor_commands"] = J.Arr(fc.Command);
            o["props_broken"] = m.Props.Count(p => p.Broken || p.ArmBroken);
            return o;
        }

        public JsonObject SetFlight(JsonObject p)
        {
            var fc = Flight;
            // [api-atomic] every value read and checked before the controller changes
            string? mode = J.Str(p, "mode");
            if (mode != null && !mode.Equals("angle", StringComparison.OrdinalIgnoreCase) && !mode.StartsWith("alt", StringComparison.OrdinalIgnoreCase))
                throw ApiException.BadParam("mode", "one of angle | altitude");
            double? throttle = J.Num(p, "throttle"), roll = J.Num(p, "roll"), pitch = J.Num(p, "pitch"), yaw = J.Num(p, "yaw");
            double? altitude = J.Num(p, "target_altitude", -1e5, 1e5);
            bool? armed = J.Has(p, "armed") ? J.Bool(p, "armed", false) : (bool?)null;
            if (DryRun) return FlightStatus();
            if (mode != null)
            {
                fc.Mode = mode.StartsWith("alt", StringComparison.OrdinalIgnoreCase) ? FlightMode.AltitudeHold : FlightMode.Angle;
                if (fc.Mode == FlightMode.AltitudeHold && altitude == null) fc.TargetAltitude = Math.Max(0, Mechanics!.Altitude);
            }

            // In altitude hold the throttle stick is a climb-rate command (0.5 = hold): centre it unless given.
            if (fc.Mode == FlightMode.AltitudeHold && (mode != null || armed == true) && throttle == null) fc.Throttle = 0.5;
            if (throttle is { } t) fc.Throttle = Math.Max(0, Math.Min(1, t));
            if (roll is { } r) fc.RollInput = Math.Max(-1, Math.Min(1, r));
            if (pitch is { } pi) fc.PitchInput = Math.Max(-1, Math.Min(1, pi));
            if (yaw is { } y) fc.YawInput = Math.Max(-1, Math.Min(1, y));
            if (altitude is { } alt) fc.TargetAltitude = Math.Max(0, alt);
            if (armed is { } arm)
            {
                if (arm && !fc.Armed && fc.Mode == FlightMode.AltitudeHold && altitude == null) fc.TargetAltitude = Math.Max(Mechanics!.Body.Position.Z, 0.6);
                fc.Armed = arm;
            }

            return FlightStatus();
        }

        // ================================================================ describe

        public override JsonObject Describe()
        {
            var m = Mechanics!;
            var a = m.Assembly;
            var objects = new JsonArray();
            foreach (var id in ObjectIds())
            {
                var o = new JsonObject { ["id"] = id, ["name"] = id == VehicleId ? Title : id, ["kind"] = id == VehicleId ? "vehicle" : id.Split(':')[0] };
                if (TryGetBody(id, out var s))
                {
                    o["position"] = J.V(s.Position);
                    o["orientation"] = J.Q(s.Orientation);
                }

                objects.Add(o);
            }

            var sensors = new JsonArray();
            foreach (var s in m.Sensors)
                sensors.Add(new JsonObject { ["refdes"] = s.Mount.RefDes, ["kind"] = s.Mount.Kind.ToString().ToLowerInvariant(), ["x"] = J.N(s.Mount.X), ["y"] = J.N(s.Mount.Y), ["yaw"] = J.N(s.Mount.Yaw) });
            return new JsonObject
            {
                ["kind"] = Kind,
                ["title"] = Title,
                ["vehicle"] = new JsonObject
                {
                    ["type"] = m.Kind == VehicleKind.Quadcopter ? "quadcopter" : "rover",
                    ["arena"] = m.Arena.Name,
                    ["mass"] = J.N(m.TotalMass),
                    ["length"] = J.N(a.Length),
                    ["width"] = J.N(a.Width),
                    ["wheel_radius"] = J.N(a.WheelRadius),
                    ["prop_diameter"] = J.N(a.PropDiameter),
                    ["arm_length"] = J.N(a.ArmLength),
                    ["wheels"] = m.Wheels.Count,
                    ["props"] = m.Props.Count,
                    ["flight_controller"] = m.Flight != null
                },
                ["objects"] = objects,
                ["mounted_sensors"] = sensors,
                ["boards"] = new JsonArray(Boards.Select(b => (JsonNode)RowOf(b)).ToArray()),
                ["actuators"] = ListActuators(),
                ["sensors"] = Sensors.List()
            };
        }
    }
}
