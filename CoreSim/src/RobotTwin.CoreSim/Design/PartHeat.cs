using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [paket-isi] The heat of the packages the library's parts come in. A body holds what its weight does, in a circuit as in a
    /// world; what lies between a junction and that body is from the transient thermal impedance of a data sheet of the package.
    /// </summary>
    internal static class PartHeat
    {
        // (K/W, s) Vishay 1N4001, 88503 fig. 7
        private static readonly (double, double)[] Do41 = { (2.0, 0.0223), (20.9, 0.813) };

        // Vishay BZX55, 85604 fig. 9
        private static readonly (double, double)[] Do35 = { (14.9, 1.67e-4), (53.2, 2.98e-3), (93.1, 1.04) };

        // Vishay 1N5400 and 1N5820, 88516 and 88526 fig. 6, the first seconds of both (after them their boards' copper counts)
        private static readonly (double, double)[] Do201 = { (1.05, 0.0212), (7.4, 0.918) };

        // onsemi 2N7000, NDS7002A-D fig. 16: 129 of its 312 K/W; a 2N3904's 83 of 200 are the same share
        private static readonly (double, double)[] To92 = { (8.9 / 312, 1.89e-4), (32.3 / 312, 0.0132), (88.2 / 312, 1.61) };

        // onsemi 2N7002, NDS7002A-D fig. 17, on its board: shares of the whole, the rest the board's copper with 13.8 s
        private static readonly (double, double)[] Sot23 = { (0.0377, 3.91e-3), (0.449, 0.194) };
        private const double Sot23Board = 13.8;

        // [regulator-siniri] on their smallest pads, and what the copper they stand on holds (J/K)
        // onsemi NDT014L fig. 17: 35 of its 110 K/W, the rest with 52 s
        private static readonly (double, double)[] Sot223 = { (0.4, 2.0e-4), (3.6, 0.0213), (31.0, 1.51) };
        private const double Sot223Holds = 0.70;

        // onsemi FDD8447L fig. 13: 56 of its 96 K/W, the rest with 29 s
        private static readonly (double, double)[] DPak = { (0.7, 8.6e-4), (11.5, 0.0234), (43.9, 0.593) };
        private const double DPakHolds = 0.73;

        // onsemi FDMC8878 fig. 15 on 6.5 cm² of copper: 24 of its 60 K/W, the rest with 44 s
        private static readonly (double, double)[] Dfn3 = { (0.7, 1.61e-3), (3.6, 0.0551), (19.6, 1.45) };
        private const double Dfn3Holds = 1.22;

        // onsemi FDC6330L fig. 8, a six-legged one's: shares of its 180 K/W, the rest with 1.76 s
        private static readonly (double, double)[] Sot23Five = { (0.018, 2.6e-5), (0.038, 4.8e-3), (0.284, 0.143) };
        private const double Sot23FiveHolds = 0.0148;

        // International Rectifier IRFZ44N fig. 11, 1.5 K/W to its tab
        private static readonly (double, double)[] To220Fet = { (0.31, 2.31e-4), (1.19, 5.61e-3) };

        // onsemi TIP31, TIP31A-D fig. 4, 3.125 K/W to its tab: shares of that
        private static readonly (double, double)[] PowerBipolar = { (0.023, 1.93e-5), (0.244, 2.79e-3), (0.733, 0.11) };

        /// <summary>
        /// The key of a part's body in <see cref="ApproximateGeometry.PackageBody"/>: its footprint, or what a part on wires is (their footprint is the wires').
        /// </summary>
        internal static string BodyKey(PartDefinition def, IReadOnlyDictionary<string, string> parameters)
        {
            string Of(string key, string otherwise) => parameters.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : otherwise;
            return def.Id switch
            {
                "heater" => "HEATER-" + Of("body", "cartridge-6x20"),
                "peltier" => "TEC-40X40",
                "fan" => "FAN-" + Of("body", "4010"),
                "solenoid-valve" => "VALVE-SOLENOID",
                "solenoid" => "SOLENOID-B12",
                "electromagnet" => "ELECTROMAGNET-" + Of("diameter", "20"),
                "pump" => "PUMP",
                _ => Of("footprint", def.Footprint)
            };
        }

        /// <summary>
        /// [kart-isi] Whether a part of a design stands beside its board, on wires or on its own cable: its heat is its own body's then, and
        /// the air's. A cell on a board of 30 g warmed as slowly as the board, and a second one's heat went nowhere.
        /// </summary>
        internal static bool OnWires(PartDefinition def, IReadOnlyDictionary<string, string> parameters, IReadOnlyList<AnalogDevice> devices) =>
            devices.Any(d => !(d is VoltageSource && !(d is Battery) || d is CurrentSource || d is BenchSupply)) &&
            ((parameters.TryGetValue("footprint", out var own) && !string.IsNullOrWhiteSpace(own) ? own : def.Footprint).StartsWith("WIRE-", StringComparison.OrdinalIgnoreCase) ||
             devices.Any(d => d is DcMotor || d is StepperMotor || d is Servo || d is Battery || d is Peltier));

        /// <summary>Gives the part's devices that warm the package they are in; after its build, in every compiler.</summary>
        public static void Lay(PartBuildContext c, PartDefinition def, PartLibrary library)
        {
            foreach (var motor in c.Devices.OfType<DcMotor>()) MotorHeat.Lay(motor, c, def, library);   // [motor-isi]
            foreach (var chip in c.Devices)
                if (chip.ChipPackage != null) LayChip(chip);
            var warm = c.Devices.Where(d => !d.OwnPackage && d.ChipPackage == null && Warms(d)).ToList();
            if (warm.Count == 0) return;
            string key = BodyKey(def, c.Parameters).Trim().ToUpperInvariant();
            double holds = HeldBy(def.Id == "coil" ? CoilBody(c.Parameters) : ApproximateGeometry.PackageBody(key, def.Id));
            foreach (var d in warm)
            {
                if (OnItsPads(key, RatedOf(d)) is { } pads) d.Package = pads;
                else if (holds > 0) d.Package = new PackageHeat(holds / warm.Count, Inside(key, d, holds));
            }
        }

        /// <summary>[regulator-siniri] A chip on a part's own board gets the package it says it is in.</summary>
        internal static void LayChip(AnalogDevice chip) =>
            chip.Package = OnItsPads(chip.ChipPackage!, RatedOf(chip)) ?? throw new InvalidOperationException($"{chip.Id}: {chip.ChipPackage}");

        /// <summary>A surface-mount package with the copper it stands on; null for any other.</summary>
        private static PackageHeat? OnItsPads(string key, double rth)
        {
            (double, double)[] Shares((double, double)[] of) => of.Select(p => (p.Item1 * rth, p.Item2)).ToArray();
            if (!(rth > 0)) return null;
            return key switch
            {
                "SOT23" => new PackageHeat(Sot23Board / ((1 - Sot23.Sum(p => p.Item1)) * rth), Shares(Sot23)),
                "SOT23-5" => new PackageHeat(Sot23FiveHolds, Shares(Sot23Five)),
                "SOT223" => new PackageHeat(Sot223Holds, Sot223),
                "DPAK" => new PackageHeat(DPakHolds, DPak),
                "DFN3X3" => new PackageHeat(Dfn3Holds, Dfn3),
                "POWERSSO36" => HighSide.Package,   // [pnp-cikis]
                _ => null
            };
        }

        private static Sandbox.WorldBodyGeometry CoilBody(IReadOnlyDictionary<string, string> parameters) =>
            Sandbox.WorldPhysics.CoilGeometry(new Sandbox.WorldObject { PartId = "coil", Parameters = parameters.ToDictionary(p => p.Key, p => p.Value) });

        /// <summary>What a body on a bench sheds from its own faces (W/K): 15 W/m²K, still air and radiation together some 50 K above the room.</summary>
        internal static double Surface(string part, IReadOnlyDictionary<string, string> parameters)
        {
            const double shed = 15;
            if (part == "coil")
            {
                var (outer, wall, length, _) = Sandbox.WorldPhysics.CoilBody(new Sandbox.WorldObject { PartId = "coil", Parameters = parameters.ToDictionary(p => p.Key, p => p.Value) });
                double bore = Math.Max(0, outer - 2 * wall);
                return shed * Math.PI * ((outer + bore) * length + (outer * outer - bore * bore) / 2);
            }

            string body = parameters.TryGetValue("body", out var b) ? b : "";
            return body == "pad-50" ? shed * 2 * 0.05 * 0.05 : 0;   // (a cartridge's 4 cm² are less than its wires')
        }

        private static double HeldBy(Sandbox.WorldBodyGeometry? body) => body == null || double.IsNaN(body.SpecificHeat) ? 0 : body.MassKg * body.SpecificHeat;

        /// <summary>What has no figures of its own to keep: a semiconductor, a regulator, a plain resistor or a winding.</summary>
        private static bool Warms(AnalogDevice d) =>
            d is Diode || d is Bjt || d is Mosfet || d is LinearRegulator || d is Inductor || d is Coil { HeatCapacity: double.NaN } ||
            d.GetType() == typeof(Resistor) && double.IsNaN(((Resistor)d).HeatCapacity);

        private static double RatedOf(AnalogDevice d) => d switch
        {
            Diode x => x.ThermalResistance,
            Bjt x => x.ThermalResistance,
            Mosfet x => x.ThermalResistance,
            LinearRegulator x => x.ThermalResistance,
            DigitalPin { HighSide: { } side } => side.Thermal.ThermalResistance,
            _ => 0
        };

        private static (double, double)[] Inside(string key, AnalogDevice d, double holds)
        {
            (double, double)[] Times((double, double)[] shares, double whole) => shares.Select(p => (p.Item1 * whole, p.Item2)).ToArray();
            switch (key)
            {
                case "LED-5MM": return Along(260, holds);   // Broadcom AB I-002: from its chip down a steel lead frame to its pin
                case "LED-3MM": return Along(290, holds);
                case "DO35": return Do35;
                case "DO41": return Do41;
                case "DO201": return Do201;
                case "TO92": return Times(To92, RatedOf(d));
                case "TO220": return d is Mosfet ? To220Fet : Times(PowerBipolar, d is LinearRegulator ? 4 : 3.125);   // (an LM340's 4 K/W: TI SNOSBT0)
                case "TO126": return Times(PowerBipolar, 10);   // a BD139's
                default: return Array.Empty<(double, double)>();
            }
        }

        /// <summary>
        /// A lamp's lead frame runs from its chip through the epoxy that it warms on its way: a bar of its resistance with half the lamp's
        /// heat along it (its first three terms; no maker gives a lamp's transient curve).
        /// </summary>
        private static (double, double)[] Along(double resistance, double holds)
        {
            double first = 8 / (Math.PI * Math.PI), slow = 4 / (Math.PI * Math.PI) * resistance * holds / 2;
            return new[] { (resistance * first, slow), (resistance * first / 9, slow / 9), (resistance * (1 - first * 10 / 9), slow / 40) };
        }
    }
}
