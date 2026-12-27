using System;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [motor-isi] What a DC motor is made of, as far as its heat goes: its copper, its can and the box its gears are in. A world parts its body by it
    /// (WorldPhysics.Thermal) and a circuit its motor: a jammed yellow gear motor burnt in a world and never did on the bench, whose motors all held 20 J/K.
    /// </summary>
    internal sealed class MotorHeat
    {
        /// <summary>A bell that turns round its stator; a can without iron in its winding; a plastic gearbox with a can clipped into it. None: a steel can, with or without steel gears.</summary>
        public bool Outrunner, Coreless, PlasticGears;

        /// <summary>A round body (its faces are π/4 of its box's); the others are flat-sided.</summary>
        public bool Round;

        /// <summary>The motor's weight and its winding's, a stator's laminations with it (kg).</summary>
        public double Kg, WindingKg;

        /// <summary>From its winding to its can (W/K): 25 K/W in a coreless can, 8 in a 130-size one, 10 in a Ø25 mm one.</summary>
        public double Through;

        /// <summary>The share of its friction that is in its gears.</summary>
        public double GearShare;

        // a plastic gearbox's can: its weight, its faces, and what goes through its clip and bosses, k(ABS) = 0.17 W/mK
        public const double CanShare = 0.33, GearboxShare = 0.53, CanArea = 1.9e-3, Clip = 0.02;

        /// <summary>What copper with its insulation holds, and a steel can (J/kgK).</summary>
        public const double WindingHeat = 420, CanHeat = 470;

        /// <summary>Of a motor by its name (upper case), as heavy as this and geared so.</summary>
        public static MotorHeat Of(string model, double kg, double gear)
        {
            var m = new MotorHeat { Kg = kg };
            m.Outrunner = model.Contains("KV") || model.Contains("BRUSHLESS") || model.Contains("BLDC") || model.Contains("2204") || model.Contains("2212");
            m.Coreless = model.Contains("8520") || model.Contains("0720") || model.Contains("CORELESS");
            bool metal = Mechanics.Gearbox.IsMetal(model);
            m.PlasticGears = !m.Outrunner && !m.Coreless && !metal && gear > 1;
            m.Round = m.Outrunner || m.Coreless || model.Contains("25GA") || model.Contains("JGA") || model.Contains("370");
            if (m.Outrunner) (m.WindingKg, m.Through) = (0.45 * kg, 0.6 * kg / 0.028);
            else if (m.PlasticGears) (m.WindingKg, m.Through, m.GearShare) = (0.14 * kg, 0.12, 0.5);
            else if (m.Coreless) (m.WindingKg, m.Through) = (0.15 * kg, 0.04);
            else if (metal) (m.WindingKg, m.Through, m.GearShare) = (0.12 * kg, 0.10 * Math.Max(0.3, kg / 0.03), 0.5);
            else (m.WindingKg, m.Through) = (0.25 * kg, 0.12 * Math.Max(0.3, kg / 0.017));   // the 130 of a yellow gear motor without its gearbox: the same 4 g of copper
            return m;
        }

        /// <summary>Gives a circuit's motor the body it has in a world: its weight, its faces in still air, the box its gears are in.</summary>
        public static void Lay(DcMotor motor, PartBuildContext c, PartDefinition def, PartLibrary library)
        {
            double Set(string name) => c.Parameters.TryGetValue(name, out var v) ? SiValue.Parse(v, 0) : 0;
            var o = new WorldObject { Id = "m", Kind = WorldObjectKind.Component, PartId = def.Id, Parameters = c.Parameters.ToDictionary(p => p.Key, p => p.Value) };
            var body = new ApproximateGeometry(new WorldDocument(), library).GeometryOf(o);
            var m = Of(((c.Parameters.TryGetValue("model", out var name) ? name : "") + " " + def.Id).ToUpperInvariant(), body.MassKg, motor.GearRatio);
            var steel = Analysis.Fem.StructuralMaterial.For("ÇELİK");
            var frame = m.Outrunner ? Analysis.Fem.StructuralMaterial.For("ALÜMİNYUM") : m.PlasticGears ? Analysis.Fem.StructuralMaterial.For("ABS") : steel;
            var size = body.Max - body.Min;
            double area = 2 * (size.X * size.Y + size.Y * size.Z + size.Z * size.X) * (m.Round ? Math.PI / 4 : 1);
            double across = Math.Max(Math.Min(size.X, size.Y), Math.Min(Math.Max(size.X, size.Y), size.Z));

            double winding = m.WindingKg * WindingHeat, can = m.PlasticGears ? CanShare * m.Kg * CanHeat : (m.Kg - m.WindingKg) * frame.SpecificHeat;
            double whole = winding + can + (m.PlasticGears ? GearboxShare * m.Kg * frame.SpecificHeat : 0), scale = Set("cth") is > 0 and var held ? held / whole : 1;
            motor.Thermal.ThermalCapacitance = scale * (winding + can);
            motor.WindingCapacitanceShare = winding / (winding + can);
            motor.GearFriction = m.GearShare;

            double rated = Set("rth"), shed;
            if (rated > 0) shed = 1 / ((1 - motor.WindingResistanceShare) * rated);
            else if (m.PlasticGears)
            {
                double box = Still(across, frame.Emissivity) * 0.7 * area, own = Still(across, steel.Emissivity) * CanArea;
                motor.Gearbox = (scale * GearboxShare * m.Kg * frame.SpecificHeat, Clip, box);
                shed = own + 1 / (1 / Clip + 1 / box);
            }
            else shed = Still(across, frame.Emissivity) * area;

            if (rated <= 0)
            {
                double through = 1 / m.Through;
                motor.Thermal.ThermalResistance = through + 1 / shed;
                motor.WindingResistanceShare = through / motor.Thermal.ThermalResistance;
            }

            if (m.Outrunner)
            {
                double stirred = WorldPhysics.SolidConvection(across, Warm, Room, BellAir * 1000 * BellRadius, 101325, 0.5, out double still);
                motor.BellCooling = Math.Max(0, stirred - still) * area;
            }
        }

        /// <summary>The air a bell stirs over the motor, as a share of its rim's speed, and its radius (m).</summary>
        public const double BellAir = 0.3, BellRadius = 0.0135;

        private const double Warm = 75, Room = 25;

        /// <summary>What a body half a hundred kelvin over a still room sheds from a square metre: the air's rise and its radiation.</summary>
        private static double Still(double across, double emissivity)
        {
            double t = (Warm + Room) / 2 + 273.15;
            return WorldPhysics.SolidConvection(across, Warm, Room, 0, 101325, 0.5, out _) + 4 * emissivity * 5.670374e-8 * t * t * t;
        }
    }
}
