using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [cift-kopru] The two dual H-bridge boards most small robots drive their motors with, as they are sold: the red L298N board with its
    /// heat sink, regulator and jumpers, and the TB6612FNG on its 2 × 8 pins. Each output is an averaged half bridge that follows the
    /// chip's truth table (docs/gelistirici/tasarim/cift-kopru.md). Figures: ST DS0218 (L298), Toshiba's TB6612FNG sheet.
    /// </summary>
    public static class BridgeParts
    {
        public const string L298nId = "l298n";
        public const string Tb6612Id = "tb6612fng";

        public static bool IsBridge(string? partId) => partId is L298nId or Tb6612Id;

        /// <summary>Whether a motor's lead on this pin hangs on a dual bridge's output, a DRV8833's too.</summary>
        public static bool IsOutput(string? partId, string pin) => partId switch
        {
            L298nId => pin.StartsWith("OUT", StringComparison.OrdinalIgnoreCase),
            Tb6612Id => pin.StartsWith("AO", StringComparison.OrdinalIgnoreCase) || pin.StartsWith("BO", StringComparison.OrdinalIgnoreCase),
            WirelessParts.Drv8833Id => pin.StartsWith("AOUT", StringComparison.OrdinalIgnoreCase) || pin.StartsWith("BOUT", StringComparison.OrdinalIgnoreCase),
            _ => false
        };

        public static void Register(PartLibrary lib)
        {
            RegisterL298n(lib);
            RegisterTb6612(lib);
        }

        private static void RegisterL298n(PartLibrary lib)
        {
            var d = new PartDefinition
            {
                Id = L298nId,
                Name = "L298N Çift H-Köprü Motor Sürücü",
                Category = StandardParts.Electromechanical,
                RefPrefix = "U",
                Symbol = SymbolKind.Module,
                Footprint = Pcb.FootprintLibrary.L298nId,
                ValueKey = "model",
                Description = "İki kanal bipolar H-köprü: IN1 HIGH + IN2 LOW = ileri, tersi = geri, ikisi aynı = fren, ENA LOW = boşta (serbest döner). Hız PWM'i ENA/ENB'ye verilir; o ayağa kablo gelmezse köprüsü takılıdır (hep açık). Köprü 1 A'de 2,5 V düşürür.",
                Build = c =>
                {
                    int vs = c.Pin("12V"), gnd = c.Pin("GND"), v5 = c.Pin("5V");
                    // the board's 78M05 makes the logic supply from the motors', unless its jumper is off and 5V comes from outside
                    if (c.Flag("reg5v"))
                        c.Add(new LinearRegulator(c.Sub("REG"), vs, gnd, v5, 5) { Dropout = 2, OutputResistance = 0.02, RatedCurrent = 0.5, CurrentLimit = 0.7, QuiescentCurrent = 4.5e-3, ThermalResistance = 80, ChipPackage = "DPAK" });
                    c.Add(new Resistor(c.Sub("ISS"), v5, gnd, 5 / 18e-3));      // the chip's 24 or 7 mA as its inputs lie, and the board's LED
                    c.Add(new Resistor(c.Sub("IQ"), vs, gnd, 42 / 32e-3));      // 50 or 13 mA at 42 V
                    var halves = new List<AveragedPwmDriver>();
                    foreach (var (input, output, enable) in new[] { ("IN1", "OUT1", "ENA"), ("IN2", "OUT2", "ENA"), ("IN3", "OUT3", "ENB"), ("IN4", "OUT4", "ENB") })
                    {
                        // each transistor 0.7 V + 0.575 Ω: 1.35 + 1.2 V at 1 A, 2 + 1.7 V at 2 A, high and low side together
                        var half = Half(c, vs, gnd, output, input, enable, 0.575, c.Num("imax", 2), 900e-9);   // the source current's 0.7 µs rise + 0.2 µs fall
                        half.SaturationVoltage = 0.7;
                        half.DropsBothWays = true;
                        half.LogicNode = v5;
                        (half.LogicOff, half.LogicOn) = (3.0, 3.2);   // the sheet guarantees it from 4.5 V and names no lockout
                        half.ShutdownTempC = c.Num("tsd", 150);       // ST names the protection and not its figure: its greatest junction temperature
                        halves.Add(half);
                    }

                    foreach (var input in new[] { "IN1", "IN2", "IN3", "IN4" }) c.Add(new Resistor(c.Sub("R" + input), c.Pin(input), gnd, 150e3));   // 30 µA at 4.4 V
                    foreach (var enable in new[] { "ENA", "ENB" }) c.Add(new Resistor(c.Sub("J" + enable), c.Pin(enable), v5, 10e3));   // the jumper, off once a wire holds the pin
                    AveragedPwmDriver.OnOneDie(halves.ToArray(), c.Num("rth", 20), 13);
                }
            };
            d.Parameters.Add(new ParameterDefinition("model", "Model", "L298N", ""));
            d.Parameters.Add(new ParameterDefinition("reg5v", "5 V regülatör (köprü)", "true", "", new[] { "true", "false" }));
            d.Parameters.Add(new ParameterDefinition("imax", "Sürekli akım / kanal", "2", "A"));
            d.Parameters.Add(new ParameterDefinition("vmax", "En yüksek motor beslemesi", "46", "V"));
            d.Parameters.Add(new ParameterDefinition("logic", "Lojik seviye", "2.3", "V"));
            d.Parameters.Add(new ParameterDefinition("rth", "Isıl direnç (soğutuculu)", "20", "K/W"));
            d.Parameters.Add(new ParameterDefinition("tsd", "Isıl kapanma", "150", "°C"));
            Pins(d, new[] { "ENA", "IN1", "IN2", "IN3", "IN4", "ENB" }, new[] { "12V", "GND", "5V", "OUT1", "OUT2", "OUT3", "OUT4" }, Pcb.FootprintLibrary.L298nPads);
            lib.Add(d);
            Preset(lib, "l298n", "L298N Çift Motor Sürücü", d.Id, "2 × 2 A bipolar H-köprü, soğutuculu kart, 5–35 V, 5 V regülatörlü");
        }

        private static void RegisterTb6612(PartLibrary lib)
        {
            var d = new PartDefinition
            {
                Id = Tb6612Id,
                Name = "TB6612FNG Çift H-Köprü Motor Sürücü",
                Category = StandardParts.Electromechanical,
                RefPrefix = "U",
                Symbol = SymbolKind.Module,
                Footprint = Pcb.FootprintLibrary.Tb6612Id,
                ValueKey = "model",
                Description = "İki kanal MOSFET H-köprü: AIN1 HIGH + AIN2 LOW = ileri, tersi = geri, ikisi HIGH = fren, ikisi LOW = boşta. Hız PWM'i PWMA/PWMB'ye verilir (LOW = fren). STBY HIGH değilse sürücü uyur.",
                Build = c =>
                {
                    int vm = c.Pin("VM"), gnd = c.Pin("GND"), vcc = c.Pin("VCC");
                    c.Add(new GroundCopper(c.Sub("GNDTIE2"), gnd, c.Pin("GND2"), 0.001));
                    c.Add(new GroundCopper(c.Sub("GNDTIE3"), gnd, c.Pin("GND3"), 0.001));
                    c.Add(new Resistor(c.Sub("ICC"), vcc, gnd, 3 / 1.1e-3));
                    var halves = new List<AveragedPwmDriver>();
                    foreach (var (input, output, pair, pwm) in new[] { ("AIN1", "AO1", "AIN2", "PWMA"), ("AIN2", "AO2", "AIN1", "PWMA"), ("BIN1", "BO1", "BIN2", "PWMB"), ("BIN2", "BO2", "BIN1", "PWMB") })
                    {
                        var half = Half(c, vm, gnd, output, input, "STBY", c.Num("rds", 0.5) / 2, c.Num("imax", 1.2), 65e-9);   // tr 24 + tf 41 ns
                        half.PartnerNode = c.Pin(pair);
                        half.PwmNode = c.Pin(pwm);
                        half.LogicNode = vcc;   // the chip's own lockout: off at 1.9 V, on again at 2.2 V
                        half.ShutdownTempC = c.Num("tsd", 175);
                        halves.Add(half);
                    }

                    foreach (var input in new[] { "PWMA", "AIN1", "AIN2", "STBY", "BIN1", "BIN2", "PWMB" }) c.Add(new Resistor(c.Sub("R" + input), c.Pin(input), gnd, 200e3));   // inside the chip
                    AveragedPwmDriver.OnOneDie(halves.ToArray(), c.Num("rth", 92), 0.42);   // 1.36 W to 150 °C on a board
                }
            };
            d.Parameters.Add(new ParameterDefinition("model", "Model", "TB6612FNG", ""));
            d.Parameters.Add(new ParameterDefinition("rds", "Köprü direnci (HS+LS)", "0.5", "Ω"));
            d.Parameters.Add(new ParameterDefinition("imax", "Sürekli akım / kanal", "1.2", "A"));
            d.Parameters.Add(new ParameterDefinition("vmax", "En yüksek motor beslemesi", "13.5", "V"));
            d.Parameters.Add(new ParameterDefinition("logic", "Lojik seviye", "2.3", "V"));
            d.Parameters.Add(new ParameterDefinition("rth", "Isıl direnç", "92", "K/W"));
            d.Parameters.Add(new ParameterDefinition("tsd", "Isıl kapanma", "175", "°C"));
            Pins(d, new[] { "PWMA", "AIN2", "AIN1", "STBY", "BIN1", "BIN2", "PWMB", "GND3" }, new[] { "VM", "VCC", "GND", "AO1", "AO2", "BO2", "BO1", "GND2" }, Pcb.FootprintLibrary.Tb6612Pads);
            lib.Add(d);
            Preset(lib, "tb6612fng", "TB6612FNG Çift Motor Sürücü", d.Id, "2 × 1,2 A MOSFET H-köprü, 2,5–13,5 V, PWM ve STBY girişli");
        }

        private static AveragedPwmDriver Half(PartBuildContext c, int supply, int gnd, string output, string input, string enable, double resistance, double rating, double transition)
        {
            var half = c.Add(new AveragedPwmDriver(c.Sub(output), supply, c.Pin(output), gnd)
            {
                Resistance = resistance,
                CurrentRating = rating,
                MaxSupply = c.Num("vmax", 0),   // [surucu-gerilim] L298: 46 V (its board's regulator less), TB6612FNG: 13.5 V
                TransitionTime = transition,
                Conduction = 0,
                LogicHigh = c.Num("logic", 2.3)
            });
            half.ControlNode = c.Pin(input);
            half.EnableNode = c.Pin(enable);
            c.Add(new Resistor(c.Sub("Z" + output), c.Pin(output), gnd, 1e6));   // holds the level of an output that is off
            return half;
        }

        /// <summary>Its pins down the two sides of a box, inputs on the left; each on the pad of its name's place in <paramref name="pads"/>.</summary>
        private static void Pins(PartDefinition d, string[] left, string[] right, string[] pads)
        {
            foreach (var (names, x) in new[] { (left, -6), (right, 6) })
                for (int i = 0; i < names.Length; i++)
                    d.Pins.Add(new PinDefinition(names[i], (Array.IndexOf(pads, names[i]) + 1).ToString(CultureInfo.InvariantCulture), x, 1 - names.Length + 2 * i));
            d.HalfWidth = 5;
            d.HalfHeight = Math.Max(left.Length, right.Length);
        }

        private static void Preset(PartLibrary lib, string id, string name, string partId, string description) =>
            lib.AddPreset(new PartPreset(id, name, partId, StandardParts.Electromechanical, description, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)));
    }
}
