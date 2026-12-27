using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [modul-model] The breakout boards that were drawn as a bare pin header (barometers, the high-g accelerometer, HC-05, the
    /// two CAN boards, DRV8833), and the wired things that were a small connector (the depth sensor in its bolt, bench supplies,
    /// a circuit breaker, a residual-current device, a fuse box, a hot wire, an igniter, the fault boxes), at their makers' sizes.
    /// </summary>
    public static partial class Gen
    {
        // ================================================================== breakout boards on a header

        /// <summary>A breakout board on its own header; false for a part that is not one of them.</summary>
        internal static bool TryBreakout(PartBuilder b, ModelRequest r)
        {
            if (r.Id is not ("bmp280" or "ms5611" or "adxl375" or "hc-05" or "can-transceiver" or "mcp2515-module" or "drv8833")) return false;
            using (ModuleFrame(b, r, out var pins, out double yc))
            {
                double top = ModZ + 1.6;
                var names = PinNames(r, pins);
                // Beside a board, the CAN pair of an MCP2515 board leaves through its screw terminal, not through its header.
                var bus = r.Id == "mcp2515-module" && r.Standalone
                    ? names.Select((n, i) => (n, i)).Where(x => x.n.StartsWith("CAN", StringComparison.OrdinalIgnoreCase)).Select(x => x.i).ToList() : new List<int>();
                var row = pins.Where((_, i) => !bus.Contains(i)).ToList();
                var rowNames = names.Where((_, i) => !bus.Contains(i)).ToList();
                ModulePins(b, row);
                switch (r.Id)
                {
                    case "bmp280": PressureBoard(b, row, rowNames, yc, top, 11.5, 15.0, 0x4C2F86u, "BMP280", 2.0, 2.5, 0.95); break;
                    case "ms5611": PressureBoard(b, row, rowNames, yc, top, 13.0, 19.0, 0x1F55A8u, "GY-63", 5.0, 3.0, 1.0); break;
                    case "adxl375": HighG(b, row, rowNames, yc, top); break;
                    case "hc-05": BluetoothBoard(b, row, rowNames, yc, top); break;
                    case "can-transceiver": CanTransceiver(b, row, rowNames, yc, top); break;
                    case "mcp2515-module": CanController(b, row, rowNames, yc, top, bus.Select(i => (pins[i].Name, names[i])).ToList()); break;
                    default: DualBridge(b, row, rowNames, yc, top); break;
                }

                foreach (var (name, y) in row) b.Anchor(name, P(0, y, Tail), V(0, 0, -1));
            }

            return true;
        }

        private static void PressureBoard(PartBuilder b, List<(string Name, double Y)> pins, IReadOnlyList<string> names, double yc, double top, double depth, double wide, uint mask,
            string title, double sx, double sy, double sh)
        {
            double x0 = -1.8, x1 = x0 + depth, sensor = x1 - 3.4;
            Pcb(b, x0, yc - wide / 2, x1, yc + wide / 2, ModZ, mask, Keyed(title, names), dc =>
            {
                PinLabels(dc, pins, names, 2.2, 0.8);
                SilkText(dc, title, x1 - 3.0, yc + wide / 2 - 1.1, 1.0, true, 0, true);
                MountHole(dc, x1 - 2.0, yc - wide / 2 + 2.2, 2.2);
            }, 1.6, 0.5);
            // the sensor's metal lid with its vent
            b.MetalBody(0xC9CCD2u, 0.85).Tapered(sensor, yc, top + 0.02, sx, sy, sh, 0.06);
            b[Mat.Plastic(0x08080Au, 0.05)].CylinderZ(sensor + sx * 0.25, yc - sy * 0.25, top + sh, top + sh + 0.03, 0.25, 12);
            b.Heat(P(sensor, yc, top + sh));
            if (title != "BMP280") Sot23Like(b, sensor - 0.8, yc + sy / 2 + 2.2, top);   // [modul-rayi] its regulator: the six-pin GY-BMP280 has none
            SmdScatter(b, top, (sensor - 1.2, yc - sy / 2 - 1.1, 0, false), (sensor + 1.2, yc - sy / 2 - 1.1, 0, true), (x1 - 1.1, yc + sy / 2 + 2.2, 90, false));
        }

        private static void HighG(PartBuilder b, List<(string Name, double Y)> pins, IReadOnlyList<string> names, double yc, double top)
        {
            Pcb(b, -2.0, yc - 12.7, 15.8, yc + 12.7, ModZ, 0x232428u, Keyed("adxl375", names), dc =>
            {
                PinLabels(dc, pins, names, 2.4, 0.9);
                foreach (int s in new[] { -1, 1 }) MountHole(dc, 13.2, yc + s * 10.1, 2.6);
                SilkText(dc, "ADXL375", 12.8, yc, 1.4, true, -90, true);
                SilkText(dc, "±200 g", 10.6, yc + 6.8, 1.0, true, -90);
            }, 1.6, 1.4);
            b.Body(0x1A1A1Du, 0.3).Tapered(7.6, yc, top + 0.05, 3.0, 5.0, 1.0, 0.06);
            b.Heat(P(7.6, yc, top + 1));
            Sot23Like(b, 6.6, yc - 7.4, top);
            SmdScatter(b, top, (7.4, yc + 5.2, 0, true), (4.8, yc - 4.6, 90, false), (4.8, yc + 4.2, 90, false));
            SmdLed(b, 5.0, yc + 9.4, top, 0x3BD45Au, 90);
        }

        private static void BluetoothBoard(PartBuilder b, List<(string Name, double Y)> pins, IReadOnlyList<string> names, double yc, double top)
        {
            // the carrier, 37.3 × 15.5 mm, and the 27 × 13 mm radio board soldered on it by its edges
            Pcb(b, -1.8, yc - 7.75, 35.5, yc + 7.75, ModZ, 0x1E4FA0u, Keyed("zs040", names), dc =>
            {
                PinLabels(dc, pins, names, 2.6, 0.8);
                SilkText(dc, "ZS-040", 6.2, yc, 0.9, true, -90);
            }, 1.6, 0.5);
            const double x0 = 7.8, x1 = 34.8;
            double z = top + 0.05;
            Pcb(b, x0, yc - 6.5, x1, yc + 6.5, z, 0x1F6B3Au, Keyed("hc05", names), dc =>
            {
                SilkText(dc, "HC-05", x0 + 15.4, yc - 5.6, 0.9);
                // the antenna: a meander of the bare board's end
                var pen = new Pen(Gold, 0.5);
                double x = x1 - 5.2;
                for (int i = 0; i < 4; i++, x += 1.2)
                {
                    double from = i % 2 == 0 ? yc - 4.6 : yc + 4.6;
                    dc.DrawLine(pen, new Point(x, yc - 4.6), new Point(x, yc + 4.6));
                    dc.DrawLine(pen, new Point(x, -from + 2 * yc), new Point(x + 1.2, -from + 2 * yc));
                }
            }, 0.8, 0.3);
            for (int i = 0; i < 13; i++)
                foreach (int s in new[] { -1, 1 })
                    b[Mat.Solder].BoxZ(x0 + 1.6 + i * 1.5, yc + s * 6.55, top, 0.8, 0.7, 0.85);
            Quad(b, x0 + 14.6, yc, z + 0.8, 8.0, 0.95, 12, 0, "BC417", 0, true);
            Soic(b, x0 + 5.2, yc, z + 0.8, 8, 1.27, 3.9, 90, "FLASH");
            Sot23Like(b, 6.0, yc + 4.6, top);
            TactSmd(b, 6.1, yc - 4.1, top, 3.0);
            SmdLed(b, x0 + 9.2, yc - 4.6, z + 0.8, 0xE02020u);
            SmdScatter(b, z + 0.8, (x0 + 20.0, yc + 3.4, 90, true), (x0 + 20.0, yc - 3.4, 90, true));
        }

        private static void CanTransceiver(PartBuilder b, List<(string Name, double Y)> pins, IReadOnlyList<string> names, double yc, double top)
        {
            Pcb(b, -1.8, yc - 8.25, 11.4, yc + 8.25, ModZ, 0x232428u, Keyed("cjmcu230", names), dc =>
            {
                PinLabels(dc, pins, names, 2.4, 0.8);
                SilkText(dc, "CAN 3V3", 8.4, yc + 7.2, 0.9, true, 0, true);
            }, 1.6, 0.4);
            Soic(b, 6.8, yc, top, 8, 1.27, 3.9, 90, "VP230");
            b.Body(0x1A1A1Du, 0.3).BoxZ(6.8, yc, top + 1.5, 3.0, 3.2, 0.1);
            b.Heat(P(6.8, yc, top + 1.6));
            SmdScatter(b, top, (6.0, yc - 6.2, 0, false), (9.2, yc - 6.2, 0, false), (7.0, yc + 4.2, 0, true));
        }

        private static void CanController(PartBuilder b, List<(string Name, double Y)> pins, IReadOnlyList<string> names, double yc, double top, IReadOnlyList<(string Pad, string Name)> bus)
        {
            // 40 × 28 mm: the controller and its crystal, the 5 V transceiver, the bus's screw terminal at the far end
            const double x1 = 38.0;
            Pcb(b, -2.0, yc - 14, x1, yc + 14, ModZ, 0x1E4FA0u, Keyed("mcp2515", names), dc =>
            {
                PinLabels(dc, pins, names, 2.6, 0.95);
                foreach (double x in new[] { 7.2, x1 - 2.6 }) foreach (int s in new[] { -1, 1 }) MountHole(dc, x, yc + s * 11.6, 2.8);
                SilkText(dc, "CAN BUS", 27.6, yc + 11.6, 1.4, true, 0, true);
                SilkText(dc, "H", 26.4, yc - 2.54, 1.1, true, 0, true);
                SilkText(dc, "L", 26.4, yc + 2.54, 1.1, true, 0, true);
                SilkText(dc, "J1", 28.6, yc - 11.4, 0.9);
            }, 1.6, 0.6);
            Soic(b, 10.8, yc - 0.6, top, 18, 1.27, 7.5, 90, "MCP2515");
            b.Body(0x1A1A1Du, 0.3).BoxZ(10.8, yc - 0.6, top + 1.5, 5.6, 8.0, 0.8);
            b.Heat(P(10.8, yc - 0.6, top + 2.3));
            Crystal49(b, 15.8, yc + 9.8, top, 0, 11.0, 4.65, 3.6, "8.000");
            Soic(b, 21.0, yc, top, 8, 1.27, 3.9, 90, "TJA1050");
            MaleHeaderPins(b, new List<(double, double)> { (23.4, yc - 11.4), (25.94, yc - 11.4) }, top, top + 8.5, top - 1.0);
            SmdLed(b, 13.0, yc - 11.6, top, 0xE02020u);
            SmdScatter(b, top, (17.4, yc - 6.0, 90, true), (21.0, yc - 6.0, 90, false), (24.0, yc + 6.4, 90, false));
            // the terminal faces out of the board's end: its wires come in along −x
            using (b.At(Mx.Rz(-90) * Mx.T(x1 - 4.6, yc, top)))
            {
                for (int i = 0; i < 2; i++)
                {
                    double x = (i - 0.5) * 5.08;
                    using (b.At(Mx.Frame(P(x - 2.48, 0, 0), V(0, 1, 0), V(0, 0, 1), V(1, 0, 0))))
                        b[Mat.Plastic(0x1D64C8u, 0.25)].Extrude(new[] { new Point(-3.6, 0), new Point(4.0, 0), new Point(4.0, 7.4), new Point(3.0, 10.0), new Point(-3.6, 10.0) }, 0, 4.96);
                    b[Mat.Steel].CylinderZ(x, -0.3, 9.4, 10.25, 1.6, 16);
                    b[Mat.Plastic(0x0A0A0Bu, 0)].Block(x - 1.3, 4.02, 2.7, x + 1.3, 4.04, 5.5);
                }
            }

            foreach (var (pad, name) in bus)
                b.Anchor(pad, P(x1 - 0.6, yc + (name.EndsWith("H", StringComparison.OrdinalIgnoreCase) ? -2.54 : 2.54), top + 4.1), V(1, 0, 0));
        }

        private static void DualBridge(PartBuilder b, List<(string Name, double Y)> pins, IReadOnlyList<string> names, double yc, double top)
        {
            double wide = Math.Max(25.4, pins.Count * 2.54 + 1.0);
            Pcb(b, -1.8, yc - wide / 2, 16.0, yc + wide / 2, ModZ, 0x1E4FA0u, Keyed("drv8833", names), dc =>
            {
                PinLabels(dc, pins, names, 2.6, 0.85);
                SilkText(dc, "DRV8833", 13.6, yc, 1.4, true, -90, true);
                foreach (int s in new[] { -1, 1 }) MountHole(dc, 13.6, yc + s * (wide / 2 - 2.5), 2.5);
            }, 1.6, 0.8);
            Soic(b, 8.6, yc, top, 16, 0.65, 4.4, 90, "8833", 1.1);
            b.Body(0x1A1A1Du, 0.3).BoxZ(8.6, yc, top + 1.1, 3.4, 4.4, 0.1);
            b.Heat(P(8.6, yc, top + 1.2));
            SmdElectrolytic(b, 9.0, yc - wide / 2 + 5.0, top, 4.0, 5.4);
            SmdScatter(b, top, (8.6, yc + 5.0, 0, true), (6.2, yc + 7.4, 90, false), (8.6, yc + 7.4, 90, false), (11.0, yc + 7.4, 90, true));
        }

        // ================================================================== wired things

        /// <summary>A wired sensor, supply or protection device standing on its own; false for a part that is not one of them.</summary>
        internal static bool TryDevice(PartBuilder b, ModelRequest r)
        {
            switch (r.Id)
            {
                case "ms5837": DepthSensor(b, r); return true;
                case "bench-psu":
                case "acdc-psu": BenchSupplyCase(b, r); return true;
                case "mcb": DinBreaker(b, r, 17.5, new[] { ("A", 1, 0.0), ("B", -1, 0.0) }); return true;
                case "rcd": DinBreaker(b, r, 35, new[] { ("L", 1, -8.75), ("N", 1, 8.75), ("L'", -1, -8.75), ("N'", -1, 8.75) }); return true;
                case "fuse-box": BladeFuseBox(b, r); return true;
                case "bare-wire": HotWire(b, r); return true;
                case "e-match": Igniter(b, r); return true;
                case "loose-contact":
                case "line-fault": FaultBox(b, r); return true;
                default: return false;
            }
        }

        private static string PadFor(ModelRequest r, string pin)
        {
            var d = r.Def?.FindPin(pin);
            return d == null ? pin : r.Def!.ResolvePad(d, r.P);
        }

        private static void DepthSensor(PartBuilder b, ModelRequest r)
        {
            // an M10 × 1.5 bolt with the sensor in its head, 16 mm across its flats, potted wires out of its end
            const double head = 6.0, thread = 14.0, z0 = 3.0;
            var bolt = b.Body(0x24303Eu, 0.6);
            bolt.CylinderZ(0, 0, z0, z0 + thread, 4.4, 28);
            for (int i = 0; i < 9; i++) bolt.CylinderZ(0, 0, z0 + 0.4 + 1.5 * i, z0 + 1.15 + 1.5 * i, 5.0, 28);
            using (b.At(0, 0, z0 + thread))
            {
                bolt.Lathe(new[] { new Point(0, 0), new Point(9.0, 0), new Point(9.25, 0.4), new Point(9.25, 2.4), new Point(8.0, 2.4) }, 40);
                bolt.Extrude(MeshBuilder.Circle(0, 0, 8.0 / Math.Cos(Math.PI / 6), 6), 2.4, head);
                b[Mat.WhitePlastic].CylinderZ(0, 0, head, head + 0.3, 3.0, 28);
                b[Mat.Clear(0xDCE6F0u, 120, 0.9)].CylinderZ(0, 0, head + 0.3, head + 0.8, 1.6, 24);
            }

            b[Mat.Plastic(0x0E0F11u, 0.3)].CylinderZ(0, 0, 0.6, z0, 3.4, 24);   // the potting
            uint[] colours = { 0xC8282Cu, 0x1E1E22u, 0x2E9A4Au, 0xE8E8E2u };
            string[] order = { "VCC", "GND", "SCL", "SDA" };
            for (int i = 0; i < 4; i++) Wire(b, P(3.0, (i - 1.5) * 1.3, 1.6), V(1, 0, 0), 28, colours[i], 0.5, PadFor(r, order[i]));
            b.Heat(P(0, 0, z0 + thread + head));
        }

        private static void BenchSupplyCase(PartBuilder b, ModelRequest r)
        {
            // 105 × 210 × 155 mm, its front to +y (towards the viewer)
            const double w = 105, d = 210, h = 155, foot = 5, front = d / 2;
            foreach (int sx in new[] { -1, 1 }) foreach (int sy in new[] { -1, 1 }) b[Mat.Rubber].CylinderZ(sx * (w / 2 - 12), sy * (d / 2 - 16), 0, foot, 7, 20);
            b.Body(0x5B6068u, 0.25).RoundedBox(0, 0, foot, w, d - 6, h - foot, 2.5, 4);
            b[Mat.Plastic(0x24262Bu, 0.15)].Block(-w / 2, front - 4, foot, w / 2, front, h);
            for (int i = 0; i < 9; i++)
                foreach (int s in new[] { -1, 1 })
                    b[Mat.Plastic(0x101114u, 0.05)].Box(s * w / 2, -30, 45 + 9 * i, 0.4, 70, 3);

            string mode = r.Id == "acdc-psu" ? r.Text("mode", "dc").ToLowerInvariant() : "dc";
            bool off = r.Text("output", "on") == "off";
            string volts = mode == "ac" ? F(r.Num("vrms", 12), "0.0") + " V~" : F(r.Num("voltage", 12), "0.00") + " V";
            string amps = mode == "ac" ? F(r.Num("frequency", 50)) + " Hz" : F(r.Num("ilimit", 1), "0.00") + " A";
            Vector3D n = V(0, 1, 0), up = V(0, 0, 1);
            b[Mat.Plastic(0x07110Bu, 0.5)].Block(-40, front, 98, 40, front + 0.6, 142);
            FrontLabel(b, volts, P(0, front + 0.7, 130), n, up, 72, 18, off ? Color.FromRgb(0x3A, 0x4A, 0x3E) : Color.FromRgb(0x7C, 0xF2, 0x8C), true);
            FrontLabel(b, amps, P(0, front + 0.7, 109), n, up, 72, 18, off ? Color.FromRgb(0x4A, 0x3A, 0x30) : Color.FromRgb(0xFF, 0xA0, 0x4A), true);
            foreach (var (x, z, text) in new[] { (-26.0, 74.0, "V"), (4.0, 74.0, "A") })
            {
                b[Mat.Plastic(0x121317u, 0.35)].Rod(P(x, front, z), P(x, front + 14, z), 9, 28);
                b[Mat.Plastic(0xD8DADEu, 0.2)].Block(x - 0.5, front + 14, z + 2, x + 0.5, front + 14.1, z + 8.5);
                FrontLabel(b, text, P(x, front + 0.1, z - 14), n, up, 8, 6, Color.FromRgb(0xD8, 0xDA, 0xDE), true);
            }

            b[Mat.Plastic(off ? 0x5A1E1Eu : 0x2E9A4Au, 0.4)].Rod(P(34, front, 74), P(34, front + 5, 74), 5.5, 24);   // the output's key
            FrontLabel(b, "OUT", P(34, front + 0.1, 60), n, up, 12, 5, Color.FromRgb(0xD8, 0xDA, 0xDE), true);
            foreach (var (pin, x, colour, text) in new[] { ("+", 24.0, 0xC8282Cu, mode == "ac" ? "~" : "+"), ("-", -24.0, 0x1E1E22u, mode == "ac" ? "~" : "−") })
            {
                b[Mat.Plastic(colour, 0.4)].Rod(P(x, front, 30), P(x, front + 9, 30), 6.5, 24);
                b[Mat.Brass].Rod(P(x, front + 9, 30), P(x, front + 14, 30), 2.4, 16);
                FrontLabel(b, text, P(x, front + 0.1, 44), n, up, 9, 9, Color.FromRgb(0xE8, 0xEA, 0xEE), true);
                b.Anchor(PadFor(r, pin), P(x, front + 14, 30), n);
            }

            b[Mat.Plastic(0x2E9A4Au, 0.4)].Rod(P(0, front, 30), P(0, front + 9, 30), 6.5, 24);   // the case's earth post
            b[Mat.Brass].Rod(P(0, front + 9, 30), P(0, front + 14, 30), 2.4, 16);
            b.Heat(P(0, 0, h));
        }

        private static void DinBreaker(PartBuilder b, ModelRequest r, double wide, IReadOnlyList<(string Pin, int End, double X)> poles)
        {
            // a DIN 43880 case standing on its rail side: 85 mm from terminal to terminal, its front 45 mm wide and 66 mm up
            var profile = new[]
            {
                new Point(-42.5, 0), new Point(42.5, 0), new Point(42.5, 45), new Point(22.5, 45), new Point(22.5, 66), new Point(-22.5, 66), new Point(-22.5, 45), new Point(-42.5, 45)
            };
            using (b.At(Mx.Frame(P(-wide / 2 + 0.1, 0, 0), V(0, 1, 0), V(0, 0, 1), V(1, 0, 0)))) b.Body(0xE6E7E4u, 0.2).Extrude(profile, 0, wide - 0.2);
            bool closed = r.Text("closed", "true") != "false";
            using (b.At(Mx.Rx(closed ? 24 : -24) * Mx.T(0, 0, 65)))
                b[Mat.Plastic(r.Id == "rcd" ? 0x2A5FA8u : 0x1B1C1Fu, 0.3)].BoxZ(0, 0, 0, wide - 6, 6, 12);
            Color ink = Color.FromRgb(0x26, 0x28, 0x2C);
            if (r.Id == "rcd")
            {
                TopLabel(b, $"{F(r.Num("rating", 40))} A   IΔn {F(r.Num("residual", 0.03), "0.###")} A", 0, -15.5, 66.02, 30, 5, ink, 0, true);
                b[Mat.Plastic(0xE0A020u, 0.35)].BoxZ(11, 15.5, 66, 7, 6, 1.4);
                TopLabel(b, "T", 11, 15.5, 67.42, 5, 4.5, ink, 0, true);
            }
            else
            {
                TopLabel(b, r.Text("curve", "C") + F(r.Num("rating", 16)), 0, 15.5, 66.02, 14, 6, ink, 0, true);
                TopLabel(b, "230/400 V~", 0, -15.5, 66.02, 14, 3.4, ink);
            }

            foreach (var (pin, end, x) in poles)
            {
                b[Mat.Plastic(0x101114u, 0.05)].CylinderZ(x, end * 33.5, 45, 45.03, 4.2, 24);   // the screw down its well
                b[Mat.Steel].CylinderZ(x, end * 33.5, 45.03, 45.1, 3.4, 20);
                b[Mat.Plastic(0x101114u, 0.05)].Rod(P(x, end * 42.45, 22), P(x, end * 42.55, 22), 4.5, 24);
                b[Mat.Brass].Rod(P(x, end * 42.5, 22), P(x, end * 42.6, 22), 2.6, 20);
                b.Anchor(PadFor(r, pin), P(x, end * 42.6, 22), V(0, end, 0));
            }

            b.Heat(P(0, 0, 66));
        }

        private static void BladeFuseBox(PartBuilder b, ModelRequest r)
        {
            // four ways side by side under a clear lid, the common stud on −x, a blade tab a way on +x
            const double l = 70, w = 48, h = 16;
            b.Body(0x1C1D20u, 0.2).RoundedBox(0, 0, 0, l, w, h, 3, 4);
            foreach (int s in new[] { -1, 1 }) b[Mat.Steel].CylinderZ(s * 30, -s * 19, h, h + 1.4, 3.2, 18);
            for (int i = 1; i <= 4; i++)
            {
                double y = (2.5 - i) * 10.0, rating = r.Num("r" + i, i <= 2 ? 10 : i == 3 ? 15 : 20);
                string pad = PadFor(r, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (rating > 0)
                {
                    uint colour = rating <= 5 ? 0xC98A4Au : rating <= 7.5 ? 0x8A5A30u : rating <= 10 ? 0xD23A34u : rating <= 15 ? 0x3E86D6u : rating <= 20 ? 0xE6C83Au : rating <= 25 ? 0xE8E8E2u : 0x3AA85Au;
                    b[Mat.Plastic(colour, 0.35)].BoxZ(0, y, h, 19, 5, 12);
                    TopLabel(b, F(rating), 0, y, h + 12.02, 8, 4, Color.FromRgb(0xF4, 0xF4, 0xF0), 0, true);
                }

                b[Mat.Tin].Box(l / 2 + 4, y, 8, 9, 6.3, 0.8);
                b.Anchor(pad, P(l / 2 + 8.5, y, 8), V(1, 0, 0));
            }

            b[Mat.Brass].CylinderZ(-27, 0, h, h + 9, 2.5, 18);
            b[Mat.Steel].Extrude(MeshBuilder.Circle(-27, 0, 4.6, 6), h, h + 3.6);
            b.Anchor(PadFor(r, "IN"), P(-27, 0, h + 9), V(0, 0, 1));
            b[Mat.Clear(0xDCE6F0u, 36, 0.9)].RoundedBox(3, 0, h, 40, 44, 16, 2.5, 4);
            b.Heat(P(0, 0, h + 12));
        }

        private static void HotWire(PartBuilder b, ModelRequest r)
        {
            // stretched between two ceramic posts, as long and as thick as it is asked
            double l = Math.Max(2, r.Num("length", 0.1) * 1000), d = Math.Max(0.02, r.Num("diameter", 0.3e-3) * 1000), z = 9;
            var posts = b.Body(0xE4E2DAu, 0.15);
            posts.BoxZ(0, 0, 0, l + 16, 8, 2);
            foreach (int s in new[] { -1, 1 })
            {
                posts.BoxZ(s * (l / 2 + 4), 0, 2, 8, 8, 5.4);
                b[Mat.Brass].CylinderZ(s * (l / 2 + 3), 0, 7.4, z + 1.4, 2.4, 18);
                b[Mat.Steel].CylinderZ(s * (l / 2 + 3), 0, z + 1.4, z + 2.6, 1.8, 18);
                b.Anchor(PadFor(r, s < 0 ? "A" : "B"), P(s * (l / 2 + 5.4), 0, z), V(s, 0, 0));
            }

            uint metal = r.Text("material", "nichrome").ToLowerInvariant() switch { "copper" => 0xC97A45u, "aluminium" => 0xC8CCD2u, "tungsten" => 0x7E828Au, _ => 0x9A9DA3u };
            b[Mat.Metal(metal)].Rod(P(-l / 2 - 1, 0, z), P(l / 2 + 1, 0, z), d / 2, 10);
            b.Heat(P(0, 0, z));
        }

        private static void Igniter(PartBuilder b, ModelRequest r)
        {
            // the match head on its bridge, the shunted pair behind it
            var head = b.Body(0x7A2E22u, 0.35);
            using (b.At(Mx.Ry(90) * Mx.T(-6, 0, 1.6)))
                head.Lathe(new[] { new Point(0, 0), new Point(1.0, 0.3), new Point(1.5, 1.4), new Point(1.6, 3.2), new Point(1.4, 6.0), new Point(1.0, 7.4), new Point(0, 7.4) }, 24);
            b[Mat.Plastic(0xB8863Eu, 0.2)].Box(4, 0, 1.6, 6, 2.4, 0.4);
            foreach (var (pin, y, colour) in new[] { ("A", 0.6, 0xC8282Cu), ("B", -0.6, 0xE6C83Au) }) Wire(b, P(5.5, y, 1.6), V(1, 0, 0), 32, colour, 0.5, PadFor(r, pin));
            b.Heat(P(-2, 0, 3.2));
        }

        private static void FaultBox(PartBuilder b, ModelRequest r)
        {
            // a small box in the line: what it does to it on its lid, its posts beside
            string fault = r.Text("fault", r.Id == "loose-contact" ? "intermittent" : "glitch-low");
            b.Body(0x2A2C31u, 0.2).RoundedBox(0, 0, 0, 60, 40, 24, 2.5, 4);
            b[Mat.Plastic(0xE0A020u, 0.25)].BoxZ(-8, 0, 24, 34, 12, 0.3);
            TopLabel(b, fault.ToUpperInvariant(), -8, 0, 24.32, 31, 7, Color.FromRgb(0x1A, 0x1A, 0x1C), 0, true);
            var pins = r.Def?.Pins ?? new List<PinDefinition>();
            for (int i = 0; i < pins.Count; i++)
            {
                double y = ((pins.Count - 1) / 2.0 - i) * (pins.Count > 2 ? 12.5 : 18);
                uint colour = pins[i].Name == "GND" ? 0x1E1E22u : pins[i].Name == "VCC" ? 0xC8282Cu : 0x3E86D6u;
                b[Mat.Plastic(colour, 0.4)].CylinderZ(20, y, 24, 30, 3.2, 20);
                b[Mat.Brass].CylinderZ(20, y, 30, 32, 1.2, 14);
                b.Anchor(r.Def!.ResolvePad(pins[i], r.P), P(20, y, 32), V(0, 0, 1));
            }

            b.Heat(P(0, 0, 24));
        }
    }
}
