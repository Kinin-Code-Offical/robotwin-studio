using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[hf-operator] What an operator is: a law of physics, a check on the state, the books, a user's script or a sensor.</summary>
    public enum OperatorKind
    {
        Physics,
        Supervision,
        Ledger,
        Script,
        Sensor
    }

    /// <summary>[hf-operator] How often an operator runs: each world step, only when something asks for it, or every n steps.</summary>
    public enum OperatorTimeScale
    {
        EveryStep,
        WhenAsked,
        EveryNSteps
    }

    /// <summary>
    /// [hf-operator] A part of the world's state an operator reads, writes (as its one owner) or adds to (a sum many give to:
    /// forces, heat, the circuit's inputs). Units are each field's own.
    /// </summary>
    [Flags]
    public enum StateField
    {
        None = 0,

        /// <summary>Bodies' positions and orientations (m, rad).</summary>
        Pose = 1 << 0,

        /// <summary>Bodies' linear and angular velocities (m/s, rad/s).</summary>
        Velocity = 1 << 1,

        /// <summary>Forces and torques on the bodies over the step (N, N·m): a sum.</summary>
        Force = 1 << 2,

        /// <summary>Drive commands: joints' target speeds, motor torques and friction, belts' surface speed (rad/s, m/s, N·m).</summary>
        Drive = 1 << 3,

        /// <summary>Joints' angles and travel, ropes' lengths and tensions, the contacts and their impulses (rad, m, N·s).</summary>
        Constraint = 1 << 4,

        /// <summary>Parts' temperatures (°C).</summary>
        Temperature = 1 << 5,

        /// <summary>Heat into the parts over the step (J): a sum (losses, friction, plastic work).</summary>
        Heat = 1 << 6,

        /// <summary>Parts' phase (solid, liquid).</summary>
        Phase = 1 << 7,

        /// <summary>Flexible bodies' and living hinges' bending, stresses and set (m, Pa).</summary>
        Deformation = 1 << 8,

        /// <summary>Bearings' and gear teeth's life used, hinges' fatigue.</summary>
        Wear = 1 << 9,

        /// <summary>What the world gives the circuit (switch states, induced voltages, shafts' loads, case temperatures): a sum of inputs.</summary>
        CircuitInput = 1 << 10,

        /// <summary>The circuit's currents and voltages (A, V): stepped by the caller before the world's step.</summary>
        Circuit = 1 << 11,

        /// <summary>Gas in vessels and under lids: pressure, temperature, mass (Pa, K, kg).</summary>
        Gas = 1 << 12,

        /// <summary>Liquids as particles and open water (m, m/s), valves' seats.</summary>
        Liquid = 1 << 13,

        /// <summary>Cables' points as ropes (m, m/s).</summary>
        Cable = 1 << 14,

        /// <summary>Machines' and PLCs' own state (programs, cylinders' strokes, arms' paths).</summary>
        Machine = 1 << 15,

        /// <summary>Sensors' readings, zones' occupants, impacts' peaks.</summary>
        Reading = 1 << 16,

        /// <summary>Model-limit and validity warnings, the run's halt.</summary>
        Warning = 1 << 17,

        /// <summary>The energy and momentum ledger.</summary>
        Books = 1 << 18,

        /// <summary>Solver settings: substeps, the fast mode.</summary>
        Solver = 1 << 19,

        /// <summary>Where the bodies stood before the step (drawing between steps).</summary>
        Drawing = 1 << 20,

        /// <summary>The air around flying parts (m/s, Pa).</summary>
        Air = 1 << 21,

        /// <summary>Cloths' and sheets' points (m, m/s).</summary>
        Cloth = 1 << 22,

        /// <summary>Who acts on whom: the interaction graph's live edges and their changes.</summary>
        Interaction = 1 << 23
    }

    /// <summary>
    /// [hf-operator] The kinds of power an operator exchanges, each an effort and a flow whose product is power
    /// (docs/gelistirici/tasarim/hibrit-baglasim.md): force and velocity, torque and angular velocity, voltage and current,
    /// temperature and heat flow, pressure and volume flow, magnetomotive force and flux change, radiance and light power.
    /// </summary>
    [Flags]
    public enum EnergyPort
    {
        None = 0,
        Translation = 1 << 0,
        Rotation = 1 << 1,
        Electrical = 1 << 2,
        Thermal = 1 << 3,
        Flow = 1 << 4,
        Magnetic = 1 << 5,
        Light = 1 << 6
    }

    /// <summary>
    /// [hf-operator] One sub-step of the world's step, described: its identity, what kind of work it does and how often it runs.
    /// The catalogue (<see cref="WorldPhysics.Operators"/>) is the step's own order; each world measures what each one costs
    /// (<see cref="WorldPhysics.CostOf"/>). The first slice of the operator library (docs/gelistirici/tasarim/hibrit-fizik.md,
    /// step 4): the physics is unchanged, only described.
    /// </summary>
    public sealed class PhysicsOperator
    {
        private PhysicsOperator(int index, string id, string name, OperatorKind kind, OperatorTimeScale timeScale, int every, string description)
        {
            Index = index;
            Id = id;
            Name = name;
            Kind = kind;
            TimeScale = timeScale;
            Every = every;
            Description = description;
        }

        /// <summary>Its place in the step's order (0 the first).</summary>
        public int Index { get; }

        /// <summary>Its stable key ("wings", "bodies", "thermal").</summary>
        public string Id { get; }

        /// <summary>Its name as the energy ledger and the reports give it.</summary>
        public string Name { get; }

        public OperatorKind Kind { get; }

        public OperatorTimeScale TimeScale { get; }

        /// <summary>For one that runs every n steps, its n; 1 otherwise.</summary>
        public int Every { get; }

        /// <summary>What it computes, in a line.</summary>
        public string Description { get; }

        /// <summary>The state it reads.</summary>
        public StateField Reads { get; private set; }

        /// <summary>The state it writes as its owner (one writer a field, but for <see cref="SharedWrites"/>).</summary>
        public StateField Writes { get; private set; }

        /// <summary>The sums it adds to (forces, heat, the circuit's inputs, liquid it brings or takes).</summary>
        public StateField Adds { get; private set; }

        /// <summary>The kinds of power it exchanges.</summary>
        public EnergyPort Ports { get; private set; }

        /// <summary>
        /// Its property ports: state it reads that another operator owns and that sets a property of its own (a temperature
        /// its stiffness, a deformation its shape), as against the power it exchanges.
        /// </summary>
        public StateField PropertyPorts => Reads & (StateField.Temperature | StateField.Phase | StateField.Deformation | StateField.Wear) & ~Writes;

        /// <summary>
        /// The energy ledger's sites it books its transfers under (its forces' work, its losses, its heat), each its own;
        /// a site several share is in <see cref="SharedSites"/>.
        /// </summary>
        public IReadOnlyList<string> Sites { get; private set; } = Array.Empty<string>();

        private void Books(params string[] sites) => Sites = sites;

        private PhysicsOperator Is(StateField reads, StateField writes, StateField adds = StateField.None, EnergyPort ports = EnergyPort.None)
        {
            Reads = reads;
            Writes = writes;
            Adds = adds;
            Ports = ports;
            return this;
        }

        public override string ToString() => Id;

        private static readonly List<PhysicsOperator> List = new List<PhysicsOperator>();

        /// <summary>Every operator in the order the world's step runs them.</summary>
        public static IReadOnlyList<PhysicsOperator> All => List;

        private static PhysicsOperator Def(string id, string name, OperatorKind kind, string description, OperatorTimeScale scale = OperatorTimeScale.EveryStep, int every = 1)
        {
            var op = new PhysicsOperator(List.Count, id, name, kind, scale, every, description);
            List.Add(op);
            return op;
        }

        // The step's order (Sandbox/WorldPhysics.cs, Advance). Each is defined in turn, its index its place.
        internal static readonly PhysicsOperator Guard = Def("guard", "durum denetimi", OperatorKind.Supervision, "What the last step left: kept as the good state, or the run stops on a state that is not a number.");
        internal static readonly PhysicsOperator Fast = Def("fast", "hızlı kip", OperatorKind.Supervision, "The fast mode's solver settings, or back to the accurate ones.");
        internal static readonly PhysicsOperator ModelLimits = Def("model-limits", "model sınırları", OperatorKind.Supervision, "Where the last step left the contacts and joints against the solver's own limits.");
        internal static readonly PhysicsOperator Validity = Def("validity", "geçerlilik", OperatorKind.Supervision, "Each model's own range (small strains, laminar flow, thin walls) against the state.");
        internal static readonly PhysicsOperator PreviousPose = Def("previous-pose", "önceki konum", OperatorKind.Ledger, "Where each body stood before the step, for drawing between steps.");
        internal static readonly PhysicsOperator MomentumBooks = Def("momentum-books", "momentum defteri", OperatorKind.Ledger, "The momentum and energy books opened on what the bodies and liquids hold.");
        internal static readonly PhysicsOperator Sources = Def("sources", "kaynak enerjisi", OperatorKind.Ledger, "The cells' and supplies' energy into the circuit over the step.");
        internal static readonly PhysicsOperator Switches = Def("switches", "anahtarlar", OperatorKind.Physics, "Timed and clicked switches.");
        internal static readonly PhysicsOperator JointDrives = Def("joint-drives", "eklem sürücüleri", OperatorKind.Physics, "Motors on hinges and sliders.");
        internal static readonly PhysicsOperator Actuators = Def("actuators", "eyleyiciler", OperatorKind.Physics, "Motors, servos and steppers driven by the circuit: their torque on their shafts.");
        internal static readonly PhysicsOperator ReadyParts = Def("ready-parts", "hazır parçalar", OperatorKind.Physics, "Propellers at their hubs' speed, and their blades' drag.");
        internal static readonly PhysicsOperator Fans = Def("fans", "fanlar", OperatorKind.Physics, "Cased fans' discs at their rotors' speed.");
        internal static readonly PhysicsOperator Machines = Def("machines", "makineler", OperatorKind.Physics, "Industrial machines: arms, tools, conveyors, cylinders, compressors, PLCs.");
        internal static readonly PhysicsOperator ScriptsBefore = Def("scripts-before", "betik (önce)", OperatorKind.Script, "User behaviours before the step: the room's wind, buoyancy and fields, a script's pushes.", OperatorTimeScale.WhenAsked);
        internal static readonly PhysicsOperator Launches = Def("launches", "fırlatma", OperatorKind.Physics, "Hand launches after their hold.");
        internal static readonly PhysicsOperator Wings = Def("wings", "kanatlar", OperatorKind.Physics, "Lift, drag and moment of wings, tails and fins.");
        internal static readonly PhysicsOperator Air3D = Def("air-3d", "3B hava", OperatorKind.Physics, "The 3D air around the parts that fly in it and its force back on their pieces.");
        internal static readonly PhysicsOperator Gas = Def("gas", "gaz", OperatorKind.Physics, "Gas vessels: burning, flow and thrust.");
        internal static readonly PhysicsOperator Lids = Def("lids", "buhar basıncı", OperatorKind.Physics, "A closed vessel's gas pressure on its lid.");
        internal static readonly PhysicsOperator Chutes = Def("chutes", "paraşüt", OperatorKind.Physics, "Recovery parachutes' drag.");
        internal static readonly PhysicsOperator ConstantForces = Def("constant-forces", "sabit kuvvet", OperatorKind.Physics, "Constant pushes and twists.");
        internal static readonly PhysicsOperator TimedLoads = Def("timed-loads", "zamanlı yükler", OperatorKind.Physics, "The timeline's forces, torques, blows, speeds and accelerations at their times.");
        internal static readonly PhysicsOperator Magnets = Def("magnets", "mıknatıs", OperatorKind.Physics, "Permanent magnets' pull on the steel in front of their faces.");
        internal static readonly PhysicsOperator MagnetPairs = Def("magnet-pairs", "mıknatıs çiftleri", OperatorKind.Physics, "Magnets' push and pull on each other by their poles.");
        internal static readonly PhysicsOperator Coils = Def("coils", "bobin", OperatorKind.Physics, "Electromagnets' and solenoids' pull with their current.");
        internal static readonly PhysicsOperator Induction = Def("induction", "indüksiyon", OperatorKind.Physics, "Induced voltages in the coils, the coils' and eddy rings' push on the magnets.");
        internal static readonly PhysicsOperator FlexSubstep = Def("flex-substep", "esnek alt adım", OperatorKind.Physics, "The flexible bodies' substep, finer while they touch something.");
        internal static readonly PhysicsOperator Valves = Def("valves", "valfler", OperatorKind.Physics, "Solenoid valves' coils pulling in or letting go.");
        internal static readonly PhysicsOperator Pumps = Def("pumps", "pompalar", OperatorKind.Physics, "Pumps lifting their liquid to their hoses' ends.");
        internal static readonly PhysicsOperator Liquids = Def("liquids", "sıvılar", OperatorKind.Physics, "Liquids as particles and their push on the bodies.");
        internal static readonly PhysicsOperator Soak = Def("soak", "toprağa sızma", OperatorKind.Physics, "Liquid lying on loose ground soaking into it.");
        internal static readonly PhysicsOperator LiquidSections = Def("liquid-sections", "sıvı ölçüm kesitleri", OperatorKind.Sensor, "The liquid crossing the measuring sections.");
        internal static readonly PhysicsOperator Waters = Def("waters", "açık su", OperatorKind.Physics, "Open water's buoyancy, drag and waves.");
        internal static readonly PhysicsOperator Bodies = Def("bodies", "katı gövdeler", OperatorKind.Physics, "Rigid bodies: contacts with friction, joints, ropes, wheels and the step's integration.");
        internal static readonly PhysicsOperator Impacts = Def("impacts", "çarpma tepeleri", OperatorKind.Sensor, "A render's impact peaks between its samples.", OperatorTimeScale.WhenAsked);
        internal static readonly PhysicsOperator PushBooks = Def("push-books", "itiş defteri", OperatorKind.Ledger, "What the forces, the air and the drives did on the bodies over the step.");
        internal static readonly PhysicsOperator Flex = Def("flex", "esnek gövdeler", OperatorKind.Physics, "Flexible bodies' stresses, yield and plastic hinges.");
        internal static readonly PhysicsOperator Hinges = Def("hinges", "canlı menteşeler", OperatorKind.Physics, "Living hinges' bending, set and fatigue.");
        internal static readonly PhysicsOperator Life = Def("life", "rulman ömrü", OperatorKind.Physics, "Rolling bearings' and gear teeth's life used.");
        internal static readonly PhysicsOperator Triggers = Def("triggers", "tetik bölgeleri", OperatorKind.Sensor, "Who is inside each trigger zone now.");
        internal static readonly PhysicsOperator Resonance = Def("resonance", "rezonans", OperatorKind.Supervision, "Motors and propellers near a part's natural frequency.");
        internal static readonly PhysicsOperator Field = Def("field", "manyetik alan", OperatorKind.Physics, "The magnetic field's push on the currents in the cables and back on the magnets.");
        internal static readonly PhysicsOperator Cables = Def("cables", "kablo çekişi", OperatorKind.Physics, "Cables as ropes and their pull on their plugs.");
        internal static readonly PhysicsOperator Cloths = Def("cloths", "kumaş", OperatorKind.Physics, "Cloths and sheets after the bodies.");
        internal static readonly PhysicsOperator FeedBack = Def("feedback", "yük geri beslemesi", OperatorKind.Physics, "The shafts' load and speed back to the motors and propellers in the circuit.");
        internal static readonly PhysicsOperator ScriptsAfter = Def("scripts-after", "betik (sonra)", OperatorKind.Script, "User behaviours after the step.", OperatorTimeScale.WhenAsked);
        internal static readonly PhysicsOperator Thermal = Def("thermal", "ısı", OperatorKind.Physics, "Heat in the parts and the air: conduction, convection, radiation, losses, phase change.");
        internal static readonly PhysicsOperator Interactions = Def("interactions", "etkileşim grafiği", OperatorKind.Supervision, "Who acts on whom after the step: the interaction graph's edges made and gone.");
        internal static readonly PhysicsOperator Links = Def("links", "bağlantı modeli", OperatorKind.Supervision, "The learned connection model's advice set against the engine's own contacts, every half second when a model is loaded.", OperatorTimeScale.EveryNSteps, 500);
        internal static readonly PhysicsOperator Ranging = Def("ranging", "ultrasonik ölçüm", OperatorKind.Sensor, "Ultrasonic rangers' echoes.", OperatorTimeScale.EveryNSteps, 5);

        /// <summary>
        /// [hf-cizge] The sensors, stepped beside the world's step (light, sound, fields on their faces): the operator of the
        /// interactions they find, outside the catalogue of the world's own step.
        /// </summary>
        public static PhysicsOperator Sensing { get; } = new PhysicsOperator(-1, "sensing", "algılama", OperatorKind.Sensor, OperatorTimeScale.EveryStep, 1,
            "Sensors beside the world's step: what light reaches a light sensor's face.");

        /// <summary>The state written from outside the world's step: the circuit, stepped by the caller before it.</summary>
        public const StateField External = StateField.Circuit;

        /// <summary>
        /// The fields that have more than one writer today, each with its writers and why: the one-writer rule's known
        /// exceptions, left for the compiler (step 6) to order.
        /// </summary>
        public static IReadOnlyList<(StateField Field, string[] Writers, string Why)> SharedWrites { get; } = new[]
        {
            (StateField.Pose, new[] { "guard", "bodies" }, "the guard puts the last good state back when it stops the run"),
            (StateField.Velocity, new[] { "guard", "launches", "bodies" }, "the guard as for the pose; a hand launch throws its part at its speed"),
            (StateField.Drive, new[] { "joint-drives", "actuators", "machines" }, "each its own joints: the world's drives, the circuit's motors, the machines' axes"),
            (StateField.Deformation, new[] { "flex", "hinges" }, "each its own parts: flexible bodies, living hinges"),
            (StateField.Wear, new[] { "hinges", "life" }, "each its own parts: living hinges' fatigue, bearings' and gear teeth's life"),
            (StateField.Solver, new[] { "fast", "flex-substep" }, "each its own setting: the fast mode the iterations, the flexible bodies the substep")
        };

        /// <summary>The ledger's sites several operators book under together (their forces taken at one mark), with their operators.</summary>
        public static IReadOnlyList<(string Site, string[] Operators)> SharedSites { get; } = new[]
        {
            ("mıknatıs", new[] { "magnets", "magnet-pairs" }),
            ("esnek gövdeler", new[] { "flex-substep", "flex", "hinges" }),
            ("sıvı itişi", new[] { "liquids", "waters" })
        };

        /// <summary>The ledger's sites of what comes from outside the step: a script's or the API's pushes between steps.</summary>
        public static IReadOnlyList<string> ExternalSites { get; } = new[] { "adımlar arası itiş" };

        private const StateField Body = StateField.Pose | StateField.Velocity;
        private const EnergyPort Motion = EnergyPort.Translation | EnergyPort.Rotation;

        // What each reads, writes and adds to, and the power it exchanges (read from each step's code), once every operator is defined.
        static PhysicsOperator()
        {
            Guard.Is(Body, StateField.Warning | Body);
            Fast.Is(StateField.None, StateField.Solver);
            ModelLimits.Is(Body | StateField.Constraint, StateField.None, StateField.Warning);
            Validity.Is(Body | StateField.Temperature | StateField.Deformation | StateField.Liquid | StateField.Gas, StateField.None, StateField.Warning);
            PreviousPose.Is(StateField.Pose, StateField.Drawing);
            MomentumBooks.Is(Body | StateField.Liquid, StateField.None, StateField.Books);
            Sources.Is(StateField.Circuit, StateField.None, StateField.Books);
            Switches.Is(StateField.Pose, StateField.None, StateField.CircuitInput);
            JointDrives.Is(StateField.Constraint, StateField.Drive, ports: EnergyPort.Rotation | EnergyPort.Translation);
            Actuators.Is(StateField.Circuit | StateField.Constraint, StateField.Drive, ports: EnergyPort.Electrical | EnergyPort.Rotation);
            ReadyParts.Is(Body | StateField.Circuit, StateField.None, StateField.Force, Motion | EnergyPort.Flow);
            Fans.Is(StateField.Constraint, StateField.None, StateField.Force, Motion | EnergyPort.Flow);
            Machines.Is(Body | StateField.Constraint | StateField.Circuit, StateField.Machine | StateField.Drive, StateField.Force | StateField.CircuitInput, Motion | EnergyPort.Electrical | EnergyPort.Flow);
            ScriptsBefore.Is(Body, StateField.None, StateField.Force, Motion);
            Launches.Is(Body, StateField.Velocity, StateField.Force, EnergyPort.Translation);
            Wings.Is(Body | StateField.Deformation, StateField.None, StateField.Force, Motion | EnergyPort.Flow);
            Air3D.Is(Body, StateField.Air, StateField.Force, Motion | EnergyPort.Flow);
            Gas.Is(Body | StateField.Circuit, StateField.Gas, StateField.Force | StateField.Heat, EnergyPort.Translation | EnergyPort.Flow | EnergyPort.Thermal);
            Lids.Is(Body | StateField.Temperature | StateField.Gas, StateField.None, StateField.Force, EnergyPort.Translation | EnergyPort.Flow);
            Chutes.Is(Body, StateField.None, StateField.Force, EnergyPort.Translation | EnergyPort.Flow);
            ConstantForces.Is(Body, StateField.None, StateField.Force, Motion);
            TimedLoads.Is(Body, StateField.None, StateField.Force, Motion);
            Magnets.Is(Body, StateField.None, StateField.Force, Motion | EnergyPort.Magnetic);
            MagnetPairs.Is(Body, StateField.None, StateField.Force, Motion | EnergyPort.Magnetic);
            Coils.Is(Body | StateField.Circuit, StateField.None, StateField.Force, Motion | EnergyPort.Magnetic | EnergyPort.Electrical);
            Induction.Is(Body | StateField.Circuit, StateField.None, StateField.Force | StateField.CircuitInput | StateField.Heat, Motion | EnergyPort.Magnetic | EnergyPort.Electrical | EnergyPort.Thermal);   // eddy currents' heat
            FlexSubstep.Is(Body | StateField.Constraint, StateField.Solver);
            Valves.Is(StateField.Circuit, StateField.None, StateField.Liquid, EnergyPort.Electrical | EnergyPort.Flow);
            Pumps.Is(StateField.Circuit | StateField.Liquid, StateField.None, StateField.Liquid, EnergyPort.Electrical | EnergyPort.Flow);
            Liquids.Is(Body | StateField.Temperature, StateField.Liquid, StateField.Force, Motion | EnergyPort.Flow);
            Soak.Is(StateField.Liquid, StateField.None, StateField.Liquid, EnergyPort.Flow);
            LiquidSections.Is(StateField.Liquid, StateField.None, StateField.Reading);
            Waters.Is(Body, StateField.None, StateField.Force, Motion | EnergyPort.Flow);
            Bodies.Is(Body | StateField.Force | StateField.Drive | StateField.Constraint, Body | StateField.Constraint, StateField.Heat, Motion | EnergyPort.Thermal);
            Impacts.Is(StateField.Constraint, StateField.None, StateField.Reading);
            PushBooks.Is(Body | StateField.Force, StateField.None, StateField.Books);
            Flex.Is(Body | StateField.Constraint | StateField.Temperature, StateField.Deformation, StateField.Heat, Motion | EnergyPort.Thermal);
            Hinges.Is(Body | StateField.Constraint | StateField.Temperature, StateField.Deformation | StateField.Wear, StateField.Heat, EnergyPort.Rotation | EnergyPort.Thermal);
            Life.Is(StateField.Constraint | StateField.Temperature, StateField.Wear);
            Triggers.Is(StateField.Pose, StateField.None, StateField.Reading);
            Resonance.Is(StateField.Constraint | StateField.Circuit, StateField.None, StateField.Warning);
            Field.Is(Body | StateField.Circuit | StateField.Cable, StateField.None, StateField.Force, Motion | EnergyPort.Magnetic | EnergyPort.Electrical);
            Cables.Is(Body | StateField.Circuit, StateField.Cable, StateField.Force | StateField.CircuitInput, EnergyPort.Translation);
            Cloths.Is(Body | StateField.Liquid, StateField.Cloth, StateField.Force, EnergyPort.Translation | EnergyPort.Flow);
            FeedBack.Is(StateField.Constraint, StateField.None, StateField.CircuitInput, EnergyPort.Rotation | EnergyPort.Electrical);
            ScriptsAfter.Is(Body, StateField.None, StateField.Force, Motion);
            Thermal.Is(StateField.Heat | StateField.Circuit | Body | StateField.Liquid, StateField.Temperature | StateField.Phase, StateField.CircuitInput, EnergyPort.Thermal | EnergyPort.Electrical | EnergyPort.Light);
            Interactions.Is(StateField.Constraint | StateField.Circuit, StateField.Interaction);
            Links.Is(Body | StateField.Temperature | StateField.Interaction, StateField.None, StateField.Reading);
            Ranging.Is(StateField.Pose | StateField.Liquid | StateField.Cloth, StateField.None, StateField.Reading);

            // the ledger's sites each books under (Sandbox/WorldPhysics.Energy.cs and each step's own)
            Sources.Books("hücre", "pil yaşlanması", "yanan hücre", "besleme", "kablo");
            ReadyParts.Books("pervane");
            Fans.Books("fan havası");
            Actuators.Books("motor mili", "servo mili", "step motor mili");
            Machines.Books("makineler");
            ScriptsBefore.Books("ortam");
            Launches.Books("fırlatma");
            Wings.Books("kanatlar");
            Air3D.Books("3B hava");
            Gas.Books("gaz");
            Lids.Books("buhar basıncı");
            Chutes.Books("paraşüt");
            ConstantForces.Books("sabit kuvvet");
            TimedLoads.Books("zamanlı yük");
            Coils.Books("bobin");
            Induction.Books("indüksiyon", "girdap akımı");
            Liquids.Books("sıvı kaynağı");
            Pumps.Books("pompa");
            Bodies.Books("hava", "tekerlek", "sönüm", "yürüyen yüzey", "eklem yayı", "eklem sınırı", "eklem kısıtı", "kayış esnemesi", "dişli ve kayış", "eklem sürtünmesi", "eklem sürücüsü", "temas", "temas (zemin)");
            Field.Books("manyetik alan");
            Cables.Books("kablo çekişi");
            Cloths.Books("kumaş");
            ScriptsAfter.Books("betik");
            Thermal.Books("parça kaybı", "motor", "hücre direnci", "hücre yangını", "Peltier", "yatak", "yatak (oda)", "sıcak gaz", "çiy", "buharın duyulur ısısı", "havaya",
                "buharlaşma ve kaynama", "ısı kaynağı", "yoğuşma", "damla");
        }
    }

    /// <summary>[hf-operator] What an operator cost in a world since it was built: its calls, wall-clock seconds and managed bytes.</summary>
    public readonly struct OperatorCost
    {
        public OperatorCost(PhysicsOperator op, long calls, double seconds, long bytes, long skipped = 0)
        {
            Operator = op;
            Calls = calls;
            Seconds = seconds;
            Bytes = bytes;
            Skipped = skipped;
        }

        /// <summary>[hf-derleyici] Of its turns, how many it was skipped with nothing to apply to.</summary>
        public long Skipped { get; }

        public PhysicsOperator Operator { get; }

        public long Calls { get; }

        public double Seconds { get; }

        public long Bytes { get; }
    }
}
