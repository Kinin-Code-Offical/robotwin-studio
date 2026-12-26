using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Devices;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// Finds the SPI devices really wired to an MCU (shared by the app's world session and the
    /// headless runner): each device line (SCK, MOSI, MISO, CS) is followed through the board and
    /// the cables to the MCU GPIO it reaches. A device whose clock or data lines reach no GPIO is not
    /// on the bus at all; one whose CS is not wired is never selected.
    /// </summary>
    public static class SpiWiring
    {
        /// <summary>SPI line pin names of a part: (SCK, MOSI, MISO, CS), or null when it is not an SPI device.</summary>
        public static (string Sck, string Mosi, string Miso, string Cs)? LinesOf(PartDefinition def) => def.Id switch
        {
            "mcp3008" => ("CLK", "DIN", "DOUT", "CS"),
            "bmp280" or AvionicsParts.Ms5611Id => ("SCL", "SDA", "SDO", "CSB"),
            "mcp2515-module" => ("SCK", "SI", "SO", "CS"),   // [d8-8]
            _ => null
        };

        /// <summary>
        /// The world inputs a device model needs: pin voltages from the solved circuit, ambient
        /// temperature and the height of a part above sea level.
        /// </summary>
        public sealed class Context
        {
            public Func<string, string, double> PinVolts { get; set; } = (_, _) => 0;
            public Func<double> AmbientC { get; set; } = () => 25;
            public Func<string, double> AltitudeOf { get; set; } = _ => 0;

            /// <summary>[hava-basinci] The air's pressure (Pa) where the part with this designator is; null: the standard atmosphere's at <see cref="AltitudeOf"/>.</summary>
            public Func<string, double>? PressureOf { get; set; }

            /// <summary>[ambient] The temperature of the part with this designator (°C): the object it is on; null: the ambient air.</summary>
            public Func<string, double>? TemperatureOf { get; set; }

            public int Seed { get; set; } = 1;

            /// <summary>[d8-8] The simulation's time (s): a CAN controller's frames take their time on the bus.</summary>
            public Func<double> Now { get; set; } = () => 0;

            /// <summary>[d8-8] The circuit's CAN buses, shared by every board's devices (null: no CAN).</summary>
            public Can.CanNetwork? Can { get; set; }

            /// <summary>[d8-8] The bus a part's CANH pin is on (set by <see cref="Attach"/> from the wiring).</summary>
            public Func<string, Can.CanBus?> CanBusOf { get; set; } = _ => null;
        }

        /// <summary>Protocol model of an SPI part (also used for parts that speak I²C and SPI).</summary>
        public static ISpiDevice? Create(string fullRef, PartDefinition def, IReadOnlyDictionary<string, string> parameters, Context ctx)
        {
            switch (def.Id)
            {
                case "mcp3008":
                    return new Mcp3008(ch => ctx.PinVolts(fullRef, "CH" + ch) - ctx.PinVolts(fullRef, "AGND"),
                        () => ctx.PinVolts(fullRef, "VREF") - ctx.PinVolts(fullRef, "AGND"));
                case "bmp280":
                    return Barometer(fullRef, parameters, ctx);
                case AvionicsParts.Ms5611Id:
                    return PressureModule(fullRef, def, parameters, ctx);
                case "mcp2515-module":
                    double crystal = parameters.TryGetValue("crystal", out var x) && x.Trim().StartsWith("16", StringComparison.Ordinal) ? 16e6 : 8e6;
                    return new Mcp2515(ctx.CanBusOf(fullRef), ctx.Now, crystal);
                default:
                    return null;
            }
        }

        /// <summary>BMP280 model reading the world at the part's height (I²C address from SDO / the parameter).</summary>
        public static Bmp280 Barometer(string fullRef, IReadOnlyDictionary<string, string> parameters, Context ctx)
        {
            byte address = parameters.TryGetValue("address", out var a) && a.Trim().EndsWith("77", StringComparison.Ordinal) ? (byte)0x77 : (byte)0x76;
            // [ambient] its temperature is its die's: the object it sits on, warmed by what is near it
            Func<double> temperature = ctx.TemperatureOf is { } of ? () => of(fullRef) : ctx.AmbientC;
            Func<double> pressure = ctx.PressureOf is { } air ? () => air(fullRef) : () => Bmp280.PressureAt(ctx.AltitudeOf(fullRef));
            return new Bmp280(address, pressure, temperature, ctx.Seed ^ Automation.J.StableHash(fullRef));
        }

        /// <summary>[havacilik-i2c] An MS5611's or MS5837's model, on the run's clock (its conversions take their time).</summary>
        public static Ms56xx PressureModule(string fullRef, PartDefinition def, IReadOnlyDictionary<string, string> parameters, Context ctx)
        {
            bool depth = def.Id == AvionicsParts.Ms5837Id;
            string end = parameters.TryGetValue("address", out var a) ? a.Trim() : string.Empty;
            byte address = depth ? (byte)0x76 : end.EndsWith("76", StringComparison.Ordinal) ? (byte)0x76 : (byte)0x77;   // the MS5837 has only the one
            return new Ms56xx(depth, address, ctx.Seed ^ Automation.J.StableHash(fullRef))
            {
                Clock = ctx.Now, Noise = !(parameters.TryGetValue("noise", out var heard) && heard == "false")
            };
        }

        /// <summary>[d8-8] The bus a part's CANH pin is on: one for each net the transceivers share (keyed by the lowest node the wires join to it).</summary>
        public static Can.CanBus? CanBus(Can.CanNetwork can, Func<string, string, int> pinNode, Func<int, HashSet<int>> reach, string fullRef)
        {
            int n = pinNode(fullRef, "CANH");
            if (n <= 0) return null;
            int key = n;
            foreach (int m in reach(n)) key = Math.Min(key, m);
            return can.BusFor(key);
        }

        /// <summary>
        /// [d8-8] The bus of the CAN transceiver (SN65HVD230 module) whose CTX pin the MCU's <paramref name="txGpio"/> reaches,
        /// or null when none is wired there.
        /// </summary>
        public static Can.CanBus? TransceiverBus(IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> parts,
            Func<string, string, int> pinNode, Func<int, int> gpioNode, Func<int, HashSet<int>> reach, Can.CanNetwork can, int txGpio)
        {
            int g = gpioNode(txGpio);
            if (g <= 0) return null;
            var nets = reach(g);
            foreach (var (fullRef, def, _) in parts)
            {
                if (def.Id != "can-transceiver") continue;
                int ctx = pinNode(fullRef, "CTX");
                if (ctx > 0 && (ctx == g || nets.Contains(ctx))) return CanBus(can, pinNode, reach, fullRef);
            }

            return null;
        }

        /// <summary>The most pins a board's program numbers: a Nucleo-64 has 52, its A2–A5 the last of them.</summary>
        internal const int Gpios = 64;

        /// <summary>
        /// Builds the bus slaves for <paramref name="boardRef"/>'s MCU. <paramref name="gpioNode"/> gives
        /// the circuit node of a GPIO (−1 if the board has no such pin); <paramref name="reach"/> the nodes
        /// joined to a node by wires; <paramref name="gpioName"/> the board's name of a GPIO for the log (IOn when not given).
        /// </summary>
        public static List<SpiSlave> Attach(
            IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> parts,
            Func<string, string, int> pinNode, Func<int, int> gpioNode, Func<int, HashSet<int>> reach,
            Func<string, bool> powered, Context ctx, Action<string>? log = null, Func<int, string?>? gpioName = null) =>
            AttachTold(parts, pinNode, gpioNode, reach, powered, ctx, log == null ? (Action<Told>?)null : m => log(m.Turkish), gpioName);

        /// <summary>[api-dil] As <see cref="Attach"/>, what it says in both languages.</summary>
        public static List<SpiSlave> AttachTold(
            IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> parts,
            Func<string, string, int> pinNode, Func<int, int> gpioNode, Func<int, HashSet<int>> reach,
            Func<string, bool> powered, Context ctx, Action<Told>? log = null, Func<int, string?>? gpioName = null)
        {
            string Name(int g) => gpioName?.Invoke(g) ?? "IO" + g;
            if (ctx.Can is { } can) ctx.CanBusOf = r => CanBus(can, pinNode, reach, r);

            // Node → GPIO over everything the MCU's pins reach.
            var gpioOf = new Dictionary<int, int>();
            for (int g = 0; g < Gpios; g++)
            {
                int n = gpioNode(g);
                if (n <= 0) continue;
                foreach (int r in reach(n))
                    if (!gpioOf.ContainsKey(r)) gpioOf[r] = g;
            }

            int Gpio(string fullRef, string pin)
            {
                int n = pinNode(fullRef, pin);
                return n > 0 && gpioOf.TryGetValue(n, out int g) ? g : -1;
            }

            var list = new List<SpiSlave>();
            foreach (var (fullRef, def, parameters) in parts)
            {
                if (def.Symbol == SymbolKind.Board || LinesOf(def) is not { } lines) continue;
                int sck = Gpio(fullRef, lines.Sck), mosi = Gpio(fullRef, lines.Mosi), miso = Gpio(fullRef, lines.Miso), cs = Gpio(fullRef, lines.Cs);
                if (sck < 0 || mosi < 0 || cs < 0) continue;   // not an SPI connection to this MCU (e.g. a BMP280 on I²C)
                var device = Create(fullRef, def, parameters, ctx);
                if (device == null) continue;
                string r = fullRef;
                var slave = new SpiSlave(r, device, sck, miso, mosi, cs, () => powered(r));
                if (def.Id == "mcp3008")
                {
                    // Datasheet: 3.6 MHz at VDD = 5 V, 1.35 MHz at 2.7 V (linear in between).
                    slave.MaxClockHz = () =>
                    {
                        double vdd = ctx.PinVolts(r, "VDD") - ctx.PinVolts(r, "DGND");
                        return 1.35e6 + (3.6e6 - 1.35e6) * Math.Max(0, Math.Min(1, (vdd - 2.7) / 2.3));
                    };
                }

                list.Add(slave);
                log?.Invoke(($"{r}: SPI veri yoluna bağlandı (SCK {Name(sck)}, MOSI {Name(mosi)}, MISO {(miso >= 0 ? Name(miso) : "bağlı değil")}, CS {Name(cs)})",
                    $"{r}: connected to the SPI bus (SCK {Name(sck)}, MOSI {Name(mosi)}, MISO {(miso >= 0 ? Name(miso) : "not connected")}, CS {Name(cs)})"));
            }

            return list;
        }
    }
}
