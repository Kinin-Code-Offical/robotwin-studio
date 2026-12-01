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
            public double T;                 // °C
            public double Power;             // W heating it right now
            public List<AnalogDevice> Devices = new List<AnalogDevice>();
            public string State = "katı";
            public bool Melted;

            /// <summary>What this node is inside its part ("dişli kutusu", "motor gövdesi", "sargı"…); empty for a one-piece part.</summary>
            public string Label = string.Empty;

            /// <summary>An inner node (a winding, a can inside a gearbox): no joints, no structural response.</summary>
            public bool Inner;

            /// <summary>Extra air speed over this node's surface (m/s), e.g. an outrunner's spinning bell.</summary>
            public double SelfAir;

            /// <summary>Conductance to the ambient air at the last step (W/K).</summary>
            public double GAmbient;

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

            /// <summary>
            /// [shared] A motor's rated still-air path from the can it is held by (W/K): its datasheet thermal resistance less
            /// the winding's share (<see cref="DcMotor.WindingResistanceShare"/>); negative for none.
            /// </summary>
            public double MotorRated = -1;

            /// <summary>[shared] Its surface's conductance to the room in still air (W/K): natural convection and radiation over all of it.</summary>
            public double GStill;
        }

        private sealed class ThermalLink
        {
            public ThermalNode A = null!, B = null!;
            public double G;                 // W/K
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
            public double BellRadius;         // outrunner: the rotating bell cools itself
        }

        private readonly Dictionary<string, ThermalNode> _thermal = new Dictionary<string, ThermalNode>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ThermalNode> _thermalNodes = new List<ThermalNode>();
        private readonly List<ThermalLink> _thermalLinks = new List<ThermalLink>();
        private readonly List<MotorThermal> _motorThermal = new List<MotorThermal>();
        private readonly List<(Battery Battery, ThermalNode Node)> _batteryThermal = new List<(Battery, ThermalNode)>();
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

        /// <summary>Screwed / clamped contact conductance between parts (W/m²K) and the share of the smaller footprint in contact.</summary>
        public const double ContactConductance = 400, ContactShare = 0.15;

        private void BuildThermal(WorldDocument world)
        {
            _thermal.Clear();
            _thermalByBody.Clear();
            _bearingHeat.Clear();
            _thermalNodes.Clear();
            _thermalLinks.Clear();
            _motorThermal.Clear();
            _batteryThermal.Clear();
            _ambient = world.Environment.AmbientC;
            // [shared] the world's air (its atmosphere settings): where liquids boil and how much vapour the room already holds
            var atmosphere = world.Sdk?.Atmosphere;
            _pressure = RobotTwin.CoreSim.Sdk.Atmosphere.PressureAt((atmosphere?.PressureHPa ?? 1013.25) * 100, atmosphere?.AltitudeM ?? 0);
            _humidity = Math.Max(0, Math.Min(1, atmosphere?.Humidity ?? 0));
            foreach (var it in _items.Values)
            {
                if (it.Body == null) continue;
                var o = it.Object;
                var mat = StructuralMaterial.For(o.Kind == WorldObjectKind.Board ? "FR4" : o.Material);
                mat.Emissivity = SurfaceFinish.EmissivityOf(o, mat.Emissivity);   // [surface] polished, anodised, painted…
                // [shared] the whole part: a flexible body's pieces and a shell's walls hold heat and lose it with its body (a
                // flexible bar used to be only its first piece here, and cooled 11 % faster than the same rigid bar)
                var solids = SolidsOf(it).ToList();
                var size = ThermalSize(it);
                static double BoxArea(Vec3 s) => 2 * (s.X * s.Y + s.Y * s.Z + s.Z * s.X);
                double area = it.Walls != null ? solids.Sum(b => BoxArea(SizeOf(b))) : BoxArea(size);   // a shell's walls: both faces in the air
                double mass = it.Flex != null || it.Walls != null
                    ? solids.Sum(b => b.IsStatic ? mat.Density * Math.Max(1e-9, SizeOf(b).X * SizeOf(b).Y * SizeOf(b).Z) : b.Mass)
                    : it.Body.IsStatic ? (o.MassKg is > 0 ? o.MassKg.Value : mat.Density * Math.Max(1e-7, o.Kind == WorldObjectKind.Body ? BodyVolume(o) : size.X * size.Y * size.Z))   // [shared] a held glass weighs its 210 g, not a solid box of glass
                    : it.Body.Mass;
                var node = new ThermalNode { Item = it, Material = mat, Capacity = Math.Max(0.05, mass * mat.SpecificHeat), Area = Math.Max(1e-5, area), T = Param(o, "temperature", _ambient) };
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
                if (node.Devices.OfType<DcMotor>().FirstOrDefault() is { } motor) SplitMotor(o, node, motor, mass);
                if (node.Devices.OfType<Battery>().FirstOrDefault() is { } battery)
                {
                    // A cell stack: ~1 J/gK whatever the wrapping is.
                    node.Capacity = Math.Max(0.05, mass * 1000);
                    battery.Thermal.Driven = true;
                    battery.Thermal.Set(node.T);
                    _batteryThermal.Add((battery, node));
                }
            }

            foreach (var j in world.Joints)
            {
                if (j.ObjectB == null || !_thermal.TryGetValue(j.ObjectA, out var a) || !_thermal.TryGetValue(j.ObjectB, out var b)) continue;
                double fa = Footprint(a), fb = Footprint(b);
                var fastening = j.Kind == WorldJointKind.Fixed && j.Fastening.Length > 0 ? Fastening.For(j.Fastening) : null;   // [fasten] glue conducts far better than screw heads
                _thermalLinks.Add(new ThermalLink { A = a, B = b, G = (fastening?.Conductance ?? ContactConductance) * (fastening?.ContactShare ?? ContactShare) * Math.Min(fa, fb) });
            }

            foreach (var sj in Scene.Joints)
                if (!double.IsInfinity(sj.BreakForce)) _baseBreak[sj] = sj.BreakForce;
        }

        /// <summary>The motor's inner nodes by its construction (see <see cref="MotorThermal"/>).</summary>
        private void SplitMotor(WorldObject o, ThermalNode mount, DcMotor motor, double mass)
        {
            string model = ((o.Parameters.TryGetValue("model", out var m) ? m : string.Empty) + " " + (o.PresetId ?? o.PartId ?? string.Empty)).ToUpperInvariant();
            bool outrunner = model.Contains("KV") || model.Contains("BRUSHLESS") || model.Contains("BLDC") || model.Contains("2204") || model.Contains("2212");
            bool coreless = model.Contains("8520") || model.Contains("0720") || model.Contains("CORELESS");
            bool metalGear = model.Contains("N20") || model.Contains("25GA") || model.Contains("JGA") || model.Contains("370");
            bool tt = !outrunner && !coreless && !metalGear;
            var copper = StructuralMaterial.For("BAKIR");
            var steel = StructuralMaterial.For("ÇELİK");
            var mt = new MotorThermal { Motor = motor, Mount = mount };
            ThermalNode Inner(string label, StructuralMaterial mat, double kg, double cp, double areaM2) =>
                new ThermalNode { Item = mount.Item, Material = mat, Capacity = Math.Max(0.02, kg * cp), Area = areaM2, T = mount.T, Label = label, Inner = true };
            void Link(ThermalNode a, ThermalNode b, double g) => _thermalLinks.Add(new ThermalLink { A = a, B = b, G = g });

            if (outrunner)
            {
                // Stator (copper + laminations) pressed onto the aluminium base the screws go into; the bell around it.
                mount.Material = StructuralMaterial.For("ALÜMİNYUM");
                mount.Label = "gövde (alüminyum)";
                double stator = 0.45 * mass;
                mount.Capacity = Math.Max(0.05, (mass - stator) * mount.Material.SpecificHeat);
                mt.Winding = Inner("stator sargısı", copper, stator, 420, 1e-5);
                mt.Can = mount;
                Link(mt.Winding, mount, 0.6 * mass / 0.028);
                mt.BellRadius = 0.0135;
            }
            else if (tt)
            {
                // Yellow TT (or a bare 130 can): a steel can clipped into an ABS gearbox; the screws hold the gearbox.
                mount.Material = StructuralMaterial.For("ABS");
                mount.Label = "dişli kutusu (ABS)";
                mount.Capacity = Math.Max(0.05, 0.53 * mass * mount.Material.SpecificHeat);
                mount.Area *= 0.7;
                mt.Can = Inner("motor gövdesi (çelik)", steel, 0.33 * mass, 470, 1.9e-3);
                mt.Winding = Inner("sargı", copper, 0.14 * mass, 420, 1e-5);
                Link(mt.Winding, mt.Can, 0.12);   // ≈ 8 K/W winding to can, a 130-size motor
                Link(mt.Can, mount, 0.02);        // through the plastic clip and bosses: k(ABS) = 0.17 W/mK
                mt.GearShare = 0.5;
            }
            else
            {
                // Coreless or metal gear motor: the can / steel gearbox is what is clamped.
                mount.Material = steel;
                mount.Label = coreless ? "motor gövdesi (çelik)" : "gövde + metal dişli kutusu";
                double w = (coreless ? 0.15 : 0.12) * mass;
                mount.Capacity = Math.Max(0.02, (mass - w) * steel.SpecificHeat);
                mt.Winding = Inner("sargı", copper, w, 420, 1e-5);
                mt.Can = mount;
                Link(mt.Winding, mount, coreless ? 0.04 : 0.10 * Math.Max(0.3, mass / 0.03));   // ≈ 25 K/W in a coreless can, ≈ 10 K/W in a 25GA
                mt.GearShare = metalGear ? 0.5 : 0;
            }

            // [shared] a motor with a datasheet thermal resistance of its own (an 8520's 40 K/W) runs in still air as its
            // circuit model does: the winding's share of it to the can (an 8520's 10 K/W; the construction's 25 K/W estimate
            // held its winding 60 K over the can and burnt it in half a minute on a thrust stand at 1.5 A), the rest from the
            // can to the room as the floor a draught or its prop's slipstream adds to
            if (RatedThermalResistance(o) is var rth && rth > 0)
            {
                double share = Math.Max(0.01, Math.Min(0.99, motor.WindingResistanceShare));
                foreach (var l in _thermalLinks)
                    if (l.A == mt.Winding) l.G = 1 / (share * rth);
                if (mt.Can == mount) mount.MotorRated = 1 / ((1 - share) * rth);
            }

            if (mt.Can != mount) _thermalNodes.Add(mt.Can);
            _thermalNodes.Add(mt.Winding);
            motor.Thermal.Driven = true;
            motor.Thermal.Set(mt.Winding.T);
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
            LiquidKind kind, double surfaceC, double airC, double humidity, double pressurePa)
        {
            double tf = (surfaceC + airC) / 2;
            double rho = RobotTwin.CoreSim.Sdk.Atmosphere.Density(tf, pressurePa, humidity);
            double k = 0.0241 + 7.6e-5 * tf;
            double nu = RobotTwin.CoreSim.Sdk.Atmosphere.Viscosity(tf) / rho, alpha = k / (rho * 1006);
            double d = kind.VapourDiffusivity * Math.Pow((tf + 273.15) / 298.15, 1.75) * 101325 / pressurePa;
            double inRoom = kind.Vapour == "water" ? humidity * LiquidKind.Water.VapourDensity(airC) : 0;
            return (rho, k, nu, alpha, d, kind.VapourDensity(surfaceC), inRoom);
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
        internal static double SurfaceExchange(LiquidKind kind, double tempC, double airC, double humidity, double pressurePa, double area, out double evaporation)
        {
            var f = AirFilm(kind, tempC, airC, humidity, pressurePa);
            double film = (tempC + airC) / 2 + 273.15;
            double buoyancy = (tempC - airC) / film + (kind.MolarMass > 0 ? (0.028965 / kind.MolarMass - 1) * (f.AtSurface - f.InRoom) / f.Rho : 0);
            double lc = Math.Max(1e-3, Math.Sqrt(Math.Max(area, 1e-8) / Math.PI) / 2);
            double ra = 9.81 * Math.Abs(buoyancy) * lc * lc * lc / (f.Nu * f.Alpha);
            double nusselt = buoyancy > 0 ? (ra < 1e7 ? 0.54 * Math.Pow(ra, 0.25) : 0.15 * Math.Pow(ra, 1.0 / 3)) : 0.27 * Math.Pow(ra, 0.25);
            double hc = Math.Max(2, nusselt * f.K / lc);
            evaporation = 0;
            if (kind.MolarMass > 0 && f.AtSurface > f.InRoom)
            {
                double xs = Math.Min(0.99, kind.VapourPressure(tempC) / pressurePa);
                double xr = kind.Vapour == "water" ? Math.Min(xs, humidity * LiquidKind.Water.VapourPressure(airC) / pressurePa) : 0;
                double stefan = xs - xr > 1e-9 ? Math.Log((1 - xr) / (1 - xs)) / (xs - xr) : 1;
                evaporation = hc / (f.Rho * 1006 * Math.Pow(f.Alpha / f.D, 2.0 / 3)) * area * (f.AtSurface - f.InRoom) * stefan;
            }

            return hc;
        }

        /// <summary>[shared] Sets a part's temperature now, as a heater would bring it there (a test's shortcut).</summary>
        internal void SetTemperature(string objectId, double tempC)
        {
            if (_thermal.TryGetValue(objectId, out var n)) n.T = n.T0 = tempC;
        }

        /// <summary>[shared] The thermal resistance (K/W) a part's own parameters state, 0 when it takes its model's default.</summary>
        private double RatedThermalResistance(WorldObject o) =>
            _circuit?.ComponentRef(o.Id) is { } r && _circuit.PartParameters.TryGetValue(r, out var ps) && ps.TryGetValue("rth", out var v)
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
            return new Vec3(Math.Max(1e-3, size.X), Math.Max(1e-3, size.Y), Math.Max(1e-3, size.Z));
        }

        /// <summary>[shared] The part's extent for its heat: a flexible body's whole length, not its first piece.</summary>
        private static Vec3 ThermalSize(Item it) => it.Flex != null ? FlexSize(it.Object) : SizeOf(it.Body);

        private static double Footprint(ThermalNode n)
        {
            var s = ThermalSize(n.Item);
            return Math.Max(s.X * s.Y, Math.Max(s.Y * s.Z, s.Z * s.X));
        }

        /// <summary>Temperature of an object (°C): its hottest outer surface (a TT motor's can, not its gearbox); ambient when unknown.</summary>
        public double TemperatureOf(string objectId)
        {
            foreach (var l in _liquids)
                if (string.Equals(l.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)) return double.IsNaN(l.T) ? Param(l.Object, "temperature", _ambient) : l.T;   // [shared] a liquid's own
            if (!_thermal.TryGetValue(objectId, out var n)) return _ambient;
            double t = n.T;
            foreach (var mt in _motorThermal)
                if (mt.Mount == n) t = Math.Max(t, mt.Can.T);
            return t;
        }

        /// <summary>Every thermal node of an object with its temperature (gearbox, can, winding …).</summary>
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

            return list;
        }

        /// <summary>Temperature of the part's mounting face (what its screws touch: a TT's gearbox), °C.</summary>
        public double MountTemperatureOf(string objectId) => _thermal.TryGetValue(objectId, out var n) ? n.T : _ambient;

        /// <summary>Heat currently generated in an object, all its nodes together (W).</summary>
        public double HeatOf(string objectId)
        {
            if (!_thermal.TryGetValue(objectId, out var n)) return 0;
            double p = n.Power;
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

        private double AirSpeedAt(ThermalNode n)
        {
            var body = n.Item.Body;
            var p = body.Position;
            double v = body.IsStatic ? Scene.WindAt(p).Length : (body.Velocity - Scene.WindAt(p)).Length;
            double rho = Scene.AirDensity;
            if (rho <= 0) return 0;
            foreach (var pr in Scene.Propellers)
            {
                if (pr.Body == null || pr.Detached || Math.Abs(pr.Thrust) < 1e-4) continue;
                var axis = pr.Body.Orientation.Rotate(pr.Axis).Normalized();
                var dir = axis * -Math.Sign(pr.Thrust);   // the slipstream leaves against the thrust
                double r = pr.Diameter / 2, area = Math.PI * r * r;
                double vi = Math.Sqrt(Math.Abs(pr.Thrust) / (2 * rho * area));   // induced velocity at the disc
                var d = p - pr.Body.Position;
                double along = d.Dot(dir);
                if (along < -0.02 || along > 8 * pr.Diameter) continue;
                double radial = (d - dir * along).Length;
                if (radial > 1.1 * r) continue;
                // Actuator disc: v_i at the disc, rising to 2·v_i in the contracted wake.
                double slip = vi * (1 + Math.Max(0, along) / Math.Sqrt(along * along + r * r));
                v = Math.Max(v, slip);
            }

            return v + n.SelfAir;
        }

        private void StepThermal(double dt, AnalogSimulator? sim)
        {
            if (_thermal.Count == 0) return;
            _thermalPending += dt;
            if (_thermalPending < ThermalStep) return;
            double h = _thermalPending;
            _thermalPending = 0;
            if (_fastened.Count > 0) WeakenFastenings();   // [fasten] from the temperatures of the last thermal step

            foreach (var n in _thermalNodes) n.Power = sim == null || n.Inner ? 0 : HeatOf(n, sim);
            if (sim != null)
            {
                foreach (var mt in _motorThermal)
                {
                    mt.Winding.Power = mt.Motor.CopperLoss;
                    double friction = mt.Motor.FrictionLoss;
                    mt.Can.Power += friction * (1 - mt.GearShare);
                    mt.Mount.Power += friction * mt.GearShare + mt.Motor.GearLoss;   // [phys] a loaded gear train heats its gearbox
                    if (mt.BellRadius > 0) mt.Mount.SelfAir = 0.3 * Math.Abs(mt.Motor.AngularVelocity) * mt.BellRadius;
                }

                foreach (var (b, n) in _batteryThermal)
                    n.Power += Math.Abs(b.Current) * (Math.Abs(b.Current) * b.SeriesResistance + Math.Abs(b.PolarizationVoltage));
            }

            // [bearing-heat] a bearing's friction turns into heat where it sits: half in each part it joins (a pin in a
            // printed hinge warms the PLA around it, which softens near its glass transition as any warm part does)
            _bearingHeat.Clear();
            foreach (var sj in Scene.Joints)
            {
                double w = sj.BearingFriction * Math.Abs(sj.Speed);
                if (!(w > 0) || !double.IsFinite(w)) continue;
                _bearingHeat[sj.Id] = w;
                var na = _thermalByBody.TryGetValue(sj.A, out var a) ? a : null;
                var nb = sj.B != null && _thermalByBody.TryGetValue(sj.B, out var b) ? b : null;
                if (na != null && nb != null)
                {
                    na.Power += w / 2;
                    nb.Power += w / 2;
                }
                else if ((na ?? nb) is { } only) only.Power += w;
            }

            if (_vessels.Count > 0)
                foreach (var n in _thermalNodes)
                    if (!n.Inner) n.Power += TakeGasHeat(n.Item.Object.Id, h) + TakeJetHeat(n.Item.Object.Id, h);   // [gas] hot gas heats the vessel wall, a jet what it hits

            // Convection (natural → forced by the real air speed) and linearised radiation to ambient; [shared] the part of its
            // surface a liquid wets gives its heat to the liquid instead (still water ~500 W/m²K against the air's ~10).
            const double sigma = 5.670374419e-8;
            foreach (var n in _thermalNodes)
            {
                double v = AirSpeedAt(n);
                double hc = Math.Max(6, 10.45 - v + 10 * Math.Sqrt(v));
                double tk = n.T + 273.15, ta = _ambient + 273.15;
                double hr = n.Material.Emissivity * sigma * (tk * tk + ta * ta) * (tk + ta);
                double wet = 0;
                n.Wet.Clear();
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
                    }
                }

                n.GAmbient = (hc + hr) * Math.Max(0, n.Area - wet);
                n.Power += RoomDew(n, hc, Math.Max(0, n.Area - wet), h);   // [vapour] the room's moisture: dew on it, or its condensate drying
                // [shared] as well cooled in still air as its best-rated part says: what its surface's still-air convection and
                // radiation fall short of are its leads, its board, its mount, which conduct whatever the air does (a draught,
                // a prop's slipstream or a liquid cools the surface on top of them; they used to make up only the shortfall,
                // so a rated part in a draught ran as hot as in still air)
                double rated = 0;
                if (!n.Inner)
                    foreach (var d in n.Devices)
                        if (d is DcMotor && n.MotorRated >= 0) rated = Math.Max(rated, n.MotorRated);
                        else if (DeviceThermal(d) is { } ts && ts.ThermalResistance > 0) rated = Math.Max(rated, 1 / ts.ThermalResistance);
                n.GStill = (10.45 + hr) * n.Area;
                n.GRated = Math.Max(0, rated - n.GStill);
            }

            // Backward Euler on the network, Gauss–Seidel sweeps (unconditionally stable). Each sweep solves the same step from
            // T(n): it used the last sweep's T instead, so three sweeps were three steps and every part heated and cooled three
            // times too fast (a 20 mm steel cube in still air lost 1.76 K in 10 s for the 0.60 K its 12.8 W/m²K give).
            foreach (var n in _thermalNodes) n.T0 = n.T;
            // [shared] a liquid is a node of its own: what it holds (its mass's c_p), its free surface to the air (natural
            // convection and water's radiation, ε 0.95; the surface the area it covers from above: a glass's mouth, a puddle's
            // top. Its volume over its depth fell to 1/50 when a splash threw one particle a metre up)
            foreach (var l in _liquids)
            {
                if (double.IsNaN(l.T)) l.T = Param(l.Object, "temperature", _ambient);
                l.T0 = l.T;
                l.Capacity = Math.Max(1e-3, l.Body.TotalMass * l.Body.Kind.SpecificHeat);
                double surface = l.Body.FootprintArea();
                double tk = l.T + 273.15, ta = _ambient + 273.15;
                // [shared] natural convection over its free surface, the air over it lighter for its warmth and its vapour, and
                // what evaporates off it (it used to lose heat to the air at a still 10.45 W/m²K and never evaporate)
                double hc = SurfaceExchange(l.Body.Kind, l.T, _ambient, _humidity, _pressure, surface, out double evaporation);
                l.GAir = (hc + 0.95 * sigma * (tk * tk + ta * ta) * (tk + ta)) * surface;
                l.Surface = surface;
                l.Evaporation = evaporation;
                l.EvaporationHeat = evaporation * l.Body.Kind.LatentHeatAt(l.T);
                l.BoilingPoint = l.Body.Kind.BoilingPointAt(_pressure);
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
                        num += g * n.T;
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
                    double num = n.Capacity / h * n.T0 + n.Power + (n.GAmbient + n.GRated) * _ambient, den = n.Capacity / h + n.GAmbient + n.GRated;
                    foreach (var (l, g) in n.Wet)
                    {
                        num += g * l.T;
                        den += g;
                    }
                    foreach (var l in _thermalLinks)
                    {
                        if (l.A == n)
                        {
                            num += l.G * l.B.T;
                            den += l.G;
                        }
                        else if (l.B == n)
                        {
                            num += l.G * l.A.T;
                            den += l.G;
                        }
                    }

                    n.T = num / den;
                }
            }

            foreach (var mt in _motorThermal)
            {
                mt.Motor.Thermal.Set(mt.Winding.T);   // the copper resistance follows the winding
                mt.Motor.DriveCaseTemperature(mt.Can.T);   // [motor-thermal] the magnets' flux the can
            }
            foreach (var (b, n) in _batteryThermal) b.Thermal.Set(n.T);
            CoupleDevices();
            // [shared] a liquid flows as thick as its temperature makes it (honey at 40 °C runs about ten times thinner)
            foreach (var l in _liquids)
            {
                l.Body.ViscosityFactor = l.Body.Kind.ViscosityAt(l.T) / l.Body.Kind.Viscosity;
                // [shared] and takes as much room as its temperature makes it (water 2.7 % more at 80 °C than at 20 °C)
                l.Body.DensityFactor = l.Body.Kind.DensityAt(l.T) / l.Body.Kind.Density;
                double boiled = l.Boiled;
                if (l.BoilPower > 0) Boil(l, h);
                else if (l.T < l.BoilingPoint - 1) l.Boiling = false;
                // [shared] what evaporated off its surface leaves it as well
                double evaporated = l.Evaporation * h;
                l.Evaporated += evaporated;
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
                if (n.Inner || n.Devices.Count == 0) continue;
                // the node's still-air conductance, not its present one: what the part keeps is its own (its element to its
                // body), so a draught, a liquid or a heat sink cools the part through its node (measured against the present
                // one, the part's share grew as the node's fell, and it ran exactly as hot in water as in still air)
                double g = n.GStill + n.GRated;
                foreach (var d in n.Devices)
                {
                    if (d is DcMotor || d is Battery || DeviceThermal(d) is not { } ts || ts.Driven) continue;
                    ts.AmbientOverride = n.T;
                    ts.ResistanceToAmbient = g > 0 ? Math.Max(0, ts.ThermalResistance - 1 / g) : ts.ThermalResistance;
                }
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, System.Reflection.PropertyInfo?> ThermalProperty =
            new System.Collections.Concurrent.ConcurrentDictionary<Type, System.Reflection.PropertyInfo?>();

        /// <summary>[shared] A circuit part's own temperature model, if it has one (its "Thermal").</summary>
        private static ThermalState? DeviceThermal(AnalogDevice d)
        {
            var p = ThermalProperty.GetOrAdd(d.GetType(), t => t.GetProperty("Thermal", typeof(ThermalState)));
            return p?.GetValue(d) as ThermalState;
        }

        /// <summary>Heat produced inside an object by its devices (W); motors and batteries are handled with their inner nodes.</summary>
        private double HeatOf(ThermalNode n, AnalogSimulator sim)
        {
            double p = 0;
            foreach (var d in n.Devices)
            {
                switch (d)
                {
                    case DcMotor:
                    case Battery:
                        break;
                    case Servo s:
                        // Micro servos turn ~85 % of their input into heat (motor, gears, driver); at stall all of it.
                        if (_circuit != null && _circuit.ComponentRef(n.Item.Object.Id) is { } r)
                        {
                            double v = _circuit.Compiled.PinVoltage(sim, r, "V+") - _circuit.Compiled.PinVoltage(sim, r, "GND");
                            p += 0.85 * Math.Max(0, v) * Math.Abs(s.SupplyCurrent);
                        }

                        break;
                    default:
                        p += ReportedLoss(d);
                        break;
                }
            }

            return Math.Max(0, p);
        }

        private readonly LossSink _lossSink = new LossSink();

        private double ReportedLoss(AnalogDevice d)
        {
            _lossSink.Power = 0;
            d.Report(_lossSink);
            return _lossSink.Power;
        }

        /// <summary>Collects the "P" / "PLOSS" signals a device reports (its dissipation).</summary>
        private sealed class LossSink : ISignalSink
        {
            public double Power;

            public void Write(string device, string key, double value)
            {
                if ((key == "P" || key == "PLOSS") && double.IsFinite(value)) Power += Math.Abs(value);
            }
        }

        /// <summary>Material response to the new temperature: softening events, weaker joints, melting.</summary>
        private void Respond(ThermalNode n)
        {
            string state = n.Material.StateAt(n.T);
            var o = n.Item.Object;
            if (state != n.State)
            {
                string mat = n.Material.Name;
                string msg = state switch
                {
                    "yumuşamaya yaklaşıyor" => $"{o.Name} ({mat}) {n.T:0} °C: camsı geçişe ({n.Material.GlassTransition:0} °C) yaklaşıyor, sertliği %{n.Material.ModulusFactor(n.T) * 100:0}'e düştü",
                    "yumuşadı" => $"{o.Name} ({mat}) {n.T:0} °C: camsı geçişi aştı ve yumuşadı (sertlik %{n.Material.ModulusFactor(n.T) * 100:0}); vidalı/geçme bağlantıları zayıfladı",
                    "eriyor" => $"{o.Name} ({mat}) {n.T:0} °C: eriyor — bağlantıları artık tutmuyor",
                    _ => $"{o.Name} ({mat}) soğudu: {n.T:0} °C"
                };
                string matEn = EventCodes.En(mat);
                string english = state switch
                {
                    "yumuşamaya yaklaşıyor" => Invariant($"{o.Name} ({matEn}) {n.T:0} °C: nearing its glass transition ({n.Material.GlassTransition:0} °C), its stiffness down to {n.Material.ModulusFactor(n.T) * 100:0} %"),
                    "yumuşadı" => Invariant($"{o.Name} ({matEn}) {n.T:0} °C: past its glass transition and softened (stiffness {n.Material.ModulusFactor(n.T) * 100:0} %); its screwed and press-fit joints weakened"),
                    "eriyor" => Invariant($"{o.Name} ({matEn}) {n.T:0} °C: melting — its joints no longer hold"),
                    _ => Invariant($"{o.Name} ({matEn}) cooled: {n.T:0} °C")
                };
                string code = state switch
                {
                    "yumuşamaya yaklaşıyor" => EventCodes.MaterialSoftening,
                    "yumuşadı" => EventCodes.MaterialSoftened,
                    "eriyor" => EventCodes.MaterialMelting,
                    _ => EventCodes.MaterialCooled
                };
                bool severe = state == "yumuşadı" || state == "eriyor";
                Scene.Report(new PhysicsEvent(Scene.Time, o.Id, severe ? PhysicsEventKind.BodyBroken : PhysicsEventKind.Impact, code, msg, english, n.T, severe));
                n.State = state;
            }

            double factor = n.Material.YieldFactor(n.T);
            foreach (var sj in Scene.Joints)
            {
                if (!n.Solids.Contains(sj.A) && (sj.B == null || !n.Solids.Contains(sj.B))) continue;
                if (_baseBreak.TryGetValue(sj, out double baseForce)) sj.BreakForce = baseForce * Math.Max(0.01, factor);
                if (state == "eriyor" && !n.Melted && sj.Enabled)
                {
                    sj.Enabled = false;
                    Scene.Report(new PhysicsEvent(Scene.Time, o.Id, PhysicsEventKind.JointBroken, EventCodes.JointMelted, $"{o.Name}: eriyen malzeme bağlantıyı bıraktı",
                        $"{o.Name}: the melting material let go of the joint", n.T, true));
                }
            }

            if (state == "eriyor") n.Melted = true;
        }
    }
}
