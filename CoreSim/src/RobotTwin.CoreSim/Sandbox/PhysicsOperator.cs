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
        internal static readonly PhysicsOperator ReadyParts = Def("ready-parts", "hazır parçalar", OperatorKind.Physics, "Propeller thrust and omni and mecanum rollers' traction.");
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
        internal static readonly PhysicsOperator Ranging = Def("ranging", "ultrasonik ölçüm", OperatorKind.Sensor, "Ultrasonic rangers' echoes.", OperatorTimeScale.EveryNSteps, 5);
    }

    /// <summary>[hf-operator] What an operator cost in a world since it was built: its calls, wall-clock seconds and managed bytes.</summary>
    public readonly struct OperatorCost
    {
        public OperatorCost(PhysicsOperator op, long calls, double seconds, long bytes)
        {
            Operator = op;
            Calls = calls;
            Seconds = seconds;
            Bytes = bytes;
        }

        public PhysicsOperator Operator { get; }

        public long Calls { get; }

        public double Seconds { get; }

        public long Bytes { get; }
    }
}
