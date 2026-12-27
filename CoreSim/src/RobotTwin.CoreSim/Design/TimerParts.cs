using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>[zamanlayici-555] The 555 timer, bipolar and CMOS, in its 8-pin DIP (<see cref="Timer555"/>).</summary>
    public static class TimerParts
    {
        public const string Id = "timer555";

        public static void Register(PartLibrary lib)
        {
            var d = new PartDefinition
            {
                Id = Id,
                Name = "555 Zamanlayıcı",
                Category = StandardParts.Analog,
                RefPrefix = "U",
                Symbol = SymbolKind.Module,
                Footprint = "DIP-8",
                ValueKey = "model",
                HalfWidth = 4,
                HalfHeight = 4,
                Description = "TRIG beslemenin 1/3'ünün altına inince çıkış yükselir, THRES 2/3'ünü geçince alçalır; çıkış alçakken DISCH toprağa bağlanır. RESET 0,7 V'un altındayken çıkış hep alçaktır. İki direnç ve bir kondansatörle salınır: T = 0,693·(RA + 2·RB)·C.",
                Build = c => c.Add(new Timer555(c.RefDes, c.Pin("VCC"), c.Pin("GND"), c.Pin("TRIG"), c.Pin("OUT"), c.Pin("RESET"), c.Pin("CONT"), c.Pin("THRES"), c.Pin("DISCH"),
                    string.Equals(c.Text("type"), "cmos", StringComparison.OrdinalIgnoreCase)))
            };
            d.Parameters.Add(new ParameterDefinition("model", "Model", "NE555", ""));
            d.Parameters.Add(new ParameterDefinition("type", "Tür", "bipolar", "", new[] { "bipolar", "cmos" }));
            foreach (var (name, pad, x, y) in new[]
                     {
                         ("DISCH", "7", -5, -3), ("THRES", "6", -5, -1), ("TRIG", "2", -5, 1), ("CONT", "5", -5, 3),
                         ("VCC", "8", 5, -3), ("RESET", "4", 5, -1), ("OUT", "3", 5, 1), ("GND", "1", 5, 3)
                     })
                d.Pins.Add(new PinDefinition(name, pad, x, y));
            lib.Add(d);
            Preset(lib, "ne555", "NE555 Zamanlayıcı", "4,5–16 V, çıkışı 200 mA; 100 kHz'e kadar", "NE555", "bipolar");
            Preset(lib, "tlc555", "TLC555 Zamanlayıcı (CMOS)", "2–15 V, 0,2 mA çeker, çıkışı raydan raya; 2 MHz'e kadar", "TLC555", "cmos");
        }

        private static void Preset(PartLibrary lib, string id, string name, string description, string model, string type) =>
            lib.AddPreset(new PartPreset(id, name, Id, StandardParts.Analog, description, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["model"] = model, ["type"] = type }));
    }
}
