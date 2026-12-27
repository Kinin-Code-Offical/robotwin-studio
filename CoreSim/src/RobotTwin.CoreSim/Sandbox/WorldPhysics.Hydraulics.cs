using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hydr] A double-acting hydraulic cylinder with its 4/3 solenoid valve (closed centre, spring-centred): SOLA sends the
    /// supply to the cap end (out), SOLB to the rod end (back), neither holds it where it is.
    /// </summary>
    public sealed class HydraulicCylinder
    {
        internal HydraulicCylinder(WorldObject o) => Object = o;

        public WorldObject Object { get; }

        internal SceneBody Rod = null!;
        internal SceneJoint Slide = null!;
        internal Coil? CoilA, CoilB;

        /// <summary>[valf-bobini] Whether each coil holds its plunger in.</summary>
        internal bool HoldsA, HoldsB;
        internal DigitalPin? ExtendedPin, RetractedPin;
        internal double Bore, RodDiameter, Stroke, Kv, CoilAmps, SealFriction, LoadEstimate, LastX = double.NaN;
        internal string UnitName = string.Empty;
        internal (MachineFaults.Fault Fault, double At, double Value)? Fault;   // [fault]
        internal bool FaultSaid;

        /// <summary>[fault] A worn piston seal's leak across the piston (m³/s per Pa of the chambers' difference; 0 healthy).</summary>
        internal double Leak;

        /// <summary>The power unit it draws from (null: a supply at its own pressure that never runs short).</summary>
        public HydraulicUnit? Unit { get; internal set; }

        /// <summary>Its own supply pressure when no power unit feeds it (gauge, Pa).</summary>
        internal double OwnSupply;

        /// <summary>The spool: +1 supply to the cap end (out), −1 to the rod end (back), 0 centre (ports closed).</summary>
        public int Spool { get; internal set; }

        /// <summary>Gauge pressures in the cap-end (A) and rod-end (B) chambers (Pa).</summary>
        public double PressureA { get; internal set; }

        public double PressureB { get; internal set; }

        /// <summary>Piston position from the retracted end (m) and speed (m/s, + out).</summary>
        public double Position => Math.Max(0, Math.Min(Stroke, Slide.Angle));   // [machines] within its stroke: past its ends is Overrun

        /// <summary>[machines] How far its rod went past an end stop (m): what the end cap gave under the push (0 within the stroke).</summary>
        public double Overrun => Math.Max(0, Slide.Angle - Stroke) + Math.Max(0, -Slide.Angle);

        public double Speed { get; internal set; }

        /// <summary>The oil's net force on the piston (N, + out), and the flow it takes from the supply (m³/s).</summary>
        public double Force { get; internal set; }

        public double Flow { get; internal set; }

        public bool Extended { get; internal set; }

        public bool Retracted { get; internal set; }

        internal double AreaA => Math.PI / 4 * Bore * Bore;

        internal double AreaB => Math.PI / 4 * (Bore * Bore - RodDiameter * RodDiameter);

        /// <summary>
        /// The quasi-static meter-in / meter-out solution for the spool's direction at supply <paramref name="supply"/>
        /// against a load <paramref name="load"/> (N, resisting the motion): the speed at which the inlet edge's flow fills
        /// the driving chamber exactly as the outlet edge empties the other, Q = Kv √Δp on both. Out:
        /// A·p − (A³ + B³) v² / Kv² = F; back the same with the areas swapped.
        /// </summary>
        internal double SpeedAt(double supply, double load)
        {
            if (Spool == 0 || supply <= 0) return 0;
            if (Leak > 0) return Leaking(supply, load).V;
            double drive = Spool > 0 ? AreaA : AreaB;
            double net = drive * supply - load;
            if (net <= 0) return 0;
            return Kv * Math.Sqrt(net / (AreaA * AreaA * AreaA + AreaB * AreaB * AreaB));
        }

        internal bool AtStop => Spool > 0 && Slide.Angle >= Stroke - 1e-4 || Spool < 0 && Slide.Angle <= 1e-4;

        /// <summary>
        /// The flow (m³/s) it draws from the supply at that pressure: none at the end stop it is driven against, unless a worn
        /// seal passes oil across the piston to the other chamber and back to the tank.
        /// </summary>
        internal double FlowAt(double supply)
        {
            if (Spool == 0 || supply <= 0) return 0;
            if (Leak > 0)
            {
                var s = AtStop ? (V: 0.0, Pd: 0.0, Po: 0.0) : Leaking(supply, LoadEstimate);
                return s.V > 0 ? Kv * Math.Sqrt(Math.Max(0, supply - s.Pd)) : Bypass(supply);
            }

            if (AtStop) return 0;
            return SpeedAt(supply, LoadEstimate) * (Spool > 0 ? AreaA : AreaB);
        }

        /// <summary>
        /// [fault] The metering edges with a worn piston seal: of the oil the inlet edge lets into the driving chamber, c·(pd − po)
        /// crosses the piston and leaves with the other chamber's oil through the outlet edge. Ad·v + c·Δp = Kv √(ps − pd),
        /// Ao·v + c·Δp = Kv √po, Ad·pd − Ao·po = F: for a driving pressure pd the two edges give two speeds, whose difference
        /// falls as pd rises, so pd is found by bisection. A leak the inflow cannot outrun leaves the rod standing (v = 0).
        /// </summary>
        internal (double V, double Pd, double Po) Leaking(double supply, double load)
        {
            double ad = Spool > 0 ? AreaA : AreaB, ao = Spool > 0 ? AreaB : AreaA, c = Leak;
            double Po(double pd) => Math.Max(0, (ad * pd - load) / ao);
            double Gap(double pd)
            {
                double po = Po(pd), cross = c * (pd - po);
                return (Kv * Math.Sqrt(Math.Max(0, supply - pd)) - cross) / ad - (Kv * Math.Sqrt(po) - cross) / ao;
            }

            double lo = Math.Max(0, load / ad), hi = supply;
            if (lo >= hi || Gap(lo) <= 0) return (0, Math.Min(supply, lo), Po(Math.Min(supply, lo)));
            for (int k = 0; k < 60 && hi - lo > 1; k++)
            {
                double mid = 0.5 * (lo + hi);
                if (Gap(mid) > 0) lo = mid;
                else hi = mid;
            }

            double p = 0.5 * (lo + hi), o = Po(p);
            double v = (Kv * Math.Sqrt(Math.Max(0, supply - p)) - c * (p - o)) / ad;
            return (Math.Max(0, v), p, o);
        }

        /// <summary>
        /// [fault] A standing rod with a worn seal: the oil runs in through the inlet edge, across the piston and out through
        /// the outlet edge, Kv √(ps − pd) = c (pd − po) = Kv √po, so 2q²/Kv² + q/c = ps.
        /// </summary>
        internal double Bypass(double supply)
        {
            if (Leak <= 0 || supply <= 0) return 0;
            double b = 1 / Leak;
            return 2 * supply / (b + Math.Sqrt(b * b + 8 * supply / (Kv * Kv)));
        }
    }

    /// <summary>
    /// [hydr] A hydraulic power unit: an electric motor turning a fixed-displacement pump out of the tank, a pressure-relief
    /// valve on the line. The line's pressure is where the pump's flow equals what the cylinders take plus what the relief
    /// valve lets back to the tank; the power through the relief valve and the pump's losses heat the oil.
    /// </summary>
    public sealed class HydraulicUnit
    {
        internal HydraulicUnit(WorldObject o) => Object = o;

        public WorldObject Object { get; }

        /// <summary>The relief valve's setting, gauge (Pa).</summary>
        public double Relief { get; internal set; }

        internal double Displacement, Rpm, VolumetricEfficiency = 0.93, TotalEfficiency = 0.8, OilVolume, CoolingWPerK, Override = 0.1;
        internal DigitalPin? RunPin, PressurePin;

        /// <summary>[cf-akiskan-guc] Its motor's supply when its L and N are wired; null runs it off an ideal supply.</summary>
        internal MotorSupply? Supply;
        internal (MachineFaults.Fault Fault, double At, double Value)? Fault;   // [fault]
        internal bool FaultSaid;

        /// <summary>[fault] The pressure the relief valve opens at now (its setting, or lower with a tired spring), gauge (Pa).</summary>
        public double ActiveRelief { get; internal set; }

        /// <summary>The motor turns (off when its protection has tripped).</summary>
        public bool Running { get; internal set; } = true;

        /// <summary>Line pressure, gauge (Pa).</summary>
        public double Pressure { get; internal set; }

        /// <summary>The pump's flow and what goes back over the relief valve (m³/s).</summary>
        public double PumpFlow { get; internal set; }

        public double ReliefFlow { get; internal set; }

        /// <summary>The motor's shaft power (W) and the oil's temperature (°C).</summary>
        public double MotorWatts { get; internal set; }

        public double OilTemperature { get; internal set; } = 25;

        /// <summary>Oil pumped since the start (L).</summary>
        public double Pumped { get; internal set; }

        internal double ReliefAt(double pressure)
        {
            // a direct-acting relief valve: shut below its setting, full pump flow at the setting plus its override
            if (pressure <= ActiveRelief) return 0;
            return PumpFlow * Math.Min(1.5, (pressure - ActiveRelief) / (Override * ActiveRelief));
        }
    }

    /// <summary>
    /// [hydr] Hydraulic cylinders and power units (Design/CellParts.cs). Oil is close to incompressible: its pressures settle
    /// within a millisecond, far under the world's step, so each step the network is solved quasi-statically: the line
    /// pressure from the pump's flow balance, each cylinder's speed from its valve's two metering edges (turbulent orifice
    /// flow, Q = Kv √Δp) under the load it carried in the last step. The slider takes that speed as a velocity drive whose
    /// force is limited to pressure × area, so a load the oil cannot move stalls it and one it can is moved at the speed the
    /// flow allows; the constraint solver handles the stiff oil column implicitly.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private const double OilDensity = 870, OilHeat = 1880;   // ISO VG 46: kg/m³, J/(kg·K)

        private readonly List<HydraulicCylinder> _hydraulicCylinders = new List<HydraulicCylinder>();
        private readonly List<HydraulicUnit> _hydraulicUnits = new List<HydraulicUnit>();

        public IReadOnlyList<HydraulicCylinder> HydraulicCylinders => _hydraulicCylinders;

        public IReadOnlyList<HydraulicUnit> HydraulicUnits => _hydraulicUnits;

        public HydraulicCylinder? HydraulicCylinderOf(string objectId) => _hydraulicCylinders.FirstOrDefault(c => c.Object.Id == objectId);

        public HydraulicUnit? HydraulicUnitOf(string objectId) => _hydraulicUnits.FirstOrDefault(u => u.Object.Id == objectId);

        private void BuildHydraulicUnit(WorldObject o, Dictionary<string, string> p)
        {
            var u = new HydraulicUnit(o)
            {
                Displacement = Math.Max(0.1, CellParts.Num(p, "displacement", 8)) * 1e-6,
                Rpm = Math.Max(100, CellParts.Num(p, "rpm", 1450)),
                Relief = Math.Max(5, CellParts.Num(p, "relief", 100)) * 1e5,
                OilVolume = Math.Max(1, CellParts.Num(p, "tank", 20)) / 1000,
                OilTemperature = _ambient,
            };
            u.PumpFlow = u.Displacement * u.Rpm / 60 * u.VolumetricEfficiency;
            u.ActiveRelief = u.Relief;
            u.Fault = MachineFaults.Of(o);
            u.CoolingWPerK = 6 * Math.Pow(u.OilVolume * 1000, 2.0 / 3);   // the tank's walls to the room, ~6 W/K for 1 L's surface
            var pins = IoPins(o);
            u.RunPin = pins.GetValueOrDefault("RUN");
            u.PressurePin = pins.GetValueOrDefault("PS");
            _hydraulicUnits.Add(u);
        }

        private void BuildHydraulicCylinder(WorldObject o, Item it, Dictionary<string, string> p)
        {
            var cy = new HydraulicCylinder(o)
            {
                Bore = Math.Max(0.016, CellParts.Num(p, "bore", 40) / 1000),
                Stroke = Math.Max(0.01, CellParts.Num(p, "stroke", 200) / 1000),
                // the valve's rating: litres a minute through one edge at a 10 bar drop
                Kv = Math.Max(0.1, CellParts.Num(p, "flow", 20)) / 60000 / Math.Sqrt(10e5),
                CoilAmps = Math.Max(0.1, CellParts.Num(p, "coil_w", 10)) / Math.Max(1, CellParts.Num(p, "coil_v", 24)),
                OwnSupply = Math.Max(1, CellParts.Num(p, "supply", 100)) * 1e5,
            };
            cy.RodDiameter = Math.Min(cy.Bore * 0.8, Math.Max(0.008, CellParts.Num(p, "rod", 22) / 1000));
            cy.SealFriction = 0.01 * cy.AreaA * cy.OwnSupply + 20;   // rod and piston seals: about 1 % of the full force
            cy.UnitName = p.TryGetValue("unit", out var unit) ? unit.Trim() : string.Empty;
            cy.Fault = MachineFaults.Of(o);

            // The rod: steel with the piston, sliding along the part's +X out of the front face.
            var frame = FrameOf(o.Id);
            var g = CellGeometry.For(o);
            double front = g?.Max.X ?? 0.15, axisZ = g != null ? (g.Min.Z + g.Max.Z) / 2 : cy.Bore;
            double rodLength = cy.Stroke + 0.05;
            double rodMass = 7850 * Math.PI / 4 * cy.RodDiameter * cy.RodDiameter * rodLength + 7850 * cy.AreaA * 0.02;
            var rodCentre = frame.Apply(new Vec3(front + 0.03 - rodLength / 2, 0, axisZ));
            var rod = SceneBody.Cylinder(o.Id + ":rod", cy.RodDiameter / 2, rodLength, rodMass, rodCentre, "steel");
            rod.Orientation = frame.Q * Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);
            Scene.AddBody(rod);
            Scene.NoCollide.Add((it.Body, rod));
            var slide = Scene.AddJoint(JointKind.Slider, it.Body, rod, rodCentre, frame.ApplyVector(Vec3.UnitX), o.Id + ":slide");
            slide.Lower = 0;   // [machines] its end caps do not give
            slide.Upper = cy.Stroke;
            slide.Drive = JointDrive.Velocity;
            slide.TargetSpeed = 0;
            slide.Friction = cy.SealFriction;
            cy.Rod = rod;
            cy.Slide = slide;
            cy.Retracted = true;

            if (_circuit?.ComponentRef(o.Id) is { } r)
            {
                var coils = _circuit.Compiled.DevicesOf(r).OfType<Coil>().ToList();
                cy.CoilA = coils.FirstOrDefault(d => d.Id.EndsWith(".COILA", StringComparison.OrdinalIgnoreCase));
                cy.CoilB = coils.FirstOrDefault(d => d.Id.EndsWith(".COILB", StringComparison.OrdinalIgnoreCase));
                var pins = IoPins(o);
                cy.ExtendedPin = pins.GetValueOrDefault("EXT");
                cy.RetractedPin = pins.GetValueOrDefault("RET");
            }

            _hydraulicCylinders.Add(cy);
        }

        /// <summary>The cylinders that name a power unit find it (by the object's name, or its id).</summary>
        private void LinkOil()
        {
            foreach (var cy in _hydraulicCylinders)
            {
                if (cy.UnitName.Length == 0) continue;
                cy.Unit = _hydraulicUnits.FirstOrDefault(u => string.Equals(u.Object.Name, cy.UnitName, StringComparison.OrdinalIgnoreCase))
                          ?? _hydraulicUnits.FirstOrDefault(u => string.Equals(u.Object.Id, cy.UnitName, StringComparison.OrdinalIgnoreCase));
                if (cy.Unit == null) MachineSay(cy.Object.Id, $"Hidrolik ünite '{cy.UnitName}' bulunamadı: kendi besleme basıncı kullanılıyor", true, EventCodes.HydraulicUnitMissing, $"No hydraulic unit named '{cy.UnitName}': the cylinder uses its own supply pressure");
            }
        }

        private void StepHydraulics(AnalogSimulator? sim, double dt)
        {
            if (_hydraulicCylinders.Count == 0 && _hydraulicUnits.Count == 0) return;
            foreach (var cy in _hydraulicCylinders) ReadValve(cy, sim, dt);

            // Each unit's line pressure: the pump's flow = what its cylinders take + what goes over the relief valve.
            foreach (var u in _hydraulicUnits)
            {
                // [fault] a tripped motor stops the pump; a worn pump loses part of its displacement back inside; a tired
                // relief spring opens early
                string? fault = FaultNow(u.Object, u.Fault, ref u.FaultSaid);
                double size = u.Fault?.Value ?? 0;
                u.Running = fault != "motor_trip" && (u.Running ? KeepsRunning(u.Supply, u.Object.Id) : CanStart(u.Supply, u.Object.Id));
                u.ActiveRelief = fault == "relief_low" ? Math.Min(u.Relief, Math.Max(1, size) * 1e5) : u.Relief;
                double volumetric = fault == "pump_worn" ? Math.Max(0.02, Math.Min(u.VolumetricEfficiency, size / 100)) : u.VolumetricEfficiency;
                double geometric = u.Running ? u.Displacement * u.Rpm / 60 : 0;
                u.PumpFlow = geometric * volumetric;

                var users = _hydraulicCylinders.Where(c => c.Unit == u).ToList();
                if (u.PumpFlow <= 0)
                {
                    u.Pressure = 0;   // no flow: the line drains back to the tank
                }
                else
                {
                    double Balance(double p) => users.Sum(c => c.FlowAt(p)) + u.ReliefAt(p) - u.PumpFlow;
                    double lo = 0, hi = u.ActiveRelief * (1 + 1.5 * u.Override);
                    if (Balance(hi) < 0) lo = hi;   // cannot happen with the relief valve's override, kept for safety
                    for (int k = 0; k < 60 && hi - lo > 1; k++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (Balance(mid) > 0) hi = mid;
                        else lo = mid;
                    }

                    u.Pressure = 0.5 * (lo + hi);
                }

                u.ReliefFlow = u.ReliefAt(u.Pressure);
                // the shaft turns the pump's whole displacement against the line (what leaks back inside is pushed too), through
                // the pump's mechanical losses (its total efficiency less the volumetric part)
                double mechanical = u.TotalEfficiency / u.VolumetricEfficiency;
                double shaft = u.Pressure * geometric / mechanical;
                u.MotorWatts = u.Running ? shaft + 50 : 0;
                Feed(u.Supply, u.MotorWatts);
                // all the shaft's power ends as heat in the oil but the work the rods do on their loads (the relief valve, the
                // metering edges, the pump's leaks and friction); the tank's walls take it to the room
                double work = users.Sum(c => Math.Max(0, c.Force * c.Speed));
                double heat = Math.Max(0, shaft - work);
                double mass = u.OilVolume * OilDensity;
                u.OilTemperature += (heat - u.CoolingWPerK * (u.OilTemperature - _ambient)) * dt / (mass * OilHeat);
                u.Pumped += u.PumpFlow * dt * 1000;
                Drive(u.RunPin, u.Running);
                Drive(u.PressurePin, u.Pressure > 0.8 * u.Relief);   // the pressure switch keeps its own setting
            }

            foreach (var cy in _hydraulicCylinders) StepHydraulicCylinder(cy);
        }

        /// <summary>The coils move the spool (by their current; both or neither: the springs centre it).</summary>
        private void ReadValve(HydraulicCylinder cy, AnalogSimulator? sim, double dt)
        {
            bool a = cy.HoldsA = sim != null && ValveCoil.Holds(cy.CoilA, cy.CoilAmps, cy.HoldsA), b = cy.HoldsB = sim != null && ValveCoil.Holds(cy.CoilB, cy.CoilAmps, cy.HoldsB);
            string? fault = FaultNow(cy.Object, cy.Fault, ref cy.FaultSaid);
            if (fault != "valve_stuck") cy.Spool = a && !b ? 1 : b && !a ? -1 : 0;   // a jammed spool stays where it was
            cy.Leak = fault == "internal_leak" ? Math.Max(0, cy.Fault!.Value.Value) / 60000 / 1e5 : 0;   // L/(min·bar) → m³/(s·Pa)

            double now = Math.Max(0, Math.Min(cy.Stroke, cy.Slide.Angle));
            double x = double.IsNaN(cy.LastX) ? now : cy.LastX;
            cy.Speed = dt > 0 ? (now - x) / dt : 0;
            cy.LastX = now;
            // the load it carried: what the drive had to push beyond the oil-free motion, resisting the spool's direction
            cy.LoadEstimate = cy.Spool == 0 ? 0 : LoadFrom(cy);
        }

        /// <summary>
        /// The load the oil has to overcome in the spool's direction, from what the drive delivered in the last step: a drive
        /// that pushed out with F against a load means the load resists with about F (the rod's own inertia is small).
        /// </summary>
        private static double LoadFrom(HydraulicCylinder cy)
        {
            double delivered = cy.Slide.DriveTorque;   // + out
            double along = cy.Spool > 0 ? delivered : -delivered;
            return Math.Max(0, along);
        }

        private void StepHydraulicCylinder(HydraulicCylinder cy)
        {
            double supply = cy.Unit?.Pressure ?? cy.OwnSupply;
            double relief = cy.Unit != null ? cy.Unit.ActiveRelief * (1 + cy.Unit.Override) : cy.OwnSupply;
            double v = cy.SpeedAt(supply, cy.LoadEstimate);
            if (cy.Spool == 0)
            {
                // closed centre: the trapped oil holds the rod until a chamber reaches the relief pressure
                cy.Slide.TargetSpeed = 0;
                cy.Slide.MaxTorque = Math.Max(cy.AreaA, cy.AreaB) * relief;
            }
            else
            {
                // the rod goes at the speed the metering edges allow; the force is what the pressure on the driving side can
                // give (the line rises to the relief setting when the rod stops, as the pump's flow has nowhere else to go)
                // Oil under pressure pushes a rod that stands as well: asked for no speed at all, one on its stop was pushed by nothing.
                cy.Slide.TargetSpeed = cy.Spool * Math.Max(v, 1e-6);
                cy.Slide.MaxTorque = (cy.Spool > 0 ? cy.AreaA : cy.AreaB) * Math.Max(supply, v < 1e-6 ? relief : supply);
            }

            cy.Flow = cy.FlowAt(supply);
            // the chambers' pressures that go with that motion (for the readout): each edge's drop from Q = Kv √Δp
            double qa = cy.AreaA * Math.Abs(cy.Speed), qb = cy.AreaB * Math.Abs(cy.Speed);
            double dropA = cy.Kv > 0 ? (qa / cy.Kv) * (qa / cy.Kv) : 0, dropB = cy.Kv > 0 ? (qb / cy.Kv) * (qb / cy.Kv) : 0;
            if (cy.Spool != 0 && cy.Leak > 0 && supply > 0)
            {
                // [fault] a worn seal: the driving chamber below the line by the inlet edge's drop, the other above the tank by
                // the outlet's, for the oil that moves the rod and the oil that crosses the piston
                var s = cy.AtStop ? (V: 0.0, Pd: 0.0, Po: 0.0) : cy.Leaking(supply, cy.LoadEstimate);
                double pd = s.Pd, po = s.Po;
                if (s.V <= 0)
                {
                    double q = cy.Bypass(supply), drop = (q / cy.Kv) * (q / cy.Kv);
                    pd = Math.Max(0, supply - drop);
                    po = drop;
                }

                cy.PressureA = cy.Spool > 0 ? pd : po;
                cy.PressureB = cy.Spool > 0 ? po : pd;
            }
            else if (cy.Spool > 0)
            {
                cy.PressureA = Math.Max(0, supply - dropA);
                cy.PressureB = dropB;
            }
            else if (cy.Spool < 0)
            {
                cy.PressureB = Math.Max(0, supply - dropB);
                cy.PressureA = dropA;
            }
            else
            {
                // held: the load sets the trapped pressures
                double f = cy.Slide.DriveTorque;
                cy.PressureA = f > 0 ? f / cy.AreaA : 0;
                cy.PressureB = f < 0 ? -f / cy.AreaB : 0;
            }

            cy.Force = cy.Slide.DriveTorque;
            bool extended = cy.Slide.Angle >= cy.Stroke - 0.002, retracted = cy.Slide.Angle <= 0.002;
            if (extended && !cy.Extended) MachineSay(cy.Object.Id, "Hidrolik silindir ileride", false, EventCodes.CylinderExtended, "Hydraulic cylinder extended");
            if (retracted && !cy.Retracted) MachineSay(cy.Object.Id, "Hidrolik silindir geride", false, EventCodes.CylinderRetracted, "Hydraulic cylinder retracted");
            cy.Extended = extended;
            cy.Retracted = retracted;
            Drive(cy.ExtendedPin, extended);
            Drive(cy.RetractedPin, retracted);
        }
    }
}
