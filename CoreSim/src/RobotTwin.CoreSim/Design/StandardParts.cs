using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>Built-in component catalog.</summary>
    internal static partial class StandardParts   // [objs] lights in Design/StandardParts.Lights.cs
    {
        public const string Passive = "Pasif";
        public const string Semiconductor = "Yarı İletken";
        public const string Analog = "Analog Entegre";
        public const string Power = "Güç";
        public const string Switching = "Anahtar & Röle";
        public const string Electromechanical = "Elektromekanik";
        public const string Sensors = "Sensör";
        public const string Logic = "Lojik";
        public const string Connectors = "Bağlantı";
        public const string Instruments = "Ölçüm & Kaynak";
        public const string Boards = "Geliştirme Kartı";
        public const string Displays = "Ekran & I²C Modül";

        public static void Register(PartLibrary lib)
        {
            RegisterPassives(lib);
            RegisterSemiconductors(lib);
            RegisterIntegrated(lib);
            RegisterPower(lib);
            RegisterSwitching(lib);
            RegisterElectromechanical(lib);
            RegisterLights(lib);   // [objs]
            RegisterSensors(lib);
            RegisterDisplays(lib);
            Esp32Parts.Register(lib);
            Rp2040Parts.Register(lib);   // [rp2040]
            Stm32Parts.Register(lib);    // [stm32]
            WirelessParts.Register(lib);   // [radio] wireless / USB parts (Design/WirelessParts.cs)
            SensingParts.Register(lib);    // [sense] line sensors, cameras, LiDAR, GPS, compass, encoder motors (Design/SensingParts.cs)
            TimerParts.Register(lib);      // [zamanlayici-555] NE555 and TLC555 (Design/TimerParts.cs)
            BridgeParts.Register(lib);     // [cift-kopru] L298N and TB6612FNG boards (Design/BridgeParts.cs)
            MotionParts.Register(lib);     // [stepper] stepper motors and the A4988 driver (Design/MotionParts.cs)
            PowerParts.Register(lib);      // [smps] buck and boost regulator modules (Design/PowerParts.cs)
            BusParts.Register(lib);        // SPI / I²C parts: MCP3008 ADC, BMP280 barometer (Design/BusParts.cs)
            CellParts.Register(lib);   // [arm] robot cell parts (Design/CellParts.cs)
            AvionicsParts.Register(lib);   // [aero] barometers, high-g IMU, depth sensor, e-match, 2212 motor (Design/AvionicsParts.cs)
            FaultParts.Register(lib);      // [faults] line fault injector and loose contact (Design/FaultParts.cs)
            RegisterConnectors(lib);
            RegisterBoards(lib);
        }

        // ------------------------------------------------------------------ helpers

        private static PartDefinition Def(PartLibrary lib, string id, string name, string category, string prefix,
            SymbolKind symbol, string footprint, string valueKey, Action<PartBuildContext>? build,
            params ParameterDefinition[] parameters)
        {
            var part = new PartDefinition
            {
                Id = id,
                Name = name,
                Category = category,
                RefPrefix = prefix,
                Symbol = symbol,
                Footprint = footprint,
                ValueKey = valueKey,
                Build = build
            };
            part.Parameters.AddRange(parameters);
            lib.Add(part);
            return part;
        }

        private static PartDefinition TwoPin(this PartDefinition part, string a = "A", string b = "B", string padA = "1", string padB = "2")
        {
            part.Pins.Add(new PinDefinition(a, padA, -3, 0));
            part.Pins.Add(new PinDefinition(b, padB, 3, 0));
            part.HalfWidth = 2;
            part.HalfHeight = 1;
            return part;
        }

        private static PartDefinition Vertical(this PartDefinition part, string top = "+", string bottom = "-")
        {
            part.Pins.Add(new PinDefinition(top, "1", 0, -3));
            part.Pins.Add(new PinDefinition(bottom, "2", 0, 3));
            part.HalfWidth = 1.5;
            part.HalfHeight = 2;
            return part;
        }

        private static PartDefinition Pin(this PartDefinition part, string name, string pad, double x, double y)
        {
            part.Pins.Add(new PinDefinition(name, pad, x, y));
            return part;
        }

        private static PartDefinition Size(this PartDefinition part, double halfWidth, double halfHeight)
        {
            part.HalfWidth = halfWidth;
            part.HalfHeight = halfHeight;
            return part;
        }

        private static string[] Lived => new[] { "age_days", "age_cycles" };

        private static ParameterDefinition P(string key, string label, string value, string unit = "", params string[] choices) =>
            new ParameterDefinition(key, label, value, unit, choices.Length > 0 ? choices : null);

        /// <summary>
        /// A battery: its cells, and for [usbc] lithium packs the electronics inside them — a protection
        /// board (FET + body diode in the − lead, cut on over-discharge / over-charge / over-current), a
        /// regulated output (USB-C AA cells give a flat 1.5 V until empty) and a CC/CV charger fed from
        /// the USB-C port: constant current up to 4.2 V per cell, then constant voltage while the current tapers.
        /// [usb-sarj] A single cell's is a TP4056, a series pack's steps the 5 V up (an IP2326) and draws the power it gives and loses;
        /// AA cells have one each.
        /// </summary>
        private static void BuildBattery(PartBuildContext c)
        {
            var chem = (BatteryChemistry)Enum.Parse(typeof(BatteryChemistry), c.Text("chemistry"), true);
            int cells = (int)Math.Max(1, c.Num("cells", 1));
            int plus = c.Pin("+"), minus = c.Pin("-");
            double charge = c.Num("charge", 0), regulated = c.Num("regulated", 0);
            bool protect = c.Flag("protect") || charge > 0;
            int cellPlus = regulated > 0 ? c.Internal("cell+") : plus;
            int cellMinus = protect ? c.Internal("cell-") : minus;
            var b = c.Add(new Battery(c.RefDes, cellPlus, cellMinus, chem, cells, c.Num("capacity", 2.5))
            {
                InitialStateOfCharge = c.Num("soc", 1), DischargeRate = Math.Max(0, c.Num("crate", 0)),
                HeatCapacity = 1000 * Sandbox.BatteryWeights.Kg(c.Parameters)   // [hucre-yangini] as heavy as in a world, and as slow to warm
            });
            double rint = c.Num("rint", 0);
            if (rint > 0) b.InternalResistance = rint;
            // [pil-yaslanma] its past: calendar days and full cycles lived, at a mean temperature, charge and cycle depth
            double ageDays = c.Num("age_days", 0), ageCycles = c.Num("age_cycles", 0);
            if (ageDays > 0 || ageCycles > 0)
                b.Ageing.Start(ageDays, ageCycles, c.Num("age_temp", 25), c.Num("age_soc", 0.5), c.Num("age_depth", 1));
            if (protect)
            {
                // [bms-iki-fet] two transistors back to back in the − lead, each with its body diode: the discharge one (its diode
                // lets a charger wake an empty cell) and the charge one (its diode lets a full cell still feed a load)
                int between = c.Internal("fet");
                var fet = c.Add(new Switch(c.Sub("FET"), cellMinus, between, true) { OnResistance = 0.0125 * cells, ContactMaterial = null });   // transistors: no contacts to arc
                c.Add(new Diode(c.Sub("DBODY"), cellMinus, between));
                var chargeFet = c.Add(new Switch(c.Sub("CFET"), between, minus, true) { OnResistance = 0.0125 * cells, ContactMaterial = null });
                c.Add(new Diode(c.Sub("DCHG"), minus, between));
                // A single cell's DW01 trips near 3 A; a multi-cell pack's BMS carries a few amps more.
                c.Add(new LithiumProtection(c.Sub("BMS"), cellPlus, cellMinus, fet, cells) { ChargeFet = chargeFet, OverCurrentA = cells == 1 || regulated > 0 ? 3.0 : 6.0 });
            }

            if (regulated > 0)
            {
                // [usb-sarj] a step-down converter; its loss by what an XTAR AA gives: 2120 mAh at 0.3 A, 1863 at 1 A, 1663 at 1.5 A
                c.Add(new PackConverter(c.Sub("REG"), cellPlus, minus, plus, regulated)
                {
                    Dropout = 0.05, CurrentLimit = 2.0 * Math.Max(1, cells / 4.0), OutputLoss = 0.35 * cells, QuiescentCurrent = 5e-5,
                    RatedInput = Battery.NominalCellVoltage(chem) * cells
                });
            }

            string usb = c.Text("usb").Trim();
            if (charge > 0 && (usb.Equals("true", StringComparison.OrdinalIgnoreCase) || usb.Equals("cable", StringComparison.OrdinalIgnoreCase)))
            {
                int vbus = WirelessParts.UsbSupply(c, minus, 0.1, charger: true);
                double fullCell = chem == BatteryChemistry.LiFePO4 ? 3.6 : 4.2;
                var charger = c.Add(new PackConverter(c.Sub("CHG"), vbus, minus, cellPlus, fullCell * cells) { CurrentLimit = charge, TrickleCurrent = 0.1 * charge });
                if (cells == 1 || regulated > 0)   // [usb-sarj] a TP4056 for each cell
                {
                    charger.Apart = cells;
                    charger.Reach = cells;
                    charger.Dropout = 0.15;
                    charger.QuiescentCurrent = 150e-6 * cells;
                    charger.LeastInput = 3.7;
                    charger.TrickleBelow = 2.9 * cells;
                    charger.TrickleHysteresis = 0.08 * cells;
                    charger.EndCurrent = 0.1 * charge;
                    charger.EndDelay = 2e-3;
                    charger.RestartBelow = (fullCell - 0.15) * cells;
                }
                else   // [usb-sarj] an IP2326: 94 % from 5 V to 8 V at 1 A, 92 % at 1.5 A, 91.5 % to 12 V at 1 A
                {
                    charger.Reach = 5.0;
                    charger.InputLoss = 0.14;
                    charger.QuiescentCurrent = 0.02;
                    charger.LeastInput = 4.55;
                    charger.TrickleBelow = 3.0 * cells;
                    charger.TrickleHysteresis = 0.08 * cells;
                    charger.EndCurrent = 0.2 * charge;
                    charger.EndDelay = 30.0;
                    charger.RestartBelow = (fullCell - 0.2) * cells;
                }
            }
        }

        private static void Preset(PartLibrary lib, string id, string name, string partId, string category,
            string description, string parameters = "")
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string pair in parameters.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                map[pair.Substring(0, eq).Trim()] = pair.Substring(eq + 1).Trim();
            }

            lib.AddPreset(new PartPreset(id, name, partId, category, description, map));
        }

        private static string Inv(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ passives

        private static void RegisterPassives(PartLibrary lib)
        {
            Def(lib, "resistor", "Direnç", Passive, "R", SymbolKind.Resistor, "AXIAL-400", "resistance",
                c => c.Add(new Resistor(c.RefDes, c.Pin("A"), c.Pin("B"), c.Num("resistance", 1000))
                {
                    PowerRating = c.Num("power", 0.25),
                    TempCoefficient = c.Num("tempco", 100) * 1e-6
                }),
                P("resistance", "Direnç değeri", "1k", "Ω"), P("power", "Güç", "0.25", "W"),
                P("tolerance", "Tolerans", "5", "%"), P("tempco", "Sıcaklık katsayısı", "100", "ppm/K"))
                .TwoPin();

            Def(lib, "potentiometer", "Potansiyometre", Passive, "RV", SymbolKind.Potentiometer, "POT-RV09", "resistance",
                c => c.Add(new Potentiometer(c.RefDes, c.Pin("A"), c.Pin("W"), c.Pin("B"), c.Num("resistance", 10000))
                {
                    Position = c.Num("position", 0.5),
                    Taper = c.Text("taper") == "log" ? PotTaper.Logarithmic : PotTaper.Linear,
                    PowerRating = c.Num("power", 0.05),   // [pot-gucu]
                    RiseAtRating = c.Text("track") == "cermet" ? 55 : 30,
                    Spread = c.Text("track") == "cermet" ? 4 : 0.2
                }),
                P("resistance", "Direnç değeri", "10k", "Ω"), P("position", "Konum", "0.5", "0-1"),
                P("taper", "Eğri", "linear", "", "linear", "log"), P("tolerance", "Tolerans", "20", "%"),
                P("power", "Güç", "0.05", "W"), P("track", "Direnç yolu", "carbon", "", "carbon", "cermet"))
                .Pin("A", "1", -3, 0).Pin("W", "2", 0, -2.5).Pin("B", "3", 3, 0).Size(2, 1.5);

            Def(lib, "ntc", "NTC Termistör", Passive, "TH", SymbolKind.Thermistor, "RADIAL-2.5", "resistance",
                c => c.Add(new Thermistor(c.RefDes, c.Pin("A"), c.Pin("B"), c.Num("resistance", 10000), c.Num("beta", 3950))
                {
                    SensedTempC = c.Num("temperature", c.AmbientC)   // [oda-isisi] none given: the room's
                }),
                P("resistance", "R25", "10k", "Ω"), P("beta", "Beta", "3950", "K"), P("temperature", "Ortam sıcaklığı", "", "°C"),
                P("tolerance", "Tolerans", "5", "%"))
                .TwoPin();

            Def(lib, "ldr", "LDR (Fotodirenç)", Passive, "LDR", SymbolKind.Photoresistor, "RADIAL-2.5", "resistance",
                c => c.Add(new Photoresistor(c.RefDes, c.Pin("A"), c.Pin("B"), c.Num("resistance", 10000), c.Num("gamma", 0.7))
                {
                    Lux = c.Num("lux", 100)
                }),
                P("resistance", "R @10 lux", "10k", "Ω"), P("gamma", "Gamma", "0.7"), P("lux", "Aydınlık", "100", "lux"),
                P("tolerance", "Tolerans", "30", "%"))
                .TwoPin();

            // [sigorta-kutusu] its element is a wire heated by its current (Analog/Devices/HeatedWire.cs), sized from its kind's
            // melting I²t and fusing current: its time–current curve, its glow and its arc are the wire's
            Def(lib, "fuse", "Sigorta", Passive, "F", SymbolKind.Fuse, "AXIAL-600", "rating",
                c =>
                {
                    string body = c.Text("body") is { Length: > 0 } bd ? bd : "glass";
                    if (body == "ptc")   // [ptc-sigorta] it cools down and conducts again
                    {
                        c.Add(ResettableFuse.Radial(c.RefDes, c.Pin("A"), c.Pin("B"), c.Num("rating", 0.5)));
                        return;
                    }

                    bool slow = c.Text("speed") == "slow";
                    string kind = body switch
                    {
                        "glass32" => slow ? "glass32-slow" : "glass32",
                        "ceramic" => slow ? "ceramic-slow" : "ceramic",
                        "blade" or "blade-mini" or "blade-maxi" => body,
                        _ => slow ? "slow" : "fast"
                    };
                    c.Add(HeatedWire.Fuse(c.RefDes, c.Pin("A"), c.Pin("B"), c.Num("rating", 1), kind));
                },
                P("rating", "Akım", "1", "A"), P("speed", "Tip", "fast", "", "fast", "slow"),
                P("body", "Gövde", "glass", "", "glass", "glass32", "ceramic", "blade-mini", "blade", "blade-maxi", "ptc"))
                .TwoPin();

            Def(lib, "capacitor", "Kondansatör", Passive, "C", SymbolKind.Capacitor, "RADIAL-2.5", "capacitance",
                c => c.Add(new Capacitor(c.RefDes, c.Pin("A"), c.Pin("B"), c.Num("capacitance", 100e-9))
                {
                    VoltageRating = c.Num("voltage", 50),
                    SeriesResistance = c.Num("esr", 0),
                    Dielectric = c.Text("dielectric")   // [isi-etken] its value follows its class with temperature
                }),
                P("capacitance", "Kapasite", "100n", "F"), P("voltage", "Gerilim", "50", "V"), P("esr", "ESR", "0", "Ω"),
                P("tolerance", "Tolerans", "10", "%"), P("dielectric", "Dielektrik", "X7R", "", "C0G", "X7R", "X5R", "Y5V", "Z5U"))
                .TwoPin();

            Def(lib, "electrolytic", "Elektrolitik Kondansatör", Passive, "C", SymbolKind.PolarCapacitor, "CP-5-2.0", "capacitance",
                c => c.Add(new Capacitor(c.RefDes, c.Pin("+"), c.Pin("-"), c.Num("capacitance", 100e-6))
                {
                    VoltageRating = c.Num("voltage", 16),
                    SeriesResistance = c.Num("esr", 0.1),
                    LeakageResistance = 1e7,
                    Polarized = true,
                    Dielectric = "electrolytic"   // [isi-etken] its value and ESR in the cold
                }),
                P("capacitance", "Kapasite", "100u", "F"), P("voltage", "Gerilim", "16", "V"), P("esr", "ESR", "0.1", "Ω"),
                P("tolerance", "Tolerans", "-20/+80", "%"))
                .TwoPin("+", "-");

            Def(lib, "inductor", "Bobin", Passive, "L", SymbolKind.Inductor, "IND-8.7-5.0", "inductance",
                c => c.Add(new Inductor(c.RefDes, c.Pin("A"), c.Pin("B"), c.Num("inductance", 100e-6))
                {
                    SeriesResistance = Math.Max(1e-3, c.Num("dcr", 0.1)),
                    RatedCurrent = c.Num("current", 1),   // [bobin-akimi]
                    SaturationCurrent = c.Num("isat", 0),
                    ThermalResistance = c.Num("rth", 0)
                }),
                P("inductance", "Endüktans", "100u", "H"), P("dcr", "DC direnç", "0.1", "Ω"), P("current", "Anma akımı", "1", "A"),
                P("isat", "Doyma akımı", "0", "A"), P("rth", "Rth", "0", "K/W"), P("tolerance", "Tolerans", "20", "%"))
                .TwoPin();

            double[] e12 = { 10, 12, 15, 18, 22, 27, 33, 39, 47, 56, 68, 82 };
            for (int decade = 0; decade < 5; decade++)
            {
                foreach (double mantissa in e12)
                {
                    double r = mantissa * Math.Pow(10, decade);
                    string label = SiValue.Format(r, "Ω");
                    Preset(lib, "res-" + Inv(r), "Direnç " + label, "resistor", Passive,
                        "Karbon film, 1/4 W, %5", "resistance=" + Inv(r));
                }
            }

            Preset(lib, "res-1M", "Direnç 1 MΩ", "resistor", Passive, "Karbon film, 1/4 W, %5", "resistance=1M");
            Preset(lib, "res-1R-1W", "Direnç 1 Ω 1 W", "resistor", Passive, "Akım ölçme, metal film, %1", "resistance=1;power=1;tolerance=1;footprint=AXIAL-600");
            Preset(lib, "res-10R-2W", "Direnç 10 Ω 2 W", "resistor", Passive, "Güç direnci", "resistance=10;power=2;footprint=AXIAL-800");
            Preset(lib, "res-220-0805", "Direnç 220 Ω (0805 SMD)", "resistor", Passive, "SMD 0805, 1/8 W, %1", "resistance=220;power=0.125;tolerance=1;footprint=R0805");
            Preset(lib, "res-10k-0805", "Direnç 10 kΩ (0805 SMD)", "resistor", Passive, "SMD 0805, 1/8 W, %1", "resistance=10k;power=0.125;tolerance=1;footprint=R0805");

            foreach (var (value, name) in new[] { ("1k", "1 kΩ"), ("10k", "10 kΩ"), ("100k", "100 kΩ") })
            {
                Preset(lib, "pot-" + value, "Potansiyometre " + name, "potentiometer", Passive, "Döner, doğrusal", "resistance=" + value);
            }

            Preset(lib, "trimpot-10k", "Trimpot 10 kΩ (3296)", "potentiometer", Passive, "Çok turlu ayar trimpotu", "resistance=10k;power=0.5;track=cermet;footprint=TRIM-3296");
            Preset(lib, "ntc-10k", "NTC 10 kΩ (B3950)", "ntc", Passive, "Sıcaklık ölçümü için NTC", "resistance=10k;beta=3950");
            Preset(lib, "ldr-gl5528", "LDR GL5528", "ldr", Passive, "5 mm fotodirenç, 10-20 kΩ @10 lux", "resistance=15k;gamma=0.7");
            // [sigorta-kutusu] a fuse box: a supply in, four fused ways out, each its own fuse (an empty slot rated 0)
            Def(lib, "fuse-box", "Sigorta kutusu", Passive, "FB", SymbolKind.Module, "HDR-1x5", "body",
                c =>
                {
                    string kind = c.Text("body") is { Length: > 0 } bd ? bd : "blade";
                    for (int i = 1; i <= 4; i++)
                    {
                        double r = c.Num("r" + i, 0);
                        if (r > 0) c.Add(HeatedWire.Fuse(c.RefDes + "." + i, c.Pin("IN"), c.Pin(i.ToString(CultureInfo.InvariantCulture)), r, kind));
                    }
                },
                P("body", "Gövde", "blade", "", "blade-mini", "blade", "blade-maxi", "fast", "slow", "ceramic"),
                P("r1", "1. yol", "10", "A"), P("r2", "2. yol", "10", "A"), P("r3", "3. yol", "15", "A"), P("r4", "4. yol", "20", "A"))
                .Pin("IN", "1", -4, 0).Pin("1", "2", 4, -3).Pin("2", "3", 4, -1).Pin("3", "4", 4, 1).Pin("4", "5", 4, 3).Size(3, 4);
            Preset(lib, "fuse-box-blade-4", "Sigorta kutusu (4 yol, bıçak)", "fuse-box", Passive, "Araç ve 12 V tesisatlar");
            Preset(lib, "fuse-500mA", "Sigorta 500 mA", "fuse", Passive, "Hızlı atan cam sigorta", "rating=0.5");
            Preset(lib, "fuse-2A-slow", "Sigorta 2 A (gecikmeli)", "fuse", Passive, "Gecikmeli, motor devreleri için", "rating=2;speed=slow");
            Preset(lib, "fuse-10A-ceramic", "Seramik sigorta 10 A", "fuse", Passive, "Kumlu, yüksek kesme kapasiteli 5×20", "rating=10;body=ceramic");
            Preset(lib, "fuse-5A-6x32", "Cam sigorta 5 A (6,3×32)", "fuse", Passive, "Hızlı atan 6,3×32", "rating=5;body=glass32");
            Preset(lib, "fuse-blade-mini-5A", "Mini bıçak sigorta 5 A", "fuse", Passive, "Otomotiv, mini", "rating=5;body=blade-mini");
            Preset(lib, "fuse-blade-10A", "Bıçak sigorta 10 A", "fuse", Passive, "Otomotiv, standart", "rating=10;body=blade");
            Preset(lib, "fuse-blade-maxi-40A", "Maksi bıçak sigorta 40 A", "fuse", Passive, "Otomotiv, maksi", "rating=40;body=blade-maxi");
            Preset(lib, "polyfuse-500mA", "PTC Sigorta 500 mA", "fuse", Passive, "Kendini sıfırlayan polyfuse", "rating=0.5;body=ptc;footprint=RADIAL-5.0");

            foreach (var (value, label) in new[] { ("10p", "10 pF"), ("22p", "22 pF"), ("100p", "100 pF"), ("1n", "1 nF"), ("10n", "10 nF"), ("100n", "100 nF"), ("1u", "1 µF") })
            {
                bool c0g = SiValue.Parse(value, 1) <= 1e-9;
                Preset(lib, "cap-" + value, "Seramik " + label, "capacitor", Passive,
                    c0g ? "Seramik C0G, 50 V, %5" : "Seramik X7R, 50 V, %10",
                    "capacitance=" + value + (c0g ? ";dielectric=C0G;tolerance=5" : ";dielectric=X7R;tolerance=10"));
            }

            Preset(lib, "cap-1u-y5v", "Seramik 1 µF (Y5V)", "capacitor", Passive, "Ucuz Y5V seramik: −20/+80 %, sıcaklıkla −82 %'ye kadar düşer",
                "capacitance=1u;dielectric=Y5V;tolerance=-20/+80;voltage=16");

            foreach (var (value, label, volts, fp) in new[]
            {
                ("1u", "1 µF", "50", "CP-5-2.0"), ("4.7u", "4.7 µF", "50", "CP-5-2.0"), ("10u", "10 µF", "25", "CP-5-2.0"),
                ("47u", "47 µF", "25", "CP-5-2.0"), ("100u", "100 µF", "16", "CP-6.3-2.5"), ("220u", "220 µF", "16", "CP-6.3-2.5"),
                ("470u", "470 µF", "25", "CP-8-3.5"), ("1000u", "1000 µF", "16", "CP-10-5.0"), ("2200u", "2200 µF", "25", "CP-13-5.0")
            })
            {
                string esr = SiValue.Parse(value, 1e-6) >= 470e-6 ? "0.05" : "0.3";
                Preset(lib, "ecap-" + value, "Elektrolitik " + label + " " + volts + " V", "electrolytic", Passive,
                    "Alüminyum elektrolitik", $"capacitance={value};voltage={volts};esr={esr};footprint={fp}");
            }

            // [datasheet] Bourns RLB0914, Ø8.7 × 12 mm on a 5 mm pitch (40 K at its rated current, 10 % less inductance at its saturation current); 10 mH: RLB1314, Ø11.7 × 12 on 7 mm (20 K, no saturation current told)
            foreach (var (value, label, dcr, amps, isat, rth, about) in new[]
            {
                ("10u", "10 µH", "0.048", "2.7", "6.7", "99", "Radyal güç bobini, 2,7 A, 48 mΩ"),
                ("100u", "100 µH", "0.28", "1.1", "2.1", "102", "Radyal güç bobini, 1,1 A, 0,28 Ω"),
                ("1m", "1 mH", "2.1", "0.42", "0.65", "93", "Radyal güç bobini, 0,42 A, 2,1 Ω"),
                ("10m", "10 mH", "12", "0.1", "0", "155", "Radyal bobin, 0,1 A, 12 Ω")
            })
            {
                Preset(lib, "ind-" + value, "Bobin " + label, "inductor", Passive, about, $"inductance={value};dcr={dcr};current={amps};isat={isat};rth={rth}" + (value == "10m" ? ";footprint=IND-11.7-7.0" : ""));
            }
        }

        // ------------------------------------------------------------------ discrete semiconductors

        private static void RegisterSemiconductors(PartLibrary lib)
        {
            Action<PartBuildContext> diode = c => c.Add(new Diode(c.RefDes, c.Pin("A"), c.Pin("K"))
            {
                SaturationCurrent = c.Num("is", 2.5e-9),
                Ideality = c.Num("n", 1.75),
                SeriesResistance = c.Num("rs", 0.5),
                BreakdownVoltage = c.Num("bv", 0),
                BreakdownCurrent = c.Num("ibv", 5e-3),
                BandGap = c.Num("eg", 1.11),
                JunctionCapacitance = c.Num("cj", 0),
                MaxCurrent = c.Num("imax", 0.3),
                ThermalResistance = c.Num("rth", 300)
            });

            Def(lib, "diode", "Diyot", Semiconductor, "D", SymbolKind.Diode, "DO35", "model", diode,
                P("model", "Model", "1N4148"), P("is", "Is", "2.52n", "A"), P("n", "N", "1.752"), P("rs", "Rs", "0.568", "Ω"),
                P("bv", "Ters kırılma", "100", "V"), P("ibv", "Ibv", "100u", "A"), P("eg", "Eg", "1.11", "eV"),
                P("cj", "Cj", "4p", "F"), P("imax", "Maks. akım", "0.3", "A"), P("rth", "Rth", "350", "K/W"))
                .TwoPin("A", "K", "2", "1");

            Def(lib, "schottky", "Schottky Diyot", Semiconductor, "D", SymbolKind.Schottky, "DO41", "model", diode,
                P("model", "Model", "1N5819"), P("is", "Is", "31.7u", "A"), P("n", "N", "1.373"), P("rs", "Rs", "0.051", "Ω"),
                P("bv", "Ters kırılma", "40", "V"), P("ibv", "Ibv", "1m", "A"), P("eg", "Eg", "0.69", "eV"),
                P("cj", "Cj", "100p", "F"), P("imax", "Maks. akım", "1", "A"), P("rth", "Rth", "80", "K/W"))
                .TwoPin("A", "K", "2", "1");

            Def(lib, "zener", "Zener Diyot", Semiconductor, "D", SymbolKind.Zener, "DO35", "voltage",
                c => c.Add(new Diode(c.RefDes, c.Pin("A"), c.Pin("K"))
                {
                    SaturationCurrent = 1e-14,
                    Ideality = 1.0,
                    SeriesResistance = c.Num("rz", 2),
                    BreakdownVoltage = c.Num("voltage", 5.1),
                    BreakdownCurrent = c.Num("izt", 5e-3),
                    MaxCurrent = c.Num("power", 0.5) / Math.Max(1.0, c.Num("voltage", 5.1)),
                    // [zener-isi] a BZX55's 300 K/W, a 1N4728A's 110: at its rated power it is at its hottest, 175 °C (it had 120 and 60)
                    ThermalResistance = (c.Num("power", 0.5) > 0.75 ? 110.0 : 150.0) / Math.Max(0.1, c.Num("power", 0.5)),
                    MaxJunctionTempC = 175
                }),
                P("voltage", "Zener gerilimi", "5.1", "V"), P("izt", "Test akımı", "5m", "A"), P("rz", "Dinamik direnç", "2", "Ω"),
                P("power", "Güç", "0.5", "W"), P("tolerance", "Tolerans", "5", "%"))
                .TwoPin("A", "K", "2", "1");

            Def(lib, "led", "LED", Semiconductor, "D", SymbolKind.Led, "LED-5MM", "color",
                c => c.Add(new Led(c.RefDes, c.Pin("A"), c.Pin("K"), c.Num("vf", 2.0), c.Num("if", 0.02))
                {
                    LightTemperature = TemperatureEffects.LedT0(c.Text("color"), c.Num("vf", 2.0))   // [isi-etken] its colour's light against heat
                }),
                P("color", "Renk", "red", "", "red", "orange", "yellow", "green", "blue", "white", "ir", "uv"),
                P("vf", "İleri gerilim", "2.0", "V"), P("if", "Nominal akım", "20m", "A"), P("vftol", "Vf dağılımı", "5", "%"))
                .TwoPin("A", "K", "2", "1").Size(2, 2.4);

            Preset(lib, "1n4148", "1N4148", "diode", Semiconductor, "Hızlı anahtarlama diyodu, 100 V 300 mA");
            Preset(lib, "1n4007", "1N4007", "diode", Semiconductor, "Doğrultucu diyot, 1000 V 1 A",
                "model=1N4007;is=7.03n;n=1.808;rs=0.034;bv=1000;ibv=5u;cj=10p;imax=1;rth=80;footprint=DO41");
            Preset(lib, "1n5408", "1N5408", "diode", Semiconductor, "Doğrultucu diyot, 1000 V 3 A",
                "model=1N5408;is=14n;n=1.9;rs=0.012;bv=1000;ibv=5u;cj=40p;imax=3;rth=40;footprint=DO201");
            Preset(lib, "1n5819", "1N5819", "schottky", Semiconductor, "Schottky, 40 V 1 A");
            Preset(lib, "1n5822", "1N5822", "schottky", Semiconductor, "Schottky, 40 V 3 A",
                "model=1N5822;is=60u;n=1.3;rs=0.02;imax=3;rth=40;footprint=DO201");
            Preset(lib, "bat54", "BAT54 (SOT-23)", "schottky", Semiconductor, "Küçük sinyal Schottky, 30 V 200 mA",
                "model=BAT54;is=0.3u;n=1.05;rs=2;bv=30;imax=0.2;rth=500;footprint=SOT23;pinmap=A:1,K:3");

            foreach (var (code, volts, izt) in new[]
            {
                ("1N4728A", 3.3, 76e-3), ("1N4732A", 4.7, 53e-3), ("1N4733A", 5.1, 49e-3), ("1N4735A", 6.2, 41e-3),
                ("1N4739A", 9.1, 28e-3), ("1N4742A", 12.0, 21e-3), ("1N4744A", 15.0, 17e-3)
            })
            {
                Preset(lib, code.ToLowerInvariant(), code, "zener", Semiconductor, $"Zener {volts.ToString(CultureInfo.InvariantCulture)} V 1 W",
                    $"voltage={Inv(volts)};izt={Inv(izt)};power=1;footprint=DO41");
            }

            Preset(lib, "bzx55c5v1", "BZX55C5V1", "zener", Semiconductor, "Zener 5.1 V 0.5 W", "voltage=5.1;izt=5m;power=0.5");
            Preset(lib, "bzx55c3v3", "BZX55C3V3", "zener", Semiconductor, "Zener 3.3 V 0.5 W", "voltage=3.3;izt=5m;power=0.5");

            foreach (var (color, name, vf) in new[]
            {
                ("red", "Kırmızı", 2.0), ("orange", "Turuncu", 2.05), ("yellow", "Sarı", 2.1), ("green", "Yeşil", 2.2),
                ("blue", "Mavi", 3.1), ("white", "Beyaz", 3.1), ("uv", "UV", 3.3), ("ir", "Kızılötesi (IR)", 1.25)
            })
            {
                Preset(lib, "led5-" + color, "LED 5 mm " + name, "led", Semiconductor, $"5 mm LED, Vf ≈ {Inv(vf)} V @ 20 mA",
                    $"color={color};vf={Inv(vf)};if=20m");
            }

            Preset(lib, "led3-red", "LED 3 mm Kırmızı", "led", Semiconductor, "3 mm LED", "color=red;vf=2.0;footprint=LED-3MM");
            Preset(lib, "led3-green", "LED 3 mm Yeşil", "led", Semiconductor, "3 mm LED", "color=green;vf=2.2;footprint=LED-3MM");
            Preset(lib, "led-0805-red", "LED 0805 Kırmızı", "led", Semiconductor, "SMD LED", "color=red;vf=2.0;if=10m;footprint=LED0805");

            Action<PartBuildContext> Bjt(Polarity polarity) => c => c.Add(new Bjt(c.RefDes, c.Pin("C"), c.Pin("B"), c.Pin("E"), polarity)
            {
                SaturationCurrent = c.Num("is", 1e-14),
                ForwardBeta = c.Num("bf", 200),
                ReverseBeta = c.Num("br", 2),
                EarlyVoltage = c.Num("va", 100),
                KneeCurrent = c.Num("ikf", 0),            // [bjt] Gummel–Poon high injection
                RecombinationCurrent = c.Num("ise", 0),
                RecombinationEmission = c.Num("ne", 1.5),
                MaxCollectorCurrent = c.Num("icmax", 0.5),
                MaxCollectorEmitterVoltage = c.Num("vceo", 40),
                ThermalResistance = c.Num("rth", 200),
                BaseEmitterCapacitance = c.Num("cje", 0),
                BaseCollectorCapacitance = c.Num("cjc", 0)
            });

            ParameterDefinition[] bjtParams =
            {
                P("model", "Model", "2N2222A"), P("is", "Is", "14.34f", "A"), P("bf", "hFE", "255.9"), P("br", "Ters β", "6.09"),
                P("va", "Early gerilimi", "74", "V"), P("icmax", "Maks. Ic", "0.8", "A"), P("vceo", "Vceo", "40", "V"),
                P("rth", "Rth", "200", "K/W"), P("cje", "Cbe", "22p", "F"), P("cjc", "Cbc", "7p", "F"), P("pinout", "Bacak sırası", "EBC"),
                P("hfespread", "hFE dağılımı", "40", "%"),
                // [bjt] Gummel–Poon: the knee current where high injection rolls the gain off, base-emitter recombination (0: none)
                P("ikf", "Diz akımı IKF", "0", "A"), P("ise", "Yeniden birleşme ISE", "0", "A"), P("ne", "NE", "1.5")
            };

            Def(lib, "npn", "NPN Transistör", Semiconductor, "Q", SymbolKind.Npn, "TO92", "model", Bjt(Polarity.N), bjtParams)
                .Pin("B", "2", -3, 0).Pin("C", "3", 1, -3).Pin("E", "1", 1, 3).Size(2, 2);
            Def(lib, "pnp", "PNP Transistör", Semiconductor, "Q", SymbolKind.Pnp, "TO92", "model", Bjt(Polarity.P), bjtParams)
                .Pin("B", "2", -3, 0).Pin("E", "1", 1, -3).Pin("C", "3", 1, 3).Size(2, 2);

            Def(lib, "darlington", "Darlington Transistör", Semiconductor, "Q", SymbolKind.Darlington, "TO220", "model",
                c =>
                {
                    int mid = c.Internal("mid");
                    c.Add(new Bjt(c.Sub("Q1"), c.Pin("C"), c.Pin("B"), mid) { ForwardBeta = c.Num("bf1", 150), EarlyVoltage = 100 });
                    c.Add(new Bjt(c.Sub("Q2"), c.Pin("C"), mid, c.Pin("E"))
                    {
                        ForwardBeta = c.Num("bf2", 40),
                        SaturationCurrent = 1e-12,
                        EarlyVoltage = 100,
                        MaxCollectorCurrent = c.Num("icmax", 5),
                        MaxCollectorEmitterVoltage = c.Num("vceo", 60),
                        ThermalResistance = c.Num("rth", 62.5)
                    });
                    c.Add(new Resistor(c.Sub("R1"), mid, c.Pin("E"), 8000));
                },
                P("model", "Model", "TIP120"), P("bf1", "β1", "150"), P("bf2", "β2", "40"), P("icmax", "Maks. Ic", "5", "A"),
                P("vceo", "Vceo", "60", "V"), P("rth", "Rth", "62.5", "K/W"), P("pinout", "Bacak sırası", "BCE"),
                P("hfespread", "hFE dağılımı", "40", "%"))
                .Pin("B", "1", -3, 0).Pin("C", "2", 1, -3).Pin("E", "3", 1, 3).Size(2, 2);

            Preset(lib, "2n2222a", "2N2222A", "npn", Semiconductor, "Genel amaçlı NPN, 40 V 800 mA", "ikf=0.2847;ise=14.34f;ne=1.307");   // Fairchild's P2N2222A model
            Preset(lib, "2n3904", "2N3904", "npn", Semiconductor, "Küçük sinyal NPN, 40 V 200 mA",
                "model=2N3904;is=6.734f;bf=416.4;br=0.737;va=74;ikf=66.78m;ise=6.734f;ne=1.259;icmax=0.2;cje=4.5p;cjc=3.6p");   // Fairchild's 2N3904 model
            Preset(lib, "bc547b", "BC547B", "npn", Semiconductor, "Küçük sinyal NPN, 45 V 100 mA",
                "model=BC547B;is=7.05f;bf=375;br=0.7;va=62;icmax=0.1;vceo=45;cje=11p;cjc=4p;pinout=CBE");
            Preset(lib, "s8050", "S8050", "npn", Semiconductor, "NPN, 25 V 500 mA", "model=S8050;is=10f;bf=300;va=60;ikf=0.1;icmax=0.5;vceo=25");   // IKF fitted to the datasheet's hFE curve
            Preset(lib, "2n3906", "2N3906", "pnp", Semiconductor, "Küçük sinyal PNP, 40 V 200 mA",
                "model=2N3906;is=1.41f;bf=180.7;br=4.98;va=18.7;ikf=80m;icmax=0.2;cje=4.5p;cjc=4.5p");   // Fairchild's 2N3906 model
            Preset(lib, "bc557b", "BC557B", "pnp", Semiconductor, "Küçük sinyal PNP, 45 V 100 mA",
                "model=BC557B;is=10f;bf=300;va=50;icmax=0.1;vceo=45;pinout=CBE");
            Preset(lib, "s8550", "S8550", "pnp", Semiconductor, "PNP, 25 V 500 mA", "model=S8550;is=10f;bf=300;va=60;icmax=0.5;vceo=25");
            Preset(lib, "tip31c", "TIP31C", "npn", Semiconductor, "Güç NPN, 100 V 3 A (TO-220)",
                "model=TIP31C;is=1e-12;bf=50;va=100;ikf=3;icmax=3;vceo=100;rth=62.5;pinout=BCE;footprint=TO220");   // IKF fitted: hFE ~25 at 3 A
            Preset(lib, "tip32c", "TIP32C", "pnp", Semiconductor, "Güç PNP, 100 V 3 A (TO-220)",
                "model=TIP32C;is=1e-12;bf=50;va=100;icmax=3;vceo=100;rth=62.5;pinout=BCE;footprint=TO220");
            Preset(lib, "bd139", "BD139", "npn", Semiconductor, "Orta güç NPN, 80 V 1.5 A (TO-126)",
                "model=BD139;is=1e-13;bf=100;va=100;icmax=1.5;vceo=80;rth=100;pinout=ECB;footprint=TO126");
            Preset(lib, "tip120", "TIP120", "darlington", Semiconductor, "Darlington NPN, 60 V 5 A, hFE ≥ 1000");
            Preset(lib, "tip122", "TIP122", "darlington", Semiconductor, "Darlington NPN, 100 V 5 A", "model=TIP122;vceo=100");

            Action<PartBuildContext> Fet(Polarity polarity) => c =>
            {
                var m = c.Add(new Mosfet(c.RefDes, c.Pin("D"), c.Pin("G"), c.Pin("S"), polarity)
                {
                    Threshold = c.Num("vth", 2),
                    MaxDrainSourceVoltage = c.Num("vds", 60),
                    MaxGateSourceVoltage = c.Num("vgsmax", 20),
                    MaxDrainCurrent = c.Num("idmax", 0),   // [akac-akimi]
                    AvalancheEnergy = Math.Max(0, c.Num("eas", 0)),   // [mosfet-cig]
                    ThermalResistance = c.Num("rth", 62),
                    GateSourceCapacitance = c.Num("cgs", 0),
                    GateDrainCapacitance = c.Num("cgd", 0)
                });
                m.SetOnResistance(c.Num("rdson", 0.1), c.Num("vgsrdson", 10), c.Num("idrdson", 0));   // [datasheet] at its test current
            };

            ParameterDefinition[] fetParams =
            {
                P("model", "Model", "IRLZ44N"), P("vth", "Eşik gerilimi", "1.5", "V"), P("rdson", "Rds(on)", "0.022", "Ω"),
                P("vgsrdson", "Rds(on) Vgs", "5", "V"), P("idrdson", "Rds(on) Id", "0", "A"), P("vds", "Maks. Vds", "55", "V"), P("vgsmax", "Maks. Vgs", "16", "V"), P("idmax", "Maks. Id", "0", "A"),
                P("eas", "Çığ enerjisi", "0", "J"),
                P("rth", "Rth", "62", "K/W"), P("cgs", "Cgs", "1.5n", "F"), P("cgd", "Cgd", "0.2n", "F"), P("pinout", "Bacak sırası", "GDS"),
                P("vthspread", "Vth dağılımı", "25", "%")
            };

            Def(lib, "nmos", "N-Kanal MOSFET", Semiconductor, "Q", SymbolKind.Nmos, "TO220", "model", Fet(Polarity.N), fetParams)
                .Pin("G", "1", -3, 0).Pin("D", "2", 1, -3).Pin("S", "3", 1, 3).Size(2, 2);
            Def(lib, "pmos", "P-Kanal MOSFET", Semiconductor, "Q", SymbolKind.Pmos, "TO220", "model", Fet(Polarity.P), fetParams)
                .Pin("G", "1", -3, 0).Pin("S", "3", 1, -3).Pin("D", "2", 1, 3).Size(2, 2);

            // [datasheet] R_ds(on) at the datasheet's own test current (idrdson): DatasheetChecks compares them
            Preset(lib, "irlz44n", "IRLZ44N", "nmos", Semiconductor, "Lojik seviye N-MOSFET, 55 V 47 A (Arduino ile sürülebilir)", "model=IRLZ44N;idrdson=25;idmax=47;eas=0.21");
            Preset(lib, "irfz44n", "IRFZ44N", "nmos", Semiconductor, "N-MOSFET, 55 V 49 A (10 V kapı gerekir)",
                "model=IRFZ44N;idmax=49;eas=0.15;vth=3;rdson=0.0175;vgsrdson=10;idrdson=25;vgsmax=20;cgs=1.3n;cgd=0.2n");
            Preset(lib, "irf540n", "IRF540N", "nmos", Semiconductor, "N-MOSFET, 100 V 33 A",
                "model=IRF540N;idmax=33;eas=0.185;vth=3;rdson=0.044;vgsrdson=10;idrdson=16;vds=100;vgsmax=20;cgs=1.8n;cgd=0.15n");
            Preset(lib, "2n7000", "2N7000", "nmos", Semiconductor, "Küçük sinyal N-MOSFET, 60 V 200 mA (TO-92)",
                "model=2N7000;idmax=0.2;vth=2.1;rdson=1.8;vgsrdson=10;idrdson=0.5;vds=60;vgsmax=20;rth=312;cgs=20p;cgd=5p;pinout=SGD;footprint=TO92");
            Preset(lib, "bs170", "BS170", "nmos", Semiconductor, "Küçük sinyal N-MOSFET, 60 V 500 mA (TO-92)",
                "model=BS170;idmax=0.5;vth=2.1;rdson=1.2;vgsrdson=10;idrdson=0.2;vds=60;vgsmax=20;rth=312;cgs=24p;cgd=5p;pinout=DGS;footprint=TO92");
            Preset(lib, "ao3400", "AO3400 (SOT-23)", "nmos", Semiconductor, "Lojik seviye N-MOSFET, 30 V 5.7 A",
                "model=AO3400;idmax=5.7;vth=1.05;rdson=0.024;vgsrdson=4.5;idrdson=5;vds=30;vgsmax=12;rth=125;cgs=0.6n;cgd=0.08n;pinout=GSD;footprint=SOT23");
            Preset(lib, "irf9540n", "IRF9540N", "pmos", Semiconductor, "P-MOSFET, -100 V -23 A",
                "model=IRF9540N;idmax=23;eas=0.43;vth=3;rdson=0.117;vgsrdson=10;idrdson=11;vds=100;vgsmax=20;cgs=1.2n;cgd=0.15n");
            Preset(lib, "ao3401", "AO3401 (SOT-23)", "pmos", Semiconductor, "Lojik seviye P-MOSFET, -30 V -4 A",
                "model=AO3401;idmax=4;vth=0.9;rdson=0.06;vgsrdson=4.5;vds=30;vgsmax=12;rth=125;cgs=0.6n;cgd=0.08n;pinout=GSD;footprint=SOT23");
        }

        // ------------------------------------------------------------------ integrated circuits

        private static void RegisterIntegrated(PartLibrary lib)
        {
            Def(lib, "opamp", "Op-Amp", Analog, "U", SymbolKind.OpAmp, "DIP-8", "model",
                c => c.Add(new OpAmp(c.RefDes, c.Pin("IN+"), c.Pin("IN-"), c.Pin("OUT"), c.Pin("V+"), c.Pin("V-"))
                {
                    GainBandwidth = c.Num("gbw", 1e6),
                    SlewRate = c.Num("slew", 0.3) * 1e6,
                    SwingLow = c.Num("swinglow", 0.02),
                    SwingHigh = c.Num("swinghigh", 1.5),
                    OutputCurrentLimit = c.Num("ilim", 0.04),
                    QuiescentCurrent = c.Num("iq", 0.35e-3),
                    OffsetVoltage = c.Num("vos", 0),
                    // [gurultu-analizi] input noise from the data sheet: white density and its 1/f corner
                    VoltageNoise = c.Num("en", 40) * 1e-9,
                    VoltageNoiseCorner = c.Num("enfc", 0),
                    CurrentNoise = c.Num("in", 0) * 1e-15,
                    CurrentNoiseCorner = c.Num("infc", 0)
                }),
                P("model", "Model", "LM358"), P("gbw", "Kazanç-bant genişliği", "1M", "Hz"), P("slew", "Yükselme hızı", "0.3", "V/µs"),
                P("swinglow", "Alt ray payı", "0.02", "V"), P("swinghigh", "Üst ray payı", "1.5", "V"), P("ilim", "Çıkış akım sınırı", "40m", "A"),
                P("iq", "Boşta akım", "0.35m", "A"), P("vos", "Ofset", "0", "V"), P("vosmax", "Ofset dağılımı (en çok)", "3m", "V"),
                P("en", "Giriş gerilim gürültüsü", "40", "nV/√Hz"), P("enfc", "Gerilim gürültüsü 1/f köşesi", "0", "Hz"),
                P("in", "Giriş akım gürültüsü", "0", "fA/√Hz"), P("infc", "Akım gürültüsü 1/f köşesi", "0", "Hz"),
                P("pinmap", "Pin eşleme", "OUT:1,IN-:2,IN+:3,V-:4,V+:8"))
                .Pin("IN-", "2", -4, -1).Pin("IN+", "3", -4, 1).Pin("OUT", "1", 4, 0).Pin("V+", "8", 0, -3).Pin("V-", "4", 0, 3).Size(3, 2.5);

            Preset(lib, "lm358", "LM358 (1/2)", "opamp", Analog, "Tek beslemeli çift op-amp, 3-32 V");
            Preset(lib, "lm324", "LM324 (1/4)", "opamp", Analog, "Tek beslemeli dörtlü op-amp",
                "model=LM324;en=35;pinmap=OUT:1,IN-:2,IN+:3,V+:4,V-:11;footprint=DIP-14");
            Preset(lib, "lm741", "LM741", "opamp", Analog, "Klasik genel amaçlı op-amp, ±15 V",
                "model=LM741;slew=0.5;swinglow=1.5;swinghigh=1.5;ilim=25m;iq=1.7m;pinmap=IN-:2,IN+:3,V-:4,OUT:6,V+:7");
            Preset(lib, "tl072", "TL072 (1/2)", "opamp", Analog, "JFET girişli düşük gürültülü op-amp",
                "model=TL072;gbw=3M;slew=13;swinglow=1.5;swinghigh=1.5;ilim=30m;iq=1.4m;en=18.38;enfc=3052;in=80");
            Preset(lib, "ne5532", "NE5532 (1/2)", "opamp", Analog, "Ses için düşük gürültülü op-amp",
                "model=NE5532;gbw=10M;slew=9;swinglow=1.8;swinghigh=1.8;ilim=38m;iq=4m;en=4.878;enfc=50.69;in=528.9;infc=751.9");
            Preset(lib, "mcp6002", "MCP6002 (1/2)", "opamp", Analog, "Raydan raya 1.8-6 V op-amp",
                "model=MCP6002;gbw=1M;slew=0.6;swinglow=0.025;swinghigh=0.025;ilim=23m;iq=0.1m;en=28;in=0.6");

            Def(lib, "gate2", "Lojik Kapı (2 giriş)", Logic, "U", SymbolKind.Gate, "DIP-14", "model",
                c =>
                {
                    var fn = (LogicFunction)Enum.Parse(typeof(LogicFunction), c.Text("function"), true);
                    c.Add(new LogicGate(c.RefDes, fn, c.Pin("Y"), c.Pin("VCC"), c.Pin("GND"), c.Pin("A"), c.Pin("B"))
                    {
                        Schmitt = c.Text("input") == "schmitt",
                        PropagationDelay = c.Num("delay", 10e-9)
                    });
                },
                P("model", "Model", "74HC00"), P("function", "Fonksiyon", "Nand", "", "And", "Nand", "Or", "Nor", "Xor", "Xnor"),
                P("input", "Giriş", "cmos", "", "cmos", "schmitt"),
                P("delay", "Gecikme", "10n", "s"), P("pinmap", "Pin eşleme", "A:1,B:2,Y:3,GND:7,VCC:14"))
                .Pin("A", "1", -4, -1).Pin("B", "2", -4, 1).Pin("Y", "3", 4, 0).Pin("VCC", "14", 0, -3).Pin("GND", "7", 0, 3).Size(3, 2);

            Def(lib, "gate1", "Lojik Kapı (1 giriş)", Logic, "U", SymbolKind.Gate, "DIP-14", "model",
                c =>
                {
                    var fn = (LogicFunction)Enum.Parse(typeof(LogicFunction), c.Text("function"), true);
                    c.Add(new LogicGate(c.RefDes, fn, c.Pin("Y"), c.Pin("VCC"), c.Pin("GND"), c.Pin("A"))
                    {
                        Schmitt = c.Text("input") == "schmitt",
                        PropagationDelay = c.Num("delay", 10e-9)
                    });
                },
                P("model", "Model", "74HC04"), P("function", "Fonksiyon", "Not", "", "Not", "Buffer"),
                P("input", "Giriş", "cmos", "", "cmos", "schmitt"),
                P("delay", "Gecikme", "8n", "s"), P("pinmap", "Pin eşleme", "A:1,Y:2,GND:7,VCC:14"))
                .Pin("A", "1", -4, 0).Pin("Y", "2", 4, 0).Pin("VCC", "14", 0, -3).Pin("GND", "7", 0, 3).Size(3, 2);

            Preset(lib, "74hc00", "74HC00 NAND", "gate2", Logic, "Dörtlü 2 girişli NAND (1 kapı)");
            Preset(lib, "74hc02", "74HC02 NOR", "gate2", Logic, "Dörtlü 2 girişli NOR (1 kapı)",
                "model=74HC02;function=Nor;pinmap=Y:1,A:2,B:3,GND:7,VCC:14");
            Preset(lib, "74hc08", "74HC08 AND", "gate2", Logic, "Dörtlü 2 girişli AND (1 kapı)", "model=74HC08;function=And");
            Preset(lib, "74hc32", "74HC32 OR", "gate2", Logic, "Dörtlü 2 girişli OR (1 kapı)", "model=74HC32;function=Or");
            Preset(lib, "74hc86", "74HC86 XOR", "gate2", Logic, "Dörtlü 2 girişli XOR (1 kapı)", "model=74HC86;function=Xor");
            Preset(lib, "74hc04", "74HC04 NOT", "gate1", Logic, "Altılı evirici (1 kapı)");
            Preset(lib, "74hc14", "74HC14 NOT (Schmitt)", "gate1", Logic, "Schmitt tetiklemeli evirici (1 kapı)", "model=74HC14;input=schmitt;delay=12n");
        }

        // ------------------------------------------------------------------ power

        private static void RegisterPower(PartLibrary lib)
        {
            Def(lib, "regulator", "Lineer Regülatör", Power, "U", SymbolKind.Regulator, "TO220", "model",
                c => c.Add(new LinearRegulator(c.RefDes, c.Pin("IN"), c.Pin("GND"), c.Pin("OUT"), c.Num("vout", 5))
                {
                    Dropout = c.Num("dropout", 2),
                    OutputResistance = c.Num("rout", 0.008),
                    OutputInductance = c.Num("lout", 0.5e-6),
                    OpenLoopResistance = c.Num("rol", 1.2),
                    CurrentLimit = c.Num("ilim", 2.1),   // [regulator-siniri] LM340 (TI SNOSBT0L): 1.5 A promised, 2.1 A into a short
                    RatedCurrent = Math.Min(c.Num("irated", 1.5), c.Num("ilim", 2.1)),
                    QuiescentCurrent = c.Num("iq", 5e-3),
                    MaxInputVoltage = c.Num("vinmax", 35),
                    ThermalResistance = c.Num("rth", 65),
                    ShutdownTempC = c.Num("tsd", 150),   // [regulator-siniri] LM340 (TI SNOSBT0L): 150 °C
                    PassesBack = c.Flag("backdiode")   // [regulator-geri]
                }),
                P("model", "Model", "LM7805"), P("vout", "Çıkış", "5", "V"), P("dropout", "Düşme gerilimi", "2", "V"),
                P("irated", "Anma akımı", "1.5", "A"), P("ilim", "Akım sınırı", "2.1", "A"), P("iq", "Boşta akım", "5m", "A"), P("vinmax", "Maks. giriş", "35", "V"),
                P("rth", "Rth (soğutucusuz)", "65", "K/W"), P("tsd", "Isıl kapanma", "150", "°C"), P("pinout", "Bacak sırası", "IGO"), P("tolerance", "Çıkış toleransı", "2", "%"),
                // [regulator] the output impedance: R + L ∥ R_ol (the LM7805's, TI SNOSBT0L, for the default part)
                P("rout", "Çıkış direnci", "8m", "Ω"), P("lout", "Çıkış endüktansı", "0.5u", "H"), P("rol", "Açık çevrim direnci", "1.2", "Ω"),
                P("backdiode", "Çıkıştan girişe iç diyot", "false", "", "false", "true"))
                .Pin("IN", "1", -4, 0).Pin("GND", "2", 0, 3).Pin("OUT", "3", 4, 0).Size(3, 1.5);

            // [regulator] TI SNOSBT0L: output resistance 8 mΩ at 1 kHz; Figure 7 (no output capacitor) rises like 0.5 µH above
            // ~2 kHz and levels near 1 Ω toward 1 MHz
            Preset(lib, "lm7805", "LM7805", "regulator", Power, "5 V 1.5 A lineer regülatör (TO-220)");   // the regulator part's defaults are the LM7805's
            Preset(lib, "lm7809", "LM7809", "regulator", Power, "9 V 1.5 A lineer regülatör (TO-220)", "model=LM7809;vout=9;ilim=1.5");
            Preset(lib, "lm7812", "LM7812", "regulator", Power, "12 V 1.5 A lineer regülatör (TO-220)", "model=LM7812;vout=12;ilim=1.5");   // 1.5 A into a short
            Preset(lib, "ams1117-3v3", "AMS1117-3.3", "regulator", Power, "3.3 V 800 mA LDO (SOT-223)",
                "model=AMS1117-3.3;vout=3.3;dropout=1.1;irated=0.8;ilim=1.1;vinmax=15;rth=90;tsd=165;pinout=GOI;footprint=SOT223;rout=0.02;lout=0;rol=0;backdiode=true");   // LDOs: no output impedance data yet, an instant loop
            Preset(lib, "ams1117-5v0", "AMS1117-5.0", "regulator", Power, "5 V 800 mA LDO (SOT-223)",
                "model=AMS1117-5.0;vout=5;dropout=1.1;irated=0.8;ilim=1.1;vinmax=15;rth=90;tsd=165;pinout=GOI;footprint=SOT223;rout=0.02;lout=0;rol=0;backdiode=true");
            Preset(lib, "ld1117v33", "LD1117V33", "regulator", Power, "3.3 V 800 mA LDO (TO-220)",
                "model=LD1117V33;vout=3.3;dropout=1.1;irated=0.8;ilim=0.95;vinmax=15;pinout=GOI;rout=0.02;lout=0;rol=0;backdiode=true");
            Preset(lib, "mcp1700-3v3", "MCP1700-3.3", "regulator", Power, "3.3 V 250 mA düşük akımlı LDO (TO-92)",
                "model=MCP1700-3.3;vout=3.3;dropout=0.18;irated=0.25;ilim=0.41;iq=1.6u;vinmax=6;rth=200;tsd=140;pinout=GIO;footprint=TO92;backdiode=true");

            Def(lib, "battery", "Batarya", Power, "BT", SymbolKind.Battery, "WIRE-2", "model",
                BuildBattery,
                P("model", "Model", "AA Alkalin"),
                P("chemistry", "Kimya", "Alkaline", "", Enum.GetNames(typeof(BatteryChemistry))),
                P("cells", "Hücre sayısı", "1"), P("capacity", "Pil kapasitesi", "2.5", "Ah"), P("soc", "Şarj durumu", "1", "0-1"),
                P("rint", "İç direnç", "0", "Ω"), P("crate", "Sürekli deşarj oranı", "0", "C"),
                P("charge", "USB-C şarj akımı", "0", "A"),
                P("usb", "USB-C şarj kablosu", "false", "", "false", "true", "cable"),
                P("usbplugged", "USB-C takılı (dünyada)", "false", "", "false", "true"),
                P("protect", "Koruma devresi (BMS)", "false", "", "false", "true"),
                P("regulated", "Sabit çıkış", "0", "V"),
                // [pil-gecmisi] what it has lived before the run: read since [pil-yaslanma], and listed nowhere
                P("age_days", "Yaşı (gün)", "0"), P("age_cycles", "Çevrim sayısı", "0"),
                new ParameterDefinition("age_temp", "Geçmiş sıcaklık", "25", "°C") { ShownWith = Lived },
                new ParameterDefinition("age_soc", "Geçmiş şarj", "0.5", "0-1") { ShownWith = Lived },
                new ParameterDefinition("age_depth", "Çevrim derinliği", "1", "0-1") { ShownWith = Lived })
                .Vertical();

            Preset(lib, "bat-aa", "AA Pil 1.5 V", "battery", Power, "Alkalin AA, 2500 mAh");
            Preset(lib, "bat-2aa", "2×AA Pil 3 V", "battery", Power, "2 adet alkalin AA", "model=2×AA;cells=2");
            Preset(lib, "bat-4aa", "4×AA Pil 6 V", "battery", Power, "4 adet alkalin AA", "model=4×AA;cells=4");
            Preset(lib, "bat-9v", "9 V Pil", "battery", Power, "Alkalin 6LR61, 550 mAh", "model=9V;cells=6;capacity=0.55;rint=1.7");
            Preset(lib, "bat-4nimh", "4×AA NiMH 4.8 V", "battery", Power, "Şarj edilebilir 2000 mAh", "model=4×NiMH;chemistry=NiMH;cells=4;capacity=2");
            Preset(lib, "bat-18650", "18650 Li-ion 3.7 V", "battery", Power, "1S Li-ion 3000 mAh", "model=18650;chemistry=LithiumIon;cells=1;capacity=3");
            Preset(lib, "bat-2s-lipo", "LiPo 2S 7.4 V", "battery", Power, "2S LiPo 2200 mAh", "model=2S LiPo;chemistry=LithiumIon;cells=2;capacity=2.2;rint=0.04;crate=25");
            Preset(lib, "bat-3s-lipo", "LiPo 3S 11.1 V", "battery", Power, "3S LiPo 2200 mAh", "model=3S LiPo;chemistry=LithiumIon;cells=3;capacity=2.2;rint=0.06;crate=25");
            Preset(lib, "bat-1s-lipo-300", "LiPo 1S 3.7 V 300 mAh", "battery", Power, "Mikro drone pili", "model=1S LiPo 300;chemistry=LithiumIon;cells=1;capacity=0.3;rint=0.15;crate=25");
            Preset(lib, "bat-cr2032", "CR2032 3 V", "battery", Power, "Lityum düğme pil 220 mAh", "model=CR2032;chemistry=LithiumCoin;cells=1;capacity=0.22");
            Preset(lib, "bat-12v-sla", "Kurşun Asit 12 V 7 Ah", "battery", Power, "Bakımsız akü", "model=12V SLA;chemistry=LeadAcid;cells=6;capacity=7");
            Preset(lib, "bat-lifepo4-4s", "LiFePO4 4S 12.8 V", "battery", Power, "4S LiFePO4 6 Ah", "model=LiFePO4 4S;chemistry=LiFePO4;cells=4;capacity=6");
            // [usbc] Lithium packs that charge from a USB-C cable: built-in CC/CV charger and protection board.
            Preset(lib, "bat-18650-usbc", "18650 Li-ion USB-C şarjlı 3.7 V", "battery", Power,
                "Korumalı 18650 hücre, ucunda USB-C şarj girişi (1 A CC/CV, 4.2 V), 2600 mAh",
                "model=18650 USB-C;chemistry=LithiumIon;cells=1;capacity=2.6;charge=1;protect=true");
            Preset(lib, "bat-2s-usbc", "2S Li-ion paket USB-C şarjlı 7.4 V", "battery", Power,
                "2×18650 paket: BMS + USB-C girişli yükseltici şarj devresi (8.4 V, 1 A), 2600 mAh",
                "model=2S 18650 USB-C;chemistry=LithiumIon;cells=2;capacity=2.6;charge=1;protect=true");
            Preset(lib, "bat-aa-usbc", "AA Li-ion USB-C şarjlı 1.5 V", "battery", Power,
                "AA boyunda Li-ion: içindeki düşürücü sabit 1.5 V verir, sonuna kadar düşmez; USB-C ile şarj",
                "model=AA USB-C Li-ion;chemistry=LithiumIon;cells=1;capacity=0.7;charge=0.35;protect=true;regulated=1.5");   // [usb-sarj] 2600 mWh
            Preset(lib, "bat-4aa-usbc", "4×AA Li-ion USB-C şarjlı 6 V", "battery", Power,
                "Yuvada 4 adet USB-C şarjlı 1.5 V AA (sabit 6 V; 4'lü USB-C kablosuyla şarj)",
                "model=4×AA USB-C Li-ion;chemistry=LithiumIon;cells=4;capacity=0.7;charge=0.35;protect=true;regulated=6");

            Def(lib, "dc-source", "DC Güç Kaynağı", Instruments, "V", SymbolKind.VoltageSource, "WIRE-2", "voltage",
                c =>
                {
                    double volts = c.Num("voltage", 5), most = c.Num("ilimit", 0);   // [usb-portu]
                    c.Add(most > 0
                        ? new UsbPort(c.RefDes, c.Pin("+"), c.Pin("-"), volts) { SeriesResistance = c.Num("rs", 0.01), CurrentLimit = most, RatedCurrent = 0 }
                        : new VoltageSource(c.RefDes, c.Pin("+"), c.Pin("-"), volts) { SeriesResistance = c.Num("rs", 0.01) });
                },
                P("voltage", "Gerilim", "5", "V"), P("rs", "İç direnç", "0.01", "Ω"), P("ilimit", "Akım sınırı", "0", "A"))
                .Vertical();

            Def(lib, "current-source", "Akım Kaynağı", Instruments, "I", SymbolKind.CurrentSource, "", "current",
                c => c.Add(new CurrentSource(c.RefDes, c.Pin("+"), c.Pin("-"), c.Num("current", 0.01))),
                P("current", "Akım", "10m", "A"))
                .Vertical();

            Def(lib, "signal-generator", "Fonksiyon Jeneratörü", Instruments, "V", SymbolKind.SignalSource, "", "frequency",
                c =>
                {
                    double f = Math.Max(1e-3, c.Num("frequency", 1000)), amp = c.Num("amplitude", 5), offset = c.Num("offset", 0);
                    double duty = c.Num("duty", 0.5), edge = Math.Max(1e-12, c.Num("edge", 10e-9));
                    // Amplitude set "into 50 Ω": the open-circuit EMF is twice the shown value, like a real generator.
                    double k = c.Text("load") == "50" ? 2.0 : 1.0;
                    double lo = offset * k, hi = (offset + amp) * k;
                    Waveform w;
                    if (c.Text("output") == "off")
                    {
                        w = new DcWaveform(0.0);
                    }
                    else
                    {
                        switch (c.Text("shape"))
                        {
                            case "sine": w = new SineWaveform(offset * k, amp * k, f, 0.0, c.Num("phase", 0)); break;
                            case "triangle": w = new PulseWaveform(lo, hi, 1.0 / f, 0.0, 0.0, 0.5 / f, 0.5 / f); break;
                            case "ramp": w = new FunctionWaveform(FunctionShape.Ramp, lo, hi, f, 0.5, edge, c.Num("phase", 0)); break;
                            case "pulse": w = new FunctionWaveform(FunctionShape.Pulse, lo, hi, f, duty, edge, c.Num("phase", 0)); break;
                            default: w = PulseWaveform.FromDuty(lo, hi, f, duty, 0.0, edge); break;
                        }
                    }

                    c.Add(new VoltageSource(c.RefDes, c.Pin("+"), c.Pin("-"), w) { SeriesResistance = Math.Max(0.0, c.Num("rs", 50)) });
                },
                P("shape", "Dalga", "square", "", "square", "sine", "triangle", "ramp", "pulse"), P("frequency", "Frekans", "1k", "Hz"),
                P("amplitude", "Genlik", "5", "V"), P("offset", "Ofset", "0", "V"), P("duty", "Doluluk / darbe genişliği", "0.5", "0-1"),
                P("edge", "Yükselme/düşme süresi", "10n", "s"), P("phase", "Faz", "0", "°"),
                P("rs", "Çıkış empedansı", "50", "Ω"), P("load", "Genlik ayarı", "hiz", "", "hiz", "50"), P("output", "Çıkış", "on", "", "on", "off"))
                .Vertical();

            Def(lib, "bench-psu", "Laboratuvar Güç Kaynağı (CV/CC)", Instruments, "PS", SymbolKind.BenchSupply, "WIRE-2", "voltage",
                c =>
                {
                    c.Add(new BenchSupply(c.RefDes, c.Pin("+"), c.Pin("-"), c.Num("voltage", 12), c.Num("ilimit", 1))
                    {
                        OvpLevel = c.Num("ovp", 0),
                        OutputEnabled = c.Text("output") != "off"
                    });
                    // Its output capacitor: a supply that cannot sink takes a load's brief return (a stepper driver's decay,
                    // a motor braking) into it, as a real one does, instead of its terminals floating off to hundreds of volts.
                    double cout = c.Num("cout", 470e-6);
                    if (cout > 0) c.Add(new Capacitor(c.Sub("COUT"), c.Pin("+"), c.Pin("-"), cout));
                },
                P("voltage", "Gerilim ayarı (CV)", "12", "V"), P("ilimit", "Akım sınırı (CC)", "1", "A"), P("ovp", "Aşırı gerilim koruması", "0", "V"),
                P("output", "Çıkış", "on", "", "on", "off"), P("cout", "Çıkış kondansatörü", "470u", "F"))
                .Vertical().Size(3, 2.4);

            // [psu] One adjustable source for DC, AC or AC on DC: the bench supply's CV/CC stage with a programmable set point.
            Def(lib, "acdc-psu", "Ayarlanabilir AC/DC Güç Kaynağı", Instruments, "PS", SymbolKind.BenchSupply, "WIRE-2", "mode",
                c => c.Add(new BenchSupply(c.RefDes, c.Pin("+"), c.Pin("-"), c.Num("voltage", 12), c.Num("ilimit", 1))
                {
                    Output = c.Text("mode") switch { "ac" => SupplyOutput.Ac, "acdc" => SupplyOutput.AcDc, _ => SupplyOutput.Dc },
                    AcRms = Math.Max(0, c.Num("vrms", 12)),
                    Frequency = Math.Max(0.01, c.Num("frequency", 50)),
                    PhaseDegrees = c.Num("phase", 0),
                    OvpLevel = c.Num("ovp", 0),
                    OutputEnabled = c.Text("output") != "off"
                }),
                P("mode", "Çıkış tipi", "dc", "", "dc", "ac", "acdc"), P("voltage", "DC gerilim (CV)", "12", "V"), P("vrms", "AC gerilim (RMS)", "12", "V"),
                P("frequency", "AC frekans", "50", "Hz"), P("phase", "AC faz", "0", "°"), P("ilimit", "Akım sınırı (CC, AC'de tepe)", "1", "A"),
                P("ovp", "Aşırı gerilim koruması (tepe)", "0", "V"), P("output", "Çıkış", "on", "", "on", "off"))
                .Vertical().Size(3, 2.4);

            Def(lib, "multimeter", "Dijital Multimetre", Instruments, "XMM", SymbolKind.Multimeter, "", "mode",
                c => c.Add(new RobotTwin.CoreSim.Instruments.Multimeter(c.RefDes, c.Pin("VΩ"), c.Pin("COM"), c.Pin("mA"), c.Pin("A"))
                {
                    Mode = RobotTwin.CoreSim.Instruments.MultimeterSpec.ParseMode(c.Text("mode"))
                }),
                P("mode", "Fonksiyon", "dcv", "", "dcv", "acv", "dca", "aca", "ohm", "cont", "diode", "cap", "freq"))
                .Pin("A", "", -3, 6).Pin("mA", "", -1, 6).Pin("COM", "", 1, 6).Pin("VΩ", "", 3, 6).Size(4, 4.5);

            Preset(lib, "psu-5v", "Güç Kaynağı 5 V", "dc-source", Instruments, "Laboratuvar tipi sabit 5 V");
            Preset(lib, "psu-3v3", "Güç Kaynağı 3.3 V", "dc-source", Instruments, "Sabit 3.3 V", "voltage=3.3");
            Preset(lib, "psu-9v", "Güç Kaynağı 9 V", "dc-source", Instruments, "Sabit 9 V", "voltage=9");
            Preset(lib, "psu-12v", "Güç Kaynağı 12 V", "dc-source", Instruments, "Sabit 12 V", "voltage=12");
            Preset(lib, "usb-5v", "USB 5 V", "dc-source", Instruments, "USB portu beslemesi", "voltage=5;rs=0.2;ilimit=1");
            Preset(lib, "isrc-10m", "Akım Kaynağı 10 mA", "current-source", Instruments, "Sabit akım");
            Preset(lib, "siggen-square", "Kare Dalga 1 kHz", "signal-generator", Instruments, "0-5 V kare dalga");
            Preset(lib, "siggen-sine", "Sinüs 1 kHz", "signal-generator", Instruments, "±1 V sinüs", "shape=sine;amplitude=1");
            Preset(lib, "siggen-pwm", "PWM 490 Hz %50", "signal-generator", Instruments, "Arduino analogWrite frekansı", "frequency=490");
            Preset(lib, "funcgen-sine-50", "Fonksiyon Jeneratörü (50 Ω, sinüs)", "signal-generator", Instruments,
                "1 kHz, 1 V tepe 50 Ω yüke ayarlı: açık uçta 2 V görülür", "shape=sine;amplitude=1;load=50");
            Preset(lib, "funcgen-pulse", "Darbe Jeneratörü 10 kHz %10", "signal-generator", Instruments, "0-5 V, 10 µs darbe, 20 ns kenar",
                "shape=pulse;frequency=10k;duty=0.1;edge=20n");
            Preset(lib, "funcgen-ramp", "Testere Dişi 100 Hz", "signal-generator", Instruments, "0-5 V rampa", "shape=ramp;frequency=100");
            Preset(lib, "bench-psu", "Lab. Güç Kaynağı 0-30 V 3 A", "bench-psu", Instruments, "CV/CC, akım sınırlı, OVP'li", "voltage=12;ilimit=3;ovp=31");
            Preset(lib, "bench-psu-5v-100ma", "Lab. Güç Kaynağı 5 V / 100 mA", "bench-psu", Instruments, "Akım sınırı ile güvenli deneme (kısa devrede CC'ye geçer)",
                "voltage=5;ilimit=0.1");
            Preset(lib, "acdc-psu", "Ayarlanabilir AC/DC Kaynak 0-30 V DC / 0-24 V AC, 3 A", "acdc-psu", Instruments,
                "DC (CV/CC), AC (RMS, frekans, faz) ya da DC üstünde AC; her iki yönde akım sınırlı, OVP'li",
                "mode=dc;voltage=12;vrms=12;frequency=50;ilimit=3;ovp=0");
            Preset(lib, "ac-12v-50hz", "AC Kaynak 12 V RMS 50 Hz", "acdc-psu", Instruments, "Trafo çıkışı gibi 12 V~ (tepe 17 V), 1 A sınırlı: köprü doğrultucu ve kondansatör denemeleri için",
                "mode=ac;vrms=12;frequency=50;ilimit=1");
            Preset(lib, "ac-24v-60hz", "AC Kaynak 24 V RMS 60 Hz", "acdc-psu", Instruments, "24 V~ 60 Hz (endüstriyel kontrol gerilimi), 2 A sınırlı", "mode=ac;vrms=24;frequency=60;ilimit=2");
            Preset(lib, "ac-230v-50hz", "Şebeke 230 V RMS 50 Hz (yalıtılmış, 10 A)", "acdc-psu", Instruments,
                "Şebeke gerilimi: tepe 325 V. Simülasyonda bile yalıtım ve sigorta düşünerek kullanın", "mode=ac;vrms=230;frequency=50;ilimit=10");
            Preset(lib, "acdc-ripple", "DC 12 V + 1 V RMS dalgalanma 100 Hz", "acdc-psu", Instruments, "Doğrultulmuş beslemenin dalgalanmasını taklit eder (regülatör ve filtre denemeleri)",
                "mode=acdc;voltage=12;vrms=1;frequency=100;ilimit=2");
            Preset(lib, "dmm", "Dijital Multimetre (6000 sayım)", "multimeter", Instruments, "True-RMS, otomatik kademe; VΩ/COM ile gerilim, mA/A ile seri akım ölçer");
            Preset(lib, "dmm-ampere", "Multimetre (akım, mA girişi)", "multimeter", Instruments, "Devreye SERİ bağlanır: mA → COM, 440 mA sigortalı", "mode=dca");

            Def(lib, "ground", "Toprak (GND)", Power, "#GND", SymbolKind.Ground, "", "", null)
                .Pin("GND", "", 0, -1).Size(1, 1).NetName = "GND";
            Def(lib, "power-rail", "Besleme Etiketi", Power, "#PWR", SymbolKind.PowerRail, "", "net", null,
                P("net", "Hat adı", "5V"))
                .Pin("PWR", "", 0, 1).Size(1, 1);

            Preset(lib, "gnd", "GND", "ground", Power, "Ortak toprak");
            Preset(lib, "rail-5v", "+5V", "power-rail", Power, "5 V hattı", "net=5V");
            Preset(lib, "rail-3v3", "+3V3", "power-rail", Power, "3.3 V hattı", "net=3V3");
            Preset(lib, "rail-12v", "+12V", "power-rail", Power, "12 V hattı", "net=12V");
            Preset(lib, "rail-vin", "VIN", "power-rail", Power, "Ham giriş hattı", "net=VIN");

            Def(lib, "ammeter", "Ampermetre", Instruments, "AM", SymbolKind.Ammeter, "", "",
                c => c.Add(new Ammeter(c.RefDes, c.Pin("+"), c.Pin("-"))))
                .TwoPin("+", "-");
            Def(lib, "voltmeter", "Voltmetre", Instruments, "VM", SymbolKind.Voltmeter, "", "",
                c => c.Add(new Resistor(c.RefDes, c.Pin("+"), c.Pin("-"), 10e6)))
                .TwoPin("+", "-");
            Preset(lib, "ammeter", "Ampermetre", "ammeter", Instruments, "Seri bağlanır, akımı ölçer");
            Preset(lib, "voltmeter", "Voltmetre (10 MΩ)", "voltmeter", Instruments, "Paralel bağlanır, gerilimi ölçer");
        }

        // ------------------------------------------------------------------ switches & relays

        private static void RegisterSwitching(PartLibrary lib)
        {
            Def(lib, "button", "Buton", Switching, "SW", SymbolKind.PushButton, "TACT-6", "",
                c => c.Add(new Switch(c.RefDes, c.Pin("A"), c.Pin("B"), c.Flag("closed")) { BounceTime = c.Num("bounce", 1.5e-3), RatedCurrent = c.Num("icontact", 0.05) }),
                P("closed", "Basılı", "false", "", "false", "true"), P("bounce", "Kontak sıçraması", "1.5m", "s"), P("icontact", "Kontak akımı", "50m", "A"))
                .TwoPin("A", "B", "1", "3");

            Def(lib, "switch", "Anahtar", Switching, "SW", SymbolKind.Switch, "SW-2", "",
                c => c.Add(new Switch(c.RefDes, c.Pin("A"), c.Pin("B"), c.Flag("closed")) { BounceTime = c.Num("bounce", 1.5e-3), RatedCurrent = c.Num("icontact", 6) }),
                P("closed", "Kontak kapalı", "false", "", "false", "true"), P("bounce", "Kontak sıçraması", "1.5m", "s"), P("icontact", "Kontak akımı", "6", "A"))
                .TwoPin();

            // [sigorta-kutusu] a miniature circuit breaker: its contact is a switch (its handle) and its release opens it on an
            // overload (thermal) or a short circuit (magnetic, by its curve) (Analog/Devices/CircuitBreaker.cs)
            Def(lib, "mcb", "Otomatik sigorta", Switching, "Q", SymbolKind.Switch, "SW-2", "rating",
                c =>
                {
                    double rating = Math.Max(1e-3, c.Num("rating", 16));
                    var contact = c.Add(new Switch(c.RefDes, c.Pin("A"), c.Pin("B"), c.Text("closed") != "false") { ContactMaterial = null, OnResistance = 0.15 / rating });
                    c.Add(new BreakerRelease(c.RefDes + ".release", contact, rating, (c.Text("curve") is { Length: > 0 } k ? k : "C")[0]));
                },
                P("rating", "Akım", "16", "A"), P("curve", "Eğri", "C", "", "B", "C", "D"), P("closed", "Kontak kapalı", "true", "", "true", "false"))
                .TwoPin();

            // [sigorta-kutusu] a residual-current device: two poles on one handle, opened when what goes out on the line does
            // not come back on the neutral
            Def(lib, "rcd", "Kaçak akım rölesi", Switching, "Q", SymbolKind.Module, "HDR-1x4", "residual",
                c =>
                {
                    double rating = Math.Max(1e-3, c.Num("rating", 40));
                    bool closed = c.Text("closed") != "false";
                    var line = c.Add(new Switch(c.RefDes, c.Pin("L"), c.Pin("L'"), closed) { ContactMaterial = null, OnResistance = 0.1 / rating });
                    var neutral = c.Add(new Switch(c.RefDes + ".N", c.Pin("N"), c.Pin("N'"), closed) { ContactMaterial = null, OnResistance = 0.1 / rating });
                    c.Add(new ResidualRelease(c.RefDes + ".release", line, neutral, c.Num("residual", 0.03)));
                },
                P("residual", "Kaçak akım", "30m", "A"), P("rating", "Akım", "40", "A"), P("closed", "Kontak kapalı", "true", "", "true", "false"))
                .Pin("L", "1", -4, -1).Pin("N", "3", -4, 1).Pin("L'", "2", 4, -1).Pin("N'", "4", 4, 1).Size(3, 3);

            Def(lib, "relay", "Röle", Switching, "K", SymbolKind.Relay, "RELAY-SRD", "model",
                c =>
                {
                    double rc = c.Num("rcoil", 70), rated = c.Num("vcoil", 0);
                    c.Add(new Relay(c.RefDes, c.Pin("COIL1"), c.Pin("COIL2"), c.Pin("COM"), c.Pin("NO"), c.Pin("NC"))
                    {
                        CoilResistance = rc,
                        CoilInductance = c.Num("lcoil", 0.15),
                        CoilVoltage = rated > 0 ? rated : c.Num("vpull", 3.75) / 0.75,   // [role-bobini] makers tell the pull-in at 75 % of it
                        CoilThermalResistance = c.Num("rth", 75),
                        PullInCurrent = c.Num("vpull", 3.75) / rc,
                        DropOutCurrent = c.Num("vdrop", 0.5) / rc,
                        OperateTime = c.Num("toperate", 8e-3),
                        BounceTime = c.Num("bounce", 1e-3),
                        RatedCurrent = c.Num("icontact", 10)
                    });
                },
                P("model", "Model", "SRD-05VDC-SL-C"), P("vcoil", "Bobin gerilimi", "0", "V"), P("rcoil", "Bobin direnci", "70", "Ω"), P("lcoil", "Bobin endüktansı", "0.15", "H"), P("rth", "Rth", "75", "K/W"),
                P("vpull", "Çekme gerilimi", "3.75", "V"), P("vdrop", "Bırakma gerilimi", "0.5", "V"), P("toperate", "Çalışma süresi", "8m", "s"), P("bounce", "Kontak sıçraması", "1m", "s"),
                P("icontact", "Kontak akımı", "10", "A"))
                .Pin("COIL1", "1", -4, -2).Pin("COIL2", "2", -4, 2).Pin("NO", "4", 4, -2).Pin("COM", "3", 4, 0).Pin("NC", "5", 4, 2).Size(3, 3);

            Preset(lib, "tact-6mm", "Buton 6×6 mm", "button", Switching, "Tactile push buton");
            Preset(lib, "mcb-b16", "Otomatik sigorta B16", "mcb", Switching, "Aydınlatma ve priz hatları", "rating=16;curve=B");
            Preset(lib, "mcb-c16", "Otomatik sigorta C16", "mcb", Switching, "Motor ve genel yükler", "rating=16;curve=C");
            Preset(lib, "mcb-d10", "Otomatik sigorta D10", "mcb", Switching, "Kalkış akımı yüksek yükler", "rating=10;curve=D");
            Preset(lib, "rcd-40-30", "Kaçak akım rölesi 40 A 30 mA", "rcd", Switching, "İki kutuplu, insan koruması");
            Preset(lib, "toggle-spst", "Açma/Kapama Anahtarı", "switch", Switching, "SPST toggle anahtar");
            Preset(lib, "limit-switch", "Sınır Anahtarı", "switch", Switching, "Mikro switch (uç durdurucu)", "bounce=0.6m;icontact=5");
            Preset(lib, "reed-switch", "Reed Anahtar", "switch", Switching, "Mıknatısla kapanan cam reed", "footprint=AXIAL-600;bounce=0.1m;icontact=0.5");
            Preset(lib, "relay-srd-05", "Röle SRD-05VDC", "relay", Switching, "5 V bobinli 10 A röle", "vcoil=5");
            Preset(lib, "relay-srd-12", "Röle SRD-12VDC", "relay", Switching, "12 V bobinli 10 A röle",
                "model=SRD-12VDC-SL-C;vcoil=12;rcoil=400;vpull=9;vdrop=1.2");
            Preset(lib, "relay-srd-03", "Röle SRD-03VDC", "relay", Switching, "3 V bobinli röle",
                "model=SRD-03VDC-SL-C;vcoil=3;rcoil=25;vpull=2.25;vdrop=0.3");
        }

        // ------------------------------------------------------------------ motors, servos, outputs

        /// <summary>
        /// [sargi-enduktans] The inductance (H) of a winding in its iron, as a world takes it (WorldPhysics.Induction): that of the turns in air, halfway
        /// between its pole and its body's side, or its iron circuit's where that is more.
        /// </summary>
        private static double Wound(Mechanics.Magnetics.CoilCircuit iron, double turns, double ampereTurns, double gap, string body, string partId)
        {
            double through = iron.Inductance(turns, ampereTurns, gap), pole = Math.Sqrt(iron.PoleArea / Math.PI);
            if (Automation.ApproximateGeometry.PackageBody(body, partId) is not { } size) return through;
            double side = Math.Sqrt((size.Max.X - size.Min.X) * (size.Max.Y - size.Min.Y) / Math.PI);
            return Math.Max(through, Mechanics.Induction.SolenoidSelf(turns, Math.Max(pole, (pole + side) / 2), size.Max.Z - size.Min.Z));
        }

        private static void RegisterElectromechanical(PartLibrary lib)
        {
            Def(lib, "dc-motor", "DC Motor", Electromechanical, "M", SymbolKind.Motor, "WIRE-2", "model",
                c =>
                {
                    var m = c.Add(new DcMotor(c.RefDes, c.Pin("A"), c.Pin("B")));
                    m.SetFromDatasheet(c.Num("voltage", 6), c.Num("rpm", 200), c.Num("i0", 0.15), c.Num("istall", 1.5),
                        Math.Max(1, c.Num("gear", 48)), c.Num("inductance", 1e-3));
                    m.GearEfficiency = Mechanics.Gearbox.EfficiencyOf(c.Num("efficiency", 0), m.GearRatio, c.Text("model"));   // [disli-verim]
                    m.LoadTorque = c.Num("load", 0);
                    if (c.Num("inertia", 0) > 0) m.Inertia = c.Num("inertia", 0);
                    if (c.Num("rth", 0) > 0) m.Thermal.ThermalResistance = c.Num("rth", 0);
                    if (c.Num("cth", 0) > 0) m.Thermal.ThermalCapacitance = c.Num("cth", 0);
                },
                P("model", "Model", "TT Motor 1:48"), P("voltage", "Nominal gerilim", "6", "V"), P("rpm", "Yüksüz devir (çıkış)", "200", "rpm"),
                P("i0", "Yüksüz akım", "0.15", "A"), P("istall", "Kilitlenme akımı", "1.5", "A"), P("gear", "Dişli oranı", "48"), P("efficiency", "Dişli verimi", "0", "%"),
                P("variant", "Üretim", "datasheet", "", "datasheet", "klon"),
                P("inductance", "Endüktans", "1m", "H"), P("load", "Yük torku", "0", "N·m"), P("inertia", "Rotor ataleti", "0", "kg·m²"),
                P("rth", "Isıl direnç", "0", "K/W"), P("cth", "Isıl kapasite", "0", "J/K"),
                P("tolerance", "Üretim toleransı", "10", "%"))
                .TwoPin();

            Preset(lib, "motor-tt", "TT Redüktörlü Motor 1:48", "dc-motor", Electromechanical, "Redüktörlü DC motor, 3-6 V");
            Preset(lib, "motor-n20", "N20 Mikro Motor 1:100", "dc-motor", Electromechanical, "6 V 300 rpm metal dişli",
                "model=N20 1:100;voltage=6;rpm=300;i0=0.04;istall=0.36;gear=100;inductance=0.5m;inertia=1e-8");   // a 2 g rotor of 3 mm radius
            Preset(lib, "motor-25ga370", "25GA-370 Redüktörlü Motor", "dc-motor", Electromechanical, "6 V 280 rpm",
                "model=25GA-370;voltage=6;rpm=280;i0=0.12;istall=2;gear=21.3;inductance=1.5m");
            Preset(lib, "motor-jga25-12v", "JGA25-370 12 V 100 rpm", "dc-motor", Electromechanical, "Encoder'lı redüktörlü motor",
                "model=JGA25-370;voltage=12;rpm=100;i0=0.08;istall=1.6;gear=78;inductance=2m");
            // [esc] 2204 2300 KV brushless (5" quad class), seen from its ESC as an averaged DC machine:
            // 2300 rpm/V, 90 mΩ winding, 0.7 A no-load; outrunner bell inertia.
            Preset(lib, "bldc-2204", "2204 2300KV Fırçasız Motor", "dc-motor", Electromechanical, "5\" drone motoru, 3S 11.1 V ~25500 rpm, ESC ile sürülür",
                "model=2204 2300KV;voltage=11.1;rpm=25530;i0=0.7;istall=123;gear=1;inductance=20u;inertia=1.7e-6;rth=8");
            Preset(lib, "motor-8520", "8520 Çekirdeksiz Motor", "dc-motor", Electromechanical, "Mikro drone motoru, 3.7 V 48000 rpm",
                "model=8520 Coreless;voltage=3.7;rpm=48000;i0=0.15;istall=3.5;gear=1;inductance=30u;inertia=1.5e-8;rth=40");
            Preset(lib, "motor-0720", "0720 Çekirdeksiz Motor", "dc-motor", Electromechanical, "Küçük drone motoru, 3.7 V 52000 rpm",
                "model=0720 Coreless;voltage=3.7;rpm=52000;i0=0.08;istall=1.6;gear=1;inductance=20u;inertia=6e-9;rth=55");
            Preset(lib, "motor-130", "130 DC Motor", "dc-motor", Electromechanical, "3 V 12000 rpm dişlisiz",
                "model=130;voltage=3;rpm=12000;i0=0.15;istall=2.2;gear=1;inductance=0.2m");

            Def(lib, "servo", "Servo Motor", Electromechanical, "M", SymbolKind.Servo, "HDR-1x3", "model",
                c => c.Add(new Servo(c.RefDes, c.Pin("V+"), c.Pin("GND"), c.Pin("SIG"))
                {
                    SpeedDegPerSec = 60.0 / Math.Max(0.01, c.Num("speed", 0.1)),
                    StallCurrent = c.Num("istall", 0.65),
                    MovingCurrent = c.Num("imove", 0.25),
                    MaxAngleDeg = c.Num("range", 180)
                }),
                P("model", "Model", "SG90"), P("speed", "Hız", "0.1", "s/60°"), P("istall", "Kilitlenme akımı", "0.65", "A"),
                P("imove", "Hareket akımı", "0.25", "A"), P("range", "Açı aralığı", "180", "°"),
                P(Sandbox.ServoLeads.Key, "Kablo boyu", "55", "mm"),   // [servo-kablo] its own lead, case to plug
                P("variant", "Üretim", "datasheet", "", "datasheet", "klon"), P("pinmap", "Pin eşleme", "GND:1,V+:2,SIG:3"))
                .Pin("SIG", "3", -4, -2).Pin("V+", "2", -4, 0).Pin("GND", "1", -4, 2).Size(3, 3);

            Preset(lib, "servo-sg90", "SG90 Mikro Servo", "servo", Electromechanical, "9 g, 1.8 kg·cm");
            Preset(lib, "servo-mg90s", "MG90S Metal Dişli Servo", "servo", Electromechanical, "13 g, 2.2 kg·cm", "model=MG90S;istall=0.7;imove=0.3");
            Preset(lib, "servo-mg996r", "MG996R Servo", "servo", Electromechanical, "55 g, 11 kg·cm", "model=MG996R;speed=0.17;istall=2.5;imove=0.5;lead=60");
            Preset(lib, "servo-ds3218", "DS3218 Servo", "servo", Electromechanical, "20 kg·cm dijital servo", "model=DS3218;speed=0.16;istall=2.8;imove=0.6;range=270;lead=60");

            Def(lib, "buzzer", "Aktif Buzzer", Electromechanical, "BZ", SymbolKind.Buzzer, "BUZZER-12", "voltage",
                c => c.Add(new Buzzer(c.RefDes, c.Pin("+"), c.Pin("-"), c.Num("voltage", 5), c.Num("current", 0.03))),
                P("voltage", "Nominal gerilim", "5", "V"), P("current", "Nominal akım", "30m", "A"))
                .TwoPin("+", "-");

            Def(lib, "lamp", "Akkor Lamba", Electromechanical, "LA", SymbolKind.Lamp, "WIRE-2", "power",
                c => c.Add(new Lamp(c.RefDes, c.Pin("A"), c.Pin("B"), c.Num("voltage", 12), c.Num("power", 5))),
                P("voltage", "Nominal gerilim", "12", "V"), P("power", "Güç", "5", "W"))
                .TwoPin();

            // [tel-isinma] a bare wire of its metal, diameter and length (Analog/Devices/HeatedWire.cs): a hot-wire cutter's
            // nichrome, a filament out of its bulb; it heats with its current, glows, melts through and arcs as any wire does
            Def(lib, "bare-wire", "Çıplak tel", Passive, "W", SymbolKind.Resistor, "WIRE-2", "material",
                c => c.Add(new HeatedWire(c.RefDes, c.Pin("A"), c.Pin("B"), WireMaterial.Find(c.Text("material")) ?? WireMaterial.Nichrome,
                    Math.Max(1e-6, c.Num("diameter", 0.3e-3)), Math.Max(1e-4, c.Num("length", 0.1)))),
                P("material", "Metal", "nichrome", "", "nichrome", "tungsten", "copper", "steel", "aluminium"),
                P("diameter", "Çap", "300u", "m"), P("length", "Boy", "0.1", "m"))   // not "100m": in a field of metres that is 100 m
                .TwoPin();
            Preset(lib, "bare-wire-nichrome", "Nikrom tel 0,3 mm", "bare-wire", Passive, "Köpük kesme teli, 100 mm");
            Preset(lib, "bare-wire-tungsten", "Tungsten tel 0,05 mm", "bare-wire", Passive, "Ampulsüz flaman, 30 mm", "material=tungsten;diameter=50u;length=0.03");

            Preset(lib, "buzzer-5v", "Aktif Buzzer 5 V", "buzzer", Electromechanical, "Kendi osilatörlü 12 mm buzzer");
            Preset(lib, "buzzer-3v", "Aktif Buzzer 3 V", "buzzer", Electromechanical, "3 V buzzer", "voltage=3;current=25m");
            // [cf-aktuator] a heater: a resistance of V²/P that turns all it takes into heat in its body (the world's heat
            // network warms its object and what it is screwed or glued to); it burns open above its element's limit
            Def(lib, "heater", "Isıtıcı", Electromechanical, "HT", SymbolKind.Resistor, "WIRE-2", "power",
                c =>
                {
                    double v = Math.Max(0.1, c.Num("voltage", 12)), w = Math.Max(0.01, c.Num("power", 40));
                    // its power is what it makes, not what it can shed: a resistor's rating stands for its heat path to the
                    // room (85 K at rated power), a heater's path is only its leads and wires (rth), the rest its body's
                    // surface; a cartridge out of its block overheats and burns open, as a real one does
                    c.Add(new Resistor(c.RefDes, c.Pin("A"), c.Pin("B"), v * v / w)
                    {
                        PowerRating = 85.0 * Math.Max(1 / Math.Max(1, c.Num("rth", 30)), PartHeat.Surface("heater", c.Parameters)),   // [paket-isi] a pad's own faces shed more than its wires
                        TempCoefficient = c.Num("tempco", 100) * 1e-6, MaxTempC = c.Num("max_temp", 450)
                    });
                },
                P("voltage", "Anma gerilimi", "12", "V"), P("power", "Anma gücü", "40", "W"), P("max_temp", "Eleman sınırı", "450", "°C"),
                P("rth", "Bacaklardan ısı direnci", "30", "K/W"), P("body", "Gövde", "cartridge-6x20", "", "cartridge-6x20", "pad-50"),
                P("tempco", "Sıcaklık katsayısı", "100", "ppm/K"))
                .TwoPin();

            // [cf-aktuator] a Peltier module: R in series with its Seebeck EMF S·ΔT; pumps Qc out of its cold face and gives
            // Qc + P to its hot face (Analog/Devices/Peltier.cs). S, R, K from the datasheet's Vmax, Imax, ΔTmax.
            Def(lib, "peltier", "Peltier modülü (TEC)", Electromechanical, "TEC", SymbolKind.Module, "WIRE-2", "imax",
                c =>
                {
                    var (s, r, k, warmer) = Peltier.FromDatasheet(c.Num("vmax", 14.4), c.Num("imax", 6.4), c.Num("dtmax", 66), c.Num("qmax", 50), c.Num("th", 25));   // [peltier-qmax]
                    c.Add(new Peltier(c.RefDes, c.Pin("+"), c.Pin("-"), s, r, k, warmer));
                },
                P("vmax", "En yüksek gerilim", "14.4", "V"), P("imax", "En yüksek akım", "6.4", "A"), P("dtmax", "En büyük sıcaklık farkı", "66", "K"),
                P("qmax", "En büyük ısı pompalama", "50", "W"), P("th", "Sıcak yüz (veri sayfası)", "25", "°C"))
                .Pin("+", "1", -3, 0).Pin("-", "2", 3, 0).Size(3, 2);

            // [cf-aktuator] a small DC liquid pump (Analog/Devices/Pump.cs, Sandbox/WorldPhysics.Pumps.cs): its rated current at
            // its rated voltage; its curve from its maximum flow and shut-off head, both scaling with its speed (V/V_rated)
            Def(lib, "pump", "Sıvı pompası (DC)", Electromechanical, "PMP", SymbolKind.Module, "WIRE-2", "voltage",
                c => c.Add(new Pump(c.RefDes, c.Pin("+"), c.Pin("-"), c.Num("voltage", 12), c.Num("current", 0.4))),
                P("voltage", "Anma gerilimi", "12", "V"), P("current", "Anma akımı", "0.4", "A"), P("flow", "En büyük debi", "240", "L/h"),
                P("head", "En büyük basma yüksekliği", "3", "m"), P("hose.d", "Hortum iç çapı", "8", "mm"))
                .Pin("+", "1", -3, 0).Pin("-", "2", 3, 0).Size(3, 2);

            // [cf-aktuator] a direct-acting solenoid valve for liquids (Sandbox/WorldPhysics.Valves.cs): its coil a copper
            // resistance (it draws less as it warms), pulling in above 70 % of its rated voltage and letting go under 30 %;
            // normally closed (NC) or open (NO). In the world its body is the seat in the passage it sits in.
            Def(lib, "solenoid-valve", "Selenoid valf (sıvı)", Electromechanical, "SV", SymbolKind.Module, "WIRE-2", "voltage",
                c =>
                {
                    double v = Math.Max(0.1, c.Num("voltage", 12)), i = Math.Max(1e-3, c.Num("current", 0.25));
                    c.Add(ValveCoil.Of(c.RefDes, c.Pin("+"), c.Pin("-"), v, v * i, c.Num("inductance", 0)));   // [valf-bobini]
                },
                P("voltage", "Anma gerilimi", "12", "V"), P("current", "Bobin akımı", "0.25", "A"), P("inductance", "Endüktans", "0", "H"),
                P("normally", "Enerjisizken", "NC", "", "NC", "NO"))
                .Pin("+", "1", -3, 0).Pin("-", "2", 3, 0).Size(3, 2);

            // [cf-manyetik] a linear pull solenoid and a holding electromagnet (Sandbox/WorldPhysics.Magnets.cs): their coil a
            // copper resistance, their pull the coil's current × turns through their magnetic circuit (Mechanics/Magnetics.cs),
            // on the steel in front of their +Z face (a solenoid's plunger: a steel pin there)
            Def(lib, "solenoid", "Doğrusal solenoid (çeker)", Electromechanical, "SOL", SymbolKind.Module, "WIRE-2", "voltage",
                c =>
                {
                    // [sargi-enduktans] its inductance with the plunger out by its stroke, at its rated current; a world goes on from its real gap
                    double r = Math.Max(0.1, c.Num("resistance", 110.8)), turns = Math.Max(1, c.Num("turns", 1632)), pole = Math.Max(1e-4, c.Num("pole", 9) / 1000);
                    var iron = Mechanics.Magnetics.CoilCircuit.LedexB12();
                    iron.PoleArea = Math.PI * pole * pole / 4;
                    double henry = Wound(iron, turns, turns * c.Num("voltage", 12) / r, Math.Max(0, c.Num("stroke", 5) / 1000), "SOLENOID-B12", "solenoid");
                    c.Add(new Coil(c.RefDes, c.Pin("+"), c.Pin("-"), r, henry) { PowerRating = 13, TempCoefficient = 3930e-6, MaxTempC = 105 });
                },
                P("voltage", "Anma gerilimi", "12", "V"), P("resistance", "Bobin direnci", "110.8", "Ω"), P("turns", "Sarım", "1632", ""),
                P("pole", "Kutup çapı", "9", "mm"), P("stroke", "Strok", "5", "mm"))
                .Pin("+", "1", -3, 0).Pin("-", "2", 3, 0).Size(3, 2);
            Def(lib, "electromagnet", "Tutucu elektromıknatıs", Electromechanical, "EM", SymbolKind.Module, "WIRE-2", "voltage",
                c =>
                {
                    double v = Math.Max(0.1, c.Num("voltage", 12)), i = Math.Max(1e-3, c.Num("current", 0.17)), turns = Math.Max(1, c.Num("turns", 800));
                    var iron = Mechanics.Magnetics.CoilCircuit.Holding(Math.Max(0.005, c.Num("diameter", 20) / 1000), i * turns, Math.Max(0.1, c.Num("hold", 25)));
                    c.Add(new Coil(c.RefDes, c.Pin("+"), c.Pin("-"), v / i, Wound(iron, turns, i * turns, 0.05, "ELECTROMAGNET-" + (c.Text("diameter") is { Length: > 0 } wide ? wide : "20"), "electromagnet"))   // [sargi-enduktans] with nothing on it
                    { PowerRating = 1.5 * v * i, RatedVoltage = v, TempCoefficient = 3930e-6, MaxTempC = 130 });
                },
                P("voltage", "Anma gerilimi", "12", "V"), P("current", "Bobin akımı", "0.17", "A"), P("turns", "Sarım", "800", ""),
                P("diameter", "Çap", "20", "mm"), P("hold", "Tutma kuvveti", "25", "N"))
                .Pin("+", "1", -3, 0).Pin("-", "2", 3, 0).Size(3, 2);
            // [em-induksiyon] an air-core winding: its copper's resistance from its wire, its inductance and the voltage the
            // world induces in it from the world (Sandbox/WorldPhysics.Induction.cs); hollow, a magnet passes through it
            Def(lib, "coil", "Sargı (hava çekirdekli)", Electromechanical, "L", SymbolKind.Inductor, "WIRE-2", "turns",
                c =>
                {
                    double turns = Math.Max(1, c.Num("turns", 500)), d = Math.Max(1e-3, c.Num("diameter", 20) / 1000);
                    double r = c.Num("resistance", 0);
                    if (!(r > 0)) r = 1.72e-8 * turns * Math.PI * d / Mechanics.CableRope.CrossSection(c.Num("awg", 30));
                    double henry = Mechanics.Induction.SolenoidSelf(turns, d / 2, Math.Max(1e-3, c.Num("length", 20) / 1000));   // [sargi-enduktans]
                    c.Add(new Coil(c.RefDes, c.Pin("1"), c.Pin("2"), Math.Max(1e-3, r), henry) { PowerRating = 85.0 * PartHeat.Surface("coil", c.Parameters), TempCoefficient = 3930e-6, MaxTempC = 155 });   // [paket-isi]
                },
                P("turns", "Sarım", "500", ""), P("diameter", "Ortalama çap", "20", "mm"), P("length", "Boy", "20", "mm"),
                P("awg", "Tel kalınlığı", "30", "AWG"), P("resistance", "Direnç değeri", "0", "Ω"))
                .Pin("1", "1", -3, 0).Pin("2", "2", 3, 0).Size(3, 2);

            // [cf-aktuator] a cased brushless fan with its own driver (Analog/Devices/Fan.cs): its rated current at its rated
            // voltage, its rated speed × V/V_rated from its starting voltage; the world blows its rated airflow out of its
            // +Z face (Sandbox/WorldPhysics.Fans.cs)
            Def(lib, "fan", "Fan (kasalı, fırçasız)", Electromechanical, "FAN", SymbolKind.Module, "WIRE-2", "voltage",
                c => c.Add(new Fan(c.RefDes, c.Pin("+"), c.Pin("-"), c.Num("voltage", 5), c.Num("current", 0.1), c.Num("rpm", 6000) * 2 * Math.PI / 60,
                    c.Num("start", 45) / 100 * c.Num("voltage", 5), c.Num("spinup", 0.8)) { FreeAirPower = Sandbox.WorldPhysics.FreeDelivery(c.Num("airflow", 10.2), c.Text("body")).Power }),
                P("voltage", "Anma gerilimi", "5", "V"), P("current", "Anma akımı", "0.1", "A"), P("rpm", "Anma devri", "6000", "dev/dk"),
                P("airflow", "Serbest havada debi", "10.2", "m³/h"), P("start", "Kalkış gerilimi (anma geriliminin)", "45", "%"),
                P("spinup", "Kalkış süresi", "0.8", "s"), P("body", "Gövde", "4010", "", "4010", "6015", "8025", "12025"))
                .Pin("+", "1", -3, 0).Pin("-", "2", 3, 0).Size(3, 2);

            Preset(lib, "heater-12v-40w", "Isıtıcı kartuş 12 V 40 W", "heater", Electromechanical, "Ø6 × 20 mm, 3D yazıcı nozul ısıtıcısı");
            Preset(lib, "heater-24v-40w", "Isıtıcı kartuş 24 V 40 W", "heater", Electromechanical, "Ø6 × 20 mm", "voltage=24");
            Preset(lib, "heater-pad-12v-10w", "Silikon ısıtıcı ped 12 V 10 W", "heater", Electromechanical, "50 × 50 mm, yapışkanlı", "power=10;max_temp=220;rth=200;body=pad-50");
            Preset(lib, "tec1-12706", "Peltier TEC1-12706", "peltier", Electromechanical, "40 × 40 mm, 12 V, 6 A, ΔTmax 66 K, Qmax 50 W");
            Preset(lib, "tec1-12703", "Peltier TEC1-12703", "peltier", Electromechanical, "40 × 40 mm, 12 V, 3 A, Qmax 27 W", "imax=3;qmax=27;dtmax=66;vmax=15.4;th=50");
            Preset(lib, "fan-4010-5v", "Fan 40 × 10 mm 5 V", "fan", Electromechanical, "6000 dev/dk, 0,10 A, 10,2 m³/h");
            Preset(lib, "pump-12v-240lh", "Sıvı pompası 12 V 240 L/h", "pump", Electromechanical, "Fırçalı DC, 0,4 A, en çok 3 m basar");
            Preset(lib, "pump-5v-mini", "Mini dalgıç pompa 5 V", "pump", Electromechanical, "120 L/h, 0,2 A, en çok 0,8 m basar", "voltage=5;current=0.2;flow=120;head=0.8;hose.d=6");
            Preset(lib, "solenoid-valve-12v", "Selenoid valf 12 V NC", "solenoid-valve", Electromechanical, "Doğrudan etkili, 12 V, 0,25 A, enerjisizken kapalı");
            Preset(lib, "solenoid-valve-12v-no", "Selenoid valf 12 V NO", "solenoid-valve", Electromechanical, "Doğrudan etkili, 12 V, 0,25 A, enerjisizken açık", "normally=NO");
            Preset(lib, "coil-500", "Sargı 500 sarım", "coil", Electromechanical, "Hava çekirdekli, Ø20 mm, 20 mm boy, AWG 30");   // [em-induksiyon]
            Preset(lib, "solenoid-valve-24v", "Selenoid valf 24 V NC", "solenoid-valve", Electromechanical, "Doğrudan etkili, 24 V, 0,15 A, enerjisizken kapalı", "voltage=24;current=0.15");
            Preset(lib, "solenoid-b12-12v", "Solenoid 12 V, 5 mm strok", "solenoid", Electromechanical, "Kutu gövde 16 × 10 × 8 mm, Ø4 mm piston, 110,8 Ω, 1632 sarım");
            Preset(lib, "solenoid-b12-6v", "Solenoid 6 V, 5 mm strok", "solenoid", Electromechanical, "Kutu gövde 16 × 10 × 8 mm, Ø4 mm piston, 27,7 Ω, 824 sarım", "voltage=6;resistance=27.7;turns=824");
            Preset(lib, "electromagnet-p20-12v", "Elektromıknatıs Ø20 mm 12 V", "electromagnet", Electromechanical, "25 N tutma, 0,17 A");
            Preset(lib, "electromagnet-p25-12v", "Elektromıknatıs Ø25 mm 12 V", "electromagnet", Electromechanical, "50 N tutma, 0,25 A", "current=0.25;diameter=25;hold=50");
            Preset(lib, "fan-4010-12v", "Fan 40 × 10 mm 12 V", "fan", Electromechanical, "6000 dev/dk, 0,08 A, 10,2 m³/h", "voltage=12;current=0.08");
            Preset(lib, "fan-8025-12v", "Fan 80 × 25 mm 12 V", "fan", Electromechanical, "2500 dev/dk, 0,15 A, 54 m³/h", "voltage=12;current=0.15;rpm=2500;airflow=54;body=8025;spinup=1.2");
            Preset(lib, "fan-12025-12v", "Fan 120 × 25 mm 12 V", "fan", Electromechanical, "1500 dev/dk, 0,20 A, 95 m³/h", "voltage=12;current=0.2;rpm=1500;airflow=95;body=12025;spinup=1.5");

            Preset(lib, "lamp-12v-5w", "Lamba 12 V 5 W", "lamp", Electromechanical, "Akkor ampul");
            Preset(lib, "lamp-6v-0w6", "Lamba 6 V 0.6 W", "lamp", Electromechanical, "Küçük gösterge ampulü", "voltage=6;power=0.6");
        }

        // ------------------------------------------------------------------ sensors

        private static void RegisterSensors(PartLibrary lib)
        {
            Def(lib, "sensor-module", "Sensör Modülü", Sensors, "U", SymbolKind.Module, "HDR-1x3-SENSOR", "model",
                c => c.Add(new ControlledSource(c.RefDes, c.Pin("OUT"), c.Pin("VCC"), c.Pin("GND"), c.Text("mode") != "absolute")
                {
                    Level = c.Num("level", HandWorked.Thermometer(c.Text("quantity"), c.Text("model")) is { } tmp36 ? Sandbox.Sensing.WorldSensing.TemperatureVolts(tmp36, c.AmbientC) : 0),
                    SupplyCurrent = c.Num("isupply", 5e-3)
                }),
                P("model", "Model", "Analog Sensör"), P("mode", "Çıkış tipi", "ratio", "", "ratio", "absolute"),
                P("level", "Çıkış seviyesi", "0.5", "oran / V"), P("isupply", "Besleme akımı", "5m", "A"),
                P("quantity", "Ölçülen büyüklük", ""), P("pinmap", "Pin eşleme", "VCC:1,GND:2,OUT:3"))
                .Pin("VCC", "1", -4, -2).Pin("OUT", "3", -4, 0).Pin("GND", "2", -4, 2).Size(3, 3);

            Def(lib, "hc-sr04", "HC-SR04 Ultrasonik Mesafe", Sensors, "U", SymbolKind.Module, "HDR-1x4-HC-SR04", "model",
                c => c.Add(new UltrasonicSensor(c.RefDes, c.Pin("VCC"), c.Pin("TRIG"), c.Pin("ECHO"), c.Pin("GND"))),
                P("model", "Model", "HC-SR04"), P("pinmap", "Pin eşleme", "VCC:1,TRIG:2,ECHO:3,GND:4"))
                .Pin("VCC", "1", -4, -3).Pin("TRIG", "2", -4, -1).Pin("ECHO", "3", -4, 1).Pin("GND", "4", -4, 3).Size(3, 4);
            Preset(lib, "hc-sr04", "HC-SR04 Ultrasonik Sensör", "hc-sr04", Sensors, "2 cm – 4 m mesafe, TRIG/ECHO zamanlaması");

            Preset(lib, "lm35", "LM35 Sıcaklık Sensörü", "sensor-module", Sensors, "10 mV/°C analog çıkış (TO-92)",
                "model=LM35;mode=absolute;level=;isupply=60u;quantity=temperature;footprint=TO92;pinmap=VCC:1,OUT:2,GND:3");
            Preset(lib, "tmp36", "TMP36 Sıcaklık Sensörü", "sensor-module", Sensors, "500 mV + 10 mV/°C (TO-92)",
                "model=TMP36;mode=absolute;level=;isupply=50u;quantity=temperature;footprint=TO92;pinmap=VCC:1,OUT:2,GND:3");
            // [em-alan] a linear Hall sensor: ratiometric, half its supply at no field (Honeywell SS49E)
            Preset(lib, "ss49e", "SS49E Hall Sensörü", "sensor-module", Sensors, "Doğrusal, 1,4 mV/G, ±1000 G (TO-92)",
                "model=SS49E;level=0.5;isupply=6m;quantity=magnetic;footprint=TO92;pinmap=VCC:1,GND:2,OUT:3");
            Preset(lib, "ir-obstacle", "IR Engel Sensörü Modülü", "sensor-module", Sensors, "Dijital çıkış, engel varken LOW",
                "model=IR Engel;level=1;isupply=20m;quantity=obstacle;footprint=HDR-1x3-FC-51");
            Preset(lib, "tcrt5000", "TCRT5000 Çizgi Sensörü Modülü", "sensor-module", Sensors, "Yansıma ile çizgi algılama, analog çıkış",
                "model=TCRT5000;level=0.2;isupply=20m;quantity=reflectance;footprint=HDR-1x3-TCRT5000");
            Preset(lib, "soil-moisture", "Toprak Nem Sensörü", "sensor-module", Sensors, "Analog nem çıkışı",
                "model=Toprak Nem;level=0.4;quantity=moisture;footprint=HDR-1x3");
            Preset(lib, "pir-hcsr501", "HC-SR501 PIR Hareket Sensörü", "sensor-module", Sensors, "3.3 V dijital çıkış",
                "model=HC-SR501;mode=absolute;level=0;isupply=65u;quantity=motion;footprint=HDR-1x3-HC-SR501;pinmap=VCC:1,OUT:2,GND:3");
            Preset(lib, "joystick-axis", "Joystick Ekseni", "sensor-module", Sensors, "Analog joystick X/Y ekseni",
                "model=Joystick;level=0.5;isupply=0.5m;quantity=position;footprint=HDR-1x3-JOYSTICK");
            Preset(lib, "sound-sensor", "Ses Sensörü Modülü", "sensor-module", Sensors, "Mikrofonlu dijital/analog modül",
                "model=Ses;level=0.5;quantity=sound;footprint=HDR-1x3-MIC");
        }

        // ------------------------------------------------------------------ I²C displays and modules

        /// <summary>
        /// I²C modules: electrically a supply load plus the module's SDA/SCL pull-ups;
        /// their protocol side (SSD1306, HD44780 behind a PCF8574, MPU-6050) attaches to
        /// the microcontroller's bus when SDA/SCL are wired to its I²C pins.
        /// </summary>
        private static void RegisterDisplays(PartLibrary lib)
        {
            Action<PartBuildContext> I2cModule(double defaultCurrent, bool regulated = false) => c =>
            {
                int vcc = c.Pin("VCC"), gnd = c.Pin("GND");
                // [modul-rayi] behind a regulator the chip is on its rail: that is what holds the rail down when the bus is pulled up to more
                int rail = regulated ? Firmware.SignalLines.Regulated(c, vcc, gnd) : vcc;
                c.Add(new Resistor(c.RefDes, rail, gnd, (regulated ? 3.3 : 5.0) / Math.Max(1e-4, c.Num("isupply", defaultCurrent))));
                double pull = c.Num("pullup", 10e3);
                if (pull > 0)
                {
                    c.Add(new Resistor(c.Sub("RSDA"), c.Pin("SDA"), rail, pull));
                    c.Add(new Resistor(c.Sub("RSCL"), c.Pin("SCL"), rail, pull));
                }
            };

            var oled = Def(lib, "oled-ssd1306", "OLED Ekran (SSD1306, I²C)", Displays, "DS", SymbolKind.Module, "HDR-1x4-OLED-096", "model",
                I2cModule(0.02),
                P("model", "Model", "SSD1306 128×64"), P("height", "Yükseklik (piksel)", "64", "", "64", "32"),
                P("address", "I²C adresi", "0x3C", "", "0x3C", "0x3D"), P("color", "Piksel rengi", "white", "", "white", "blue", "yellow-blue"),
                P("isupply", "Besleme akımı", "20m", "A"), P("pullup", "Pull-up direnci", "10k", "Ω"),
                P("pinmap", "Pin eşleme", "GND:1,VCC:2,SCL:3,SDA:4"));
            oled.SymbolVariant = "OLED";
            oled.Pin("GND", "1", -8, -3).Pin("VCC", "2", -8, -1).Pin("SCL", "3", -8, 1).Pin("SDA", "4", -8, 3).Size(7, 4.5);
            Preset(lib, "oled-128x64", "0.96\" OLED 128×64 (SSD1306)", "oled-ssd1306", Displays, "I²C monokrom grafik ekran, 0x3C");
            Preset(lib, "oled-128x32", "0.91\" OLED 128×32 (SSD1306)", "oled-ssd1306", Displays, "I²C ince grafik ekran, 0x3C",
                "model=SSD1306 128×32;height=32;isupply=12m;footprint=HDR-1x4-OLED-091");

            var lcd = Def(lib, "lcd-i2c", "Karakter LCD (I²C, PCF8574)", Displays, "DS", SymbolKind.Module, "HDR-1x4-LCD-1602", "model",
                I2cModule(0.035),
                P("model", "Model", "LCD 1602 I²C"), P("columns", "Sütun", "16", "", "16", "20"), P("rows", "Satır", "2", "", "2", "4"),
                P("address", "I²C adresi", "0x27", "", "0x27", "0x3F", "0x20"), P("backlight", "Arka ışık", "blue", "", "blue", "green"),
                P("isupply", "Besleme akımı", "35m", "A"), P("pullup", "Pull-up direnci", "4.7k", "Ω"),
                P("pinmap", "Pin eşleme", "GND:1,VCC:2,SDA:3,SCL:4"));
            lcd.SymbolVariant = "LCD";
            lcd.Pin("GND", "1", -11, -3).Pin("VCC", "2", -11, -1).Pin("SDA", "3", -11, 1).Pin("SCL", "4", -11, 3).Size(10, 4.5);
            Preset(lib, "lcd1602-i2c", "LCD 1602 + I²C modül", "lcd-i2c", Displays, "16×2 karakter, mavi arka ışık, PCF8574 0x27");
            Preset(lib, "lcd2004-i2c", "LCD 2004 + I²C modül", "lcd-i2c", Displays, "20×4 karakter, PCF8574 0x27",
                "model=LCD 2004 I²C;columns=20;rows=4;isupply=60m;footprint=HDR-1x4-LCD-2004");

            var mpu = Def(lib, "mpu6050", "MPU-6050 İvme + Jiroskop", Displays, "U", SymbolKind.Module, "HDR-1x8-GY-521", "model",
                c =>
                {
                    I2cModule(0.004, regulated: true)(c);
                    // [kesme-ucu] INT on the module's 3.3 V: 0.1 V at 0.3 mA (PS-MPU-6000A, 6.4); AD0 held low by the module's 4.7 kΩ
                    Firmware.SignalLines.Lay(c, "INT", c.Pin("VCC"), c.Pin("GND"), idlesHigh: false, 0.1 / 0.3e-3, regulated: true);
                    if (c.Wired("AD0")) c.Add(new Resistor(c.Sub("RAD0"), c.Pin("AD0"), c.Pin("GND"), 4.7e3));
                },
                P("model", "Model", "GY-521 MPU-6050"), P("address", "I²C adresi", "0x68", "", "0x68", "0x69"),
                P("isupply", "Besleme akımı", "4m", "A"), P("pullup", "Pull-up direnci", "4.7k", "Ω"),
                P("pinmap", "Pin eşleme", "VCC:1,GND:2,SCL:3,SDA:4,AD0:7,INT:8"));
            mpu.Pin("VCC", "1", -5, -3).Pin("GND", "2", -5, -1).Pin("SCL", "3", -5, 1).Pin("SDA", "4", -5, 3).Pin("AD0", "7", 5, 1).Pin("INT", "8", 5, 3).Size(4, 4);
            Preset(lib, "gy-521", "GY-521 MPU-6050 Modülü", "mpu6050", Displays, "3 eksen ivmeölçer + 3 eksen jiroskop, I²C 0x68");
        }

        // ------------------------------------------------------------------ connectors

        private static void RegisterConnectors(PartLibrary lib)
        {
            foreach (int n in new[] { 2, 3, 4, 5, 6, 8 })
            {
                var part = Def(lib, "header-" + n, $"Erkek Header 1×{n}", Connectors, "J", SymbolKind.Connector, "HDR-1x" + n, "", null);
                for (int i = 0; i < n; i++)
                {
                    string name = (i + 1).ToString(CultureInfo.InvariantCulture);
                    part.Pins.Add(new PinDefinition(name, name, -3, (i - (n - 1) / 2.0) * 2));
                }

                part.Size(1.5, n);
                Preset(lib, "hdr-1x" + n, $"Erkek Header 1×{n}", "header-" + n, Connectors, "2.54 mm erkek header");
            }

            foreach (int n in new[] { 2, 3 })
            {
                var part = Def(lib, "terminal-" + n, $"Klemens {n}'li", Connectors, "J", SymbolKind.Connector, "TERM-" + n, "", null);
                for (int i = 0; i < n; i++)
                {
                    string name = (i + 1).ToString(CultureInfo.InvariantCulture);
                    part.Pins.Add(new PinDefinition(name, name, -3, (i - (n - 1) / 2.0) * 2));
                }

                part.Size(1.5, n);
                Preset(lib, "term-" + n, $"Vidalı Klemens {n}'li", "terminal-" + n, Connectors, "5.08 mm vidalı klemens");
            }
        }

        // ------------------------------------------------------------------ development boards

        private static void BuildArduino(PartBuildContext c, IEnumerable<string> ioPins, bool nano = false)
        {
            int v5 = c.Pin("5V"), v3 = c.Pin("3V3"), vin = c.Pin("VIN"), gnd = c.Pin("GND1");

            if (c.Flag("usb") || WirelessParts.UsbFromCable(c))
            {
                int usb = WirelessParts.UsbSupply(c, gnd, 0.1, rated: 0);   // [radio] usb=cable: VBUS switched by the world's USB cable
                int fused = c.Internal("usbvcc");
                c.Add(ResettableFuse.Msmf050(c.Sub("F1"), usb, fused));   // [ptc-sigorta] both boards' schematics: MF-MSMF050-2
                // [usb-yolu] from there to the 5 V line: the Nano's Schottky diode (D1, an SS1P3L: its curve at 25 °C, 0.31 V at
                // 0.1 A and 0.40 V at 1 A), the Uno's MOSFET, which lets the USB go when VIN is there
                if (nano)
                {
                    c.Add(new Diode(c.Sub("DUSB"), fused, v5)   // "D1" is the board's TX pin
                    {
                        SaturationCurrent = 1.37e-6, Ideality = 1.065, SeriesResistance = 0.03, BreakdownVoltage = 30, BreakdownCurrent = 1e-3, BandGap = 0.69,
                        MaxCurrent = 1.5, SurgeCurrent = 50, ThermalResistance = 105
                    });
                }
                else
                {
                    c.Add(new SupplySelector(c.Sub("T1"), fused, v5, vin, v3, gnd));
                }
            }

            // NCP1117 5 V regulator fed from the barrel jack / VIN.
            c.Add(new LinearRegulator(c.Sub("REG5V"), vin, gnd, v5, 5.0)
            {
                Dropout = 1.1, RatedCurrent = 1.0, CurrentLimit = 1.5, ShutdownTempC = 175,   // [regulator-siniri] its sheet: 1 A, limits at 1.5 A, shuts down at 175 °C
                MaxInputVoltage = 20, ThermalResistance = 60, QuiescentCurrent = 5e-3, ChipPackage = "SOT223", PassesBack = true
            });
            // [usb-yolu] the Uno's own regulator (LP2985); the Nano has none, its 3V3 pin is the USB chip's (FT232RL): 50 mA, 6 V
            c.Add(new LinearRegulator(c.Sub("REG3V3"), v5, gnd, v3, 3.3)
            {
                Dropout = 0.3, RatedCurrent = nano ? 0 : 0.15, CurrentLimit = nano ? 0.05 : 0.35, ShutdownTempC = nano ? 150 : 170,   // [regulator-siniri] LP2985: 150 mA, 350 mA at its peak, 170 °C
                ChipPackage = nano ? null : "SOT23-5", MaxInputVoltage = nano ? 6 : 16, ThermalResistance = 250, QuiescentCurrent = 0.1e-3, PassesBack = !nano
            });

            // Microcontroller core, USB bridge and power LED.
            c.Add(new ChipLoad(c.Sub("CORE"), v5, gnd, 5.0, c.Num("idle", 0.045)) { Chip = "ATmega328P", MaxSupply = 6.0 });   // [cip-besleme] its sheet's absolute maximum

            foreach (string pin in ioPins)
            {
                c.Add(new DigitalPin(c.Sub(pin), c.Pin(pin), v5, gnd) { Protection = PinProtection.Avr });
            }
        }

        private static void RegisterBoards(PartLibrary lib)
        {
            Def(lib, "motor-driver", "PWM Motor Sürücü", Electromechanical, "U", SymbolKind.Module, "HDR-1x4-TB6612", "model",
                c =>
                {
                    var d = c.Add(new AveragedPwmDriver(c.RefDes, c.Pin("VM"), c.Pin("OUT"), c.Pin("GND"))
                    {
                        Resistance = c.Num("rds", 0.5),
                        CurrentRating = c.Num("imax", 1.2),
                        SaturationVoltage = c.Num("vsat", 0),   // [bipolar] L298N
                        TransitionTime = c.Num("tsw", 65) * 1e-9,   // [anahtarlama-kaybi] TB6612FNG: tr 24 + tf 41 ns
                        MaxSupply = c.Num("vmax", 13.5),   // [surucu-gerilim] TB6612FNG: runs to 13.5 V, 15 V its absolute maximum; L298: 46 V and 50 V
                        ShutdownTempC = c.Num("tsd", 175)   // [surucu-koruma] TB6612FNG: 175 °C and 20 K back; neither it nor the L298N looks at its current
                    });
                    d.ControlNode = c.Pin("PWM");
                    d.LogicHigh = c.Num("logic", 2.3);   // [surucu-mantik] L298N: V(IH) 2.3 V; TB6612FNG: 0.7 of its 3.3 V
                    c.Add(new Resistor(c.Sub("RIN"), c.Pin("PWM"), c.Pin("GND"), 100e3));
                },
                P("model", "Model", "TB6612 (1 kanal)"), P("rds", "Anahtar direnci", "0.5", "Ω"), P("imax", "Sürekli akım", "1.2", "A"), P("vmax", "En yüksek motor beslemesi", "13.5", "V"),
                P("vsat", "Doyma gerilimi", "0", "V"), P("tsw", "Anahtarlama süresi (tr+tf)", "65", "ns"), P("tsd", "Isıl kapanma", "175", "°C"),
                P("logic", "Lojik seviye", "2.3", "V"), P("pinmap", "Pin eşleme", "VM:1,PWM:2,OUT:3,GND:4"))
                .Pin("VM", "1", -4, -3).Pin("PWM", "2", -4, -1).Pin("OUT", "3", -4, 1).Pin("GND", "4", -4, 3).Size(3, 4);
            Preset(lib, "tb6612-ch", "TB6612FNG Motor Sürücü (1 kanal)", "motor-driver", Electromechanical, "PWM girişli MOSFET köprü, 1.2 A");
            Preset(lib, "l298n-ch", "L298N Motor Sürücü (1 kanal)", "motor-driver", Electromechanical, "Bipolar köprü, ~2 V düşümlü, 2 A",
                "model=L298N (1 kanal);rds=1.15;vsat=1.4;imax=2;vmax=46;tsw=900;tsd=150;footprint=HDR-1x4-L298N");   // [anahtarlama-kaybi] the source current's 0.7 µs rise + 0.2 µs fall; [surucu-koruma] ST names the protection and not its figure: its greatest junction temperature

            // [esc] Brushless ESC: battery in, motor out at the throttle the servo pulse asks for
            // (averaged three-phase stage), arms on low throttle, stops on signal loss, 5 V BEC.
            Def(lib, "esc", "Fırçasız ESC", Electromechanical, "U", SymbolKind.Module, "HDR-1x6", "model",
                c =>
                {
                    int bp = c.Pin("B+"), bm = c.Pin("B-");
                    var d = c.Add(new AveragedPwmDriver(c.RefDes, bp, c.Pin("M+"), bm)
                    {
                        Resistance = c.Num("rds", 0.012),
                        CurrentRating = c.Num("imax", 20),
                        ThermalResistance = 25,
                        // [anahtarlama-kaybi] BLHeli_S switches at 24 kHz; its MOSFETs' edges behind a gate driver are some tens
                        // of nanoseconds (not measured: a parameter)
                        SwitchingFrequency = c.Num("fpwm", 24) * 1e3,
                        TransitionTime = c.Num("tsw", 50) * 1e-9
                    });
                    d.PulseNode = c.Pin("SIG");
                    c.Add(new Resistor(c.Sub("RIN"), c.Pin("SIG"), bm, 100e3));
                    c.Add(new Resistor(c.Sub("MRET"), c.Pin("M-"), bm, 1e-3));   // the motor's return is the battery minus
                    c.Add(new Resistor(c.Sub("MCU"), bp, bm, 11.1 / 0.025));     // ESC MCU and gate drive, ~25 mA
                    c.Add(new LinearRegulator(c.Sub("BEC"), bp, bm, c.Pin("5V"), 5.0));
                },
                P("model", "Model", "BLHeli_S 20A"), P("rds", "Anahtar direnci", "0.012", "Ω"), P("imax", "Sürekli akım", "20", "A"),
                P("fpwm", "PWM frekansı", "24", "kHz"), P("tsw", "Anahtarlama süresi (tr+tf)", "50", "ns"),
                P("pinmap", "Pin eşleme", "B+:1,B-:2,SIG:3,5V:4,M+:5,M-:6"))
                .Pin("B+", "1", -4, -4).Pin("B-", "2", -4, -2).Pin("SIG", "3", -4, 0).Pin("5V", "4", -4, 2).Pin("M+", "5", 4, -1).Pin("M-", "6", 4, 1).Size(3, 5);
            Preset(lib, "esc-20a", "Fırçasız ESC 20 A (BLHeli_S)", "esc", Electromechanical, "1000–2000 µs servo darbesi, düşük gazda kurulur, sinyal kesilince durur, 5 V BEC");

            var fc = Def(lib, "flight-controller", "Fırçalı Uçuş Kontrolcüsü", Boards, "U", SymbolKind.Board, "HDR-1x6-FC-BRUSHED", "model",
                c =>
                {
                    int vbat = c.Pin("VBAT"), gnd = c.Pin("GND");
                    foreach (var m in new[] { "M1", "M2", "M3", "M4" })
                    {
                        // [anahtarlama-kaybi] Betaflight drives brushed motors at 16 kHz; the MCU's pin charges the MOSFET's gate
                        // itself, slower than a gate driver (a few nC through tens of ohms: about 100 ns, not measured)
                        c.Add(new AveragedPwmDriver(c.Sub(m), vbat, c.Pin(m), gnd) { Resistance = 0.03, CurrentRating = 4.0, ThermalResistance = 120, SwitchingFrequency = 16e3, TransitionTime = 100e-9 });
                    }

                    c.Add(new Resistor(c.Sub("MCU"), vbat, gnd, 3.7 / 0.06));
                },
                P("model", "Model", "F3 Brushed FC"), P("pinmap", "Pin eşleme", "VBAT:1,GND:2,M1:3,M2:4,M3:5,M4:6"));
            fc.SymbolVariant = "FC";
            fc.Pin("VBAT", "1", -7, -2).Pin("GND", "2", -7, 2).Pin("M1", "3", 7, -3).Pin("M2", "4", 7, -1).Pin("M3", "5", 7, 1).Pin("M4", "6", 7, 3).Size(6, 4.5);
            Preset(lib, "fc-brushed", "Fırçalı Uçuş Kontrolcüsü (F3)", "flight-controller", Boards, "IMU + PID dengeleme + 4 MOSFET, 1S mikro drone");

            var uno = Def(lib, "arduino-uno", "Arduino Uno R3", Boards, "U", SymbolKind.Board, "ARDUINO-UNO", "",
                null, P("usb", "USB bağlı", "true", "", "true", "false"), P("idle", "Boşta akım", "45m", "A"));
            uno.SymbolVariant = "UNO";
            string[] unoLeft = { "VIN", "5V", "3V3", "AREF", "GND1", "GND2", "GND3", "A0", "A1", "A2", "A3", "A4", "A5" };
            for (int i = 0; i < unoLeft.Length; i++) uno.Pins.Add(new PinDefinition(unoLeft[i], unoLeft[i], -7, -12 + 2 * i));
            var unoIo = new List<string>();
            for (int i = 0; i <= 13; i++)
            {
                string name = "D" + i.ToString(CultureInfo.InvariantCulture);
                uno.Pins.Add(new PinDefinition(name, name, 7, -13 + 2 * i));
                unoIo.Add(name);
            }

            for (int i = 0; i <= 5; i++) unoIo.Add("A" + i.ToString(CultureInfo.InvariantCulture));
            uno.Size(6, 14);
            uno.InternalConnections.Add(new[] { "GND1", "GND2", "GND3" });
            uno.Build = c => BuildArduino(c, unoIo);
            Preset(lib, "arduino-uno", "Arduino Uno R3", "arduino-uno", Boards, "ATmega328P, 14 dijital / 6 analog pin, 16 MHz");

            var nano = Def(lib, "arduino-nano", "Arduino Nano", Boards, "U", SymbolKind.Board, "ARDUINO-NANO", "",
                null, P("usb", "USB bağlı", "true", "", "true", "false"), P("idle", "Boşta akım", "25m", "A"));
            nano.SymbolVariant = "NANO";
            string[] nanoLeft = { "VIN", "5V", "3V3", "AREF", "GND1", "GND2", "A0", "A1", "A2", "A3", "A4", "A5", "A6", "A7" };
            for (int i = 0; i < nanoLeft.Length; i++) nano.Pins.Add(new PinDefinition(nanoLeft[i], nanoLeft[i], -7, -13 + 2 * i));
            var nanoIo = new List<string>();
            for (int i = 0; i <= 13; i++)
            {
                string name = "D" + i.ToString(CultureInfo.InvariantCulture);
                nano.Pins.Add(new PinDefinition(name, name, 7, -13 + 2 * i));
                nanoIo.Add(name);
            }

            for (int i = 0; i <= 5; i++) nanoIo.Add("A" + i.ToString(CultureInfo.InvariantCulture));
            nano.Size(6, 14);
            nano.InternalConnections.Add(new[] { "GND1", "GND2" });
            nano.Build = c => BuildArduino(c, nanoIo, nano: true);
            Preset(lib, "arduino-nano", "Arduino Nano", "arduino-nano", Boards, "ATmega328P, breadboard dostu, 8 analog giriş");
        }
    }
}
