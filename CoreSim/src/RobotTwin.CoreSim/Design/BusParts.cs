using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// Parts that talk over SPI (and I²C): an MCP3008 8-channel ADC and a BMP280 barometer. Their
    /// electrical side (supply current, input leakage, pull-ups) is in the circuit; the protocol
    /// models live in <see cref="Firmware.Devices"/> and are attached by <see cref="Firmware.SpiWiring"/>.
    /// </summary>
    public static class BusParts
    {
        public const string Category = "Sensör · Veri yolu (SPI / I²C)";

        /// <summary>[neopixel] Addressable LEDs: outputs driven over a single data line.</summary>
        public const string LedCategory = "Çıkış · Adreslenebilir LED";

        public static void Register(PartLibrary lib)
        {
            // MCP3008: VDD 2.7–5.5 V, 500 µA typical; analog inputs see the sample capacitor only (≈1 GΩ leakage here).
            var adc = Part(lib, "mcp3008", "MCP3008 8 Kanal 10 bit ADC (SPI)", "U", "DIP-16",
                "8 kanallı 10 bit ardışık yaklaşımlı ADC. SPI (mod 0,0 / 1,1), 3.6 MHz'e kadar (5 V). Kanal gerilimi devreden okunur: kod = 1024·Vin/VREF.",
                c =>
                {
                    int vdd = c.Pin("VDD"), dgnd = c.Pin("DGND"), agnd = c.Pin("AGND");
                    c.Add(new Resistor(c.RefDes, vdd, dgnd, 5.0 / Math.Max(1e-5, c.Num("isupply", 0.5e-3))));
                    c.Add(new Resistor(c.Sub("RREF"), c.Pin("VREF"), agnd, 50e3));   // reference input during conversion
                    for (int ch = 0; ch < 8; ch++) c.Add(new Resistor(c.Sub("RIN" + ch), c.Pin("CH" + ch), agnd, 1e9));
                    c.Add(new Resistor(c.Sub("RDOUT"), c.Pin("DOUT"), dgnd, 1e9));
                    c.Add(new Resistor(c.Sub("RCLK"), c.Pin("CLK"), dgnd, 1e9));
                    c.Add(new Resistor(c.Sub("RDIN"), c.Pin("DIN"), dgnd, 1e9));
                    c.Add(new Resistor(c.Sub("RCS"), c.Pin("CS"), dgnd, 1e9));
                    c.Add(new Resistor(c.Sub("RGND"), agnd, dgnd, 1e9));
                },
                P("model", "Model", "MCP3008-I/P"), P("isupply", "Besleme akımı", "500u", "A"),
                P("pinmap", "Pin eşleme", "CH0:1,CH1:2,CH2:3,CH3:4,CH4:5,CH5:6,CH6:7,CH7:8,DGND:9,CS:10,DIN:11,DOUT:12,CLK:13,AGND:14,VREF:15,VDD:16"));
            for (int ch = 0; ch < 8; ch++) adc.Pin("CH" + ch, (ch + 1).ToString(), -6, -7 + 2 * ch);
            adc.Pin("VDD", "16", 6, -7).Pin("VREF", "15", 6, -5).Pin("AGND", "14", 6, -3).Pin("CLK", "13", 6, -1)
               .Pin("DOUT", "12", 6, 1).Pin("DIN", "11", 6, 3).Pin("CS", "10", 6, 5).Pin("DGND", "9", 6, 7).Size(5, 8);

            // [modul-rayi] GY-BMP280, the module of six pins: no regulator and no level shifter, 10 k pull-ups to its supply on SCL/SDA/CSB/SDO.
            var baro = Part(lib, "bmp280", "BMP280 Basınç + Sıcaklık (I²C / SPI)", "U", "HDR-1x6-GY-BMP280",
                "Bosch BMP280 barometrik basınç ve sıcaklık sensörü. CSB yüksekte I²C (SDO: 0x76 / 0x77), CSB bir pine bağlıysa 4 telli SPI. Ölçülen basınç modülün dünyadaki yüksekliğinden (ISA atmosferi), sıcaklık ortamdan gelir.",
                c =>
                {
                    int vcc = c.Pin("VCC"), gnd = c.Pin("GND");
                    c.Add(new Resistor(c.RefDes, vcc, gnd, 3.3 / Math.Max(1e-6, c.Num("isupply", 0.7e-3))));
                    double pull = c.Num("pullup", 10e3);
                    foreach (var pin in new[] { "SCL", "SDA", "CSB", "SDO" }) c.Add(new Resistor(c.Sub("R" + pin), c.Pin(pin), vcc, pull));
                },
                P("model", "Model", "GY-BMP280"), P("address", "I²C adresi", "0x76", "", "0x76", "0x77"),
                P("isupply", "Besleme akımı", "0.7m", "A"), P("pullup", "Pull-up direnci", "10k", "Ω"),
                P("pinmap", "Pin eşleme", "VCC:1,GND:2,SCL:3,SDA:4,CSB:5,SDO:6"));
            baro.Pin("VCC", "1", -5, -5).Pin("GND", "2", -5, -3).Pin("SCL", "3", -5, -1).Pin("SDA", "4", -5, 1)
                .Pin("CSB", "5", -5, 3).Pin("SDO", "6", -5, 5).Size(4, 6);
            Preset(lib, "gy-bmp280", "GY-BMP280 Basınç Modülü", "bmp280", "300–1100 hPa, ±1 Pa çözünürlük, I²C 0x76 veya SPI");

            // [neopixel] WS2812B strip: 5 V RGB LEDs on one data line (GRB words, 800 kHz); ≈1 mA an LED, up to 60 mA at full white.
            var strip = Part(lib, "ws2812-strip", "WS2812B Adreslenebilir LED Şerit", "LED", "HDR-1x4",
                "Tek veri hattıyla sürülen 5 V RGB LED zinciri (WS2812B / NeoPixel). Her LED kendisine ulaşan ilk 24 bitlik GRB sözcüğünü alır, gerisini DOUT'tan sonrakine geçirir. LED başına ≈1 mA, tam beyazda 60 mA'ya kadar.",
                c =>
                {
                    int vdd = c.Pin("VDD"), gnd = c.Pin("GND");
                    int count = (int)Math.Max(1, Math.Min(1024, c.Num("count", 8)));
                    c.Add(new Firmware.Devices.Ws2812Load(c.RefDes, vdd, gnd, c.Pin("DIN"), count));
                    c.Add(new Resistor(c.Sub("RDOUT"), c.Pin("DOUT"), gnd, 1e9));
                },
                P("model", "Model", "WS2812B"), P("count", "LED sayısı", "8", ""),
                P("pinmap", "Pin eşleme", "VDD:1,DIN:2,GND:3,DOUT:4"));
            strip.Category = LedCategory;
            strip.SymbolVariant = "LEDSTRIP";   // the schematic draws the LEDs in their live colours
            strip.Pin("VDD", "1", -5, -3).Pin("DIN", "2", -5, -1).Pin("GND", "3", -5, 1).Pin("DOUT", "4", 5, -1).Size(4, 4);
            Preset(lib, "ws2812-8", "WS2812B 8 LED Şerit (NeoPixel)", "ws2812-strip", "8 adreslenebilir RGB LED, 5 V, tek veri hattı");
            // [d8-8] MCP2515 CAN module: the controller, its 8 MHz crystal and a TJA1050 transceiver (5 V), J1 the 120 Ω terminator.
            var can = Part(lib, "mcp2515-module", "MCP2515 CAN Modülü (SPI)", "U", "HDR-1x9-MCP2515",
                "Microchip MCP2515 bağımsız CAN denetleyicisi ve TJA1050 alıcı-vericisi. SPI (mod 0,0 / 1,1) 10 MHz'e kadar; CANH ve CANL öbür düğümlerle aynı hatta. Etkin bir kesme bekledikçe INT alçaktır.",
                c =>
                {
                    int vcc = c.Pin("VCC"), gnd = c.Pin("GND");
                    c.Add(new Resistor(c.RefDes, vcc, gnd, 5.0 / Math.Max(1e-5, c.Num("isupply", 10e-3))));
                    foreach (var pin in new[] { "CS", "SO", "SI", "SCK" }) c.Add(new Resistor(c.Sub("R" + pin), c.Pin(pin), gnd, 1e9));
                    // [kesme-ucu] INT, active low: 0.6 V at 1.6 mA at the most (DS20001801J, table 13-1)
                    Firmware.SignalLines.Lay(c, "INT", vcc, gnd, idlesHigh: true, 0.6 / 1.6e-3, regulated: false);
                    int h = c.Pin("CANH"), l = c.Pin("CANL");
                    // the recessive bus: both lines at VCC/2 through the transceiver's input resistance
                    c.Add(new Resistor(c.Sub("RH"), h, gnd, 25e3));
                    c.Add(new Resistor(c.Sub("RL"), l, gnd, 25e3));
                    if (c.Text("termination") != "kapalı") c.Add(new Resistor(c.Sub("RT"), h, l, 120));
                },
                P("model", "Model", "MCP2515 + TJA1050"), P("crystal", "Kristal", "8 MHz", "", "8 MHz", "16 MHz"),
                P("termination", "120 Ω sonlandırma (J1)", "açık", "", "açık", "kapalı"), P("isupply", "Besleme akımı", "10m", "A"),
                P("pinmap", "Pin eşleme", "INT:1,SCK:2,SI:3,SO:4,CS:5,GND:6,VCC:7,CANH:8,CANL:9"));
            can.Pin("VCC", "7", -6, -7).Pin("GND", "6", -6, -5).Pin("CS", "5", -6, -3).Pin("SO", "4", -6, -1).Pin("SI", "3", -6, 1)
               .Pin("SCK", "2", -6, 3).Pin("INT", "1", -6, 5).Pin("CANH", "8", 6, -1).Pin("CANL", "9", 6, 1).Size(5, 8);
            // [d8-8] SN65HVD230 CAN transceiver module (3.3 V) for the ESP32's own CAN controller (TWAI): CTX from its TX pin, CRX to its RX.
            var xcvr = Part(lib, "can-transceiver", "SN65HVD230 CAN Alıcı-Verici Modülü", "U", "HDR-1x6-SN65HVD230",
                "Texas Instruments SN65HVD230 3,3 V CAN alıcı-vericisi. ESP32'nin TWAI denetleyicisini hatta bağlar: CTX kartın TX pinine, CRX RX pinine; CANH ve CANL öbür düğümlerle aynı hatta.",
                c =>
                {
                    int vcc = c.Pin("3V3"), gnd = c.Pin("GND");
                    c.Add(new Resistor(c.RefDes, vcc, gnd, 3.3 / Math.Max(1e-5, c.Num("isupply", 10e-3))));
                    c.Add(new Resistor(c.Sub("RCTX"), c.Pin("CTX"), gnd, 1e9));
                    c.Add(new Resistor(c.Sub("RCRX"), c.Pin("CRX"), vcc, 10e3));   // the receiver's output idles recessive (high)
                    int h = c.Pin("CANH"), l = c.Pin("CANL");
                    c.Add(new Resistor(c.Sub("RH"), h, gnd, 25e3));
                    c.Add(new Resistor(c.Sub("RL"), l, gnd, 25e3));
                    if (c.Text("termination") != "kapalı") c.Add(new Resistor(c.Sub("RT"), h, l, 120));
                },
                P("model", "Model", "SN65HVD230"), P("termination", "120 Ω sonlandırma", "açık", "", "açık", "kapalı"),
                P("isupply", "Besleme akımı", "10m", "A"), P("pinmap", "Pin eşleme", "3V3:1,GND:2,CTX:3,CRX:4,CANH:5,CANL:6"));
            xcvr.Pin("3V3", "1", -5, -5).Pin("GND", "2", -5, -3).Pin("CTX", "3", -5, -1).Pin("CRX", "4", -5, 1)
                .Pin("CANH", "5", 5, -1).Pin("CANL", "6", 5, 1).Size(4, 6);
            Preset(lib, "mcp2515-tja1050", "MCP2515 CAN Modülü (TJA1050, 8 MHz)", "mcp2515-module", "SPI ile CAN 2.0B denetleyici, 5 V alıcı-verici, 120 Ω sonlandırma");   // [d8-8]
            Preset(lib, "sn65hvd230-module", "SN65HVD230 CAN Alıcı-Verici", "can-transceiver", "3,3 V, ESP32 TWAI için; 120 Ω sonlandırma");   // [d8-8]
            Preset(lib, "mcp3008-dip", "MCP3008 ADC (DIP-16)", "mcp3008", "8 kanal 10 bit SPI ADC — Raspberry Pi / ESP32 için analog giriş çoğaltıcı");
        }

        private static PartDefinition Part(PartLibrary lib, string id, string name, string prefix, string footprint, string description,
            Action<PartBuildContext> build, params ParameterDefinition[] parameters)
        {
            var part = new PartDefinition
            {
                Id = id, Name = name, Category = Category, RefPrefix = prefix, Symbol = SymbolKind.Module, Footprint = footprint,
                ValueKey = "model", Description = description, Build = build
            };
            part.Parameters.AddRange(parameters);
            lib.Add(part);
            return part;
        }

        private static PartDefinition Pin(this PartDefinition part, string name, string pad, double x, double y)
        {
            part.Pins.Add(new PinDefinition(name, pad, x, y));
            return part;
        }

        private static PartDefinition Size(this PartDefinition part, double hw, double hh)
        {
            part.HalfWidth = hw;
            part.HalfHeight = hh;
            return part;
        }

        private static ParameterDefinition P(string key, string label, string value, string unit = "", params string[] choices) =>
            new ParameterDefinition(key, label, value, unit, choices.Length > 0 ? choices : null);

        private static void Preset(PartLibrary lib, string id, string name, string partId, string description) =>
            lib.AddPreset(new PartPreset(id, name, partId, Category, description, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)));
    }
}
