using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [olu-deger] A value a part offers does something: changed, it changes the part's model in the circuit, or it is one that the
    /// world, the firmware, the tolerances or the drawing reads. An inductor's rated current and a Peltier module's Qmax did nothing.
    /// </summary>
    public class DeclaredValuesTests
    {
        private static readonly PartLibrary Lib = SpiceExportTests.Library;
        private readonly ITestOutputHelper _out;

        public DeclaredValuesTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// What is read outside the circuit's model, by part: by the world (a body's size, what it moves, what a sensor sees), by the model a
        /// board's program talks to (an address, a frame's size), by the tolerance runs. A new value belongs here only once something reads it.
        /// </summary>
        private static readonly Dictionary<string, string> ReadElsewhere = new Dictionary<string, string>
        {
            ["adxl375"] = "address noise",
            ["battery"] = "usbplugged",
            ["bmp280"] = "address",
            ["camera"] = "framesize format fov k1 k2 fps quality host noise",
            ["compressor"] = "tank fad on off start motor_w",
            ["conveyor"] = "length width height speed running stopper feed feed_period box box_mass opening opening_w",
            ["darlington"] = "hfespread",
            ["door-switch"] = "reach pretravel",
            ["electromagnet"] = "hold",
            ["esp32-devkit-v1"] = "mode",
            ["esp32-devkitc"] = "mode",
            ["fan"] = "airflow body",
            ["gps"] = "rate start baud",
            ["hc-05"] = "name baud format role pin cmode bind",
            ["heater"] = "body",
            ["hmc5883l"] = "address hardiron",
            ["hydraulic-cylinder"] = "bore rod stroke flow unit supply",
            ["hydraulic-unit"] = "displacement rpm relief tank",
            ["lcd-i2c"] = "columns rows address backlight",
            ["led"] = "vftol",
            ["led-power"] = "color lumens",
            ["led-rgb"] = "lumens",
            ["led-strip"] = "color lumens",
            ["lidar"] = "scanrate azimuth",
            ["light-curtain"] = "width height beams",
            ["limit-switch"] = "pretravel reach",
            ["mcp2515-module"] = "crystal",
            ["modbus-io"] = "unit bus port bind baud format",
            ["mpu6050"] = "address",
            ["ms5611"] = "address noise",
            ["ms5837"] = "noise",
            ["nmos"] = "vthspread",
            ["npn"] = "hfespread",
            ["oled-ssd1306"] = "height address color",
            ["opamp"] = "vosmax",
            ["photo-sensor"] = "mode range logic response",
            ["plc"] = "language cycle step_var modbus modbus_port opcua opcua_port opcua_security opcua_users opcua_clients bind",
            ["pmos"] = "vthspread",
            ["pneumatic-cylinder"] = "bore stroke rod supply flow speed plate action spring0 spring1 air",
            ["pnp"] = "hfespread",
            ["pump"] = "flow head hose.d",
            ["qtr-8a"] = "seed",
            ["qtr-8rc"] = "seed",
            ["robot-arm"] = "q0 autostart loop profile override safety_restart pathcheck",
            ["rotary-actuator"] = "bore angle pinion supply flow speed air",
            ["servo"] = "lead",
            ["solenoid-valve"] = "normally",
            ["stepper"] = "length"
        };

        /// <summary>Read the same for every part: its name, its drawing, how its value scatters.</summary>
        private static readonly HashSet<string> OfEveryPart = new HashSet<string> { "model", "footprint", "pinout", "pinmap", "tolerance", "variant", "pn", "url" };

        [Fact]
        public void EveryValueAPartOffersDoesSomething()
        {
            var dead = new List<string>();
            foreach (var def in Lib.Presets.Select(p => p.PartId).Distinct().OrderBy(id => id, StringComparer.Ordinal).Select(id => Lib.Get(id)))
            {
                if (def.Build == null || def.Symbol is SymbolKind.Ground or SymbolKind.PowerRail) continue;
                ReadElsewhere.TryGetValue(def.Id, out var elsewhere);
                var known = new HashSet<string>((elsewhere ?? string.Empty).Split(' '));
                foreach (var p in def.Parameters)
                {
                    if (OfEveryPart.Contains(p.Key) || p.Choices is { Length: 1 }) continue;   // one choice is a label
                    bool does = Lib.Presets.Where(x => x.PartId == def.Id).Any(x => Others(p).Any(o => Built(def, x.Id, p.Key, o, p.ShownWith) != Built(def, x.Id, null, null, p.ShownWith)));
                    if (!does && !known.Contains(p.Key)) dead.Add(def.Id + "." + p.Key);
                    if (does && known.Contains(p.Key)) dead.Add(def.Id + "." + p.Key + " (its circuit reads it: take it off the list)");
                }

                foreach (var k in known) if (k.Length > 0 && def.Parameters.All(p => p.Key != k)) dead.Add(def.Id + "." + k + " (not offered any more)");
            }

            foreach (var g in dead.GroupBy(d => d.Split('.')[0])) _out.WriteLine($"[\"{g.Key}\"] = \"{string.Join(" ", g.Select(d => d.Substring(g.Key.Length + 1)))}\",");
            Assert.Empty(dead);
        }

        /// <summary>Other values it may have.</summary>
        private static IEnumerable<string> Others(ParameterDefinition p)
        {
            if (p.Choices is { Length: > 1 }) return p.Choices.Where(c => c != p.DefaultValue);
            if (p.DefaultValue is "true" or "false") return new[] { p.DefaultValue == "true" ? "false" : "true" };
            double v = SiValue.Parse(p.DefaultValue, double.NaN);
            if (double.IsNaN(v)) return new[] { "1", "x", string.Join("x", p.DefaultValue.Split('x').Select(_ => "37")) }.Where(o => PartValues.Read(p, o) != null);   // a size, "160x120x100"
            return (v == 0 ? new[] { 1.0, 0.01 } : new[] { v * 0.5, v * 1.7 }).Select(x => x.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>All that the part's devices say about themselves once built.</summary>
        private static string Built(PartDefinition def, string preset, string? key, string? value, string[]? with)
        {
            var sch = SpiceExportTests.Circuit("t", (preset, "", string.Join(" ", def.Pins.Select(p => p.Name + "_"))));
            var part = sch.Parts.Single(p => p.PresetId == preset);
            foreach (string on in with ?? Array.Empty<string>()) part.Parameters[on] = "100";
            if (key != null) part.Parameters[key] = value!;
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var text = new StringBuilder(string.Join("|", compiled.Warnings));
            foreach (var d in compiled.Circuit.Devices.ToList()) d.Setup(compiled.Circuit);   // some add devices of their own
            foreach (var d in compiled.Circuit.Devices) Tell(d, text, 0);

            return text.ToString();
        }

        private static void Tell(object o, StringBuilder text, int depth)
        {
            text.Append(o.GetType().Name).Append('{');
            for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(f => f.Name, StringComparer.Ordinal))
                {
                    object? v = f.GetValue(o);
                    if (v == null || v is Delegate) continue;
                    if (v is string or bool or Enum || v.GetType().IsPrimitive) text.Append(f.Name).Append('=').Append(Convert.ToString(v, CultureInfo.InvariantCulture)).Append(';');
                    else if (v is double[] numbers) text.Append(f.Name).Append('=').Append(string.Join(",", numbers.Take(64).Select(n => n.ToString("R", CultureInfo.InvariantCulture)))).Append(';');
                    else if (v is Array { Rank: 1 } list)
                    {
                        text.Append(f.Name).Append('[').Append(list.Length).Append(']');
                        if (depth < 2)
                            foreach (var item in list.Cast<object?>().Where(x => x != null && x.GetType().Assembly == typeof(AnalogDevice).Assembly && x is not AnalogCircuit).Take(8)) Tell(item!, text, depth + 1);
                    }
                    else if (depth < 3 && v.GetType().Assembly == typeof(AnalogDevice).Assembly && v is not AnalogCircuit) Tell(v, text, depth + 1);
                }

            text.Append('}');
        }
    }
}
