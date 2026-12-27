using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>Physical description of a world object, in its own frame (metres; origin = pose point).</summary>
    public sealed class WorldBodyGeometry
    {
        public Vec3 Min { get; set; }
        public Vec3 Max { get; set; }
        public double MassKg { get; set; } = 0.01;

        /// <summary>[badges] A stand-in: the part's own size and mass are not known, a generic box is used.</summary>
        public bool Assumed { get; set; }

        /// <summary>[parca-kutle] Its mass is known all the same (Sandbox/PartWeights); an assumed mass is a stand-in without it.</summary>
        public bool Weighed { get; set; }

        /// <summary>
        /// [cf-parca-boyutu] The body's own specific heat (J/kg·K) when its package says what it is made of (a resistor's
        /// ceramic under epoxy, a moulded IC, an aluminium can); NaN: its material's. The heat network takes it for a part
        /// whose material is still the ABS placeholder.
        /// </summary>
        public double SpecificHeat { get; set; } = double.NaN;

        /// <summary>
        /// [govde-zarf] The size of the package heat leaves through (m) where the body stands on its leads: they carry it a
        /// few millimetres up and shed next to nothing. Null: the body's own shape sheds it.
        /// </summary>
        public Vec3? HeatSize { get; set; }

        /// <summary>"box", "sphere", "cylinder-x/y/z" (rolls about that local axis), "hull" or "mesh".</summary>
        public string Shape { get; set; } = "box";

        public MeshModel? Mesh { get; set; }

        /// <summary>
        /// Shape "hull": points of the part's own 3D model (object frame, metres) whose convex hull is
        /// the rigid body, so a round motor rolls and a tapered wing is tapered instead of a bounding box.
        /// </summary>
        public List<Vec3>? Hull { get; set; }

        /// <summary>Moving output (servo horn, motor shaft): name, pivot and axis in the object frame.</summary>
        public string? PortName { get; set; }
        public Vec3 PortPivot { get; set; }
        public Vec3 PortAxis { get; set; } = Vec3.UnitZ;

        /// <summary>Ranging sensor (ultrasonic): where its beam leaves the part and which way it looks (object frame).</summary>
        public Vec3? SensorOrigin { get; set; }
        public Vec3 SensorAxis { get; set; } = Vec3.UnitX;
    }

    /// <summary>
    /// The mechanical side of a world: one rigid body per object (plus a small rotor body for every
    /// servo horn and motor shaft), joints for the user's mechanical connections, gravity, ground and
    /// collisions — all in one <see cref="PhysicsScene"/>. Actuators are coupled to the circuit both
    /// ways: servos read their pulse command and report their supply current; DC motors drive their
    /// shaft at the electrically computed speed and feel the shaft's load torque.
    /// </summary>
    public sealed partial class WorldPhysics // [phys] partial: cables as ropes, floor materials, sleeping in WorldPhysics.Cables.cs
    {
        private sealed class Item
        {
            public WorldObject Object = null!;
            public SceneBody Body = null!;

            /// <summary>Rotation from the object frame to the body frame (cylinders roll about the body z axis).</summary>
            public Quat ShapeTurn = Quat.Identity;

            public Vec3 Centre;

            /// <summary>[katman-dayanimi] Its sides along its own axes (m).</summary>
            public Vec3 Sides;

            /// <summary>[per-surec] Its number in the frames published (Sandbox/WorldPhysics.Frames.cs); -1 for none.</summary>
            public int FrameAt = -1;

            /// <summary>[interpolate] The body's pose before the last step (what drawing blends from).</summary>
            public Vec3 PrevPosition;

            public Quat PrevOrientation = Quat.Identity;
            public bool HasPrev;

            /// <summary>[interpolate] Unity's Rigidbody Interpolate: 0 none, 1 interpolate (the default), 2 extrapolate.</summary>
            public int Interpolation = 1;
            public SceneBody? Rotor;
            public List<SceneBody>? Broken;   // [canli-kirilma] the other pieces of a broken part (Sandbox/WorldPhysics.Fracture.cs)
            public List<Item>? Parts;   // [kirilma-sonuclari] and each of them as a part (Sandbox/WorldPhysics.Pieces.cs)
            public Vec3 InWhole;   // and where its middle was in the whole part, from the whole's
            public List<SceneBody>? Walls;   // [shell] Sandbox/WorldPhysics.Shells.cs

            // [flex] a flexible body's pieces from its -axis end (the first is Body), their lengths and the beam's axis (Sandbox/WorldPhysics.Flex.cs)
            public List<SceneBody>? Flex;

            /// <summary>[cok-oranli] Its own flexible pieces' fastest swing (rad/s), the least substep it may take, and whether it needs the fine one alone.</summary>
            public double FlexOmega, FlexFloor = 1;

            public bool FlexWide;

            /// <summary>[esnek-birlikte] Its first swing as a whole, free in the air (rad/s), when the solver takes its pieces together; 0: one after another.</summary>
            public double FlexFirst;
            public double[]? FlexLengths;
            public int FlexAxis;
            public FlexInfo? FlexInfo;   // [flex] stresses and yield (Sandbox/WorldPhysics.FlexState.cs)
            public double[]? FlexOffsets;   // [canli-mentese] each drawn piece's middle from its solid's, along the axis (null: the same)
            public List<LivingHinge>? Hinges;   // [canli-mentese] a part's living hinges (Sandbox/WorldPhysics.LivingHinge.cs)

            // [mesh-bolge] a model split by its flexible regions: its layout, which piece is Body, every piece's body in the
            // layout's order (Sandbox/WorldPhysics.MeshRegions.cs)
            public MeshRegionLayout? RegionLayout;
            public int RegionRoot;
            public List<SceneBody>? Pieces;

            /// <summary>[shared] Its body a stand-in box: nothing is known of the part's shape (its heat then the part's datasheet's).</summary>
            public bool StandIn;

            /// <summary>
            /// [modul-isi] A stand-in of which no one knows what its heat leaves by. A module on its own board is weighed, and as large as its model: its board
            /// holds its heat and sheds it from both its faces. Through the best of its resistors alone, a line sensor of 0.14 W read 75 °C.
            /// </summary>
            public bool HeatUnknown => StandIn && double.IsNaN(SpecificHeat);

            /// <summary>[govde-zarf] The package its heat leaves through, where its body stands on leads (m).</summary>
            public Vec3? HeatSize;

            /// <summary>[cf-parca-boyutu] Its body's specific heat as its package gives it (J/kg·K), NaN for its material's.</summary>
            public double SpecificHeat = double.NaN;

            /// <summary>[sabit-isi] What it weighs, its rotor with it (kg), held in place or not: a solid held in place has no mass of its own to ask, and one under a tenth of a gram is moved as that.</summary>
            public double Mass;
            public SceneJoint? RotorJoint;
            public KnobShaft? Knob;   // [pot-mil] (Sandbox/WorldPhysics.Knobs.cs)
            public double MotorStood;   // [rotor-satir] where the motor's model stood (rad/s at the shaft) when the bodies' step was set going
            public string? PortName;
            public Servo? Servo;
            public double WorkBooked, WorkLeft;   // [sonum-isi] J: the work of its horn or blades its heat has been told of, and what of it was more than it drew
            public ServoMotor? ServoMotor;
            public DcMotor? Motor;
            public StepperMotor? Stepper;   // [stepper]
            public string? ServoRef;
            public UltrasonicSensor? Sonar;
            public Vec3 SonarOrigin;
            public Vec3 SonarAxis;
            public double SonarRange = double.NaN;
            public Vec3 SonarHit, SonarWay;
            public LooseSurfaces? SonarLoose;
            public int SonarTurn;
        }

        private readonly Dictionary<string, Item> _items = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        private readonly WorldCircuit? _circuit;
        private double _pending;

        public PhysicsScene Scene { get; } = new PhysicsScene();

        /// <summary>
        /// [per-gpu] The GPU an analysis's run casts its sensors' many rays on (a 3D LiDAR's step), or null: the live world
        /// stays on the CPU, so its runs and recordings are the same on every machine.
        /// </summary>
        public SceneRaysGpu? Rays { get; set; }

        /// <summary>Wind, drag, force fields and user behaviours of the world (Sdk/WorldSdkRuntime.cs).</summary>
        public RobotTwin.CoreSim.Sdk.WorldSdkRuntime? Sdk { get; private set; }   // [sdk]

        /// <summary>Simulated mechanical time step (s).</summary>
        public double Step { get; set; } = 1e-3;

        /// <summary>
        /// [cok-oranli] Whether a new world's islands take their own substeps: a flexible body's island its fine one, the
        /// rest the scene's (off: every body the finest any of them needs, as before).
        /// </summary>
        public static bool MultiRateDefault { get; set; } = true;

        /// <summary>[api] Automation hook: called for every moving port (object id, its hinge) before the circuit drives it; return true when it was driven.</summary>
        public Func<string, SceneJoint, bool>? DriveOverride { get; set; }   // [api]

        private readonly Dictionary<string, double> _servoHold = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// [kin] A servo command (°, 0–180) that replaces the firmware's pulses, as a servo tester on the signal wire does;
        /// null gives the signal back. The servo still moves with its own motor, its speed and torque limits and its supply.
        /// </summary>
        public void HoldServo(string objectId, double? degrees)
        {
            if (degrees is { } d) _servoHold[objectId] = Math.Max(0, Math.Min(180, d));
            else _servoHold.Remove(objectId);
        }

        /// <summary>[kin] The servos whose command is held (object ids).</summary>
        public IReadOnlyCollection<string> HeldServos => _servoHold.Keys;

        private WorldPhysics(WorldCircuit? circuit)
        {
            _circuit = circuit;
        }

        public static WorldPhysics Build(WorldDocument world, Func<WorldObject, WorldBodyGeometry> geometry, WorldCircuit? circuit, LiquidQuality? liquid = null)
        {
            world = world.ForRun();   // [active] [empty] a switched-off object is not in the run
            Analysis.Fem.UserMaterials.Use(world.Materials);   // [malzeme-editor] the project's own materials, as they are now
            var p = new WorldPhysics(circuit) { _world = world };
            if (world.HmiAlarms is { Count: > 0 } alarms) p.WatchPanelAlarms(alarms.Select(a => a.Told()).ToList());   // [panel-pencere] Sandbox/WorldPhysics.Alarms.cs
            var env = world.Environment;
            p.Scene.Gravity = new Vec3(0, 0, -env.RunGravity);   // [robust] Sandbox/WorldPhysics.Inputs.cs
            if (env.RunGravity != env.Gravity) p.Issue($"Yerçekimi geçersiz ({Shown(env.Gravity)} m/s²); {Shown(env.RunGravity)} m/s² alındı.",
                $"The gravity is not valid ({Shown(env.Gravity)} m/s²); {Shown(env.RunGravity)} m/s² is used");
            p.Scene.GroundEnabled = true;
            p.SetAir(world);   // [hava-basinci] before what breathes it (Sandbox/WorldPhysics.Thermal.cs)
            // Assemblies are chains of welded parts: more solver passes keep them rigid.
            p.Scene.Iterations = 16;
            p.Scene.RelaxIterations = 4;
            // Small light parts see large accelerations on ordinary touches; report real knocks only.
            p.Scene.ImpactReportG = 87;   // of the blow's peak
            p.ConfigureGround(env); // [phys] material-pair floor friction scaled to the tyre grip μ, regions, sleeping
            p.BuildRoom(env);   // [oda-duvari] the walls round the floor and the obstacles on it (Sandbox/WorldPhysics.Room.cs)
            p.TellUnknownMaterials(world);   // [b41-montaj-eksiksiz] Sandbox/WorldPhysics.Inputs.cs
            p.ConfigureTerrain(world); // [terrain] sculpted ground, painted layers
            var shapes = SplitHollowAhead(world, geometry);   // [kapali-ag]
            foreach (var o in world.Objects)
            {
                if (IsLiquid(o)) continue;   // [liquid] particles, built once every solid stands (Sandbox/WorldPhysics.Liquids.cs)
                if (IsTrigger(o)) continue;   // [trigger] a zone, not a body (Sandbox/WorldPhysics.Triggers.cs)
                if (IsOpenWater(o)) continue;   // [f-acik-su] a basin, not a body (Sandbox/WorldPhysics.Water.cs)
                if (IsCloth(o))
                {
                    p._clothPending.Add((o, geometry(o)));   // [kumas-zar] a sheet of particles (Sandbox/WorldPhysics.Cloth.cs)
                    continue;
                }

                if (!p.TryAddProp(o)) p.AddObject(o, shapes.TryGetValue(o, out var made) ? made : geometry(o)); // [terrain] static props collide piecewise
            }
            p.BuildMachines(world);   // [arm] robot arms, tools, conveyors, light curtains
            p.BuildCloths();   // [kumas-zar] before the joints: one may hold a cloth
            p.BuildWaters(world.Objects, geometry);   // [f-acik-su] open water: pools, lakes, the sea
            foreach (var j in world.Joints) p.AddJoint(world, j);
            p.CoupleMimics(world);   // [urdf] mimic joints follow their masters
            p.CoupleJoints(world);   // [couple] gears, belts, lead screws (Sandbox/WorldPhysics.Couplings.cs)
            p.BuildRopes(world);   // [dr-ip-makara] ropes round pulleys, drums and pegs (Sandbox/WorldPhysics.Ropes.cs)
            p.ApplyFrictionPairs(world);   // [surtunme-ayrinti] the world's own contact pairs (Sandbox/WorldPhysics.Friction.cs)
            p.FinishReady(world);   // [objs] propellers on shafts, light rotors
            p.OutOfTheFloor();   // [kablo-baslangic] free parts placed into the floor set on it (Sandbox/WorldPhysics.Floor.cs)
            p.BuildFans(world);   // [cf-aktuator] cased fans blow through their faces (Sandbox/WorldPhysics.Fans.cs)
            p.Liquid = liquid ?? LiquidQuality.Live;
            p.BuildLiquids(world, geometry);   // [liquid] water, oil, honey … as particles (Sandbox/WorldPhysics.Liquids.cs)
            p.BuildValves(world);   // [cf-aktuator] solenoid valves: their seats hold the liquids or let them through (Sandbox/WorldPhysics.Valves.cs)
            p.BuildPumps(world);   // [cf-aktuator] liquid pumps and their hoses (Sandbox/WorldPhysics.Pumps.cs)
            p.BuildLiquidSources(world);   // [fir-sivi] a tap, a hose, a leak (Sandbox/WorldPhysics.Sources.cs)
            p.FilterAssemblyCollisions(); // only parts within two joints of each other skip collisions (WorldPhysics.Overlap.cs)
            p.QuietAssemblies(world);   // [montaj-ici] and none of an assembly told not to collide with itself
            p.ApplyLayers(world);   // [layers] Unity's layer collision matrix (Sandbox/WorldLayers.cs)
            p.ScrewLids();   // [shell] lids seated on their shell's rim are screwed down (Sandbox/WorldPhysics.Shells.cs)
            p.Sdk = RobotTwin.CoreSim.Sdk.WorldSdkRuntime.Attach(world, p, circuit);   // [sdk] environment, force fields, behaviours
            p.BuildWings();   // [aero] lifting surfaces replace the generic drag the environment just gave every body (Sandbox/WorldPhysics.Wings.cs)
            p.ShieldEnclosedDrag();   // [drag] parts inside a closed shell are out of the airflow (Sandbox/WorldPhysics.Drag.cs)
            p.BuildAir3D();   // [d3-8] parts flying in their own 3D air, both ways (Sandbox/WorldPhysics.Air3D.cs)
            p.BuildPlates();   // [d20-1] a free thin plate falls as a plate does (Sandbox/WorldPhysics.Plates.cs)
            p.ApplyLaunches(world);   // [aero] hand-launched aircraft
            p.BuildThermal(world);   // [thermal] part temperatures, softening, melting (Sandbox/WorldPhysics.Thermal.cs)
            p.BuildObjects();   // [hf-ortak-nesne] each object one shared record: identity, body, material, temperature (Sandbox/WorldPhysics.Objects.cs)
            p.KeepCableEnds(world);   // [hf-cizge] the cables' ends for the interaction graph (Sandbox/WorldPhysics.Graph.cs)
            p.UpdateInteractions(false);   // [hf-cizge] the graph as built: its first changes are the run's own
            p.LinkModel = LinkModel.Default;   // [hf-baglanti] the model shipped with the app, checked against the engine by the links operator
            p.BuildWork();   // [hf-derleyici] each operator's condition: one with nothing to apply to is skipped (Sandbox/WorldPhysics.Plan.cs)
            p.BuildEntries();   // [hf-derleyici] each operator's work and what follows it, run in the plan's order (Sandbox/WorldPhysics.Run.cs)
            p.ExpandSolids();   // [d5-5] parts at their starting temperatures' sizes, from the first step
            p.SeizeFits();   // [d20-17] and a shaft already grown into its bush held from it
            p.BuildHeatSources();   // [fir-isi] a body's own heater or thermostat (Sandbox/WorldPhysics.Sources.cs)
            p.BuildGas(world);   // [gas] pressure vessels, propellant grains, nozzles, water (Sandbox/WorldPhysics.Gas.cs)
            p.BuildChutes();   // [launch] recovery parachutes (Sandbox/WorldPhysics.Launch.cs)
            p.Scene.MultiRate = MultiRateDefault;   // [cok-oranli] islands at their own substeps (Mechanics/PhysicsScene.MultiRate.cs)
            p.Scene.StepMode = env.AdaptiveStep ? StepMode.Adaptive : StepMode.Fixed;   // [adaptif-adim] Mechanics/PhysicsScene.Adaptive.cs
            p.Scene.Tolerance = env.RunStepTolerance;
            p.BuildMagnets(world);   // [cf-manyetik] magnets and coils pull steel (Sandbox/WorldPhysics.Magnets.cs)
            p.BuildInduction();   // [em-induksiyon] coils' induced voltages and couplings, eddy currents in tubes (Sandbox/WorldPhysics.Induction.cs)
            p.BuildConstantForces();   // [cforce] Unity's Constant Force (Sandbox/WorldPhysics.ConstantForce.cs)
            p.AnySlender();   // [esneme-sekme] the first step's contacts are kept for it as well
            p.Fracture = world.Environment.Fracture;   // [canli-kirilma] Sandbox/WorldPhysics.Fracture.cs
            p.SetTimedLoads(world.Loads);   // [yuk-cizelgesi] Sandbox/WorldPhysics.TimedLoads.cs
            p.BuildTriggers(world, geometry);   // [trigger] Unity's trigger zones
            p.ApplyTransmittance();   // [d20-9] a part's own clarity (Mechanics/PhysicsScene.Optics.cs)
            p.FlexSubstep(false);   // [cok-oranli] the flexible pieces' own substeps, now that every piece is built
            return p;
        }

        /// <summary>[d20-9] A part's "transmittance" setting (0 opaque … 1 clear) on all its solids; without it, its material's.</summary>
        private void ApplyTransmittance()
        {
            foreach (var it in _items.Values)
            {
                if (!it.Object.Parameters.TryGetValue("transmittance", out var text) ||
                    !double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double t) || !double.IsFinite(t)) continue;
                foreach (var b in SolidsOf(it)) b.Transmittance = Math.Max(0, Math.Min(1, t));
            }

            // [d11-7] a part's "reflectance": a mirror's share of the light it turns
            foreach (var it in _items.Values)
            {
                if (!it.Object.Parameters.TryGetValue("reflectance", out var text) ||
                    !double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double r) || !double.IsFinite(r)) continue;
                foreach (var b in SolidsOf(it)) b.Reflectance = Math.Max(0, Math.Min(1, r));
            }
        }

        /// <summary>[hf-ortak-nesne] An object's one material, every table's reading of it in one place (Sandbox/ObjectMaterial.cs).</summary>
        private static ObjectMaterial MaterialOf(WorldObject o) => new ObjectMaterial(o.Material);

        /// <summary>
        /// [kapali-ag] The convex pieces of the world's closed models, found side by side before any body is made (each body
        /// then takes its own from the cache): one after the other, a car's eleven closed body panels took 24 s to open. The
        /// geometry of each model, asked for once.
        /// </summary>
        private static Dictionary<WorldObject, WorldBodyGeometry> SplitHollowAhead(WorldDocument world, Func<WorldObject, WorldBodyGeometry> geometry)
        {
            var shapes = new Dictionary<WorldObject, WorldBodyGeometry>();
            var work = new List<(MeshModel Mesh, double Tolerance, int Pieces)>();
            foreach (var o in world.Objects)
            {
                if (o.Mesh == null || IsLiquid(o) || IsTrigger(o) || IsOpenWater(o) || IsCloth(o) || IsShell(o) || IsFlexible(o) || HasFlexRegions(o)) continue;
                var g = geometry(o);
                shapes[o] = g;
                if (g.Shape != "mesh" || g.Mesh == null) continue;
                if (CollisionShapeOf(o) is "none" or "hull" or "box") continue;   // [carpisma-sekli] no pieces asked for: none cut
                work.Add((g.Mesh, Within(o, "collision.tolerance", 100 * ConvexDecomposition.DefaultTolerance) / 100,
                    (int)Within(o, "collision.pieces", ConvexDecomposition.DefaultMaxPieces)));
            }

            if (work.Count > 1)
                System.Threading.Tasks.Parallel.ForEach(work, w => ConvexDecomposition.Decompose(w.Mesh, w.Tolerance, w.Pieces));
            return shapes;
        }

        private void AddObject(WorldObject o, WorldBodyGeometry g)
        {
            if (IsCoil(o)) g = CoilGeometry(o);   // [sargi-govde] whatever its model is drawn as, a winding has its bore
            var size = g.Max - g.Min;
            size = new Vec3(Math.Max(size.X, 0.002), Math.Max(size.Y, 0.002), Math.Max(size.Z, 0.001));
            size = SaneSize(o, size);   // [robust] not a number, or larger than a part can be (Sandbox/WorldPhysics.Inputs.cs)
            var centre = (g.Min + g.Max) * 0.5;
            if (!Finite(centre)) centre = Vec3.Zero;
            double mass = SaneMass(o, size, g.MassKg, out double weighs);
            // [mil-kutle] What turns is a part of the part: up to ten grams, heavy enough not to starve the joint solver between a
            // motor and a wheel, taken from the rest. It stood beside it, and a servo of nine grams weighed nineteen.
            double hub = 0;
            if (g.PortName != null) mass -= hub = Math.Min(0.01, 0.3 * mass);
            string material = MaterialOf(o).Surface;
            var it = new Item { Object = o, Centre = centre, Sides = size, StandIn = g.Assumed, SpecificHeat = g.SpecificHeat, HeatSize = g.HeatSize, Mass = weighs };
            var regions = RegionsFor(o, g);   // [mesh-bolge]
            SceneBody body;
            switch (g.Shape)
            {
                case var _ when IsShell(o):   // [shell] hollow body: floor here, walls below
                    body = ShellFloor(o, size, centre, mass, material, it);
                    break;
                case var _ when IsFlexible(o):   // [flex] a beam of pieces: the first here, the rest below
                    body = FlexRoot(o, size, centre, mass, material, it);
                    break;
                case var _ when IsHinged(o):   // [canli-mentese] pieces joined by living hinges: the first here, the rest below
                    body = HingeRoot(o, size, centre, mass, material, it);
                    break;
                case var _ when IsWing(o):   // [kanat-govde] its own solid, a panel each side
                    body = WingBody(o, mass, material);
                    it.Centre = body.ModelOffset;
                    break;
                case "omni-y" or "mecanum-y" or "caster" or "prop-z":   // [objs]
                    body = ReadyBody(o, g, size, mass, it);
                    break;
                case "sphere":
                    body = SceneBody.Sphere(o.Id, Math.Max(size.X, Math.Max(size.Y, size.Z)) / 2, mass, default, material);
                    break;
                case "cylinder-y":
                    // Body z = object y: a wheel on a sideways axle.
                    body = SceneBody.Cylinder(o.Id, Math.Max(size.X, size.Z) / 2, size.Y, mass, default, material);
                    it.ShapeTurn = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                    break;
                case "cylinder-x":
                    body = SceneBody.Cylinder(o.Id, Math.Max(size.Y, size.Z) / 2, size.X, mass, default, material);
                    it.ShapeTurn = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);
                    break;
                case "cylinder-z":
                    body = SceneBody.Cylinder(o.Id, Math.Max(size.X, size.Y) / 2, size.Z, mass, default, material);
                    break;
                case "mesh" when regions != null:   // [mesh-bolge] split by its flexible regions: the largest piece here, the rest below
                    body = RegionRoot(o, regions, mass, material, it);
                    break;
                case "mesh" when g.Mesh != null:
                    // hollow models hold things; [dr-evolvent] "collision.tolerance" (the hull volume a piece may add, % of the
                    // solid) and "collision.pieces" (most pieces) set how finely: an extruded outline is cut exactly anyway
                    // [carpisma-sekli] told otherwise ("collision.shape"), its hull alone or its bounding box: nothing is cut
                    string told = CollisionShapeOf(o);
                    body = SceneBody.FromMesh(o.Id, g.Mesh, null, mass, material, concave: told is "" or "pieces",
                        tolerance: Within(o, "collision.tolerance", 100 * ConvexDecomposition.DefaultTolerance) / 100,
                        maxPieces: (int)Within(o, "collision.pieces", ConvexDecomposition.DefaultMaxPieces), box: told == "box");
                    it.Centre = body.ModelOffset;
                    break;
                case "hull" when HullBody(o.Id, g.Hull, mass, material) is { } hull:
                    body = hull;
                    it.Centre = body.ModelOffset;
                    break;
                default:
                    body = SceneBody.Box(o.Id, size, mass, default, material);
                    break;
            }

            if (o.Kind == WorldObjectKind.Board) Balance(it, body);   // [kart-agirlik] Sandbox/WorldPhysics.Mounts.cs
            if (CollisionShapeOf(o) == "none") body.Collides = false;   // [carpisma-sekli] it meets nothing: carried by what holds it
            if (g.Shape is "cylinder-z" or "cylinder-x" or "cylinder-y" && Param(o, "tube.wall", 0) > 0) _bores[o.Id] = MakeTube(body, Param(o, "tube.wall", 0), Param(o, "tube.bottom", 0));   // [tube]
            else if (IsCoil(o)) _bores[o.Id] = MakeTube(body, CoilWall(o));   // [em-induksiyon] a winding's bore

            if (g.SensorOrigin is { } so && _circuit?.ComponentRef(o.Id) is { } sref)
            {
                it.Sonar = _circuit.Compiled.DevicesOf(sref).OfType<UltrasonicSensor>().FirstOrDefault();
                it.SonarOrigin = so;
                it.SonarAxis = g.SensorAxis.Normalized();
            }

            // [rigidbody] Unity's centre of mass and inertia set by hand ("rb.com": the part's frame, m; "rb.inertia": kg·m² about
            // the part's axes through that centre, with "rb.inertia.products"): a battery low in a chassis, a counterweight, a
            // part's measured values, a robot description's
            if (!IsShell(o) && ParamText(o, RigidbodyCentreKey) is { } comText && TryVector(comText, out var com))
            {
                body.ShiftCentreOfMass(it.ShapeTurn.Conjugate.Rotate(com - it.Centre));
                it.Centre = com;
            }

            if (GivenInertia(o) is { } given)
            {
                body.Inertia = given.Moments;
                body.PrincipalAxes = it.ShapeTurn.Conjugate * given.Axes;   // the part's axes in the body's frame
            }

            var q = SaneTurn(o);
            body.Orientation = q * it.ShapeTurn;
            body.Position = SanePlace(o) + q.Rotate(it.Centre);
            // [rigidbody] Unity's Is Kinematic: moved only by its own velocity (a behaviour's), pushing what it meets
            bool kinematic = !o.IsStatic && Param(o, KinematicKey, 0) > 0;
            body.IsStatic = o.IsStatic || kinematic;
            body.IsKinematic = kinematic;
            if (kinematic)
            {
                body.Velocity = ParamVec(o, KinematicVelocityKey);   // world axes, m/s
                body.AngularVelocity = ParamVec(o, KinematicSpinKey) * (Math.PI / 180);   // world axes, °/s
            }

            // [rigidbody] Unity's damping and frozen axes, from the part's parameters
            it.Interpolation = (o.Parameters.TryGetValue(InterpolationKey, out var interp) ? interp : null) switch { "none" => 0, "extrapolate" => 2, _ => 1 };   // [interpolate]
            body.LinearDamping = Within(o, "rb.damping", 0);
            body.AngularDamping = Within(o, "rb.angdamping", 0);
            body.LockPosition = AxisMask(o, "rb.lockpos");
            body.LockRotation = AxisMask(o, "rb.lockrot");
            body.Tag = o;
            Scene.AddBody(body);
            it.Body = body;
            if (IsShell(o)) AddShellWalls(it, size, mass, material);   // [shell]
            if (IsFlexible(o))
            {
                AddFlexPieces(it, size, mass, material);   // [flex]
                foreach (var piece in it.Flex ?? new List<SceneBody>()) piece.WholeMass = mass;   // [d20-1] its blows against its whole weight
            }
            else if (IsHinged(o))
            {
                AddHingePieces(it, size, mass, material);   // [canli-mentese]
                foreach (var piece in it.Flex ?? new List<SceneBody>()) piece.WholeMass = mass;
            }
            else if (it.RegionLayout != null)
            {
                AddRegionPieces(it, mass, material);   // [mesh-bolge]
                foreach (var piece in it.Pieces ?? new List<SceneBody>()) piece.WholeMass = mass;
            }

            // A moving output becomes its own small rotor on a hinge.
            if (g.PortName != null)
            {
                var axis = q.Rotate(g.PortAxis).Normalized();
                var pivot = o.Pose.ToWorld(g.PortPivot);
                var rotor = SceneBody.Cylinder(o.Id + ":" + g.PortName, 0.006, 0.006, hub, pivot, "abs");
                rotor.Orientation = FromTo(Vec3.UnitZ, axis);
                Scene.AddBody(rotor);
                var hinge = Scene.AddJoint(JointKind.Hinge, body, rotor, pivot, axis, o.Id + ":" + g.PortName);
                it.Rotor = rotor;
                it.RotorJoint = hinge;
                it.PortName = g.PortName;
            }

            // Actuators from the circuit.
            if (_circuit != null && o.Kind == WorldObjectKind.Component && _circuit.ComponentRef(o.Id) is { } r)
            {
                foreach (var d in _circuit.Compiled.DevicesOf(r))
                {
                    if (d is Servo s && it.RotorJoint != null)
                    {
                        it.Servo = s;
                        it.ServoRef = r;
                        o.Parameters.TryGetValue("model", out var model);
                        it.ServoMotor = ServoMotor.ForModel(model ?? o.PresetId);
                        it.ServoMotor.Backlash = Within(o, "backlash", 0) * Math.PI / 180;   // [eklem-boslugu] its gears' play (°)
                        s.MechanicallyDriven = true;
                    }
                    else if (d is DcMotor m && it.RotorJoint != null)
                    {
                        it.Motor = m;
                    }
                    else if (it.RotorJoint != null && KnobShaft.Of(it.PortName, d) is { } knob)
                    {
                        it.Knob = knob;   // [pot-mil]
                        knob.Hold(it.RotorJoint);
                    }
                    else if (d is StepperMotor st && it.RotorJoint != null)
                    {
                        // [stepper] The rotor is this body: the motor's torque turns it, its angle and speed go back to the
                        // circuit, and it has the rotor's own inertia (54 g·cm² for a 17HS4401).
                        it.Stepper = st;
                        st.MechanicallyDriven = st.Swings = true;
                        it.RotorJoint.SpringDamping = st.ViscousFriction;   // [adim-durma] its bearings' drag, growing with speed: it was left out, and a rotor let go ran a third longer
                        if (it.Rotor != null) it.Rotor.Inertia = new Vec3(Math.Max(it.Rotor.Inertia.X, st.Inertia / 2), Math.Max(it.Rotor.Inertia.Y, st.Inertia / 2), st.Inertia);
                    }
                }
            }

            _items[o.Id] = it;
            RegisterReady(o, it);   // [objs]
        }

        /// <summary>
        /// Rigid body whose collision shape is the convex hull of <paramref name="points"/> (object frame),
        /// mass spread uniformly through it; null when the points span no volume.
        /// </summary>
        public static SceneBody? HullBody(string id, IReadOnlyList<Vec3>? points, double mass, string material)
        {
            if (points == null || points.Count < 4) return null;
            var hull = ConvexHull.Compute(points);
            if (hull.IsDegenerate || hull.Vertices.Count < 4) return null;
            try
            {
                // Round parts need enough contact points to roll smoothly rather than as a coarse polygon.
                return SceneBody.FromMesh(id, hull.ToMesh(), null, mass, material, default, 64);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>Parts joined into one assembly do not collide with each other (their shapes are approximate boxes).</summary>
        /// <summary>[layers] Each part's bodies on its layer, and the world's matrix on the scene.</summary>
        private void ApplyLayers(WorldDocument world)
        {
            if (world.LayerIgnores == null || world.LayerIgnores.Count == 0) return;   // everything meets everything
            var masks = WorldLayers.Masks(world);
            Array.Copy(masks, Scene.LayerMasks, masks.Length);
            foreach (var it in _items.Values)
            {
                int layer = WorldLayers.LayerOf(it.Object);
                if (layer == 0 || it.Body == null) continue;
                it.Body.CollisionLayer = layer;
                if (it.Rotor != null) it.Rotor.CollisionLayer = layer;
                if (it.Walls != null) foreach (var w in it.Walls) w.CollisionLayer = layer;
            }
        }

        private void IgnoreSelfCollisions()
        {
            var bodies = Scene.Bodies.ToList();
            var index = bodies.Select((b, i) => (b, i)).ToDictionary(x => x.b, x => x.i);
            var parent = Enumerable.Range(0, bodies.Count).ToArray();
            int Find(int x)
            {
                while (parent[x] != x) x = parent[x] = parent[parent[x]];
                return x;
            }

            foreach (var j in Scene.Joints)
            {
                if (j.B == null || !index.TryGetValue(j.A, out int a) || !index.TryGetValue(j.B, out int b)) continue;
                parent[Find(a)] = Find(b);
            }

            foreach (var group in Enumerable.Range(0, bodies.Count).GroupBy(Find).Where(g => g.Count() > 1))
            {
                var members = group.ToList();
                for (int x = 0; x < members.Count; x++)
                {
                    for (int y = x + 1; y < members.Count; y++) Scene.NoCollide.Add((bodies[members[x]], bodies[members[y]]));
                }
            }
        }

        private void AddJoint(WorldDocument world, WorldJoint j)
        {
            if (ClothJoint(j)) return;   // [kumas-zar] it holds a cloth's particles
            if (!_items.TryGetValue(j.ObjectA, out var child)) return;
            if (j.ObjectB != null && !_items.ContainsKey(j.ObjectB) && world.Find(j.ObjectB) is { } zone && IsTrigger(zone)) return;   // [trigger] a zone holds nothing: what hangs on it stands free
            SceneBody? parent = null;
            if (j.ObjectB != null && _items.TryGetValue(j.ObjectB, out var p))
            {
                parent = !string.IsNullOrEmpty(j.PortB) && p.PortName == j.PortB && p.Rotor != null ? p.Rotor : p.Body;
            }

            var anchor = j.AnchorX == 0 && j.AnchorY == 0 && j.AnchorZ == 0 ? child.Body.Position : new Vec3(j.AnchorX, j.AnchorY, j.AnchorZ);
            if (!Finite(anchor))
            {
                // [robust] a NaN anchor made both parts' motion NaN, and everything joined to them
                Issue($"{j.Id}: eklemin noktası geçersiz; parçanın merkezi alındı.",
                    $"{j.Id}: the joint's point is not valid; the part's centre is used");
                anchor = child.Body.Position;
            }

            // [kopma-torku] the torque that parts a fixed joint is taken where the two meet: about the held part's own middle its
            // weight would never bend the joint, however far it stood out
            if (j.Kind == WorldJointKind.Fixed && j.BreakTorque > 0 && parent != null && j.AnchorX == 0 && j.AnchorY == 0 && j.AnchorZ == 0 && BodyLoads.Meeting(child.Body, parent) is { } meet)
                anchor = child.Body.ToWorld(meet);

            // [flex] a joint on a flexible body holds the piece at its anchor (a mass hung at the tip pulls the tip)
            var childBody = PieceNear(child, anchor);
            if (parent != null && j.ObjectB != null && _items.TryGetValue(j.ObjectB, out var pf) && parent == pf.Body) parent = PieceNear(pf, anchor);
            var axis = new Vec3(j.AxisX, j.AxisY, j.AxisZ);
            if (!Finite(axis))
            {
                Issue($"{j.Id}: eklemin ekseni geçersiz; düşey eksen alındı.",
                    $"{j.Id}: the joint's axis is not valid; the vertical is used");
                axis = Vec3.UnitZ;
            }

            if (axis.Length < 1e-9) axis = Vec3.UnitZ;
            var kind = j.Kind switch
            {
                WorldJointKind.Hinge => JointKind.Hinge,
                WorldJointKind.Slider => JointKind.Slider,
                WorldJointKind.Character or WorldJointKind.Configurable => JointKind.Configurable,   // [d6]
                _ => JointKind.Fixed
            };
            Item? po = null;
            if (j.ObjectB != null) _items.TryGetValue(j.ObjectB, out po);
            if (po?.RotorJoint == null || po.RotorJoint.ChildBody != parent)   // [mil-kure] what a shaft carries turns with it
                kind = CasterKind(kind, child, parent, po?.Object); // [phys] a ball held in a socket rolls freely
            if (kind == JointKind.Ball && j.Kind == WorldJointKind.Fixed) anchor = child.Body.Position;   // its socket holds it by its middle (an anchor left beside it by an old move would swing it)
            // Parent first so Angle measures the child.
            var joint = parent != null ? Scene.AddJoint(kind, parent, childBody, anchor, axis.Normalized(), j.Id) : Scene.AddJoint(kind, childBody, null, anchor, axis.Normalized(), j.Id);
            bool turns = kind is JointKind.Hinge or JointKind.Configurable;   // [d6] a twist is kept in degrees like a hinge's angle
            if (j.Lower.HasValue) joint.Lower = turns ? j.Lower.Value * Math.PI / 180 : j.Lower.Value;
            if (j.Upper.HasValue) joint.Upper = turns ? j.Upper.Value * Math.PI / 180 : j.Upper.Value;
            if (kind == JointKind.Configurable) SixAxis(j, joint);   // [d6] Sandbox/WorldPhysics.Configurable.cs
            if (j.Friction > 0 && kind is (JointKind.Hinge or JointKind.Slider)) joint.Friction = j.Friction;   // [phys] bushing / bearing friction
            AddSpring(j, joint);   // [spring] torsion / coil spring and damper (Sandbox/WorldPhysics.Springs.cs)
            if (kind is JointKind.Hinge or JointKind.Slider) joint.LoadFriction = Bearings.LoadFriction(j);   // [bearing] Sandbox/Bearings.cs
            if (kind == JointKind.Hinge && Bearings.Find(j.Bearing) is { Linear: false, Mu: >= 0.01 }) _fitJoints.Add((j, joint));   // [d20-17] a shaft in a bush
            if (kind == JointKind.Hinge) KeepBearingLife(world, j, joint);   // [rulman-asinma] Sandbox/WorldPhysics.Life.cs
            if (kind == JointKind.Slider) KeepLinearBearingLife(world, j, joint);
            if (j.BreakForce > 0) joint.BreakForce = j.BreakForce;
            else if (kind == JointKind.Fixed && j.Fastening.Length > 0)
            {
                // [fasten] screws by count, adhesives by strength over the bonded area (Sandbox/Fastening.cs)
                var spec = Fastening.For(j.Fastening);
                double area = Math.Min(FaceOf(child.Body), parent != null ? FaceOf(parent) : double.MaxValue);
                double force = spec.BreakForce(area);
                if (force > 0)
                {
                    var held = new Fastened { Joint = joint, Spec = spec, Force = force, A = j.ObjectA, B = j.ObjectB };
                    if (spec.Sticks && Glue(held)) force = held.Force;   // [yapisma] Sandbox/WorldPhysics.Bonds.cs
                    joint.BreakForce = force;
                    _fastened.Add(held);
                    if (spec.Id == "vida-somun") KeepBoltLife(j, joint, child.Body, parent);   // [on-yuk] Sandbox/WorldPhysics.Life.cs
                }
            }

            if (j.BreakTorque > 0) joint.BreakTorque = j.BreakTorque;   // [break]
            joint.CollideConnected = j.CollideConnected;   // [collide] its two parts collide (Sandbox/WorldPhysics.Overlap.cs)

            // [weld] A fixed joint that cannot break is a rigid bond: both parts are solved as one rigid body.
            joint.Weld = kind == JointKind.Fixed && double.IsPositiveInfinity(joint.BreakForce) && double.IsPositiveInfinity(joint.BreakTorque);
            if (j.Driven && kind != JointKind.Fixed) AddDrive(j, joint, kind == JointKind.Hinge);
        }

        // ================================================================ [drive] motors on hinges and sliders

        /// <summary>A motor on a world joint: its target in the joint's own units (rad or m; rad/s or m/s for a speed drive).</summary>
        private sealed class JointMotor
        {
            public SceneJoint Joint = null!;
            public bool Hinge, Speed;
            public double Target, MaxSpeed;
            public SceneJoint? Master;   // [urdf] a mimic joint: Target = Factor × Master + Offset
            public double Factor = 1, Offset;
        }

        /// <summary>[urdf] Mimic joints get their master's scene joint once every joint is built.</summary>
        private void CoupleMimics(WorldDocument world)
        {
            foreach (var j in world.Joints.Where(j => j.MimicOf != null))
            {
                if (!_motors.TryGetValue(j.Id, out var m) || m.Speed) continue;
                m.Master = Scene.Joints.FirstOrDefault(s => s.Id == j.MimicOf);
                m.Factor = j.MimicFactor ?? 1;
                m.Offset = j.MimicOffset;
            }
        }

        private readonly Dictionary<string, JointMotor> _motors = new Dictionary<string, JointMotor>(StringComparer.Ordinal);

        private void AddDrive(WorldJoint j, SceneJoint joint, bool hinge)
        {
            double unit = hinge ? Math.PI / 180 : 1;   // the document keeps degrees for hinges
            // Like a servo axis (and the cell's robot arms): a rigid velocity constraint, as strong as the drive's peak torque,
            // whose speed a position loop sets every step.
            joint.Drive = JointDrive.Velocity;
            joint.Damping = 0;
            joint.TargetSpeed = 0;
            joint.MaxTorque = j.DriveForce > 0 ? j.DriveForce : hinge ? 10 : 200;
            _motors[j.Id] = new JointMotor
            {
                Joint = joint, Hinge = hinge, Speed = j.Drive == WorldJoint.DriveSpeedMode,
                Target = j.DriveTarget * unit,
                MaxSpeed = (j.DriveSpeed > 0 ? j.DriveSpeed : hinge ? 180 : 0.5) * unit
            };
        }

        /// <summary>Position gain of the drives' loop (1/s): an error of 1° asks for 50 °/s, up to the drive's top speed.</summary>
        private const double DriveGain = 50;

        private void DriveJoints()
        {
            foreach (var m in _motors.Values)
            {
                if (m.Speed)
                {
                    m.Joint.TargetSpeed = m.Target;
                    continue;
                }

                if (m.Master != null) m.Target = m.Factor * m.Master.Angle + m.Offset;
                double v = DriveGain * (m.Target - m.Joint.Angle) + (m.Master != null ? m.Factor * m.Master.Speed : 0);   // [takip-gecikme] a follower goes at its leader's speed: by its place alone it was 20 ms behind
                m.Joint.TargetSpeed = Math.Max(-m.MaxSpeed, Math.Min(m.MaxSpeed, v));
            }
        }

        /// <summary>The world joints that have a drive.</summary>
        public IEnumerable<string> DrivenJoints => _motors.Keys;

        /// <summary>
        /// [drive] Sets a joint drive's target while running: an angle (°) or travel (m) for a position drive, a speed (°/s or
        /// m/s) for a speed drive. False when the joint has no drive.
        /// </summary>
        public bool SetJointTarget(string jointId, double value)
        {
            if (!_motors.TryGetValue(jointId, out var m)) return false;
            m.Target = m.Hinge ? value * Math.PI / 180 : value;
            return true;
        }

        /// <summary>A driven joint's target and where it is now, in the document's units (° or m; °/s or m/s); null without a drive.</summary>
        public (double Target, double Now)? JointDriveState(string jointId)
        {
            if (!_motors.TryGetValue(jointId, out var m)) return null;
            double unit = m.Hinge ? 180 / Math.PI : 1;
            return (m.Target * unit, m.Joint.Angle * unit);
        }

        private sealed class Fastened
        {
            public SceneJoint Joint = null!;
            public Fastening Spec = null!;
            public double Force;
            public string A = string.Empty;
            public string? B;
            public bool Softening, Gone;
            public double Soft = 1;        // [yapisma] what the heat leaves of its strength
            public GluedFace? Face;
        }

        private readonly List<Fastened> _fastened = new List<Fastened>();

        private static double FaceOf(SceneBody body)
        {
            var s = SizeOf(body);
            return Math.Max(s.X * s.Y, Math.Max(s.X * s.Z, s.Y * s.Z));
        }

        /// <summary>[fasten] Glues and plastics soften as the joined parts warm up; past the failure temperature the joint lets go.</summary>
        private void WeakenFastenings()
        {
            foreach (var f in _fastened)
            {
                if (f.Joint.Broken || f.Gone || double.IsNaN(f.Spec.SoftenC)) continue;
                double t = f.B != null ? (JointSideTemperature(f.A, f.Joint) + JointSideTemperature(f.B, f.Joint)) / 2 : JointSideTemperature(f.A, f.Joint);
                double k = f.Spec.StrengthFactor(t);
                f.Soft = k;
                f.Joint.BreakForce = Math.Max(1e-3, f.Force * k);
                if (k < 1)
                {
                    // A weakening joint is loaded: keep its bodies awake so the solver measures the load on it.
                    Scene.Wake(f.Joint.ChildBody);
                    if (f.Joint.ParentBody != null) Scene.Wake(f.Joint.ParentBody);
                }
                if (k < 1 && !f.Softening)
                {
                    f.Softening = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, f.A, PhysicsEventKind.Impact, EventCodes.FastenerWeakening, $"{f.Spec.Name}: {t:0} °C, bağlantı zayıflıyor (dayanım %{k * 100:0})",
                        Invariant($"{EventCodes.En(f.Spec.Name)}: {t:0} °C, the joint is weakening ({k * 100:0} % of its strength)"), t, false));
                }

                if (k <= 0)
                {
                    f.Gone = true;
                    f.Joint.Broken = true;   // nothing left to hold
                    Scene.Report(new PhysicsEvent(Scene.Time, f.A, PhysicsEventKind.BodyBroken, EventCodes.FastenerReleased, $"{f.Spec.Name} {t:0} °C'de tuttuğunu bıraktı",
                        Invariant($"{EventCodes.En(f.Spec.Name)} let go at {t:0} °C"), t, true));
                }
            }
        }

        /// <summary>
        /// [d19-11] The time given but not yet stepped (less than a step): the bodies' state is this much older than the clock.
        /// A measurement placing a moment between two states (an experiment's "time ≤ level") dates them by it.
        /// </summary>
        public double Lag => _pending;

        /// <summary>Advances the mechanics by <paramref name="dt"/> (accumulated into fixed steps) and couples actuators to the circuit.</summary>
        /// <summary>
        /// [h13] The fast mode: the rigid bodies' solver takes half its passes (16 → 8, its relaxation 4 → 2). Its substep stays
        /// 0.5 ms: at 1 ms a box on a 20° steel ramp slid 25 mm in 2 s instead of 118 and a pendulum ran 1.3° ahead, where
        /// half the passes left both within 0.1 %. Every other model keeps its own steps. Can change while running: from the
        /// next step on. (The fast mode's circuit is <see cref="Analog.AnalogOptions.AveragePwm"/>.)
        /// </summary>
        public bool Fast { get; set; }

        /// <summary>
        /// [sakin-adim] While nothing about what the bodies touch, what holds them and what pushes them changes, they take one substep of a millisecond where they take
        /// two (<see cref="PhysicsScene.LongerWhileQuiet"/>): a driven car's bodies two thirds of the work, for up to twice the usual ones' error along the way. The fast mode has it on.
        /// </summary>
        public bool LongerSteps { get; set; }

        private bool _fastApplied, _accurateKept;
        private int _accurateIterations, _accurateRelax;

        private void ApplyFast()
        {
            Scene.LongerWhileQuiet = Fast || LongerSteps;
            if (Fast == _fastApplied) return;
            // [hf-operator] its own settings only: the substep is the flexible bodies' (FlexSubstep); kept and put back here, an
            // old finer one became their ceiling for the rest of the run
            if (Fast)
            {
                _accurateKept = true;
                _accurateIterations = Scene.Iterations;
                _accurateRelax = Scene.RelaxIterations;
                Scene.Iterations = Math.Max(4, Scene.Iterations / 2);
                Scene.RelaxIterations = Math.Max(1, Scene.RelaxIterations / 2);
            }
            else if (_accurateKept)
            {
                Scene.Iterations = _accurateIterations;
                Scene.RelaxIterations = _accurateRelax;
            }

            _fastApplied = Fast;
        }

        public void Advance(double dt, AnalogSimulator? sim)
        {
            if (Halted != null) throw new InvalidStateException(Halted);   // [dr-gecersiz-durum] stopped: it stays stopped
            Go();
            _pending += dt;
            if (_pending >= Step * (1 - 1e-9)) Finish();   // [yan-yana] the step left beside the caller's slices, before the next
            if (SideBySide && HoldBetween != null && _pending >= Step * (1 - 1e-9) && _pending < 2 * Step * (1 - 1e-9) && HoldBetween())
            {
                _owed = true;
                _owedSim = sim;
                return;
            }

            RunDue(sim);
        }

        /// <summary>The steps that have fallen due; with something to run beside the circuit, the last one's is left running.</summary>
        private void RunDue(AnalogSimulator? sim)
        {
            // [phys] a step is due within a billionth of it: summed in floating point, fifty 0.01 s calls leave 0.000999999…
            // and a whole step waited for the next call (the mechanics at 0.499 s at 0.5)
            while (_pending >= Step * (1 - 1e-9))
            {
                _pending -= Step;
                _stepSim = sim;
                StepEndsAt = (sim?.Time ?? Scene.Time + Step) - (_pending > Step * 1e-9 ? _pending : 0);   // [ornek-serit]
                StartOperators();   // [hf-operator] each operator's cost from here to its mark (Sandbox/WorldPhysics.Operators.cs)
                _movedSinceTake = true;   // what came between two steps (a script's or the API's push) is taken first
                // [hf-derleyici] the compiled plan's order (Sandbox/WorldPhysics.Run.cs): each operator in turn, skipped with nothing
                // to apply to; what follows it whether it ran or not (its stage's forces taken, the solvers' timers) after it.
                // [yan-yana] The call's last step may leave its bodies to another thread (Sandbox/WorldPhysics.SideBySide.cs).
                if (!RunPlan(0, (SideBySide || RopesBeside) && !(_pending >= Step * (1 - 1e-9)))) return;
            }
        }

        private long Lap(ref double seconds, ref long bytes, long since)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            seconds += (now - since) / (double)System.Diagnostics.Stopwatch.Frequency;
            long allocated = GC.GetAllocatedBytesForCurrentThread();   // [d13-1] what the part allocated over its lap
            bytes += allocated - _lapBytes;
            _lapBytes = allocated;
            return now;
        }

        /// <summary>[d13-1] The thread's allocated bytes at the last lap.</summary>
        private long _lapBytes;

        /// <summary>[perf] Wall-clock seconds the mechanics spent in each of its parts since the world was built.</summary>
        public PhysicsTimes Times { get; } = new PhysicsTimes();

        private bool _motorsBegun;   // [rotor-satir] the motors' models have been set where their shafts are

        private void DriveActuators(AnalogSimulator? sim)
        {
            // [rotor-satir] A run begins with each motor's model where its shaft is: the circuit's operating point has a motor on
            // a supply running free, the mechanism has it at rest. The first time the bodies meet the circuit, whenever that is
            // (the bodies may have settled alone before it, and the circuit may run a slice of several of their steps before
            // their first: asked for "within a step and a half of the start", an analysis at half a millisecond never began).
            bool begin = !_motorsBegun && sim != null;
            if (sim != null) _motorsBegun = true;
            foreach (var it in _items.Values)
            {
                if (it.RotorJoint == null) continue;
                it.RotorJoint.DriveInertia = 0;
                if (DriveOverride != null && DriveOverride(it.Object.Id, it.RotorJoint))   // [api] automation drives this port directly
                {
                    bool rotor = it.RotorJoint.DriveInertia > 0;   // the motor's own, on a supply of its own
                    if (!rotor) it.RotorJoint.DriveRun = it.RotorJoint.SpinGiven = it.RotorJoint.Speed;   // where the rotor is when it is let go
                    it.RotorJoint.DrivenOutside = !rotor;
                    if (it.Stepper != null)
                    {
                        it.Stepper.Unplugged = true;   // [surulen-motor]
                        it.Stepper.Hand();
                        it.RotorJoint.Magnets = null;
                    }

                    if (it.Motor == null) continue;
                    it.Motor.GearsInShaft = it.RotorJoint.FrictionInParent = rotor;
                    if (!rotor) it.Motor.Bench = double.NaN;   // [surulen-motor] (with its rotor in the shaft, its supply is the command's)
                    if (begin) Turned(it.Motor, it.RotorJoint.Speed);
                    continue;
                }

                it.RotorJoint.DrivenOutside = false;
                if (it.Motor != null) it.Motor.Bench = null;
                if (it.Stepper != null) it.Stepper.Unplugged = false;

                if (it.Servo != null && it.ServoMotor != null)
                {
                    var m = it.ServoMotor;
                    m.SupplyVoltage = sim == null || _circuit == null ? 5.0
                        : it.Servo.DriveMotor();
                    double target = _servoHold.TryGetValue(it.Object.Id, out double held) ? held : it.Servo.TargetAngleDeg;   // [kin]
                    // Horn angle 0 = the servo's centre (90°).
                    m.CommandAngle = double.IsNaN(target) ? double.NaN : (target - 90.0) * Math.PI / 180;
                    m.Drive(it.RotorJoint, Step);
                }
                else if (it.Motor != null)
                {
                    // [rotor-satir] The rotor takes part in the bodies' solve. The circuit has run the motor on under the load
                    // the shaft took before: what its rotor would have gained without that load is what it is left alone to gain
                    // from the shaft's speed, and the joint carries its inertia (Mechanics/PhysicsScene.cs, DriveInertia). Where
                    // the shaft ends and what it takes go back to the model (FeedBack), whether that comes before the circuit's
                    // next step or beside it. With no circuit run the shaft holds the model's speed.
                    it.Motor.GearsInShaft = true;   // [disli-verim] the gears' loss is the shaft's friction
                    double gear = Math.Max(1e-9, it.Motor.GearRatio), rotor = it.Motor.OutputInertia;
                    it.RotorJoint.Friction = Scene.GearFriction(it.RotorJoint, it.Motor.GearEfficiency, it.Motor.CoulombFriction * gear);
                    it.RotorJoint.FrictionInParent = true;
                    if (begin)
                    {
                        // the shaft's speed from the bodies themselves: the joint has not been solved yet and reads none
                        var hinge = it.RotorJoint;
                        double turns = ((hinge.ChildBody.AngularVelocity - (hinge.ParentBody?.AngularVelocity ?? Vec3.Zero))).Dot(hinge.WorldAxis);
                        double held = it.Motor.Stored;
                        it.Motor.Shaft(turns - it.Motor.AngularVelocity / gear, 0);
                        Energy.Restate(EnergyAccount.Electrical, it.Motor.Stored - held);   // [devre-isi]
                        _circuitBooks.Restate(it.Motor, it.Motor.Stored - held);
                        it.Motor.TakeFreeGain();
                        hinge.DriveRun = hinge.SpinGiven = turns;
                    }

                    it.RotorJoint.Drive = JointDrive.Velocity;
                    it.RotorJoint.Damping = 0;
                    it.RotorJoint.DriveInertia = sim != null && rotor > 0 ? rotor : 0;
                    it.RotorJoint.DriveSpin = it.RotorJoint.DriveInertia > 0 ? it.Motor.OutputSpin : 0;   // [rotor-tepki]
                    it.MotorStood = it.Motor.AngularVelocity / gear;
                    it.RotorJoint.TargetSpeed = it.RotorJoint.DriveInertia > 0 ? it.RotorJoint.DriveRun + it.Motor.TakeFreeGain() : it.MotorStood;
                    it.RotorJoint.MaxTorque = it.RotorJoint.DriveInertia > 0 ? double.PositiveInfinity
                        : Math.Abs(it.Motor.MotorConstant * it.Motor.GearRatio) * Math.Max(3.0, 1.5 * Math.Abs(it.Motor.Current) + 1.0) + 1e-3;   // [esc] what the winding current can deliver (a brushless motor draws tens of amps)
                }
                else if (it.Stepper != null)
                {
                    // [stepper] The currents the circuit has run in the windings, on the rotor body: it takes their pull and the magnets'
                    // detent at the angle it is at, and the mechanism's inertia, friction and load act on it in the solver.
                    var st = it.Stepper;
                    it.RotorJoint.Drive = JointDrive.None;
                    it.RotorJoint.Magnets = st.Hand();
                    it.RotorJoint.MotorTorque = it.RotorJoint.Magnets.At(it.RotorJoint.Angle, 0, Step);
                    it.RotorJoint.Friction = st.CoulombFriction;
                }
                else if (it.Knob != null)
                {
                    it.Knob.Hold(it.RotorJoint);   // [pot-mil]
                }
                else
                {
                    it.RotorJoint.Drive = JointDrive.None;
                    it.RotorJoint.Friction = 0.002;
                }
            }
        }

        /// <summary>[surulen-motor] A motor's rotor set to turn with its shaft (rad/s at the output) by nothing the circuit gave.</summary>
        private void Turned(DcMotor motor, double speed)
        {
            double held = motor.Stored;
            motor.OnBench(speed);
            Energy.Restate(EnergyAccount.Electrical, motor.Stored - held);
            _circuitBooks.Restate(motor, motor.Stored - held);
        }

        private void FeedBack()
        {
            foreach (var it in _items.Values)
            {
                if (it.RotorJoint == null) continue;
                if (it.Servo != null && it.ServoMotor != null)
                {
                    it.Servo.DrivenAngleDeg = 90.0 + it.RotorJoint.Angle * 180 / Math.PI;
                    it.Servo.DrivenCurrent = it.RotorJoint.DrivenOutside ? it.ServoMotor.IdleCurrent : it.ServoMotor.UpdateCurrent(it.RotorJoint);
                    it.Servo.HornWork = it.RotorJoint.DriveWork;   // [devre-enerjisi]
                }
                else if (it.Motor is { Bench: not null })
                {
                    if (it.RotorJoint.DriveInertia > 0) it.Motor.OnBench(it.RotorJoint.DriveRun);   // [surulen-motor]
                    else Turned(it.Motor, it.RotorJoint.Speed);
                }
                else if (it.Motor != null)
                {
                    // Torque the shaft took = load on the gearbox output; [rotor-satir] and the speed rotor and shaft ended at.
                    if (it.RotorJoint.DriveInertia > 0) it.Motor.Shaft(it.RotorJoint.DriveRun - it.MotorStood, it.RotorJoint.DriveTorque, Step);
                    else it.Motor.LoadTorque = it.RotorJoint.DriveTorque;
                }
                else if (it.Stepper != null)
                {
                    // [stepper] where the rotor body is now (the circuit is as far ahead of it as is pending)
                    it.Stepper.Follow(it.RotorJoint.Angle, it.RotorJoint.Speed, it.RotorJoint.MotorPush.Dot(it.RotorJoint.WorldAxis), Step, it.RotorJoint.DriveWork, _pending);
                }
                else
                {
                    it.Knob?.Follow(it.RotorJoint);   // [pot-mil] the wiper goes with its shaft
                }
            }
        }

        /// <summary>Shortest rotation taking unit vector a to unit vector b.</summary>
        private static Quat FromTo(Vec3 a, Vec3 b)
        {
            var c = a.Cross(b);
            double d = a.Dot(b);
            if (d < -0.999999) return Quat.FromAxisAngle(Math.Abs(a.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY, Math.PI);
            return new Quat(1 + d, c.X, c.Y, c.Z).Normalized();
        }

        // ================================================================ readouts

        /// <summary>[interpolate] The parameter key of an object's interpolation: "none", "extrapolate"; absent: interpolate.</summary>
        public const string InterpolationKey = "rb.interp";

        /// <summary>
        /// [interpolate] Unity's Rigidbody interpolation, for what is drawn: the physics runs in whole steps and keeps the
        /// rest of a frame's time for the next, so the last step's pose is up to a step behind the frame. Interpolate
        /// (the default) draws the body between its last two steps by that rest, smooth and at most a step late; extrapolate
        /// carries it on along its velocity and spin to the frame's time, never late but a step ahead of a collision; none
        /// draws the last step as it is. Sensors, scripts and the circuit read <see cref="PoseOf"/>, never this.
        /// </summary>
        public (Vec3 Position, Quat Orientation)? RenderPoseOf(string objectId)
        {
            return _items.TryGetValue(objectId, out var it) ? DrawnPose(it) : null;
        }

        private (Vec3 Position, Quat Orientation) DrawnPose(Item it)
        {
            var (bodyPos, bodyRot) = DrawnBody(it);
            var q = bodyRot * it.ShapeTurn.Conjugate;
            return (bodyPos - q.Rotate(it.Centre), q);
        }

        /// <summary>
        /// Where an object's body is drawn: between its last two steps or ahead of the last by what is pending, as the object
        /// asks, else where it stands. [kare-kablo] A wire plugged in it is drawn with it (Sandbox/WorldPhysics.Cables.cs).
        /// </summary>
        private (Vec3 Position, Quat Orientation) DrawnBody(Item it)
        {
            var b = it.Body;
            double alpha = Step > 0 ? Math.Max(0, Math.Min(1, _pending / Step)) : 0;
            Vec3 bodyPos = b.Position;
            Quat bodyRot = b.Orientation;
            if (it.Interpolation == 1 && it.HasPrev && (!b.IsStatic || b.IsKinematic))
            {
                bodyPos = it.PrevPosition + (b.Position - it.PrevPosition) * alpha;
                var q0 = it.PrevOrientation;
                var q1 = b.Orientation;
                if (q0.W * q1.W + q0.X * q1.X + q0.Y * q1.Y + q0.Z * q1.Z < 0) q1 = new Quat(-q1.W, -q1.X, -q1.Y, -q1.Z);   // the short way round
                bodyRot = new Quat(q0.W + (q1.W - q0.W) * alpha, q0.X + (q1.X - q0.X) * alpha, q0.Y + (q1.Y - q0.Y) * alpha, q0.Z + (q1.Z - q0.Z) * alpha).Normalized();
            }
            else if (it.Interpolation == 2 && (!b.IsStatic || b.IsKinematic))
            {
                double ahead = _pending;
                bodyPos = b.Position + b.Velocity * ahead;
                bodyRot = b.Orientation.Spun(b.AngularVelocity, ahead);
            }

            return (bodyPos, bodyRot);
        }

        /// <summary>
        /// [shared] Every solid an object is made of: its body, a flexible body's other pieces, a shell's walls. What holds heat,
        /// takes a push or reaches into a zone is all of them, as the one part they are in reality.
        /// </summary>
        /// <summary>[geometri-sorgu] Every solid an object is made of (its body, a flexible body's pieces, a shell's walls), or none.</summary>
        public IReadOnlyList<SceneBody> BodiesOf(string objectId) =>
            _items.TryGetValue(objectId, out var it) && it.Body != null ? SolidsOf(it).Distinct().ToList() : (IReadOnlyList<SceneBody>)Array.Empty<SceneBody>();

        /// <summary>[mil-kutle] Everything an object's mass is in: its solids and the shaft, horn or knob that turns in it.</summary>
        public IReadOnlyList<SceneBody> MassesOf(string objectId)
        {
            var solids = BodiesOf(objectId);
            return _items.TryGetValue(objectId, out var it) && it.Rotor is { } rotor ? solids.Append(rotor).ToList() : solids;
        }

        private static IEnumerable<SceneBody> SolidsOf(Item it)
        {
            yield return it.Body;
            if (it.Flex != null)
                foreach (var b in it.Flex)
                    if (!ReferenceEquals(b, it.Body)) yield return b;
            if (it.Walls != null)
                foreach (var b in it.Walls)
                    yield return b;
            if (it.Pieces != null)   // [mesh-bolge]
                foreach (var b in it.Pieces)
                    if (!ReferenceEquals(b, it.Body)) yield return b;
            if (it.Broken != null)   // [canli-kirilma]
                foreach (var b in it.Broken) yield return b;
        }

        /// <summary>Current pose of an object's frame (origin = its pose point).</summary>
        public (Vec3 Position, Quat Orientation)? PoseOf(string objectId)
        {
            return _items.TryGetValue(objectId, out var it) ? PoseOf(it) : null;
        }

        private static (Vec3 Position, Quat Orientation)? PoseOf(Item it)
        {
            if (SheetOf(it) is { } sheet) return (sheet.Position, sheet.Orientation * it.ShapeTurn.Conjugate);   // [d20-1] a bending sheet's mean frame
            var q = it.Body.Orientation * it.ShapeTurn.Conjugate;
            return (it.Body.Position - q.Rotate(it.Centre), q);
        }

        /// <summary>[d20-1] A flexible sheet flying free as one body now (its mean frame and motion), or null for anything else.</summary>
        private static RigidBody? SheetOf(Item it)
        {
            if (it.Body?.Sheet is not { } sheet) return null;
            sheet.Gather();
            return sheet.Whole;
        }

        /// <summary>[d20-1] A flexible sheet's mean frame and motion (the whole sheet as one body), or null for anything else.</summary>
        public RigidBody? SheetFrameOf(string objectId) => _items.TryGetValue(objectId, out var it) ? SheetOf(it) : null;

        /// <summary>
        /// [ros] An object's frame in motion (world): its pose, the velocity of its origin and the angular velocity (rad/s).
        /// What odometry from ground truth reports.
        /// </summary>
        public (Vec3 Position, Quat Orientation, Vec3 Velocity, Vec3 AngularVelocity)? MotionOf(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it)) return null;
            if (SheetOf(it) is { } sheet) return (sheet.Position, sheet.Orientation * it.ShapeTurn.Conjugate, sheet.Velocity, sheet.AngularVelocity);
            var q = it.Body.Orientation * it.ShapeTurn.Conjugate;
            var p = it.Body.Position - q.Rotate(it.Centre);
            return (p, q, it.Body.PointVelocity(p), it.Body.AngularVelocity);
        }

        /// <summary>
        /// [ros] How far an object's solid reaches from an axis through its centre (a world direction): a wheel's rolling
        /// radius (m), as a drive controller is told it. Null when the object has no solid.
        /// </summary>
        public double? RollingRadius(string objectId, Vec3 worldAxis)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Body.EffectiveShape is not { } s) return null;
            var a = it.Body.Orientation.InverseRotate(worldAxis).Normalized();
            if (s.Kind == ShapeKind.Sphere) return s.Radius;
            if (s.Kind == ShapeKind.Cylinder && Math.Abs(a.Z) > 0.9) return s.Radius;
            double reach = 0;
            if (s.Kind == ShapeKind.Box)
            {
                var h = s.HalfExtents;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vec3((i & 1) == 0 ? -h.X : h.X, (i & 2) == 0 ? -h.Y : h.Y, (i & 4) == 0 ? -h.Z : h.Z);
                    reach = Math.Max(reach, (c - a * c.Dot(a)).Length);
                }

                return reach;
            }

            foreach (var v in s.Vertices) reach = Math.Max(reach, (v - a * v.Dot(a)).Length);
            return reach > 0 ? reach : s.BoundingRadius;
        }

        /// <summary>Angle of an object's servo horn / motor shaft relative to its body (rad).</summary>
        public double PortAngle(string objectId) =>
            _items.TryGetValue(objectId, out var it) && it.RotorJoint != null ? it.RotorJoint.Angle : 0;

        /// <summary>
        /// [technical] The torque an object's shaft turns its load with (N·m, + about the port's axis): a motor's from its current,
        /// behind its gears, as its own reading has it; a servo's or a stepper's from its drive. 0 for what has no shaft.
        /// </summary>
        public double ShaftTorque(string objectId) =>
            !_items.TryGetValue(objectId, out var it) || it.RotorJoint is not { } rotor ? 0
            : it.Motor is { } motor && rotor.DriveInertia > 0 ? motor.OutputTorque   // (0: something else drives its shaft)
            : Math.Abs(rotor.MotorTorque) > 1e-9 ? rotor.MotorTorque : rotor.DriveTorque;

        /// <summary>[kin] The hinge of an object's servo horn / motor shaft (its angle over turns and its speed), or null.</summary>
        public SceneJoint? PortJoint(string objectId) => _items.TryGetValue(objectId, out var it) ? it.RotorJoint : null;

        public IEnumerable<PhysicsEvent> DrainEvents() => Scene.DrainEvents();
    }
}
