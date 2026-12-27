using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [thermal] Every part of the world has a temperature. Its electrical losses heat it (a stalled
    /// servo, a motor winding I²R, a regulator, resistors, LEDs…); heat conducts through joints into
    /// whatever is screwed or glued to it; convection (faster when air flows past) and radiation cool
    /// it. The materials respond: plastics soften around their glass transition (PLA ~60 °C), lose
    /// strength (joint break forces scale with it) and melt (a melted part lets go of its joints).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class ThermalNode
        {
            public Item Item = null!;
            public StructuralMaterial Material = null!;
            public double Capacity;          // J/K
            public double Area;              // m² exposed
            public double Across;            // m: [convection] the size the air flows round (its middle dimension); 0 for √(A/π)
            public double Rest;              // [yuzey-alani] its Nusselt number on Across in air that does not move (its shape's alone); 0: not known
            public bool Ball;
            public double T;                 // °C
            public double Power;             // W heating it right now
            public double LossJ;             // [dr-sigorta-enerji] J its devices lost over the physics steps since the last thermal step
            public List<AnalogDevice> Devices = new List<AnalogDevice>();
            public Dictionary<AnalogDevice, double>? DeviceJ;   // [render-isi] J each of a board's devices lost since it was last asked; null: not kept
            public string State = "katı";
            public bool Melted;

            /// <summary>What this node is inside its part ("dişli kutusu", "motor gövdesi", "sargı"…); empty for a one-piece part.</summary>
            public string Label = string.Empty;

            /// <summary>An inner node (a winding, a can inside a gearbox): no joints, no structural response.</summary>
            public bool Inner;

            /// <summary>[kart-isi] A part that hangs on wires from a design's board: no body in the scene, but devices and faces of its own.</summary>
            public bool Hung;

            /// <summary>Whether its devices' heat goes into it: a part, not a winding or a can inside one.</summary>
            public bool Whole => !Inner || Hung;

            /// <summary>[fir-isi] Its own heater or thermostat ("heat.w", "heat.hold").</summary>
            public HeatSource? Source;

            /// <summary>Extra air speed over this node's surface (m/s), e.g. an outrunner's spinning bell.</summary>
            public double SelfAir;

            /// <summary>Conductance to the ambient air at the last step (W/K).</summary>
            public double GAmbient;

            /// <summary>[d4-11] Its surface that sees another part rather than the room, weighted by the view factor (m²).</summary>
            public double Shaded;

            /// <summary>[shared] The solids of its part (a flexible body's pieces, a shell's walls): joints to any of them soften with it.</summary>
            public readonly HashSet<SceneBody> Solids = new HashSet<SceneBody>();

            /// <summary>[shared] The liquids that wet it at the last step, each with its conductance (W/K).</summary>
            public readonly List<(LiquidItem Liquid, double G)> Wet = new List<(LiquidItem, double)>();

            /// <summary>Its temperature at the start of the thermal step (°C): backward Euler's T(n), held through the sweeps.</summary>
            public double T0;

            /// <summary>
            /// [shared] Conductance to the room its parts' rated heat paths add to its surface's (W/K): a 2 W resistor's
            /// datasheet 42.5 K/W in still air includes its leads into the board and wires, which its body's surface alone
            /// (about 185 K/W) leaves out. The leads conduct whatever the air does: a draught, a prop's slipstream or a liquid
            /// cools the surface on top of them.
            /// </summary>
            public double GRated;

            /// <summary>[serit-isi] What the datasheets of its parts say it sheds in still air (W/K).</summary>
            public double Rated;

            /// <summary>
            /// [shared] A motor's rated still-air path from the can it is held by (W/K): its datasheet thermal resistance less
            /// the winding's share (<see cref="DcMotor.WindingResistanceShare"/>); negative for none.
            /// </summary>
            public double MotorRated = -1;

            /// <summary>[shared] Its surface's conductance to the room in still air (W/K): natural convection and radiation over all of it.</summary>
            public double GStill;

            /// <summary>[e-render-fizik] Its temperature field, or null for a part of one temperature.</summary>
            public HeatField? Field;

            /// <summary>The links it has (the link, and whether it is its A side).</summary>
            public readonly List<(ThermalLink Link, bool AtA)> Links = new List<(ThermalLink, bool)>();

            /// <summary>[e-render-fizik] With a field: the links at each of its cells.</summary>
            public List<(ThermalLink Link, bool AtA)>?[]? CellLinks;

            /// <summary>[perf] What the other parts' radiation gives it now (W, net; negative: it loses), held between the refreshes
            /// (<see cref="RadiationInterval"/>); a field's cells each their own.</summary>
            public double Radiated;
            public double[]? RadiatedCells;

            /// <summary>[temas-isi] Its surface the faces it touches cover now (m²), and by cell with a field: none of it in the air.</summary>
            public double Covered;

            /// <summary>[bag-isisi] How long it has lain on the ground (s).</summary>
            public double GroundFor;

            /// <summary>[bag-isisi] Of a part of one temperature: the heat coming in through its faces to −x, +x, −y, +y, −z, +z (W), now and as far as it has come through.</summary>
            public double[]? Entering, Crossing;
            public double[]? CoveredCells;

            /// <summary>[temas-isi] Its path into the ground it stands on, to the room's temperature (W/K), and by cell with a field.</summary>
            public double GGround;
            public double[]? GroundCells;
        }

        private sealed class ThermalLink
        {
            public ThermalNode A = null!, B = null!;
            public double G;                 // W/K

            /// <summary>The joint whose path it is; null for any other.</summary>
            public string? Joint;

            /// <summary>[d4-11] Radiation between two parts (rebuilt each step), not a joint's or a fastener's path.</summary>
            public bool Radiation;

            /// <summary>[temas-isi] Two parts touching (Sandbox/WorldPhysics.TouchHeat.cs): it goes with their contact.</summary>
            public bool Touch;

            /// <summary>[perf] A radiation link's share of its pair's exchange, and the pair's A·F: its conductance each step is g·Share/Af.</summary>
            public double Share, Af;

            /// <summary>[e-render-fizik] The cells of a field part it conducts through (under the face, or at the joint's anchor); −1 for the whole part.</summary>
            public int CellA = -1, CellB = -1;

            /// <summary>[bag-isisi] What a joint's face covers of both parts' surfaces (m²): the air does not reach it.</summary>
            public double Covers;

            /// <summary>[bag-isisi] Of a joint's face: what it has whatever the time (m²·K/W), and how long it has carried (s).</summary>
            public double Fixed, For;

            /// <summary>[bag-isisi] From the face to the middle of the cell under it in each part (m); 0 for one of a single temperature.</summary>
            public double HalfA, HalfB;

            /// <summary>[bag-isisi] The face it goes through (m²), a joint's or a touching one's; 0 where it is not known.</summary>
            public double Face;

            /// <summary>[bag-isisi] Of a part of one temperature: the way out of it at the face (its own frame) and a sixth of its depth's resistance (K/W); 0 for others.</summary>
            public Vec3 OutA, OutB;
            public double SixthA, SixthB;

            /// <summary>[bag-isisi] What the heat going on through the parts' other faces adds to the difference it feels, A over B (K).</summary>
            public double Through;
        }

        /// <summary>
        /// [thermal] A motor seen as the parts heat really flows through: the winding (copper loss at its
        /// hot resistance), the can or stator it sits in, and — on a yellow TT gear motor — the plastic
        /// gearbox that the mounting screws actually go through. Friction losses heat the can (brushes,
        /// bearings) and the gearbox (gear mesh).
        /// </summary>
        private sealed class MotorThermal
        {
            public DcMotor Motor = null!;
            public ThermalNode Winding = null!, Can = null!, Mount = null!;
            public double GearShare;          // share of the friction loss that is in the gear train
            public double CopperJ, FrictionJ, GearJ;   // [dr-sigorta-enerji] J lost since the last thermal step
            public double BellRadius;         // outrunner: the rotating bell cools itself
        }

        private readonly Dictionary<string, ThermalNode> _thermal = new Dictionary<string, ThermalNode>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ThermalNode> _thermalNodes = new List<ThermalNode>();
        private readonly List<ThermalLink> _thermalLinks = new List<ThermalLink>();
        private readonly List<MotorThermal> _motorThermal = new List<MotorThermal>();
        private readonly List<(Battery Battery, ThermalNode Node)> _batteryThermal = new List<(Battery, ThermalNode)>();
        private double[] _batteryLossJ = Array.Empty<double>();   // [dr-sigorta-enerji] J each cell lost since the last thermal step
        private readonly Dictionary<SceneJoint, double> _baseBreak = new Dictionary<SceneJoint, double>();
        private double _thermalPending;
        private readonly Dictionary<SceneBody, ThermalNode> _thermalByBody = new Dictionary<SceneBody, ThermalNode>();

        /// <summary>[shared] The parts each liquid wets at this thermal step, with their conductance (W/K).</summary>
        private readonly Dictionary<LiquidItem, List<(ThermalNode Node, double G)>> _liquidWets = new Dictionary<LiquidItem, List<(ThermalNode, double)>>();
        private readonly Dictionary<string, double> _bearingHeat = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[bearing-heat] The heat a joint's bearing makes now (W): its friction times its speed; 0 for none.</summary>
        public double BearingHeat(string jointId) => _bearingHeat.TryGetValue(jointId, out double w) ? w : 0;
        private double _ambient = 25;
        private double _pressure = 101325, _humidity;   // [shared] the room's air: its pressure (Pa) and relative humidity (0–1)

        /// <summary>Thermal network time step (s): heat moves slowly; 20 Hz is plenty and cheap.</summary>
        public const double ThermalStep = 0.05;

        /// <summary>Contact conductance between parts on a hinge or a slide, or joined but drawn apart (W/m²K), and the share of the smaller footprint in contact.</summary>
        public const double ContactConductance = 400, ContactShare = 0.15;

        /// <summary>[hava-basinci] The pressure of the world's air at its floor (Pa): its sea-level pressure at its altitude.</summary>
        public double AirPressure => _pressure;

        /// <summary>
        /// [shared] The world's air (its atmosphere settings), set before anything that breathes it is built: where liquids boil, how
        /// much vapour the room holds, what a cylinder exhausts into, what a compressor takes in and a vacuum cup is pressed on by.
        /// </summary>
        private void SetAir(WorldDocument world)
        {
            var air = world.Sdk?.Atmosphere;
            _ambient = world.Environment.AmbientC;
            _pressure = Scene.AmbientPressure = RobotTwin.CoreSim.Sdk.Atmosphere.PressureIn(air);
            _humidity = Math.Max(0, Math.Min(1, air?.Humidity ?? 0));
        }

        private void BuildThermal(WorldDocument world)
        {
            _thermal.Clear();
            _thermalByBody.Clear();
            _bearingHeat.Clear();
            _thermalNodes.Clear();
            _thermalLinks.Clear();
            _heatLetGo.Clear();
            _motorThermal.Clear();
            _peltierThermal.Clear();   // [cf-aktuator]
            _batteryThermal.Clear();
            _batteryLossJ = Array.Empty<double>();
            foreach (var it in _items.Values)
            {
                if (it.Body == null) continue;
                var o = it.Object;
                var mat = o.Kind == WorldObjectKind.Board ? StructuralMaterial.For("FR4") : MaterialOf(o).Structure();
                mat.Emissivity = SurfaceFinish.EmissivityOf(o, mat.Emissivity);   // [surface] polished, anodised, painted…
                // [shared] the whole part: a flexible body's pieces and a shell's walls hold heat and lose it with its body (a
                // flexible bar used to be only its first piece here, and cooled 11 % faster than the same rigid bar)
                var solids = SolidsOf(it).ToList();
                var size = ThermalSize(it);
                double area = it.Walls != null ? solids.Sum(b => BoxArea(SizeOf(b))) : it.Flex != null ? BoxArea(size) : SkinOf(it, it.Body);   // a shell's walls: both faces in the air
                double mass = it.Flex != null || it.Walls != null || it.Pieces != null
                    ? solids.Sum(b => b.IsStatic ? mat.Density * Math.Max(1e-11, SizeOf(b).X * SizeOf(b).Y * SizeOf(b).Z) : b.OwnMass)
                    : it.Body.IsStatic || it.Mass < LeastPartMass ? it.Mass   // [sabit-isi] held in place it is as heavy as let go: a Peltier module of 22 g was a 6 g box of plastic, a hollow model a solid box; a 2 mm ball holds its 11 mg's heat, not the least mass's a body is moved with
                    : it.Body.OwnMass + (it.Rotor?.Mass ?? 0);   // [mil-kutle] its shaft is of it, and as warm
                // [cf-parca-boyutu] a circuit part on its package's body holds the heat its package does (a resistor's ceramic
                // under epoxy 850 J/kgK, a cartridge heater's stainless 500), unless a material was chosen for it: the ABS of
                // a placed part is a placeholder, and gave a quarter-watt resistor a time constant of 120 s for its 72
                double cp = o.Kind == WorldObjectKind.Component && !double.IsNaN(it.SpecificHeat) && it.SpecificHeat > 0 &&
                           (string.IsNullOrWhiteSpace(o.Material) || string.Equals(o.Material, "ABS", StringComparison.OrdinalIgnoreCase))
                    ? it.SpecificHeat : mat.SpecificHeat;
                var node = new ThermalNode { Item = it, Material = mat, Capacity = Math.Max(1e-5, mass * cp), Area = Math.Max(1e-8, area), Across = Middle(size), T = Param(o, "temperature", _ambient) };
                var shape = it.Flex != null || it.Walls != null ? null : it.HeatSize is { } package ? CollisionShape.Box(package * 0.5) : it.Body.EffectiveShape;
                (node.Rest, node.Ball) = (RestOver(size, shape, node.Area), shape?.Kind == ShapeKind.Sphere);
                node.Solids.UnionWith(solids);
                if (_circuit != null)
                {
                    string prefix = WorldCircuit.Prefix(o.Id);
                    foreach (var kv in _circuit.Compiled.DevicesByPart)
                        if (kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) node.Devices.AddRange(kv.Value);
                }

                _thermal[o.Id] = node;
                foreach (var b in solids)
                    if (!_thermalByBody.ContainsKey(b)) _thermalByBody[b] = node;   // [bearing-heat] a bearing on any of its solids
                _thermalNodes.Add(node);
                if (o.Kind == WorldObjectKind.Board) HangParts(node);
                PartsInside(node, mass);

                // [e-render-fizik] a part of one solid with no circuit inside: a temperature field over it where its material
                // and shape ask for one (a plastic part, a long thin metal one); a small or well-conducting part stays one
                if (node.Devices.Count == 0 && solids.Count == 1 && it.Flex == null && it.Walls == null && it.Pieces == null)
                    node.Field = BuildHeatField(it.Body, mat, node.Capacity, node.Area);
                else if (node.Devices.Count == 0 && it.Flex is { Count: > 1 } && it.FlexLengths?.Length == it.Flex.Count && it.Walls == null && it.Pieces == null)
                    node.Field = BuildFlexHeatField(it, mat, node.Capacity, node.Area);   // [e-render-fizik] a flexible beam: a cell per piece
                if (node.Field != null)
                    for (int c = 0; c < node.Field.Count; c++) node.Field.T[c] = node.Field.T0[c] = node.T;
            }

            foreach (var j in world.Joints)
            {
                if (j.ObjectB == null || !_thermal.TryGetValue(j.ObjectA, out var a) || !_thermal.TryGetValue(j.ObjectB, out var b)) continue;
                a = FaceToward(a, b);   // [cf-aktuator] a thermoelectric module's face on the other part's side
                b = FaceToward(b, a);
                var fastening = j.Kind == WorldJointKind.Fixed && j.Fastening.Length > 0 ? Fastening.For(j.Fastening) : null;   // [fasten] glue conducts far better than screw heads
                // a part fitted in a bore touches with its whole surface (a 6 x 20 mm cartridge: 4.3 cm2, not its 1.2 cm2 side)
                bool fitted = fastening?.Fitted == true;
                double fa = fitted ? a.Area : Footprint(a), fb = fitted ? b.Area : Footprint(b);
                double Through(double area) => (fastening?.Conductance ?? ContactConductance) * (fastening?.ContactShare ?? ContactShare) * area;
                double Pressed(double area) => ThroughScrews(j, fastening ?? Fastening.For(null), a, b, area);   // [isil-temas] [vida-isi]
                bool screwed = j.Kind == WorldJointKind.Fixed && fastening is null or { Sticks: false, Fitted: false } && a.Material.Conductivity > 0 && b.Material.Conductivity > 0;

                // [bag-isisi] through the faces that meet (Sandbox/WorldPhysics.JointHeat.cs)
                if (j.Kind == WorldJointKind.Fixed && !fitted && LinkFaces(j.Id, a, b, fastening is { Sticks: true } ? fastening.Fills : JointFills, screwed ? Pressed : Through)) continue;
                var link = new ThermalLink { A = a, B = b, G = screwed && fastening?.Id == "vida-somun" && a.Material.E >= 20e9 && b.Material.E >= 20e9 ? Pressed(Math.Min(fa, fb)) : Through(Math.Min(fa, fb)), Joint = j.Id };
                // [e-render-fizik] through the cells at the joint's anchor (a rod held at one end is heated at that end)
                var anchor = j.Anchor ?? (BodyLoads.Meeting(a.Item.Body, b.Item.Body) is { } meet ? a.Item.Body.ToWorld(meet) : a.Item.Body.Position);
                link.CellA = CellOf(a, a.Item.Body, anchor);
                link.CellB = CellOf(b, b.Item.Body, anchor);
                _thermalLinks.Add(link);
            }

            foreach (var sj in Scene.Joints)
                if (!double.IsInfinity(sj.BreakForce)) _baseBreak[sj] = sj.BreakForce;

            Scene.ContactHeatShare = _thermalNodes.Count > 0 ? ContactHeatSplit : null;   // [contact-heat]
            Scene.ContactHeatCell = ContactHeatCellOf;
            foreach (var (b, n) in _thermalByBody) KeepContactHeatByCells(n, b);   // [temas-isisi-yeri]

            BuildRadiation();   // [d4-11] parts that see each other (Sandbox/WorldPhysics.Radiation.cs)

            // each node's links in the order they were made (the sweeps add them in that order); a field's at their cells
            foreach (var l in _thermalLinks)
            {
                Attach(l.A, l, true);
                Attach(l.B, l, false);
            }

            BuildTouching();   // [temas-isi]
            TryCast();   // [ilk-gorus]
        }

        private static void Attach(ThermalNode n, ThermalLink l, bool atA)
        {
            n.Links.Add((l, atA));
            if (n.Field == null) return;
            int cell = atA ? l.CellA : l.CellB;
            if (cell < 0)
            {
                cell = n.Field.Grid.CellAt(Vec3.Zero);
                if (atA) l.CellA = cell;
                else l.CellB = cell;
            }

            n.CellLinks ??= new List<(ThermalLink, bool)>?[n.Field.Count];
            (n.CellLinks[cell] ??= new List<(ThermalLink, bool)>()).Add((l, atA));
        }

        /// <summary>What a part's own devices make of its node: a motor's or a Peltier module's inner nodes, a cell's or a stand-in's capacity.</summary>
        private void PartsInside(ThermalNode node, double mass)
        {
            var (it, o) = (node.Item, node.Item.Object);
            if (node.Devices.OfType<DcMotor>().FirstOrDefault() is { } motor) SplitMotor(o, node, motor, mass);
            if (node.Devices.OfType<Peltier>().FirstOrDefault() is { } tec) SplitPeltier(node, tec);   // [cf-aktuator]
            // [shared] a stand-in body (nothing known of the part's shape: a 30 × 20 × 12 mm, 10 g box) holds the heat its
            // datasheet gives the part, not the box's: a quarter-watt resistor's body held fifty times its own and stayed
            // near the room's while its element read 87 °C (the test session). A mass given for the part is its own.
            if (it.HeatUnknown && !(o.MassKg is double given && given > 0))
            {
                double cth = 0;
                foreach (var d in node.Devices)
                    if (!(d is DcMotor || d is Battery) && DeviceThermal(d) is { } ts && ts.BodyCapacity > 0) cth += ts.BodyCapacity;
                if (cth > 0) node.Capacity = cth;
            }

            if (node.Devices.OfType<Battery>().FirstOrDefault() is { } battery)
            {
                // A cell stack: ~1 J/gK whatever the wrapping is.
                node.Capacity = Math.Max(0.05, mass * 1000);
                battery.Thermal.Driven = true;
                battery.Thermal.Follow(() => node.T);   // [hf-ortak-nesne] the cell reads its part's temperature, no copy
                _batteryThermal.Add((battery, node));
            }
        }

        /// <summary>
        /// [kart-isi] The parts of a design's board that hang on wires: each warms the body it has as an object of its own and gives its heat to
        /// the air round the board. All of them warmed the board; of several motors, cells or Peltier modules the first alone, and the others' heat was in no book.
        /// </summary>
        private void HangParts(ThermalNode board)
        {
            string prefix = WorldCircuit.Prefix(board.Item.Object.Id);
            foreach (var (full, (o, g)) in _circuit?.OnWires.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value)) ?? Array.Empty<(string, (WorldObject, WorldBodyGeometry))>())
            {
                if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var body = IsCoil(o) ? CoilGeometry(o) : g;
                var size = body.Max - body.Min;
                size = new Vec3(Math.Max(size.X, 0.002), Math.Max(size.Y, 0.002), Math.Max(size.Z, 0.001));
                SaneMass(o, size, body.MassKg, out double mass);
                double across = Math.Max(size.X, size.Y);
                var solid = body.Shape switch
                {
                    "sphere" => SceneBody.Sphere(full, Math.Max(across, size.Z) / 2, mass, default, "ABS"),
                    "cylinder-x" => SceneBody.Cylinder(full, Math.Max(size.Y, size.Z) / 2, size.X, mass, default, "ABS"),
                    "cylinder-y" => SceneBody.Cylinder(full, Math.Max(size.X, size.Z) / 2, size.Y, mass, default, "ABS"),
                    "cylinder-z" => SceneBody.Cylinder(full, across / 2, size.Z, mass, default, "ABS"),
                    "hull" when HullBody(full, body.Hull, mass, "ABS") is { } hull => hull,
                    _ => SceneBody.Box(full, size, mass, default, "ABS")
                };
                var it = new Item { Object = o, Body = solid, Sides = size, StandIn = body.Assumed, SpecificHeat = body.SpecificHeat, HeatSize = body.HeatSize, Mass = mass };
                var mat = MaterialOf(o).Structure();
                double area = Math.Max(1e-8, SkinOf(it, solid));
                var extent = ThermalSize(it);
                var shape = it.HeatSize is { } package ? CollisionShape.Box(package * 0.5) : solid.EffectiveShape;
                it.Body = board.Item.Body;   // the air it hangs in is the board's
                var node = new ThermalNode
                {
                    Item = it, Material = mat, Capacity = Math.Max(1e-5, mass * (it.SpecificHeat > 0 ? it.SpecificHeat : mat.SpecificHeat)), Area = area,
                    Across = Middle(extent), Rest = RestOver(extent, shape, area), Ball = shape?.Kind == ShapeKind.Sphere, T = board.T, Inner = true, Hung = true
                };
                foreach (var d in _circuit!.Compiled.DevicesOf(full))
                {
                    node.Devices.Add(d);
                    board.Devices.Remove(d);
                }

                _thermalNodes.Add(node);
                PartsInside(node, mass);
            }
        }

        /// <summary>The motor's inner nodes by its construction (see <see cref="MotorThermal"/>).</summary>
        private readonly List<PeltierThermal> _peltierThermal = new List<PeltierThermal>();

        /// <summary>[peltier-darbe] A thermoelectric module's faces, and what it carried (A·s) and its resistance made (J) since the last thermal step.</summary>
        private sealed class PeltierThermal
        {
            public Peltier Tec = null!;
            public ThermalNode Hot = null!, Cold = null!;
            public double Charge, HeatJ;
        }

        /// <summary>
        /// [cf-aktuator] A thermoelectric module's two faces: its object's node is its hot face (its +Z side, the module's
        /// top), an inner node its cold face (−Z); each holds half its heat and half its surface, and a part joined to it
        /// warms or cools the face on its side. The module's pumped heat goes in each thermal step (Q_h into the hot face,
        /// Q_c out of the cold one, its own conduction K·ΔT counted in them) and it reads both faces' temperatures, so its
        /// Seebeck EMF and its pumping follow them: powered it cools what is under it, heated across it generates.
        /// </summary>
        private void SplitPeltier(ThermalNode hot, Peltier tec)
        {
            // [peltier-yuz] its faces are plates of alumina, whatever its box is drawn of: what lies on one meets no plastic
            var plate = StructuralMaterial.For("SERAMİK");
            (plate.Name, plate.E, plate.Nu, plate.Yield, plate.Crushes, plate.Conductivity, plate.SpecificHeat, plate.Density) = ("Alümina", 3.2e11, 0.22, 3.5e8, 2.1e9, 24, 880, 3750);
            hot.Material = plate;
            hot.Capacity = Math.Max(0.01, hot.Capacity / 2);
            hot.Area /= 2;
            hot.Label = "sıcak yüz";
            var cold = new ThermalNode
            {
                Item = hot.Item, Material = hot.Material, Capacity = hot.Capacity, Area = hot.Area, Across = hot.Across, Rest = hot.Rest, T = hot.T,
                Label = "soğuk yüz", Inner = true
            };
            _thermalNodes.Add(cold);
            _peltierThermal.Add(new PeltierThermal { Tec = tec, Hot = hot, Cold = cold });
            tec.HotC = hot.T;
            tec.ColdC = cold.T;
        }

        /// <summary>[cf-aktuator] A thermoelectric module's face on the side of <paramref name="other"/>'s part (its hot face otherwise any node itself).</summary>
        private ThermalNode FaceToward(ThermalNode n, ThermalNode other)
        {
            foreach (var pt in _peltierThermal)
            {
                var (hot, cold) = (pt.Hot, pt.Cold);
                if (n != hot) continue;
                var body = hot.Item.Body;
                var local = body.Orientation.InverseRotate(other.Item.Body.Position - body.Position);
                return local.Z < 0 ? cold : hot;
            }

            return n;
        }

        private void SplitMotor(WorldObject o, ThermalNode mount, DcMotor motor, double mass)
        {
            string model = ((o.Parameters.TryGetValue("model", out var m) ? m : string.Empty) + " " + (o.PresetId ?? o.PartId ?? string.Empty)).ToUpperInvariant();
            var made = Design.MotorHeat.Of(model, mass, motor.GearRatio);   // [motor-isi] as the circuit's motor is
            var copper = StructuralMaterial.For("BAKIR");
            var steel = StructuralMaterial.For("ÇELİK");
            var mt = new MotorThermal { Motor = motor, Mount = mount };
            ThermalNode Inner(string label, StructuralMaterial mat, double kg, double cp, double areaM2) =>
                new ThermalNode { Item = mount.Item, Material = mat, Capacity = Math.Max(0.02, kg * cp), Area = areaM2, T = mount.T, Label = label, Inner = true };
            void Link(ThermalNode a, ThermalNode b, double g) => _thermalLinks.Add(new ThermalLink { A = a, B = b, G = g });

            if (made.Outrunner)
            {
                // Stator (copper + laminations) pressed onto the aluminium base the screws go into; the bell around it.
                mount.Material = StructuralMaterial.For("ALÜMİNYUM");
                mount.Label = "gövde (alüminyum)";
                double stator = made.WindingKg;
                mount.Capacity = Math.Max(0.05, (mass - stator) * mount.Material.SpecificHeat);
                mt.Winding = Inner("stator sargısı", copper, stator, 420, 1e-5);
                mt.Can = mount;
                Link(mt.Winding, mount, made.Through);
                mt.BellRadius = Design.MotorHeat.BellRadius;
            }
            else if (made.PlasticGears)
            {
                // Yellow TT: a steel can clipped into an ABS gearbox; the screws hold the gearbox.
                mount.Material = StructuralMaterial.For("ABS");
                mount.Label = "dişli kutusu (ABS)";
                mount.Capacity = Math.Max(0.05, Design.MotorHeat.GearboxShare * mass * mount.Material.SpecificHeat);
                mount.Area *= 0.7;
                mt.Can = Inner("motor gövdesi (çelik)", steel, Design.MotorHeat.CanShare * mass, Design.MotorHeat.CanHeat, Design.MotorHeat.CanArea);
                mt.Winding = Inner("sargı", copper, made.WindingKg, Design.MotorHeat.WindingHeat, 1e-5);
                Link(mt.Winding, mt.Can, made.Through);
                Link(mt.Can, mount, Design.MotorHeat.Clip);
                mt.GearShare = made.GearShare;
            }
            else
            {
                // A bare can, coreless or not, or a metal gear motor: the can / steel gearbox is what is clamped.
                mount.Material = steel;
                mount.Label = made.GearShare > 0 ? "gövde + metal dişli kutusu" : "motor gövdesi (çelik)";
                double w = made.WindingKg;
                mount.Capacity = Math.Max(0.02, (mass - w) * steel.SpecificHeat);
                mt.Winding = Inner("sargı", copper, w, 420, 1e-5);
                mt.Can = mount;
                Link(mt.Winding, mount, made.Through);
                mt.GearShare = made.GearShare;
            }

            // [shared] a motor with a datasheet thermal resistance of its own (an 8520's 40 K/W) runs in still air as its
            // circuit model does: the winding's share of it to the can (an 8520's 10 K/W; the construction's 25 K/W estimate
            // held its winding 60 K over the can and burnt it in half a minute on a thrust stand at 1.5 A), the rest from the
            // can to the room as the floor a draught or its prop's slipstream adds to
            if (Given(o, "cth") is var held && held > 0)
            {
                // [motor-isi] what its data sheet says it holds, parted as it is made
                double all = mt.Winding.Capacity + mount.Capacity + (mt.Can == mount ? 0 : mt.Can.Capacity);
                mt.Winding.Capacity *= held / all;
                mount.Capacity *= held / all;
                if (mt.Can != mount) mt.Can.Capacity *= held / all;
            }

            if (Given(o, "rth") is var rth && rth > 0)
            {
                double share = Math.Max(0.01, Math.Min(0.99, motor.WindingResistanceShare));
                foreach (var l in _thermalLinks)
                    if (l.A == mt.Winding) l.G = 1 / (share * rth);
                if (mt.Can == mount) mount.MotorRated = 1 / ((1 - share) * rth);
            }

            if (mt.Can != mount) _thermalNodes.Add(mt.Can);
            _thermalNodes.Add(mt.Winding);
            motor.Thermal.Driven = true;
            motor.Thermal.Follow(() => mt.Winding.T);   // [hf-ortak-nesne] the copper reads its winding's temperature, no copy
            motor.DriveCaseTemperature(mt.Can.T);   // [motor-thermal] the magnets sit in the can
            _motorThermal.Add(mt);
        }

        /// <summary>
        /// [shared] What boils away in a thermal step (its vapour power × the step / its latent heat) leaves the liquid's free
        /// surface, its highest particles, a particle's mass at a time; each start of boiling is reported.
        /// </summary>
        private void Boil(LiquidItem l, double h)
        {
            var kind = l.Body.Kind;
            double kg = l.BoilPower * h / kind.LatentHeatAt(l.BoilingPoint);
            l.Boiled += kg;
            Phase(SpeciesOf(l)).Boiled.Add(kg, l.BoilPower * h);   // [faz-degisim-izleme]
            l.BoilPending += kg;
            if (l.Boiling) return;
            l.Boiling = true;
            Scene.Report(new PhysicsEvent(Scene.Time, l.Object.Id, PhysicsEventKind.Information, EventCodes.LiquidBoiling, $"{l.Object.Name} ({kind.Name}) {l.BoilingPoint:0.#} °C'de kaynıyor",
                Invariant($"{l.Object.Name} ({EventCodes.En(kind.Name)}) is boiling at {l.BoilingPoint:0.#} °C"), l.T, false));
        }

        /// <summary>[shared] What has left a liquid as vapour, boiled or evaporated, leaves its surface a particle at a time.</summary>
        private static void TakeVapour(LiquidItem l)
        {
            int n = (int)Math.Floor(l.BoilPending / Math.Max(1e-12, l.Body.Mass));
            if (n > 0) l.BoilPending -= l.Body.Evaporate(n) * l.Body.Mass;
        }

        /// <summary>
        /// [shared] The air film over a liquid's surface: its density (kg/m³, the room's humidity in it), conductivity (W/m·K),
        /// kinematic viscosity and thermal diffusivity (m²/s), the vapour's diffusivity in it (m²/s, ∝ T^1.75/p), and the vapour's
        /// density at the surface (saturated) and in the room (kg/m³: its humidity's water; no other vapour).
        /// </summary>
        private static (double Rho, double K, double Nu, double Alpha, double D, double AtSurface, double InRoom) AirFilm(
            LiquidKind kind, double surfaceC, double airC, double humidity, double pressurePa, double extraVapour = 0)
        {
            double tf = (surfaceC + airC) / 2;
            double rho = RobotTwin.CoreSim.Sdk.Atmosphere.Density(tf, pressurePa, humidity);
            double k = 0.0241 + 7.6e-5 * tf;
            double nu = RobotTwin.CoreSim.Sdk.Atmosphere.Viscosity(tf) / rho, alpha = k / (rho * 1006);
            double d = kind.VapourDiffusivity * Math.Pow((tf + 273.15) / 298.15, 1.75) * 101325 / pressurePa;
            double inRoom = (kind.Vapour == "water" ? humidity * LiquidKind.Water.VapourDensity(airC) : 0) + Math.Max(0, extraVapour);
            return (rho, k, nu, alpha, d, kind.VapourDensity(surfaceC), inRoom);
        }

        /// <summary>
        /// [convection] A solid's convection coefficient in air (W/m²K), across the size the air flows round, its middle
        /// dimension D (a rod's or a resistor's diameter, a cube's side, a board's width): natural convection by Churchill and
        /// Chu's correlation, Nu = {0.6 + 0.387·Ra^⅙/[1 + (0.559/Pr)^(9/16)]^(8/27)}², forced by the air speed over it by
        /// Churchill and Bernstein's, Nu = 0.3 + 0.62·Re^½·Pr^⅓/[1 + (0.4/Pr)^⅔]^¼·[1 + (Re/282000)^⅝]^⅘, the two combined as
        /// (Nu_n³ + Nu_f³)^⅓; the air's properties at the film temperature, never under 2 W/m²K (a room's air is never quite
        /// still). A 60 mm block 20 K from the air: 5.0 W/m²K still; a 2 W resistor's 5 mm body 120 K over it: 17 W/m²K, 91 at
        /// 4 m/s. It was 10.45 − v + 10·√v whatever the part's size and temperature (a wind-chill formula for a person).
        /// [yuzey-alani] Those are an endless cylinder's, whose air carries next to nothing at rest: <paramref name="rest"/> is the part's
        /// own Nusselt number then (on D), in place of their 0.36. A <paramref name="ball"/> has laws of its own: Churchill's of 1983,
        /// 2 + 0.589·Ra^¼/[1 + (0.469/Pr)^(9/16)]^(4/9), and Whitaker's, (0.4·Re^½ + 0.06·Re^⅔)·Pr^0.4.
        /// </summary>
        /// <summary>[convection] The middle one of a box's three sides.</summary>
        private static double Middle(Vec3 size)
        {
            double a = Math.Abs(size.X), b = Math.Abs(size.Y), c = Math.Abs(size.Z);
            return Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
        }

        internal static double SolidConvection(double across, double surfaceC, double airC, double speed, double pressurePa, double humidity, out double still, double rest = 0.36, bool ball = false, double gravity = 9.81)
        {
            double tf = (surfaceC + airC) / 2;
            double rho = RobotTwin.CoreSim.Sdk.Atmosphere.Density(tf, pressurePa, humidity);
            double k = 0.0241 + 7.6e-5 * tf;
            double nu = RobotTwin.CoreSim.Sdk.Atmosphere.Viscosity(tf) / rho, alpha = k / (rho * 1006), pr = nu / alpha;
            double d = Math.Max(1e-4, across);
            double ra = gravity * Math.Abs(surfaceC - airC) / (tf + 273.15) * d * d * d / (nu * alpha);
            var (natural, forced) = Moved(ra, Math.Max(0, speed) * d / nu, pr, ball);
            still = Math.Max(2, (rest + natural) * k / d);
            return Math.Max(2, (rest + Math.Cbrt(natural * natural * natural + forced * forced * forced)) * k / d);
        }

        /// <summary>[yuzey-alani] What moving air or liquid adds to a body's Nusselt number at rest: by its own warmth and by the flow past it.</summary>
        private static (double Natural, double Forced) Moved(double ra, double re, double pr, bool ball)
        {
            if (ball)
                return (0.589 * Math.Pow(ra, 0.25) / Math.Pow(1 + Math.Pow(0.469 / pr, 9.0 / 16), 4.0 / 9), (0.4 * Math.Sqrt(re) + 0.06 * Math.Pow(re, 2.0 / 3)) * Math.Pow(pr, 0.4));
            double root = 0.6 + 0.387 * Math.Pow(ra, 1.0 / 6) / Math.Pow(1 + Math.Pow(0.559 / pr, 9.0 / 16), 8.0 / 27);
            return (root * root - 0.36, 0.62 * Math.Sqrt(re) * Math.Cbrt(pr) / Math.Pow(1 + Math.Pow(0.4 / pr, 2.0 / 3), 0.25) * Math.Pow(1 + Math.Pow(re / 282000, 5.0 / 8), 0.8));
        }

        /// <summary>
        /// [shared] A liquid's free surface in air at a temperature (°C), relative humidity (0–1) and pressure (Pa): its natural
        /// convection coefficient (W/m²K) over a horizontal surface (Lloyd and Moran: Nu = 0.54·Ra^¼, 0.15·Ra^⅓ past 10⁷, when the
        /// air over it is lighter; 0.27·Ra^¼ when heavier; L its area over its perimeter), the air lighter for its warmth and for
        /// the vapour in it (M_air/M_v − 1 of the vapour's density), never under 2 W/m²K (a room's air is never quite still); and
        /// what evaporates off it (kg/s): the Chilton–Colburn analogy's mass transfer h/(ρ·c_p·Le^⅔) times its vapour's density at
        /// the surface less the air's, raised by the vapour's own outflow through the still air (Stefan: ln((1 − x∞)/(1 − xₛ))/(xₛ − x∞)
        /// in mole fractions, a third more off 80 °C water). A square metre of water in a room evaporates as Shah's correlation of
        /// pool measurements gives, a small dish faster for each square metre (its thinner boundary layer).
        /// </summary>
        /// <remarks>
        /// [vapour] <paramref name="extraVapour"/> (kg/m³): the liquid's own vapour in the air it evaporates into, above the
        /// room's (a closed container's headspace filling with it): evaporation stops once that air holds as much as the
        /// surface does.
        /// </remarks>
        internal static double SurfaceExchange(LiquidKind kind, double tempC, double airC, double humidity, double pressurePa, double area, out double evaporation, double extraVapour = 0, double column = 0, double gravity = 9.81)
        {
            var f = AirFilm(kind, tempC, airC, humidity, pressurePa, extraVapour);
            double film = (tempC + airC) / 2 + 273.15;
            double buoyancy = (tempC - airC) / film + (kind.MolarMass > 0 ? (0.028965 / kind.MolarMass - 1) * (f.AtSurface - f.InRoom) / f.Rho : 0);
            double lc = Math.Max(1e-3, Math.Sqrt(Math.Max(area, 1e-8) / Math.PI) / 2);
            double ra = gravity * Math.Abs(buoyancy) * lc * lc * lc / (f.Nu * f.Alpha);
            double nusselt = buoyancy > 0 ? (ra < 1e7 ? 0.54 * Math.Pow(ra, 0.25) : 0.15 * Math.Pow(ra, 1.0 / 3)) : 0.27 * Math.Pow(ra, 0.25);
            double hc = Math.Max(2, nusselt * f.K / lc);
            evaporation = 0;
            // [vapour] the air's vapour at the surface's temperature, as the same partial pressure (Sandbox/WorldPhysics.Vapour.cs)
            double far = SamePressure(f.InRoom, airC, tempC);
            if (kind.MolarMass > 0 && f.AtSurface > far)
            {
                double xs = Math.Min(0.99, kind.VapourPressure(tempC) / pressurePa);
                // the far air's vapour as a mole fraction (ideal gas): the room's humidity, and a headspace's own
                double xr = Math.Min(xs, f.InRoom * 8.314462 * (airC + 273.15) / (Math.Max(1e-3, kind.MolarMass) * pressurePa));
                double stefan = xs - xr > 1e-9 ? Math.Log((1 - xr) / (1 - xs)) / (xs - xr) : 1;
                double hm = hc / (f.Rho * 1006 * Math.Pow(f.Alpha / f.D, 2.0 / 3));
                if (column > 0)
                {
                    // [vapour] down an open vessel the vapour first crosses the air column to the rim: diffusion, quickened by
                    // the column's own convection where its air is lighter at the bottom (warmer, or moister: Globe and
                    // Dropkin's layer heated from below, Sh = 0.069·Ra^⅓·Pr^0.074, never under 1), in series with the rim's
                    // h_m. A cup of 40 °C water 85 mm down in a 40 °C room evaporated as from a bare surface, ~40 times its
                    // diffusion limit.
                    double raColumn = gravity * Math.Max(0, buoyancy) * column * column * column / (f.Nu * f.Alpha);
                    double sh = Math.Max(1, 0.069 * Math.Cbrt(raColumn) * Math.Pow(f.Nu / f.Alpha, 0.074));
                    hm = 1 / (1 / hm + column / (sh * f.D));
                }

                evaporation = hm * area * (f.AtSurface - far) * stefan;
            }

            return hc;
        }

        /// <summary>[shared] Sets a part's temperature now, as a heater would bring it there (a test's shortcut): at its size at that temperature too.</summary>
        internal void SetTemperature(string objectId, double tempC)
        {
            if (!_thermal.TryGetValue(objectId, out var n)) return;
            n.T = n.T0 = tempC;
            if (n.Field != null)
                for (int c = 0; c < n.Field.Count; c++) n.Field.T[c] = n.Field.T0[c] = tempC;
            Expand(n);   // [isi-genlesme]
        }

        /// <summary>[shared] What a part's own parameters state under this name (its rth, K/W; its cth, J/K), 0 when it takes its model's default.</summary>
        private double Given(WorldObject o, string name) =>
            _circuit != null && (_circuit.ComponentRef(o.Id) ?? o.Id) is { } r && _circuit.PartParameters.TryGetValue(r, out var ps) && ps.TryGetValue(name, out var v)
                ? Math.Max(0, Design.SiValue.Parse(v, 0))
                : 0;

        /// <summary>
        /// [shared] A liquid's natural convection coefficient (W/m²K) on a small part: still water's ~500, thinner for a more
        /// viscous liquid as (μ_water/μ)^¼ (sunflower oil ~180, honey ~50). The liquid itself warms with what it takes (one
        /// temperature for all of it, from its "temperature" parameter, the room's by default) and gives it to the air over its
        /// free surface.
        /// </summary>
        public static double LiquidConvection(LiquidKind kind, double tempC = 20) =>
            500 * Math.Pow(0.001 / Math.Max(1e-4, double.IsNaN(tempC) ? kind.Viscosity : kind.ViscosityAt(tempC)), 0.25);

        private static Vec3 SizeOf(SceneBody body)
        {
            var solid = Analysis.Geometry.Solid.FromShape(body.EffectiveShape);
            var size = solid?.Bounds.Size ?? new Vec3(0.02, 0.02, 0.02);
            return new Vec3(Math.Max(1e-4, size.X), Math.Max(1e-4, size.Y), Math.Max(1e-4, size.Z));
        }

        /// <summary>[shared] The part's extent for its heat: a flexible body's whole length, not its first piece.</summary>
        private static Vec3 ThermalSize(Item it) => it.Flex != null ? FlexSize(it.Object) : it.HeatSize ?? SizeOf(it.Body);

        private static double BoxArea(Vec3 s) => 2 * (s.X * s.Y + s.Y * s.Z + s.Z * s.X);

        /// <summary>
        /// [yuzey-alani] A rigid part's surface (m²): its shape's own, a tube's inside with its outside, a model's mesh. It was that of the
        /// box round it, 1.27 times a cylinder's and 1.91 times a ball's, and they lost heat by it.
        /// </summary>
        private static double SkinOf(Item it, SceneBody body)
        {
            var o = it.Object;
            if (it.HeatSize is { } package && ReferenceEquals(body, it.Body)) return BoxArea(package);   // [govde-zarf] not its leads
            double box = BoxArea(SizeOf(body));
            if (ReferenceEquals(body, it.Body) && it.Broken == null)
            {
                double wall = Param(o, "tube.wall", 0), ro = o.SizeX / 2;
                if (o.Kind == WorldObjectKind.Body && o.Shape == "cylinder" && wall > 0 && wall < ro)
                {
                    double ri = ro - wall, bottom = Math.Max(0, Math.Min(o.SizeZ, Param(o, "tube.bottom", 0)));
                    return 2 * Math.PI * (ro * o.SizeZ + ri * (o.SizeZ - bottom) + (bottom > 0 ? ro * ro : ro * ro - ri * ri));
                }

                // (a scan's inner faces count as surface too: never past what two boxes have)
                if (body.Pieces is { Length: > 0 } && o.Mesh != null && SolidMeshOf(it, body) is { } own) return Math.Min(2 * box, own.SurfaceArea());
            }

            return body.Pieces is { Length: > 0 } ? box : body.EffectiveShape switch
            {
                { Kind: ShapeKind.Sphere } s => 4 * Math.PI * s.Radius * s.Radius,
                { Kind: ShapeKind.Cylinder } s => 2 * Math.PI * s.Radius * (s.Radius + 2 * s.HalfHeight),
                { Kind: ShapeKind.ConvexHull } s when MeshOf(s) is { } hull => hull.SurfaceArea(),
                _ => box
            };
        }

        /// <summary>
        /// [yuzey-alani] A body's Nusselt number on √A where the air stands still: what conduction alone carries off it, 2√π for a ball
        /// (Nu 2 on its diameter), 3.19 for a thin disc, 3.39 for a cube, more for a long bar (Yovanovich's shape factors, within 2 % of
        /// those). A small part gives its heat by this as much as by the air it sets moving.
        /// </summary>
        internal static double RestOf(Vec3 size, CollisionShape? shape)
        {
            if (shape?.Kind == ShapeKind.Sphere) return 2 * Math.Sqrt(Math.PI);
            if (shape?.Kind == ShapeKind.Cylinder)
            {
                double slim = shape.HalfHeight / shape.Radius;
                return (3.1915 + 2.7726 * Math.Pow(slim, 0.76)) / Math.Sqrt(1 + 2 * slim);
            }

            double b = Middle(size), a = Math.Max(size.X, Math.Max(size.Y, size.Z)), c = Math.Min(size.X, Math.Min(size.Y, size.Z));
            double tall = a * c <= b * b ? c / Math.Sqrt(a * b) : a / Math.Sqrt(b * c);   // a plate by its thickness, a bar by its length
            return (3.192 + 1.868 * Math.Pow(tall, 0.76)) / Math.Sqrt(1 + 1.189 * tall);
        }

        /// <summary>[yuzey-alani] The same on the size the air flows round, over the whole <paramref name="area"/> (a tube's inside too, which still air leaves no more heat by).</summary>
        private static double RestOver(Vec3 size, CollisionShape? shape, double area)
        {
            double outer = shape?.Kind == ShapeKind.Cylinder ? 2 * Math.PI * shape.Radius * (shape.Radius + 2 * shape.HalfHeight) : BoxArea(size);
            return RestOf(size, shape) * Math.Sqrt(Math.Min(outer, area)) * Middle(size) / area;
        }

        private static double Footprint(ThermalNode n)
        {
            var s = ThermalSize(n.Item);
            return Math.Max(s.X * s.Y, Math.Max(s.Y * s.Z, s.Z * s.X));
        }

        /// <summary>
        /// Temperature of an object (°C): its hottest outer surface (a TT motor's can, not its gearbox; the hottest cell of a
        /// part with a temperature field); ambient when unknown.
        /// </summary>
        public double TemperatureOf(string objectId)
        {
            foreach (var l in _liquids)
                if (string.Equals(l.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)) return double.IsNaN(l.T) ? Param(l.Object, "temperature", _ambient) : l.T;   // [shared] a liquid's own
            if (!_thermal.TryGetValue(objectId, out var n)) return _ambient;
            double t = NodesOf(n).Max(p => p.Field?.Hottest ?? p.T);   // [kirilma-sonuclari] a broken part's hottest piece
            foreach (var mt in _motorThermal)
                if (mt.Mount == n) t = Math.Max(t, mt.Can.T);
            return t;
        }

        /// <summary>
        /// [h-isil-ayrim] A part's temperatures apart (°C): its outer surface's hottest and its area-weighted mean, its core (the
        /// cell nearest its middle), its heat-capacity mean and its coldest; a part of one temperature (no field) is "lumped",
        /// all of them its one. Null for an object with no thermal node.
        /// </summary>
        public (double SurfaceMax, double SurfaceMean, double Core, double Mean, double Min, double Max, bool Lumped)? ThermalDetail(string objectId)
        {
            if (!_thermal.TryGetValue(objectId, out var n)) return null;
            if (n.Field is not { } f || f.Count == 0) return (n.T, n.T, n.T, n.T, n.T, n.T, true);
            double sMax = double.NegativeInfinity, sSum = 0, sArea = 0, cSum = 0, cap = 0;
            var mid = Vec3.Zero;
            for (int c = 0; c < f.Count; c++)
            {
                cSum += f.C[c] * f.T[c];
                cap += f.C[c];
                mid += f.Grid.Centre(c) * f.C[c];
                if (f.Area[c] > 0)
                {
                    sMax = Math.Max(sMax, f.T[c]);
                    sSum += f.Area[c] * f.T[c];
                    sArea += f.Area[c];
                }
            }

            mid = cap > 0 ? mid * (1 / cap) : mid;
            int core = 0;
            double best = double.PositiveInfinity;
            for (int c = 0; c < f.Count; c++)
            {
                double d = (f.Grid.Centre(c) - mid).LengthSquared;
                if (d < best)
                {
                    best = d;
                    core = c;
                }
            }

            double mean = cap > 0 ? cSum / cap : f.T.Average();
            if (sArea <= 0)
            {
                sMax = f.Hottest;
                sSum = mean;
                sArea = 1;
            }

            return (sMax, sSum / sArea, f.T[core], mean, f.Coldest, f.Hottest, false);
        }

        /// <summary>Every thermal node of an object with its temperature (gearbox, can, winding …), of a board also what hangs on its wires, by designator.</summary>
        public IReadOnlyList<(string Label, double T)> PartTemperatures(string objectId)
        {
            var list = new List<(string, double)>();
            if (!_thermal.TryGetValue(objectId, out var n)) return list;
            list.Add((n.Label.Length > 0 ? n.Label : n.Material.Name, n.T));
            foreach (var mt in _motorThermal)
            {
                if (mt.Mount != n) continue;
                if (mt.Can != n) list.Add((mt.Can.Label, mt.Can.T));
                list.Add((mt.Winding.Label, mt.Winding.T));
            }

            if (n.Item.Object.Kind == WorldObjectKind.Board)
                foreach (var hung in _thermalNodes)
                    if (hung.Hung && ReferenceEquals(hung.Item.Body, n.Item.Body)) list.Add((hung.Item.Object.Id.Substring(objectId.Length + 1), _motorThermal.Find(m => m.Mount == hung)?.Can.T ?? hung.T));
            return list;
        }

        /// <summary>Temperature of the part's mounting face (what its screws touch: a TT's gearbox), °C.</summary>
        public double MountTemperatureOf(string objectId) => _thermal.TryGetValue(objectId, out var n) ? n.T : _ambient;

        /// <summary>Heat currently generated in an object, all its nodes together (W).</summary>
        public double HeatOf(string objectId)
        {
            if (!_thermal.TryGetValue(objectId, out var n)) return 0;
            double p = n.Power + (n.Field?.Local.Sum() ?? 0);
            foreach (var mt in _motorThermal)
                if (mt.Mount == n) p += mt.Winding.Power + (mt.Can != n ? mt.Can.Power : 0);
            return p;
        }

        /// <summary>Material state at the object's temperature ("katı", "yumuşamaya yaklaşıyor", "yumuşadı", "eriyor").</summary>
        public string MaterialStateOf(string objectId) => _thermal.TryGetValue(objectId, out var n) ? n.State : "katı";

        /// <summary>The structural material of an object at its current temperature.</summary>
        public StructuralMaterial? MaterialOf(string objectId) => _thermal.TryGetValue(objectId, out var n) ? n.Material : null;

        /// <summary>Air speed over a part's surface (m/s): its motion through the wind plus any propeller slipstream it sits in.</summary>
        public double AirSpeedOver(string objectId) => _thermal.TryGetValue(objectId, out var n) ? AirSpeedAt(n) : 0;

        private double AirSpeedAt(ThermalNode n, (double Density, double Viscosity, Vec3 Velocity)? water = null)
        {
            var body = n.Item.Body;
            var p = body.Position;
            var flow = water?.Velocity ?? Scene.WindAt(p);
            double v = ((body.Goes ? body.Velocity : Vec3.Zero) - flow).Length;
            double rho = water?.Density ?? Scene.AirDensity;
            if (rho <= 0) return 0;
            foreach (var pr in Scene.Propellers) v = Math.Max(v, SlipOver(pr, p, rho));
            return v + n.SelfAir;
        }

        /// <summary>A propeller's slipstream at a point (m/s); 0 outside it.</summary>
        private static double SlipOver(Propeller pr, Vec3 p, double rho)
        {
            if (pr.Body == null || pr.Detached || Math.Abs(pr.Thrust) < 1e-4 || rho <= 0) return 0;
            var axis = pr.Body.Orientation.Rotate(pr.Axis).Normalized();
            var dir = axis * -Math.Sign(pr.Thrust);   // the slipstream leaves against the thrust
            double r = pr.Diameter / 2, area = Math.PI * r * r;
            double vi = Math.Sqrt(Math.Abs(pr.Thrust) / (2 * rho * area));   // induced velocity at the disc
            var d = p - pr.Body.Position;
            double along = d.Dot(dir);
            if (along < -0.02 || along > 8 * pr.Diameter) return 0;
            double radial = (d - dir * along).Length;
            if (radial > 1.1 * r) return 0;
            // Actuator disc: v_i at the disc, rising to 2·v_i in the contracted wake.
            return vi * (1 + Math.Max(0, along) / Math.Sqrt(along * along + r * r));
        }

        /// <summary>
        /// [contact-heat] The share of a rubbing or striking contact's heat the first body takes: the surfaces' effusivities
        /// √(kρc) decide it (both see the same contact temperature): a steel block on a wooden floor keeps 98 % of it, a PLA
        /// one on concrete 24 %.
        /// </summary>
        private double ContactHeatSplit(SceneBody a, SceneBody? b)
        {
            double ea = Effusivity(a), eb = b != null ? Effusivity(b) : FloorEffusivity(Scene.GroundMaterialAt(a.Position.X, a.Position.Y));
            return ea / (ea + eb);
        }

        private double Effusivity(SceneBody body)
        {
            var m = _thermalByBody.TryGetValue(body, out var n) ? n.Material : null;
            return m != null ? Math.Sqrt(m.Conductivity * m.Density * m.SpecificHeat) : 600;
        }

        /// <summary>[contact-heat] A floor's effusivity √(kρc) (W·s^½/m²K), by its surface material.</summary>
        private static double FloorEffusivity(string floor) => floor switch
        {
            "concrete" => 1680,
            "asphalt" => 1260,
            "tile" => 1390,
            "glass" => 1450,
            "ice" => 2030,
            "steel" => 13900,
            "aluminium" => 20100,
            "carpet" => 120,
            "grass" => 600,
            "sand" => 600,
            "regolith" => 300,
            "rubber" => 590,
            "wood" => 320,
            "mdf" => 360,
            "paper" => 330,
            _ => 540   // a plastic
        };

        private void StepThermal(double dt, AnalogSimulator? sim)
        {
            if (_thermal.Count == 0) return;
            _thermalPending += dt;
            if (_cast != null) ShareOfCast(dt);   // [gorus-yayili] this step's share of the thermal views' cast (Sandbox/WorldPhysics.Radiation.cs)
            // [dr-sigorta-enerji] the devices' losses over every physics step, as the cells' energy is booked: sampled at
            // the thermal step alone, what a fuse took before it opened between two samples heated nothing and the
            // ledger lost it (85 % of a short through 1 Ω)
            if (sim != null) GatherLosses(dt, sim);
            if (_thermalPending < ThermalStep) return;
            double h = _thermalPending;
            _thermalPending = 0;
            if (_fastened.Count > 0) WeakenFastenings();   // [fasten] from the temperatures of the last thermal step

            double booked = 0;   // [cf-enerji-defteri] the circuit's losses into the parts' heat
            foreach (var n in _thermalNodes)
            {
                n.Power = sim == null || !n.Whole ? 0 : n.LossJ / h;   // their mean over the thermal step
                n.LossJ = 0;
                booked += n.Power;
                if (n.Field != null) Array.Clear(n.Field.Local, 0, n.Field.Count);
            }

            Energy.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, booked * h, "parça kaybı");
            if (sim != null)
            {
                foreach (var mt in _motorThermal)
                {
                    double copper = mt.CopperJ / h, friction = mt.FrictionJ / h, gear = mt.GearJ / h;
                    mt.CopperJ = mt.FrictionJ = mt.GearJ = 0;
                    mt.Winding.Power = copper;
                    mt.Can.Power += friction * (1 - mt.GearShare);
                    mt.Mount.Power += friction * mt.GearShare + gear;   // [phys] a loaded gear train heats its gearbox
                    Energy.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, (copper + friction + gear) * h, "motor");
                    if (mt.BellRadius > 0) mt.Mount.SelfAir = Design.MotorHeat.BellAir * Math.Abs(mt.Motor.AngularVelocity) * mt.BellRadius;
                }

                for (int i = 0; i < _batteryThermal.Count; i++)
                {
                    var n = _batteryThermal[i].Node;
                    double q = i < _batteryLossJ.Length ? _batteryLossJ[i] / h : 0;
                    if (i < _batteryLossJ.Length) _batteryLossJ[i] = 0;
                    n.Power += q;
                    Energy.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, q * h, "hücre direnci");
                    double fire = _batteryThermal[i].Battery.TakeFire();   // [hucre-yangini] of what its reactions give off, the share its body keeps
                    if (fire <= 0) continue;
                    n.Power += fire / h;
                    Energy.Book(EnergyAccount.Room, EnergyAccount.Thermal, fire, "hücre yangını");
                }
            }

            // [cf-aktuator] a thermoelectric module's pumped heat: Q_h into its hot face, Q_c out of its cold one
            // [peltier-darbe] by all it carried over the thermal step: read at the step's end alone, one pulsed at 100, 490 or 1000 Hz was
            // always met in its pause and pumped nothing of the 310 J its supply gave
            foreach (var pt in _peltierThermal)
            {
                var (into, from) = pt.Tec.Faces(pt.Charge, pt.HeatJ, h);
                pt.Charge = pt.HeatJ = 0;
                pt.Hot.Power += into / h;
                pt.Cold.Power -= from / h;
                Energy.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, into - from, "Peltier");
            }

            // [bearing-heat] a bearing's friction turns into heat where it sits: half in each part it joins (a pin in a
            // printed hinge warms the PLA around it, which softens near its glass transition as any warm part does).
            // [cf-enerji-defteri] all of a joint's friction (its own, its gears' mesh, its bearing's), as the solver took
            // it over the thermal step: it was the bearing's friction × the speed at the step's end
            _bearingHeat.Clear();
            foreach (var sj in Scene.Joints)
            {
                double w = sj.TakeFrictionHeat() / h;
                if (!(w > 0) || !double.IsFinite(w)) continue;
                _bearingHeat[sj.Id] = w;
                var na = _thermalByBody.TryGetValue(sj.Through ?? sj.A, out var a) ? a : null;
                var nb = sj.B != null && _thermalByBody.TryGetValue(sj.B, out var b) ? b : null;
                // [cf-enerji-defteri] into the parts it joins; a joint between parts without heat (the world's frame, a
                // fixed anchor) warms the room
                if (na != null || nb != null) Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Thermal, w * h, "yatak");
                else Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Room, w * h, "yatak (oda)");
                // [e-render-fizik] where it turns: the cells at its anchor
                var atA = sj.Through != null ? sj.WorldAnchor : sj.A.Position + sj.A.Orientation.Rotate(sj.LocalAnchorA);
                var atB = sj.B != null ? sj.B.Position + sj.B.Orientation.Rotate(sj.LocalAnchorB) : atA;
                if (na != null && nb != null && !sj.FrictionInParent)
                {
                    HeatAt(na, sj.Through ?? sj.A, atA, w / 2);
                    HeatAt(nb, sj.B!, atB, w / 2);
                }
                else if (na != null)
                {
                    // [rotor-kuru] a motor's shaft: what its brushes and bearings make of it is in its can, the gears' in the gearbox
                    if (sj.FrictionInParent && _motorThermal.Find(m => m.Mount == na) is { } mt && mt.Can != na)
                    {
                        double dry = Math.Min(w, mt.Motor.CoulombFriction * Math.Abs(mt.Motor.AngularVelocity)) * (1 - mt.GearShare);
                        mt.Can.Power += dry;
                        w -= dry;
                    }

                    HeatAt(na, sj.Through ?? sj.A, atA, w);
                }
                else if (nb != null) HeatAt(nb, sj.B!, atB, w);
            }

            // [contact-heat] friction's and impacts' heat where the surfaces touched
            double intoBodies = 0;
            foreach (var b in Scene.Bodies)
            {
                if (!(b.ContactHeat > 0)) continue;   // a soft contact's give-back still to net against its heat
                if (_thermalByBody.TryGetValue(b, out var n))
                {
                    TakeContactHeat(n, b, h);
                    intoBodies += b.ContactHeat;
                }

                b.ContactHeat = 0;
                if (b.ContactHeatCells != null) Array.Clear(b.ContactHeatCells, 0, b.ContactHeatCells.Length);
            }

            BookContacts(intoBodies);   // [cf-enerji-defteri]

            if (_vessels.Count > 0)
                foreach (var n in _thermalNodes)
                    if (!n.Inner)
                    {
                        double gas = TakeGasHeat(n.Item.Object.Id, h);
                        n.Power += gas;   // [gas] hot gas heats the vessel wall
                        double jet = TakeJetHeat(n.Item.Object.Id, h);   // a jet what it hits, [e-render-fizik] where it hits
                        Energy.Book(EnergyAccount.Room, EnergyAccount.Thermal, (gas + jet) * h, "sıcak gaz");
                        if (jet > 0 && n.Field != null && _jetSpot.TryGetValue(n.Item.Object.Id, out var spot)) HeatAt(n, n.Item.Body, spot, jet);
                        else n.Power += jet;
                    }

            if (_keepHeat) HoldHeat(h);   // [render-isi] Sandbox/WorldPhysics.DeviceHeat.cs
            SolveHeat(h);
        }

        /// <summary>[cekim-isi] [hava-basinci] The circuit's heated wires lose their warmth to the world's own air, under its own gravity.</summary>
        private void HangWires(double fall)
        {
            if (_circuit == null || (_wiresFall == fall && _wiresAir == _pressure)) return;
            (_wiresFall, _wiresAir) = (fall, _pressure);
            foreach (var d in _circuit.Compiled.Circuit.Devices)
                if (d is Analog.Devices.HeatedWire wire) (wire.Gravity, wire.AirPressure) = (fall, _pressure);
        }

        private double _wiresFall = 9.81, _wiresAir = 101325;

        /// <summary>The second half of a thermal step: the parts' heat as it stands, through the network, the liquids and the air, over <paramref name="h"/>.</summary>
        private void SolveHeat(double h)
        {
            // Convection (natural → forced by the real air speed) and linearised radiation to ambient; [shared] the part of its
            // surface a liquid wets gives its heat to the liquid instead (still water ~500 W/m²K against the air's ~10).
            const double sigma = 5.670374419e-8;
            double fall = Scene.Gravity.Length;   // [cekim-isi] warm air rises by the world's own gravity: on the Moon it cools a part less
            HangWires(fall);
            if (Scene.Propellers.Count > 0 || _blown.Count > 0) NoteBlown();   // [cizge-neden] Sandbox/WorldPhysics.Graph.cs
            UpdateTouching(h);   // [temas-isi] what rests on what, and how well it conducts (Sandbox/WorldPhysics.TouchHeat.cs)
            UpdateRadiation(h);   // [d4-11] the parts' view of each other as they now stand (Sandbox/WorldPhysics.Radiation.cs)
            foreach (var n in _thermalNodes)
            {
                double v = AirSpeedAt(n);
                double across = n.Across > 0 ? n.Across : Math.Sqrt(n.Area / Math.PI), rest = n.Rest > 0 ? n.Rest : 0.36;
                double hc = SolidConvection(across, n.T, _ambient, v, _pressure, _humidity, out double hStill, rest, n.Ball, fall);   // [convection]
                double tk = n.T + 273.15, ta = _ambient + 273.15;
                double hr = n.Material.Emissivity * sigma * (tk * tk + ta * ta) * (tk + ta);
                double stillAir = hStill + hr;
                // [acik-su-isi] in a pool, a lake or the sea it is the water that cools it, and the water lets no radiation through
                // (a robot's motor under water was cooled by air: 9 W took it to 250 °C)
                bool sunk = false;
                if (_waters.Count > 0 && WaterAt(n.Item.Body.Position) is { } open)
                {
                    sunk = true;
                    v = AirSpeedAt(n, open);
                    hc = WaterConvection(OpenLiquidAt(n.Item.Body.Position), across, n.T, _ambient, v, rest, n.Ball, _pressure, fall);
                    hr = 0;
                }

                double wet = 0;
                n.Wet.Clear();
                var field = n.Field;
                var wetCells = field != null && _liquids.Count > 0 ? new double[field.Count] : null;
                field?.WetShares.Clear();
                if (_liquids.Count > 0 && n.Solids.Count > 0)
                {
                    foreach (var l in _liquids)
                    {
                        double a = 0;
                        foreach (var b in n.Solids) a += l.Body.WettedArea(b);
                        if (!(a > 0)) continue;
                        a = Math.Min(a, n.Area - wet);
                        if (!(a > 0)) continue;
                        wet += a;
                        n.Wet.Add((l, LiquidConvection(l.Body.Kind, l.T) * a));
                        if (field != null) field.WetShares.Add(WetShares(n, l, a, wetCells!));
                    }
                }

                // [f-kiragi] a layer of frost insulates its surface: its resistance in series with the air's
                double dry = Math.Max(0, n.Area - wet - n.Covered);
                double frost = FrostResistance(n, dry);
                n.GAmbient = dry / (1 / (hc + hr) + frost);
                if (field != null)
                {
                    // [e-render-fizik] each cell to the room over its dry surface, its radiation at its own temperature
                    n.GAmbient = 0;
                    for (int c = 0; c < field.Count; c++)
                    {
                        double tc = field.T[c] + 273.15;
                        double hrc = sunk ? 0 : n.Material.Emissivity * sigma * (tc * tc + ta * ta) * (tc + ta);
                        field.Air[c] = Math.Max(0, field.Area[c] - (wetCells?[c] ?? 0) - (n.CoveredCells?[c] ?? 0)) / (1 / (hc + hrc) + frost);
                        n.GAmbient += field.Air[c];
                    }
                }
                // [d4-11] what of its surface sees another part radiates to that part (its link), not to the room
                if (n.Shaded > 0 && n.GAmbient > 0)
                {
                    double keep = Math.Max(0, 1 - hr * Math.Min(n.Shaded, dry) / n.GAmbient);
                    n.GAmbient *= keep;
                    if (field != null)
                        for (int c = 0; c < field.Count; c++) field.Air[c] *= keep;
                }

                // [temas-isi] what stands on the ground gives it heat too
                if (n.GGround > 0)
                {
                    n.GAmbient += n.GGround;
                    if (field != null && n.GroundCells != null)
                        for (int c = 0; c < field.Count; c++) field.Air[c] += n.GroundCells[c];
                }

                double dew = sunk ? 0 : RoomDew(n, hc, dry, h);
                n.Power += dew;   // [vapour] the room's moisture: dew on it, or its condensate drying
                Energy.Book(EnergyAccount.Room, EnergyAccount.Thermal, dew * h, "çiy");
                // [shared] as well cooled in still air as its best-rated part says: what its surface's still-air convection and
                // radiation fall short of are its leads, its board, its mount, which conduct whatever the air does (a draught,
                // a prop's slipstream or a liquid cools the surface on top of them; they used to make up only the shortfall,
                // so a rated part in a draught ran as hot as in still air)
                double rated = 0, apart = 0;
                if (n.Whole)
                    foreach (var d in n.Devices)
                        if (d is DcMotor && n.MotorRated >= 0) rated = Math.Max(rated, n.MotorRated);
                        else if (DeviceThermal(d) is { } ts && ts.ThermalResistance > 0)
                        {
                            if (d.OwnPackage) apart += 1 / ts.OuterResistance;   // [isi-ayri-paket] nine LEDs of a strip cool side by side: through one's 300 K/W its 1.5 W read 490 °C
                            else if (d.ChipPackage != null) rated = Math.Max(rated, 1 / ts.ThermalResistance);   // [regulator-siniri] a chip's own copper is not its board's surface
                            else rated = Math.Max(rated, 1 / ts.OuterResistance);   // [paket-isi] what lies between its junction and its body is not the body's
                        }

                rated += apart;
                n.Rated = rated;
                n.GStill = stillAir * n.Area;
                n.GRated = Math.Max(0, rated - n.GStill);
                if (n.Item.HeatUnknown && rated > 0 && n.GStill > rated)
                {
                    // [shared] a stand-in body's surface sheds what the part's datasheet says, not the box's (a draught still
                    // adds to it in proportion): the element then reads its body's temperature
                    double f = rated / n.GStill;
                    n.GAmbient *= f;
                    n.GStill = rated;
                    n.GRated = 0;
                }
            }

            if (_heatSources.Count > 0) HeatSourcesIn();   // [fir-isi] a body's own heater; a thermostat's is found in the sweeps

            CrossParts(h);   // [bag-isisi]

            // Backward Euler on the network, Gauss–Seidel sweeps (unconditionally stable). Each sweep solves the same step from
            // T(n): it used the last sweep's T instead, so three sweeps were three steps and every part heated and cooled three
            // times too fast (a 20 mm steel cube in still air lost 1.76 K in 10 s for the 0.60 K its 12.8 W/m²K give).
            foreach (var n in _thermalNodes)
            {
                n.T0 = n.T;
                if (n.Field != null) Array.Copy(n.Field.T, n.Field.T0, n.Field.Count);
            }
            // [shared] a liquid is a node of its own: what it holds (its mass's c_p), its free surface to the air (natural
            // convection and water's radiation, ε 0.95; the surface the area it covers from above: a glass's mouth, a puddle's
            // top. Its volume over its depth fell to 1/50 when a splash threw one particle a metre up)
            MeetLiquids();
            foreach (var l in _liquids)
            {
                if (double.IsNaN(l.T)) l.T = Param(l.Object, "temperature", _ambient);
                l.T0 = l.T;
                double held = l.Capacity;
                l.Capacity = Math.Max(1e-3, l.Body.TotalMass * l.Body.Kind.SpecificHeat);
                // [cf-enerji-defteri] what evaporated or boiled off took its warmth with it (c·(T − T_room) beside its latent
                // heat), what dripped back brought its own
                if (held > 0) Energy.Book(EnergyAccount.Thermal, EnergyAccount.Vapour, (held - l.Capacity) * (l.T - _ambient), "buharın duyulur ısısı");
                double surface = l.Surface;
                double tk = l.T + 273.15, ta = _ambient + 273.15;
                // [shared] natural convection over its free surface, the air over it lighter for its warmth and its vapour, and
                // what evaporates off it (it used to lose heat to the air at a still 10.45 W/m²K and never evaporate)
                // [vapour] under a lid it evaporates into the headspace's air, not the room's (Sandbox/WorldPhysics.Vapour.cs)
                double extra = HeadspaceVapour(l);
                l.Column = OpenColumn(l);   // [vapour] an open vessel's air column to its rim
                // under a lid the vapour crosses the air to the headspace's well-mixed middle: half the height to the lid
                double column = l.Column > 0 ? l.Column : HeadspaceOf(l) is { } closed ? (closed.Top - closed.Bottom) / 2 : 0;
                double hc = SurfaceExchange(l.Body.Kind, l.T, _ambient, _humidity, _pressure, surface, out double evaporation, extra, column, fall);
                l.GAir = (hc + 0.95 * sigma * (tk * tk + ta * ta) * (tk + ta)) * surface;
                l.Evaporation = evaporation;
                l.EvaporationHeat = evaporation * l.Body.Kind.LatentHeatAt(l.T);
                // [e-buhar-basinc] under a closed cover it boils at its headspace's pressure (a pressure cooker's 120 °C at 2 bar)
                l.BoilingPoint = l.Body.Kind.BoilingPointAt(HeadspaceOf(l) is { Vented: false } shut ? shut.Pressure : _pressure);
                if (_liquidWets.TryGetValue(l, out var list)) list.Clear();
                else _liquidWets[l] = new List<(ThermalNode, double)>();
            }

            foreach (var n in _thermalNodes)
                foreach (var (l, g) in n.Wet)
                    _liquidWets[l].Add((n, g));

            for (int sweep = 0; sweep < 3; sweep++)
            {
                foreach (var l in _liquids)
                {
                    double num = l.Capacity / h * l.T0 + l.GAir * _ambient - l.EvaporationHeat, den = l.Capacity / h + l.GAir;
                    foreach (var (n, g) in _liquidWets[l])
                    {
                        num += g * WetTemperature(n, l);
                        den += g;
                    }

                    foreach (var (with, g) in l.Meets)   // [sivi-karismaz]
                    {
                        num += g * (double.IsNaN(with.T) ? l.T0 : with.T);
                        den += g;
                    }

                    l.T = num / den;
                    // [shared] at its boiling point the liquid stays there: what more comes in (the net inflow at that
                    // temperature) goes into vapour, its latent heat
                    l.BoilPower = 0;
                    if (l.T > l.BoilingPoint && l.Body.Kind.LatentHeat > 0)
                    {
                        l.T = l.BoilingPoint;
                        l.BoilPower = num - den * l.T;
                    }
                }

                foreach (var n in _thermalNodes)
                {
                    if (n.Field != null)
                    {
                        SweepField(n, h);
                        continue;
                    }

                    var cp = n.Capacity > 0 ? n.Material.SpecificHeatCurve : null;   // [malzeme-sicaklik] c_p at its temperature: its heat below, ∫c_p dT
                    double cap = cp != null ? 0 : n.Capacity;
                    double num = cap / h * n.T0 + n.Power + n.Radiated + (n.GAmbient + n.GRated) * _ambient, den = cap / h + n.GAmbient + n.GRated;
                    foreach (var (l, g) in n.Wet)
                    {
                        num += g * l.T;
                        den += g;
                    }
                    foreach (var (l, atA) in n.Links)
                    {
                        num += l.G * (atA ? TempOf(l.B, l.CellB) - l.Through : TempOf(l.A, l.CellA) + l.Through);
                        den += l.G;
                    }

                    double Stored(double t) => cp != null ? n.Capacity / h * cp.Integral(n.T0, t) : 0;
                    if (n.Source is { Holds: true } set) num += Hold(set, Stored(set.Hold) + den * set.Hold - num);
                    n.T = cp != null ? cp.After(n.T0, num * h / n.Capacity, den * h / n.Capacity) : num / den;   // [isi-kosesi]
                }
            }

            if (_heatSources.Count > 0) BookHeatSources(h);

            // [cf-enerji-defteri] what the parts and liquids gave the room's air over the step (at their new temperatures, as
            // the backward Euler step takes it), and what left the liquids as vapour
            double toRoom = 0;
            foreach (var n in _thermalNodes)
            {
                if (n.Field != null)
                    for (int c = 0; c < n.Field.Count; c++) toRoom += n.Field.Air[c] * (n.Field.T[c] - _ambient);
                else toRoom += (n.GAmbient + n.GRated) * (n.T - _ambient);
            }

            double vapour = 0;
            foreach (var l in _liquids)
            {
                toRoom += l.GAir * (l.T - _ambient);
                vapour += l.EvaporationHeat + l.BoilPower;
            }

            Energy.Book(EnergyAccount.Thermal, EnergyAccount.Room, toRoom * h, "havaya");
            Energy.Book(EnergyAccount.Thermal, EnergyAccount.Vapour, vapour * h, "buharlaşma ve kaynama");

            foreach (var mt in _motorThermal) mt.Motor.DriveCaseTemperature(mt.Can.T);   // [motor-thermal] the magnets' flux the can
            foreach (var pt in _peltierThermal)
            {
                pt.Tec.HotC = pt.Hot.T;   // [cf-aktuator] its Seebeck EMF and its pumping from its faces' temperatures
                pt.Tec.ColdC = pt.Cold.T;
            }

            CoupleDevices();
            ExpandSolids();   // [d5-5] parts grow with their temperature (Sandbox/WorldPhysics.Expansion.cs)
            SeizeFits();   // [d20-17] a shaft grown into its bush holds it
            if (_steam.Count > 0) ReadSteam(h);   // [buhar-hava] Sandbox/WorldPhysics.Steam.cs
            // [shared] a liquid flows as thick as its temperature makes it (honey at 40 °C runs about ten times thinner)
            foreach (var l in _liquids)
            {
                l.Body.ViscosityFactor = l.Body.Kind.ViscosityAt(l.T) / l.Body.Kind.Viscosity;
                // [d4-6] and holds together as its temperature lets it (hot water's surface tension a fifth lower at 100 °C)
                l.Body.SurfaceTensionFactor = l.Body.Kind.SurfaceTensionAt(l.T) / l.Body.Kind.SurfaceTension;
                // [shared] and takes as much room as its temperature makes it (water 2.7 % more at 80 °C than at 20 °C)
                l.Body.DensityFactor = l.Body.Kind.DensityAt(l.T) / l.Body.Kind.Density;
                double boiled = l.Boiled;
                if (l.BoilPower > 0) Boil(l, h);
                else if (l.T < l.BoilingPoint - 1) l.Boiling = false;
                // [shared] what evaporated off its surface leaves it as well
                double evaporated = l.Evaporation * h;
                l.Evaporated += evaporated;
                Phase(SpeciesOf(l)).Evaporated.Add(evaporated, l.EvaporationHeat * h);   // [faz-degisim-izleme]
                l.BoilPending += evaporated;
                TakeVapour(l);
                l.VapourRate = (evaporated + l.Boiled - boiled) / h;
                EmitVapour(l, evaporated + l.Boiled - boiled, h);   // [vapour] it rises into the room (WorldPhysics.Vapour.cs)
            }

            StepVapour(h);
            foreach (var n in _thermalNodes)
                if (!n.Inner) Respond(n);
        }

        /// <summary>
        /// [shared] The circuit's parts in the world's heat: each part with a temperature of its own (a resistor, a regulator, a
        /// MOSFET, a driver, a stepper) takes its node's temperature as its ambient and keeps of its datasheet resistance only
        /// what the node does not model in the datasheet's still air (R − 1/G of the node's surface and leads to the room). A
        /// standalone part then runs as its datasheet says in still air, cooler in water or a draught, hotter beside a hot
        /// neighbour or on a hot board; it used to see the room's temperature whatever the world did around it. Motors and
        /// batteries follow their nodes already.
        /// </summary>
        private void CoupleDevices()
        {
            foreach (var n in _thermalNodes)
            {
                if (!n.Whole || n.Devices.Count == 0) continue;
                // the node's still-air conductance, not its present one: what the part keeps is its own (its element to its
                // body), so a draught, a liquid or a heat sink cools the part through its node (measured against the present
                // one, the part's share grew as the node's fell, and it ran exactly as hot in water as in still air)
                double g = n.GStill + n.GRated;
                var node = n;
                foreach (var d in n.Devices)
                {
                    // [hf-ortak-nesne] they read their part's temperature where it is kept, from the first thermal step on
                    // (bound then, not at the start: until it they keep the circuit's room, as before)
                    if (d is Capacitor cap) cap.FollowBody(() => node.T);   // [isi-etken] a capacitor at its part's temperature
                    if (d is DcMotor || d is Battery || DeviceThermal(d) is not { } ts || ts.Driven) continue;
                    ts.FollowAmbient(() => node.T);
                    // [paket-isi] what makes its heat all over (a winding, a heater, a resistor's body) is as warm as its node; on a design's board its body stands on the board
                    ts.BodyIsNode = n.Item.Object.Kind == WorldObjectKind.Component && d.ChipPackage == null;
                    ts.ResistanceToAmbient = !(g > 0) ? ts.OuterResistance : ts.BodyIsNode && ts.Package is { Inner.Count: 0 } ? 0
                        : Math.Max(0, ts.OuterResistance - (d.OwnPackage ? n.Rated * ts.OuterResistance : 1) / g);   // [serit-isi] of a strip's surface each LED has its own share only
                }
            }
        }

        /// <summary>[shared] A circuit part's own temperature model, if it has one (its "Thermal").</summary>
        private static ThermalState? DeviceThermal(AnalogDevice d) => ThermalState.Of(d);

        /// <summary>
        /// [dr-sigorta-enerji] The devices', motors' and cells' losses over one physics step, gathered for the next thermal
        /// step: what each turned into heat at the step's end × the step, as the cells' energy into the circuit is booked.
        /// </summary>
        private void GatherLosses(double dt, AnalogSimulator sim)
        {
            foreach (var n in _thermalNodes)
                if (n.Whole) n.LossJ += HeatOf(n, sim, dt) * dt;
            foreach (var mt in _motorThermal)
            {
                var (copper, friction, gear) = _booksKept ? _circuitBooks.MotorLoss(mt.Motor)
                    : (mt.Motor.CopperLoss * dt, (mt.Motor.FrictionLoss + mt.Motor.IronLoss) * dt, mt.Motor.GearLoss * dt);
                mt.CopperJ += copper;
                mt.FrictionJ += friction;
                mt.GearJ += gear;
            }

            foreach (var pt in _peltierThermal)
            {
                pt.Charge += _booksKept ? _circuitBooks.ChargeThrough(pt.Tec) : pt.Tec.Current * dt;
                pt.HeatJ += _booksKept ? _circuitBooks.LostIn(pt.Tec) : pt.Tec.HeatNow * dt;
            }

            if (_batteryLossJ.Length != _batteryThermal.Count) Array.Resize(ref _batteryLossJ, _batteryThermal.Count);
            for (int i = 0; i < _batteryThermal.Count; i++)
            {
                var b = _batteryThermal[i].Battery;
                _batteryLossJ[i] += _booksKept ? _circuitBooks.LostIn(b)
                    : b.LostStep;
            }
        }

        /// <summary>Heat produced inside an object by its devices (W); motors and batteries are handled with their inner nodes.</summary>
        private double HeatOf(ThermalNode n, AnalogSimulator sim, double dt)
        {
            double p = 0, drawn = 0, given = 0;
            bool works = false;
            foreach (var d in n.Devices)
            {
                switch (d)
                {
                    case DcMotor:
                    case Battery:
                    case Peltier:   // [peltier-darbe] into its two faces
                        break;
                    case VoltageSource:   // [cf-enerji-defteri] a source's P is what it gives the circuit, not what it loses:
                    case CurrentSource:   // a board's USB supply heated the board by all the board drew (the ledger found it)
                    case BenchSupply:
                        break;
                    case Servo:
                    case Fan:
                        // A servo turns what it draws into heat (motor, gears, driver) but for what its horn does: holding or at
                        // stall all of it. [cf-enerji-defteri] it was a fixed 85 %, so a holding servo's last 15 % went nowhere.
                        // A fan, but for what its blades give the air. [is-isi] What it drew in every step the circuit took: on
                        // a supply that is switched, the power the step ended with was all of it or nothing.
                        double took = _booksKept ? _circuitBooks.TakenIn(d) : d.TakenNow * dt;
                        (drawn, given, works) = (drawn + took, given + d.GivenOn, true);
                        if (n.DeviceJ != null) n.DeviceJ[d] = (n.DeviceJ.TryGetValue(d, out double before) ? before : 0) + took;
                        break;
                    default:
                        double lost = _booksKept ? _circuitBooks.LostIn(d) / dt : CircuitBooks.HeatNow(d);
                        p += lost;
                        if (n.DeviceJ != null) n.DeviceJ[d] = (n.DeviceJ.TryGetValue(d, out double j) ? j : 0) + lost * dt;   // [render-isi]
                        break;
                }
            }

            if (works)
            {
                // [sonum-isi] what the horn did as its joint counted it (a load that turned it gave it work, and that is heat
                // too), not the torque and the speed the step ended with: an arm swinging to its place was off by a tenth
                double left = drawn - (given - n.Item.WorkBooked) - n.Item.WorkLeft;
                (n.Item.WorkBooked, n.Item.WorkLeft) = (given, Math.Max(0, -left));
                p += Math.Max(0, left) / dt;
            }

            return Math.Max(0, p);
        }

        /// <summary>Material response to the new temperature: softening events, weaker joints, melting.</summary>
        private readonly HashSet<SceneJoint> _meltedJoints = new HashSet<SceneJoint>();

        /// <summary>
        /// The material's state at its hottest place (its one temperature, or its field's hottest cell or face) and each of its joints
        /// as strong as the material is where it sits ([bag-isisi] its faces at the joint): a PLA bar warmed at one
        /// end softens and lets go there while the joint at its cold end holds.
        /// </summary>
        private void Respond(ThermalNode n)
        {
            double hot = HottestWithFaces(n);
            string state = n.Material.StateAt(hot);
            var o = n.Item.Object;
            if (state != n.State)
            {
                // [uc-isisi] what its joints feel is their own places' heat: a propeller's tip melted on the floor while its hub,
                // still cold, held it, and the message said its joints had let go
                double held = double.NegativeInfinity;
                if (n.Field != null)
                    foreach (var sj in Scene.Joints)
                        if (n.Solids.Contains(sj.A) || sj.B != null && n.Solids.Contains(sj.B)) held = Math.Max(held, HottestAtJoint(n, sj));
                bool spot = n.Field != null && n.Material.StateAt(held) != state;
                string mat = n.Material.Name;
                string msg = state switch
                {
                    "yumuşadı" when spot => $"{o.Name} ({mat}) en sıcak yerinde {hot:0} °C: orada camsı geçişi aştı ve yumuşadı (sertlik %{n.Material.ModulusFactor(hot) * 100:0}); bağlantıları daha soğuk",
                    "eriyor" when spot => $"{o.Name} ({mat}) en sıcak yerinde {hot:0} °C: orada eriyor; bağlantıları daha soğuk",
                    "yumuşamaya yaklaşıyor" => $"{o.Name} ({mat}) {hot:0} °C: camsı geçişe ({n.Material.GlassTransition:0} °C) yaklaşıyor, sertliği %{n.Material.ModulusFactor(hot) * 100:0}'e düştü",
                    "yumuşadı" => $"{o.Name} ({mat}) {hot:0} °C: camsı geçişi aştı ve yumuşadı (sertlik %{n.Material.ModulusFactor(hot) * 100:0}); vidalı/geçme bağlantıları zayıfladı",
                    "eriyor" => $"{o.Name} ({mat}) {hot:0} °C: eriyor — bağlantıları artık tutmuyor",
                    _ => $"{o.Name} ({mat}) soğudu: {hot:0} °C"
                };
                string matEn = EventCodes.En(mat);
                string english = state switch
                {
                    "yumuşadı" when spot => Invariant($"{o.Name} ({matEn}) {hot:0} °C at its hottest place: past its glass transition and softened there (stiffness {n.Material.ModulusFactor(hot) * 100:0} %); its joints are cooler"),
                    "eriyor" when spot => Invariant($"{o.Name} ({matEn}) {hot:0} °C at its hottest place: melting there; its joints are cooler"),
                    "yumuşamaya yaklaşıyor" => Invariant($"{o.Name} ({matEn}) {hot:0} °C: nearing its glass transition ({n.Material.GlassTransition:0} °C), its stiffness down to {n.Material.ModulusFactor(hot) * 100:0} %"),
                    "yumuşadı" => Invariant($"{o.Name} ({matEn}) {hot:0} °C: past its glass transition and softened (stiffness {n.Material.ModulusFactor(hot) * 100:0} %); its screwed and press-fit joints weakened"),
                    "eriyor" => Invariant($"{o.Name} ({matEn}) {hot:0} °C: melting — its joints no longer hold"),
                    _ => Invariant($"{o.Name} ({matEn}) cooled: {hot:0} °C")
                };
                string code = state switch
                {
                    "yumuşamaya yaklaşıyor" => EventCodes.MaterialSoftening,
                    "yumuşadı" => EventCodes.MaterialSoftened,
                    "eriyor" => EventCodes.MaterialMelting,
                    _ => EventCodes.MaterialCooled
                };
                bool severe = state == "yumuşadı" || state == "eriyor";
                Scene.Report(new PhysicsEvent(Scene.Time, o.Id, severe ? PhysicsEventKind.BodyBroken : PhysicsEventKind.Impact, code, msg, english, hot, severe));
                n.State = state;
            }

            foreach (var sj in Scene.Joints)
            {
                if (!n.Solids.Contains(sj.A) && (sj.B == null || !n.Solids.Contains(sj.B))) continue;
                double at = TempAtJoint(n, sj);
                if (_baseBreak.TryGetValue(sj, out double baseForce)) sj.BreakForce = baseForce * Math.Max(0.01, n.Material.YieldFactor(at));
                if (n.Material.StateAt(at) == "eriyor" && !n.Melted && sj.Enabled && _meltedJoints.Add(sj))
                {
                    sj.Enabled = false;
                    Scene.Report(new PhysicsEvent(Scene.Time, o.Id, PhysicsEventKind.JointBroken, EventCodes.JointMelted, $"{o.Name}: eriyen malzeme bağlantıyı bıraktı",
                        $"{o.Name}: the melting material let go of the joint", at, true));
                }
            }

            if (state == "eriyor" && n.Field == null) n.Melted = true;
        }

        /// <summary>[e-render-fizik] The cells of a field a liquid wets (its share of the wet area on each), from where its particles touch.</summary>
        private double[] WetShares(ThermalNode n, LiquidItem l, double area, double[] wetCells)
        {
            var f = n.Field!;
            var share = new double[f.Count];
            _wetPoints.Clear();
            l.Body.WetPoints(n.Item.Body, _wetPoints);
            if (_wetPoints.Count > 0)
            {
                foreach (var p in _wetPoints) share[CellOf(n, n.Item.Body, p)] += 1.0 / _wetPoints.Count;
            }
            else
            {
                double total = f.Area.Sum();
                for (int c = 0; c < f.Count; c++) share[c] = total > 0 ? f.Area[c] / total : f.Share[c];
            }

            for (int c = 0; c < f.Count; c++) wetCells[c] += area * share[c];
            return share;
        }

        private readonly List<Vec3> _wetPoints = new List<Vec3>();

        /// <summary>The temperature a liquid meets on a part: its wetted cells', each by its share of the wet area.</summary>
        private static double WetTemperature(ThermalNode n, LiquidItem l)
        {
            if (n.Field is not { } f) return n.T;
            for (int w = 0; w < n.Wet.Count && w < f.WetShares.Count; w++)
            {
                if (!ReferenceEquals(n.Wet[w].Liquid, l)) continue;
                double t = 0;
                var share = f.WetShares[w];
                for (int c = 0; c < f.Count; c++) t += share[c] * f.T[c];
                return t;
            }

            return n.T;
        }
    }
}
