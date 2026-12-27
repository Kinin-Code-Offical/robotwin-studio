using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [model-cekirdek] Parametric 3D models of electronic components, boards, modules and electromechanical parts, sized from
    /// datasheet dimensions in millimetres; the app and a run without a window draw the same ones.
    /// <para>
    /// Model frame: millimetres, right-handed, +Z up. The origin is the part's footprint origin on the board surface (z = 0); a
    /// footprint pad at layout position (x, y) — layout Y points down the board — sits at (x, −y, 0), and through-hole leads go
    /// down through a 1.6 mm board to z ≈ −2.9. Off-board devices built standalone (servo, DC motor, battery, lamp, supply) are
    /// the device itself with the centre of its base at the origin.
    /// </para>
    /// Models are kept per key and shared.
    /// </summary>
    public static class PartModels
    {
        /// <summary>Board thickness the through-hole leads are sized for.</summary>
        public const double BoardThickness = 1.6;

        /// <summary>Z of through-hole lead ends below the board surface.</summary>
        public const double LeadTail = -2.9;

        private static readonly Dictionary<string, PartModel> Cache = new Dictionary<string, PartModel>();
        private static readonly object Gate = new object();

        // A new or replaced model of the user's must not be served from the kept ones.
        static PartModels() => PartModels3D.Changed += (_, _) => ClearCache();

        /// <summary>A part standing on its own: off-board devices (servo, motor, battery …) are the device itself.</summary>
        public static PartModel Of(PartDefinition def, IReadOnlyDictionary<string, string> parameters, bool standalone = true)
        {
            var fpId = def.ResolveFootprint(parameters);
            return Of(new ModelRequest(def, parameters, FootprintLibrary.Get(fpId), fpId, ValueOf(def, parameters), def.RefPrefix + "?", standalone));
        }

        /// <summary>[bas-isik] A part's model frame in its board's frame (centred, z = 0 at the bottom face), millimetres.</summary>
        public static Matrix3D Placement(BoardComponent comp, double w, double h, double t)
        {
            var o = comp.ToBoard(0, 0);
            var ex = comp.ToBoard(1, 0);
            var ey = comp.ToBoard(0, 1);
            bool bottom = comp.Side == CopperLayer.Bottom;
            // (a footprint's y runs down the board, a model's up)
            return Mx.S(1, -1, 1) * new Matrix3D(ex.X - o.X, o.Y - ex.Y, 0, 0, ey.X - o.X, o.Y - ey.Y, 0, 0, 0, 0, bottom ? -1 : 1, 0, o.X - w / 2, h / 2 - o.Y, bottom ? 0 : t, 1);
        }

        /// <summary>A part as mounted on a board's footprint (the footprint decides where its leads stand; off-board devices show their wires or plug).</summary>
        public static PartModel OnBoard(Footprint footprint, PartDefinition? def, IReadOnlyDictionary<string, string>? parameters, string value, string refDes) =>
            Of(new ModelRequest(def, parameters ?? new Dictionary<string, string>(), footprint, footprint.Id, value, refDes, false));

        /// <summary>Number of models kept (diagnostics).</summary>
        public static int Kept
        {
            get
            {
                lock (Gate) return Cache.Count;
            }
        }

        public static void ClearCache()
        {
            lock (Gate) Cache.Clear();
        }

        public static PartModel Of(ModelRequest req)
        {
            string key = req.Key;
            lock (Gate)
            {
                if (Cache.TryGetValue(key, out var t)) return t;
            }

            var b = new PartBuilder();
            try
            {
                if (req.Custom != null) req.Custom(b);
                else Generate(b, req);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                b = new PartBuilder();
                Gen.Fallback(b, req);
            }

            if (req.Fp != null) Gen.DefaultAnchors(b, req);
            var model = b.Build();
            lock (Gate)
            {
                if (Cache.TryGetValue(key, out var existing)) return existing;
                Cache[key] = model;
                if (Cache.Count > 4000) Cache.Clear();
            }

            return model;
        }

        public static string ValueOf(PartDefinition def, IReadOnlyDictionary<string, string> p) =>
            !string.IsNullOrEmpty(def.ValueKey) && p.TryGetValue(def.ValueKey, out var v) ? v : def.Name;

        private static void Generate(PartBuilder b, ModelRequest r)
        {
            // A model the user attached to the part wins.
            if (TryCustom(b, r)) return;
            if (Gen.TryLightModel(b, r)) return;   // [objs] RGB / power LED, LED strip (GenReadyParts.cs)

            string id = r.Id;
            string fp = r.FpId;

            if (r.Standalone)
            {
                if (Gen.TryCell(b, r)) return;   // [hucre-model] a robot cell's machines, fences and pallets (GenCell.cs)
                if (Gen.TryActuator(b, r)) return;   // [eyleyici-model] fans, heaters, pumps, valves, magnets, coils, ESCs (GenActuators.cs)
                if (Gen.TryDevice(b, r)) return;   // [modul-model] supplies, breakers, a fuse box, a hot wire, an igniter (GenBusModules.cs)
                if (Gen.TryDriver(b, r)) return;   // [govde-tek] steppers, their drivers, regulator modules, a meter, supply posts (GenDrivers.cs)
                if (Gen.TrySensing(b, r)) return;   // [bas-isik] line sensors, cameras, LiDARs, GPS, compass, encoder motors (GenSensing.cs)
                if (Gen.TryRadioGear(b, r)) return;   // [bas-isik] controller, laptop, server, router, beacon, remote, addressable strip (GenRadioGear.cs)
                switch (id)
                {
                    case "servo": Gen.Servo(b, r); return;
                    case "dc-motor": Gen.Motor(b, r); return;
                    case "battery": Gen.Battery(b, r); return;
                    case "lamp": Gen.Lamp(b, r); return;
                    case "dc-source":
                    case "signal-generator":
                    case "current-source":
                    case "ammeter":
                    case "voltmeter":
                        Gen.Instrument(b, r);
                        return;
                }

                if (r.Fp == null)
                {
                    Gen.Fallback(b, r);
                    return;
                }
            }

            if (r.Fp == null) return;

            // Boards and modules, aligned to their footprint pads.
            if (fp.StartsWith("HDR", StringComparison.Ordinal) && Gen.TryBreakout(b, r)) return;   // [modul-model]
            if (Gen.TryBridge(b, r)) return;   // [cift-kopru] the L298N and TB6612FNG boards (GenBridges.cs)
            if (Gen.TryDriverOnBoard(b, r)) return;   // [surucu-ayak]
            switch (id)
            {
                case "arduino-uno" when fp.StartsWith("ARDUINO-UNO", StringComparison.Ordinal): Gen.ArduinoUno(b, r); return;
                case "arduino-nano" when fp.StartsWith("ARDUINO-NANO", StringComparison.Ordinal): Gen.ArduinoNano(b, r); return;
                case Esp32Parts.DevKitCId when fp.StartsWith("ESP32", StringComparison.Ordinal):
                case Esp32Parts.DevKitV1Id when fp.StartsWith("ESP32", StringComparison.Ordinal):
                    Gen.Esp32(b, r);
                    return;
                case "hc-sr04" when fp.StartsWith("HDR", StringComparison.Ordinal): Gen.HcSr04(b, r); return;
                case "oled-ssd1306" when fp.StartsWith("HDR", StringComparison.Ordinal): Gen.Oled(b, r); return;
                case "lcd-i2c" when fp.StartsWith("HDR", StringComparison.Ordinal): Gen.Lcd(b, r); return;
                case "mpu6050" when fp.StartsWith("HDR", StringComparison.Ordinal): Gen.Gy521(b, r); return;
                case "motor-driver" when fp.StartsWith("HDR", StringComparison.Ordinal): Gen.MotorDriver(b, r); return;
                case "flight-controller" when fp.StartsWith("HDR", StringComparison.Ordinal): Gen.FlightController(b, r); return;
                case "sensor-module" when fp.StartsWith("HDR", StringComparison.Ordinal): Gen.SensorModule(b, r); return;
                case "servo" when fp.StartsWith("HDR", StringComparison.Ordinal): Gen.ServoPlug(b, r); return;
            }

            string family = Family(fp, id);
            switch (family)
            {
                case "AXIAL": Gen.Axial(b, r); return;
                case "DIODE": Gen.AxialDiode(b, r); return;
                case "CP": Gen.Electrolytic(b, r); return;
                case "DRUM": Gen.Drum(b, r); return;   // [makara-govde]
                case "RADIAL": Gen.Radial(b, r); return;
                case "LED": Gen.Led(b, r); return;
                case "CHIP": Gen.Chip(b, r); return;
                case "TO92": Gen.To92(b, r); return;
                case "TO220": Gen.To220(b, r); return;
                case "TO126": Gen.To126(b, r); return;
                case "SOT23": Gen.Sot23(b, r); return;
                case "SOT223": Gen.Sot223(b, r); return;
                case "DIP": Gen.Dip(b, r); return;
                case "SOIC": Gen.Soic(b, r); return;
                case "HDR": Gen.Header(b, r, female: false); return;
                case "SOCKET": Gen.Header(b, r, female: true); return;
                case "TERM": Gen.Terminal(b, r); return;
                case "TACT": Gen.Tact(b, r); return;
                case "SW": Gen.Toggle(b, r); return;
                case "POT": Gen.Pot(b, r); return;
                case "TRIM": Gen.Trimmer(b, r); return;
                case "RELAY": Gen.Relay(b, r); return;
                case "BUZZER": Gen.Buzzer(b, r); return;
                case "XTAL": Gen.Crystal(b, r); return;
                case "WIRE": Gen.Wires(b, r); return;
                case "UNO": Gen.ArduinoUno(b, r); return;
                case "NANO": Gen.ArduinoNano(b, r); return;
                case "ESP32": Gen.Esp32(b, r); return;
            }

            Gen.Fallback(b, r);
        }

        /// <summary>Package family from a footprint id (built-in ids and common KiCad names).</summary>
        public static string Family(string fp, string partId = "")
        {
            string f = fp.ToUpperInvariant();
            bool Has(string s) => f.IndexOf(s, StringComparison.Ordinal) >= 0;
            if (f.StartsWith("AXIAL", StringComparison.Ordinal) || Has("R_AXIAL") || Has("L_AXIAL") || (Has("FUSE") && Has("AXIAL"))) return "AXIAL";
            if (f.StartsWith("DO", StringComparison.Ordinal) && (f.StartsWith("DO35", StringComparison.Ordinal) || f.StartsWith("DO41", StringComparison.Ordinal) || f.StartsWith("DO201", StringComparison.Ordinal)) || Has("DO-35") || Has("DO-41") || Has("DO-201") || Has("DO-15")) return "DIODE";
            if (f.StartsWith("CP-", StringComparison.Ordinal) || Has("CP_RADIAL") || Has("CP_ELEC") && Has("RADIAL")) return "CP";
            if (f.StartsWith("IND-", StringComparison.Ordinal) || f.StartsWith("L_RADIAL", StringComparison.Ordinal)) return "DRUM";
            if (f.StartsWith("LED0805", StringComparison.Ordinal) || Has("LED_0805") || Has("LED_0603") || Has("LED_1206")) return "CHIP";
            if (f.StartsWith("LED-", StringComparison.Ordinal) || Has("LED_D5") || Has("LED_D3")) return "LED";
            if (f.StartsWith("RADIAL", StringComparison.Ordinal) || Has("C_DISC") || Has("C_RECT")) return "RADIAL";
            if (f.EndsWith("0805", StringComparison.Ordinal) || f.EndsWith("0603", StringComparison.Ordinal) || f.EndsWith("1206", StringComparison.Ordinal) ||
                Has("_0805_") || Has("_0603_") || Has("_1206_") || Has("_0402_")) return "CHIP";
            if (f.StartsWith("TO92", StringComparison.Ordinal) || Has("TO-92")) return "TO92";
            if (f.StartsWith("TO220", StringComparison.Ordinal) || Has("TO-220")) return "TO220";
            if (f.StartsWith("TO126", StringComparison.Ordinal) || Has("TO-126")) return "TO126";
            if (f.StartsWith("SOT223", StringComparison.Ordinal) || Has("SOT-223")) return "SOT223";
            if (f.StartsWith("SOT23", StringComparison.Ordinal) || Has("SOT-23")) return "SOT23";
            if (f.StartsWith("DIP", StringComparison.Ordinal) || Has("DIP-") && !Has("SW")) return "DIP";
            if (Has("SOIC") || Has("SOP-") || Has("TSSOP") || Has("SSOP") || Has("QFP")) return "SOIC";
            if (f.StartsWith("HDR", StringComparison.Ordinal) || Has("PINHEADER")) return "HDR";
            if (Has("PINSOCKET")) return "SOCKET";
            if (f.StartsWith("TERM", StringComparison.Ordinal) || Has("TERMINALBLOCK")) return "TERM";
            if (f.StartsWith("TACT", StringComparison.Ordinal) || Has("SW_PUSH") || Has("SW_TACTILE")) return "TACT";
            if (f.StartsWith("SW-", StringComparison.Ordinal) || Has("SW_TOGGLE") || Has("SW_SLIDE")) return "SW";
            if (f.StartsWith("POT", StringComparison.Ordinal) || Has("POTENTIOMETER") && !Has("3296")) return "POT";
            if (f.StartsWith("TRIM", StringComparison.Ordinal) || Has("3296")) return "TRIM";
            if (f.StartsWith("RELAY", StringComparison.Ordinal) || Has("RELAY")) return "RELAY";
            if (f.StartsWith("BUZZER", StringComparison.Ordinal) || Has("BUZZER")) return "BUZZER";
            if (f.StartsWith("HC49", StringComparison.Ordinal) || f.StartsWith("XTAL", StringComparison.Ordinal) || Has("CRYSTAL_HC49") || Has("CRYSTAL")) return "XTAL";
            if (f.StartsWith("WIRE", StringComparison.Ordinal)) return "WIRE";
            if (f.StartsWith("ARDUINO-UNO", StringComparison.Ordinal) || Has("ARDUINO_UNO")) return "UNO";
            if (f.StartsWith("ARDUINO-NANO", StringComparison.Ordinal) || Has("ARDUINO_NANO")) return "NANO";
            if (f.StartsWith("ESP32", StringComparison.Ordinal)) return "ESP32";
            return string.Empty;
        }

        /// <summary>The mesh the user attached to the part (STL, OBJ, PLY, WRL).</summary>
        private static bool TryCustom(PartBuilder b, ModelRequest r)
        {
            var model = PartModels3D.For(r.P);
            if (model == null) return false;
            MeshModel mesh;
            try
            {
                mesh = MeshModel.FromEmbedded(model.Mesh);
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidDataException)
            {
                return false;
            }

            var m = Mx.S(model.Scale <= 0 ? 1000 : model.Scale * 1000) * Mx.Rx(model.RotationX) * Mx.Ry(model.RotationY) * Mx.Rz(model.RotationZ) *
                    Mx.T(model.OffsetX, model.OffsetY, model.OffsetZ);
            // Undo the builder's layout-Y flip: the mesh is already in the right-handed model frame.
            using (b.At(m * Mx.S(1, -1, 1)))
            {
                var fallback = Color.Parse(model.Color) ?? Color.FromRgb(0xB4, 0xB4, 0xB4);
                bool colours = mesh.TriangleColors != null || mesh.VertexColors != null || mesh.Groups.Count > 0;
                var byColour = new Dictionary<uint, MeshBuilder>();
                for (int t = 0; t < mesh.TriangleCount; t++)
                {
                    var c = colours ? mesh.ColorOf(t) : new MeshColor(fallback.R, fallback.G, fallback.B);
                    uint key = c.ToArgb();
                    if (!byColour.TryGetValue(key, out var mb))
                    {
                        var col = Color.FromArgb(c.A, c.R, c.G, c.B);
                        byColour[key] = mb = c.A < 250 ? b[Mat.Clear(col, 0.4)] : b[Mat.Plastic(col, 0.25, 25)];
                    }

                    var (p0, p1, p2) = mesh.Triangle(t);
                    mb.Triangle(new Point3D(p0.X, p0.Y, p0.Z), new Point3D(p1.X, p1.Y, p1.Z), new Point3D(p2.X, p2.Y, p2.Z));
                }
            }

            return true;
        }
    }

    /// <summary>Everything a model generator needs to know about the part.</summary>
    public sealed class ModelRequest
    {
        private static readonly IReadOnlyDictionary<string, string> NoParameters = new Dictionary<string, string>();

        public ModelRequest(PartDefinition? def, IReadOnlyDictionary<string, string> p, Footprint? fp, string fpId, string value, string refDes, bool standalone)
        {
            Def = def;
            P = p ?? NoParameters;
            Fp = fp;
            FpId = (fpId ?? string.Empty).ToUpperInvariant();
            Value = value ?? string.Empty;
            RefDes = refDes ?? string.Empty;
            Standalone = standalone;
            Key = MakeKey();
        }

        /// <summary>Request for a non-catalog model (wheel, propeller) with its own generator.</summary>
        public ModelRequest(string kind, string args, Action<PartBuilder> custom)
        {
            P = NoParameters;
            FpId = string.Empty;
            Value = string.Empty;
            RefDes = string.Empty;
            Custom = custom;
            Key = "X|" + kind + "|" + args;
        }

        public PartDefinition? Def { get; }
        public IReadOnlyDictionary<string, string> P { get; }
        public Footprint? Fp { get; }
        public string FpId { get; }
        public string Value { get; }
        public string RefDes { get; }
        public bool Standalone { get; }
        public Action<PartBuilder>? Custom { get; }
        public string Key { get; }

        public string Id => Def?.Id ?? string.Empty;
        public SymbolKind? Symbol => Def?.Symbol;

        public string Text(string key, string fallback = "") => P.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

        public double Num(string key, double fallback) => P.TryGetValue(key, out var v) && SiValue.TryParse(v, out var d) ? d : fallback;

        /// <summary>Part number / model text ("LM358", "2N2222A", "SG90").</summary>
        public string Model => Text("model", Def?.Name ?? Value);

        public bool ModelHas(string s) => Model.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;

        public IReadOnlyList<Pad> Pads => Fp?.Pads ?? (IReadOnlyList<Pad>)Array.Empty<Pad>();

        public Pad? Pad(string name) => Fp?.FindPad(name);

        /// <summary>Pad of a named pin (honours pinmap/pinout).</summary>
        public Pad? PinPad(string pin)
        {
            var d = Def?.FindPin(pin);
            return d == null ? null : Fp?.FindPad(Def!.ResolvePad(d, P));
        }

        private string MakeKey()
        {
            var sb = new StringBuilder();
            bool cell = CellParts.IsCellPart(Def?.Id);
            sb.Append(Standalone ? 'S' : 'B').Append('|').Append(Def?.Id).Append('|').Append(FpId).Append('|').Append(Value).Append('|');
            foreach (var kv in P.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (kv.Key == "position" || kv.Key == "closed" || kv.Key == "soc" || kv.Key == "load") continue;
                if (cell && kv.Key != PartModels3D.ParameterKey && !Gen.ShapesCell(kv.Key)) continue;   // (a PLC's program changes nothing of its looks)
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append(';');
            }

            if (Fp != null)
            {
                sb.Append('|').Append(Fp.Pads.Count).Append(',').Append(Fp.CourtyardMinX.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                    .Append(Fp.CourtyardMaxX.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(Fp.CourtyardMinY.ToString("0.##", CultureInfo.InvariantCulture))
                    .Append(',').Append(Fp.CourtyardMaxY.ToString("0.##", CultureInfo.InvariantCulture));
                if (PartModels.Family(FpId, Id).Length == 0) sb.Append('|').Append(RefDes);
            }

            return sb.ToString();
        }
    }
}
