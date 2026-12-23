using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [bas-isik] The parts that look at the world, in real dimensions, with their optical points where <see cref="SensingParts"/>
    /// has them: line sensors hang optics-down with the optical face at z = 0, cameras look along +X, a LiDAR's head stands round
    /// +Z, an encoder motor's shaft points along +Y (footprint coordinates: y runs down the board, so model +Y is −y here).
    /// </summary>
    public static partial class Gen
    {
        /// <summary>A sensor standing on its own; false for a part that is not one of them.</summary>
        internal static bool TrySensing(PartBuilder b, ModelRequest r)
        {
            switch (r.Id)
            {
                case SensingParts.Tcrt5000Id: LineSingle(b, r); return true;
                case SensingParts.Line5Id: LineFive(b, r); return true;
                case SensingParts.Qtr8aId: LineEight(b, r, false); return true;
                case SensingParts.Qtr8rcId: LineEight(b, r, true); return true;
                case SensingParts.CameraId: Camera(b, r, CameraModels.Find(r.Model).Id); return true;
                case SensingParts.LidarId: Lidar(b, r, LidarSpec.For(r.Model).Id); return true;
                case SensingParts.GpsId: GpsBoard(b, r); return true;
                case SensingParts.CompassId: CompassBoard(b, r); return true;
                case SensingParts.EncoderMotorId:
                    if (r.ModelHas("JGA") || r.ModelHas("25")) EncoderMotor25(b, r);
                    else EncoderMotorN20(b, r);
                    return true;
                default: return false;
            }
        }

        // ================================================================== shared

        /// <summary>A frame whose z runs along the model's +X from (x, y, z): barrels, lenses, a camera's board seen from the front.</summary>
        private static Matrix3D FacingX(double x, double y, double z) => Mx.Frame(P(x, y, z), V(0, -1, 0), V(0, 0, -1), V(1, 0, 0));

        /// <summary>A frame whose z runs along the model's +Y: motors with their shaft that way.</summary>
        private static Matrix3D FacingY(double x, double y, double z) => Mx.Frame(P(x, y, z), V(1, 0, 0), V(0, 0, 1), V(0, -1, 0));

        /// <summary>
        /// Header pins standing up out of a board at <paramref name="z"/>, from (x, y) by (dx, dy), a cable's plug on each one's tip;
        /// <paramref name="tail"/> is how far they reach through under the board.
        /// </summary>
        private static List<(string Name, double X, double Y)> StandingPins(PartBuilder b, ModelRequest r, string[] pins, double x, double y, double dx, double dy, double z, double up = 8.5, double tail = 2.8)
        {
            var row = pins.Select((n, i) => (n, X: x + dx * i, Y: y + dy * i)).ToList();
            MaleHeaderPins(b, row.Select(p => (p.X, p.Y)), z, z + up, z - tail);
            foreach (var (n, px, py) in row)
            {
                if (tail > 1.7)
                    using (b.At(Mx.Rx(180) * Mx.T(px, py, z - 1.6))) b[Mat.Solder].Frustum(0.8, 0.4, 0, 0.6, 12, false, true);
                b.Anchor(PadFor(r, n), P(px, py, z + up), V(0, 0, 1));
            }

            return row;
        }

        private static void PinRow(DrawingContext dc, IReadOnlyList<(string Name, double X, double Y)> row, double tx, double ty, double size = 0.9, double angle = 0)
        {
            for (int i = 0; i < row.Count; i++)
            {
                PadRing(dc, row[i].X, row[i].Y, 0.85, 0.5, i == 0);
                SilkText(dc, row[i].Name, row[i].X + tx, row[i].Y + ty, size, true, angle);
            }
        }

        /// <summary>A TCRT5000 hanging optics-down, its lens tips at z = 0; the emitter clear blue, the detector black.</summary>
        private static void HangingTcrt(PartBuilder b, double x, double y, bool alongY)
        {
            double lx = alongY ? 5.8 : 10.2, ly = alongY ? 10.2 : 5.8;
            b.Body(0x18181Bu, 0.25).BoxZ(x, y, 1.0, lx, ly, 6.0);
            double ox = alongY ? 0 : 2.5, oy = alongY ? 2.5 : 0;
            var dome = new[] { new Point(1.95, -0.6), new Point(1.95, 0.4), new Point(1.35, 1.05), new Point(0, 1.3) };
            using (b.At(Mx.Rx(180) * Mx.T(x - ox, y + oy, 1.3))) b[Mat.Clear(0x587CC8u, 210, 0.9)].Lathe(dome, 18);
            using (b.At(Mx.Rx(180) * Mx.T(x + ox, y - oy, 1.3))) b[Mat.Plastic(0x0C0C0Eu, 0.7)].Lathe(dome, 18);
        }

        /// <summary>3362 trimmer with its cross knob.</summary>
        private static void Trimmer3362(PartBuilder b, double x, double y, double top)
        {
            b[Mat.Plastic(0x2152B8u, 0.3)].BoxZ(x, y, top, 6.6, 6.8, 4.6);
            b[Mat.WhitePlastic].CylinderZ(x, y, top + 4.6, top + 5.3, 2.2, 18);
            b[Mat.Plastic(0x303030u, 0)].Box(x, y, top + 5.32, 3.2, 0.5, 0.04);
            b[Mat.Plastic(0x303030u, 0)].Box(x, y, top + 5.32, 0.5, 3.2, 0.04);
        }

        // ================================================================== line sensors (optics down)

        private static void LineSingle(PartBuilder b, ModelRequest r)
        {
            const double z = 7.0, top = z + 1.6;
            b.Solid(-16, -7, 0, 16, 7, top);
            var row = StandingPins(b, r, new[] { "VCC", "GND", "DO", "AO" }, -14, 3.81, 0, -2.54, top);
            Pcb(b, -16, -7, 16, 7, z, 0x1D4F9Eu, Keyed("line-tcrt", row.Select(p => p.Name)), dc =>
            {
                PinRow(dc, row, 2.7, 0, 0.9);
                MountHole(dc, 1.5, 4.2, 3.0);
                SilkText(dc, "TCRT5000", 9.5, 5.6, 0.9);
            }, 1.6, 0.6);
            HangingTcrt(b, 11.5, 0, true);
            Soic(b, 0, -2.2, top, 8, 1.27, 3.9, 0, "LM393");
            Trimmer3362(b, -5, 2.9, top);
            // the signal LED (lit while DO is low) and the supply's own
            LampLed(b, "signal", 5.0, 4.5, top);
            LampLed(b, "power", 8.0, 4.5, top);
            SmdScatter(b, top, (6.0, -4.6, 0, false), (9.0, -4.6, 0, false), (6.4, 1.2, 90, true));
            b.Heat(P(11.5, 0, top));
        }

        /// <summary>A 1.6 mm chip LED lit as the part runs (<see cref="PartBuilder.Lamp"/>).</summary>
        private static void LampLed(PartBuilder b, string name, double x, double y, double z)
        {
            b[Mat.Plastic(0xF2F2EEu, 0.2)].Box(x, y, z + 0.25, 1.6, 0.8, 0.5);
            b[Mat.Tin].Box(x - 0.75, y, z + 0.25, 0.3, 0.82, 0.52);
            b[Mat.Tin].Box(x + 0.75, y, z + 0.25, 0.3, 0.82, 0.52);
            b.Lamp(name).Box(x, y, z + 0.6, 1.2, 0.7, 0.2);
        }

        private static void LineFive(PartBuilder b, ModelRequest r)
        {
            const double z = 7.0, top = z + 1.6;
            b.Solid(-10, -40, 0, 11.2, 40, top);
            var row = StandingPins(b, r, new[] { "VCC", "GND", "OUT1", "OUT2", "OUT3", "OUT4", "OUT5" }, -7, -7.62, 0, 2.54, top);
            Pcb(b, -10, -40, 10, 40, z, 0x1B1B1Eu, Keyed("line-5", row.Select(p => p.Name)), dc =>
            {
                PinRow(dc, row, 3.2, 0, 0.9);
                foreach (int s in new[] { -1, 1 }) MountHole(dc, -5.5, s * 35.0, 3.0);
                for (int i = 0; i < 5; i++) SilkText(dc, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 0.4, (i - 2) * 15.0, 1.4, true, 0, true);
            }, 1.6, 1.0);
            for (int i = 0; i < 5; i++) HangingTcrt(b, 6, (i - 2) * 15.0, false);
            Soic(b, -2, -18, top, 14, 1.27, 3.9, 0, "LM339");
            Trimmer3362(b, -2, 18, top);
            for (int i = 0; i < 5; i++) SmdLed(b, 7.6, (i - 2) * 15.0 + 4.5, top, 0xE02020u, 90);
            SmdScatter(b, top, (4.5, -26, 90, false), (4.5, -11, 90, false), (4.5, 4, 90, false), (4.5, 19, 90, false), (-6.0, -26, 0, true));
            b.Heat(P(-2, -18, top + 1.5));
        }

        private static void LineEight(PartBuilder b, ModelRequest r, bool rc)
        {
            const double z = 1.7, top = z + 1.6;
            b.Solid(-6.35, -37.45, 0, 6.35, 37.45, top);
            var row = StandingPins(b, r, new[] { "VCC", "GND", "LEDON" }.Concat(Enumerable.Range(1, 8).Select(i => "OUT" + i)).ToArray(), -4.6, -12.7, 0, 2.54, top, 8.5, 1.65);
            Pcb(b, -6.35, -37.45, 6.35, 37.45, z, 0x245E38u, Keyed(rc ? "qtr-8rc" : "qtr-8a", row.Select(p => p.Name)), dc =>
            {
                PinRow(dc, row, 2.7, 0, 0.85);
                foreach (int s in new[] { -1, 1 }) MountHole(dc, -3.2, s * 34.6, 2.2);
                SilkText(dc, rc ? "QTR-8RC" : "QTR-8A", 3.4, 0, 1.5, true, 90, true);
            }, 1.6, 0.6);
            for (int i = 0; i < 8; i++)
            {
                double y = -(3.5 - i) * 9.525;
                b.Body(0x18181Bu, 0.2).BoxZ(1.5, y, 0.08, 2.9, 3.6, 1.62);
                b[Mat.Clear(0x587CC8u, 210, 0.9)].BoxZ(1.5, y + 0.9, 0, 1.2, 1.2, 0.1);
                b[Mat.Plastic(0x0C0C0Eu, 0.6)].BoxZ(1.5, y - 0.9, 0, 1.2, 1.2, 0.1);
                SmdChip(b, -1.2, y + 3.6, top, 1.6, 0.8, 0.5, rc ? 0xA88A5Au : 0x1A1A1Cu, 90);
            }

            b.Heat(P(1.5, 0, top));
        }

        // ================================================================== cameras (look along +X)

        private static void Camera(PartBuilder b, ModelRequest r, string id)
        {
            var lens = SensingParts.CameraLens(id);
            double lx = lens.X * 1e3, lz = lens.Z * 1e3;
            // a barrel from x0 to the front glass, ribbed for the fingers, the glass set back in its bevel
            void Barrel(double x0, double radius, double glass, int seg, bool ribbed)
            {
                using (b.At(FacingX(x0, 0, lz)))
                {
                    double h = lx - x0, step = Math.Min(1.0, h * 0.2);
                    b[Mat.Plastic(0x141416u, 0.3)].Lathe(new[]
                    {
                        new Point(0, 0), new Point(radius, 0), new Point(radius, 0), new Point(radius, h - 0.4), new Point(radius - 0.4, h), new Point(glass + 0.3, h), new Point(glass, h - step)
                    }, seg);
                    if (ribbed)
                        for (int i = 0; i < 24; i++)
                        {
                            double a = i * Math.PI / 12;
                            b[Mat.Plastic(0x101012u, 0.2)].Rod(P(radius * Math.Cos(a), radius * Math.Sin(a), h * 0.45), P(radius * Math.Cos(a), radius * Math.Sin(a), h * 0.8), 0.35, 6);
                        }

                    b[Mat.Plastic(0x06070Au, 0.9)].Lathe(new[] { new Point(glass, h - step), new Point(glass * 0.55, h - step - 0.2), new Point(0, h - step - 0.35) }, seg);
                    b[Mat.Clear(0x6A84C8u, 90, 1.0)].Lathe(new[] { new Point(glass, h - step), new Point(glass * 0.6, h - step * 0.35), new Point(0, h - step * 0.05) }, seg);
                }
            }

            // the board it stands on edge, seen from the front (x right, y down); its header behind it, its pins bent up
            void Board(double wide, double high, double thick, uint mask, string title, double corner, Action<DrawingContext>? more)
            {
                using (b.At(FacingX(0, 0, high / 2)))
                    Pcb(b, -wide / 2, -high / 2, wide / 2, high / 2, 0, mask, "camera|" + title, dc =>
                    {
                        more?.Invoke(dc);
                    }, thick, corner);
            }

            string[] pins = { "VCC", "GND", "SDA", "SCL" };
            void Behind(double x, double up)
            {
                StandingPins(b, r, pins, x, 3.81, 0, -2.54, 0, up, 0);
                for (int i = 0; i < pins.Length; i++) b[Mat.Gold].Box(x / 2, 3.81 - 2.54 * i, 1.25, -x, 0.64, 0.64);
            }

            switch (id)
            {
                case "OV7670":
                    b.Solid(-0.5, -17, 0, lx, 17, 34);
                    Board(34, 34, 1.6, 0x1D4F9Eu, "OV7670", 0.8, dc =>
                    {
                        foreach (int sx in new[] { -1, 1 })
                            foreach (int sy in new[] { -1, 1 }) MountHole(dc, sx * 14.2, sy * 14.2, 3.0);
                        for (int i = 0; i < 9; i++)
                            for (int k = 0; k < 2; k++) PadRing(dc, (i - 4) * 2.54, 13.4 + k * 2.54 - 1.0, 0.8, 0.45);
                        SilkText(dc, "OV7670", 0, -14.6, 1.8, true, 0, true);
                    });
                    b.Body(0x18181Bu, 0.15).Box(4.6, 0, lz, 6, 14, 14);
                    Barrel(7.6, 6, 4.2, 32, true);
                    foreach (int s in new[] { -1, 1 }) b[Mat.Nickel].Rod(P(1.6, s * 8.5, lz), P(3.0, s * 8.5, lz), 1.6, 14);
                    Behind(-3, 6);
                    break;
                case "USB720":
                {
                    b.Solid(-12.5, -35, 0, lx, 35, lz + 13);
                    var body = b.Body(0x26262Au, 0.25);
                    using (b.At(FacingX(-12.5, 0, lz))) body.RoundedBox(0, 0, 0, 70, 26, 25, 12.5, 10);
                    b[Mat.Plastic(0x1A1A1Du, 0.15)].RoundedBox(0, 0, 0, 30, 34, 5, 6, 6);                  // foot
                    b[Mat.Plastic(0x1A1A1Du, 0.15)].CylinderZ(0, 0, 5, lz - 12.6, 5.5, 24);                 // its ball neck
                    using (b.At(FacingX(12.5, 0, lz))) b[Mat.Plastic(0x101013u, 0.7)].Lathe(new[] { new Point(0, 0), new Point(10.5, 0), new Point(10.5, 0), new Point(10.2, 0.5), new Point(7.2, 0.5) }, 40);
                    Barrel(12.4, 7, 4.5, 32, false);
                    using (b.At(FacingX(12.5, -24, lz))) b[Mat.Clear(0x3BD45Au, 160, 0.9)].Cylinder(1.0, 0, 0.3, 14);
                    using (b.At(FacingX(12.52, 22, lz))) TopLabel(b, "HD 720p", 0, 0, 0, 13, 3.2, Color.FromRgb(0xC8, 0xCA, 0xCE));
                    StandingPins(b, r, pins, -14, 3.81, 0, -2.54, 0, 5, 0);
                    break;
                }

                case "IMX219":
                    b.Solid(-0.5, -12, 0, lx, 12, 25);
                    Board(23.86, 25, 1.0, 0x1F6B3Au, "IMX219", 2.0, dc =>
                    {
                        foreach (int sx in new[] { -1, 1 })
                            foreach (double y in new[] { -10.5, 2.0 }) MountHole(dc, sx * 9.93, y, 2.0);
                        SilkText(dc, "Camera Module 2", 0, -10.6, 1.1, true, 0, true);
                    });
                    b.Body(0x18181Bu, 0.2).Box(3.5, 0, lz, 5, 8.5, 8.5);
                    Barrel(6.0, 2.9, 1.7, 24, false);
                    b[Mat.Plastic(0xE8E4D8u, 0.2)].Box(-1.4, 0, 3.4, 2.8, 20, 4.0);                         // ribbon connector
                    b[Mat.Plastic(0x202024u, 0.1)].Box(-2.0, 0, 1.0, 1.6, 20.6, 1.2);
                    b[Mat.Plastic(0xEDE9DCu, 0.3)].Box(-0.4, 0, 0.5, 0.3, 16, 1);
                    Behind(-3, 5);
                    break;
                default:
                    // OV2640 on a small carrier (ESP32-CAM style FPC module with an 8 mm lens)
                    b.Solid(-0.5, -11, 0, lx, 11, 24);
                    Board(22, 24, 1.6, 0x1B1B1Eu, "OV2640", 0.8, dc =>
                    {
                        foreach (int sx in new[] { -1, 1 }) MountHole(dc, sx * 8.6, -9.6, 2.2);
                        SilkText(dc, "OV2640", 0, -9.6, 1.4, true, 0, true);
                    });
                    b.Body(0x303034u, 0.3).Box(2.6, 0, lz, 2, 8.5, 8.5);
                    Barrel(3.6, 4, 2.6, 28, false);
                    b[Mat.Plastic(0xC88A30u, 0.35, 30)].Box(1.75, 0, 6.2, 0.3, 8.4, 8.6);                   // its flat cable
                    b[Mat.Plastic(0xE8E4D8u, 0.2)].Box(2.2, 0, 1.8, 1.4, 11, 3.0);
                    Behind(-3, 5);
                    break;
            }

            b.Heat(P(2, 0, lz + 5));
        }

        // ================================================================== LiDAR

        private static void Lidar(PartBuilder b, ModelRequest r, string id)
        {
            string[] pins = { "VCC", "GND", "TX", "RX", "MOTOCTL" };
            switch (id)
            {
                case "VLP16":
                {
                    b.Solid(-51.65, -51.65, 0, 51.65, 51.65, 71.7);
                    const double R = 51.65;
                    b.MetalBody(0xB8BCC4u, 0.7).Lathe(new[] { new Point(0, 0), new Point(R - 1, 0), new Point(R, 1), new Point(R, 21.5), new Point(R - 0.8, 22.3), new Point(0, 22.3) }, 64);
                    b[Mat.Plastic(0x0C0C10u, 0.85, 60)].CylinderZ(0, 0, 22.3, 45.0, R - 0.6, 64, false, false);
                    b[Mat.Metal(0xB8BCC4u, 0.6, 40)].Lathe(new[] { new Point(0, 45), new Point(R - 0.8, 45), new Point(R, 45.8), new Point(R, 69.7), new Point(R - 2, 71.7), new Point(0, 71.7) }, 64);
                    TopLabel(b, "VLP-16", 0, 0, 71.72, 40, 10, Color.FromRgb(0x30, 0x32, 0x36), 0, true);
                    b[Mat.Plastic(0x1A1A1Du, 0.2)].RoundedBox(-53, 0, 0, 12, 22, 12, 1.5, 4);                            // the cable's box at its back
                    StandingPins(b, r, pins, -56, 5.08, 0, -2.54, 12, 4, 0);
                    b.Heat(P(0, 0, 71.7));
                    break;
                }

                case "LD06":
                    b.Solid(-19.3, -19.3, 0, 19.3, 19.3, 34.8);
                    b.Body(0x18181Bu, 0.15).RoundedBox(0, 0, 0, 38.6, 38.6, 14, 4, 6);
                    b[Mat.Plastic(0x202024u, 0.5, 40)].Lathe(new[] { new Point(0, 14), new Point(18.6, 14), new Point(18.6, 14), new Point(19, 14.6), new Point(19, 33.4), new Point(17.8, 34.8), new Point(0, 34.8) }, 48);
                    b[Mat.Plastic(0x3A1016u, 0.9, 70)].Lathe(new[] { new Point(19.06, 22.6), new Point(19.06, 29.4) }, 24, -0.42, 0.42);   // the window it looks through
                    b[Mat.Plastic(0x101012u, 0.2)].Lathe(new[] { new Point(19.04, 17.4), new Point(19.04, 18.0) }, 48);
                    TopLabel(b, "LD06", 0, 0, 34.82, 16, 5, Color.FromRgb(0xC8, 0xCA, 0xCE), 0, true);
                    StandingPins(b, r, pins, -16, 5.08, 0, -2.54, 14, 4, 0);
                    b.Heat(P(0, 0, 34.8));
                    break;
                default:
                {
                    // A1-class: base 96.8 × 70.3 mm with its drive belt's cover, the turning head on it, 55 mm in all
                    b.Solid(-61.4, -35.15, 0, 35.4, 35.15, 55);
                    b[Mat.Plastic(0x2A2A2Eu, 0.15)].RoundedBox(-13, 0, 2, 96.8, 70.3, 8, 12, 8);
                    foreach (var (x, y) in new[] { (-54.0, -28.0), (-54.0, 28.0), (28.0, -28.0), (28.0, 28.0) }) b[Mat.Rubber].CylinderZ(x, y, 0, 2, 4, 18);
                    b.Body(0x202024u, 0.25).RoundedBox(-44, 0, 10, 23, 34, 15, 8, 6);                                    // the motor's hood
                    b[Mat.Plastic(0x505056u, 0.3)].Lathe(new[] { new Point(0, 10), new Point(35, 10), new Point(35, 10), new Point(35, 12.4), new Point(34.4, 13), new Point(0, 13) }, 56);
                    b[Mat.Plastic(0x18181Cu, 0.45, 35)].Lathe(new[]
                    {
                        new Point(33, 13), new Point(33, 38.5), new Point(31.4, 39.6), new Point(31.4, 39.6), new Point(31.4, 50.4), new Point(31.4, 50.4), new Point(33, 51.4), new Point(33, 53.8), new Point(31.8, 55), new Point(0, 55)
                    }, 56);
                    foreach (var (a0, a1) in new[] { (-0.34, -0.02), (0.06, 0.34) })
                        b[Mat.Plastic(0x3A1016u, 0.9, 70)].Lathe(new[] { new Point(31.5, 40.4), new Point(31.5, 49.6) }, 12, a0, a1);      // its two optical windows
                    TopLabel(b, "360°", 0, 0, 55.02, 22, 9, Color.FromRgb(0xB8, 0xBA, 0xC0), 0, true);
                    StandingPins(b, r, pins, -58.4, 5.08, 0, -2.54, 10, 5, 0);
                    b.Heat(P(-46, 0, 25));
                    break;
                }
            }
        }

        // ================================================================== GPS, compass

        private static void GpsBoard(PartBuilder b, ModelRequest r)
        {
            const double top = 1.6;
            b.Solid(-12.5, -17.5, 0, 12.5, 17.5, 14);
            var row = StandingPins(b, r, new[] { "VCC", "RX", "TX", "GND" }, -3.81, -16, 2.54, 0, top, 8.5, 1.55);
            Pcb(b, -12.5, -17.5, 12.5, 17.5, 0, 0x1D4F9Eu, Keyed("gps", row.Select(p => p.Name)), dc =>
            {
                PinRow(dc, row, 0, 2.4, 0.85);
                foreach (int s in new[] { -1, 1 }) MountHole(dc, s * 10.0, -15.0, 2.6);
            }, 1.6, 0.8);
            b[Mat.Nickel].BoxZ(0, -10.2, top, 16, 4.4, 2.4);                                                 // the receiver's shield, under the antenna
            b[Mat.Plastic(0xE8E090u, 0.1)].BoxZ(0, 6, top, 24, 22, 2.5);                                     // foam tape
            b.Body(0xC8B48Cu, 0.3).RoundedBox(0, 5, top + 2.5, 25, 25, 8, 1.2, 4);                           // ceramic patch antenna
            b[Mat.Metal(0xD8D8DCu, 0.85, 50)].BoxZ(0, 5, top + 10.5, 19, 19, 0.12);
            b[Mat.Solder].CylinderZ(1.6, 5, top + 10.62, top + 11.4, 1.0, 14);
            b.Heat(P(0, -10.2, top + 2.4));
        }

        private static void CompassBoard(PartBuilder b, ModelRequest r)
        {
            const double top = 1.6;
            b.Solid(-7, -9, 0, 7, 9, 3);
            var row = StandingPins(b, r, new[] { "VCC", "GND", "SCL", "SDA", "DRDY" }, -5.08, 7.5, 2.54, 0, top, 8.5, 1.55);
            Pcb(b, -7, -9, 7, 9, 0, 0x1D4F9Eu, Keyed("gy271", row.Select(p => p.Name)), dc =>
            {
                PinRow(dc, row, 0, -2.6, 0.8, -90);
                foreach (int s in new[] { -1, 1 }) MountHole(dc, s * 5.0, -7.0, 2.4);
                SilkText(dc, "GY-271", 0, -7.2, 1.0, true, 0, true);
            }, 1.6, 0.5);
            Quad(b, 0, -2, top, 3.0, 0.9, 4, 0, "L883", 0.1, true);
            Sot23Like(b, -4.2, -2.6, top);
            SmdScatter(b, top, (3.9, -3.6, 90, false), (3.9, -0.6, 90, true), (-4.2, 1.0, 0, true));
            b.Heat(P(0, -2, top + 0.9));
        }

        // ================================================================== encoder motors (shaft along the model's +Y)

        private static readonly string[] EncoderPins = { "M1", "GND", "C1", "C2", "VCC", "M2" };

        /// <summary>Ø25 mm gear motor with its Hall encoder: gearbox, can, the encoder's board and its magnet on the motor's tail shaft.</summary>
        private static void EncoderMotor25(PartBuilder b, ModelRequest r)
        {
            const double c = 12.5;
            b.Solid(-12.5, 0, 0, 12.5, 58, 25);
            using (b.At(FacingY(0, 0, c)))
            {
                var can = b.MetalBody(0xC4C6CBu);
                can.Lathe(new[] { new Point(0, -52), new Point(11.6, -52), new Point(12.2, -51.4), new Point(12.2, -21.8), new Point(12.2, -21.8), new Point(12.5, -21.6), new Point(12.5, -0.6), new Point(12.0, 0), new Point(0, 0) }, 40);
                b[Mat.Brass].Cylinder(3.5, 0, 0.9, 20);
                foreach (int s in new[] { -1, 1 }) b[Mat.Plastic(0x101010u, 0)].CylinderZ(s * 8.5, 0, 0, 0.02, 1.4, 14);   // its M3 threads
                b[Mat.Plastic(0x1A1A1Cu, 0.15)].Cylinder(10.5, -53.6, -52, 28);
                b[Mat.Plastic(0x1D6B3Au, 0.15)].Cylinder(12.0, -56.6, -55.0, 36);
                b[Mat.Plastic(0x2B2B2Eu, 0.3)].Cylinder(6.0, -61, -58.4, 24);
                b[Mat.Steel].Cylinder(1.0, -58.4, -52, 12);
                foreach (int s in new[] { -1, 1 }) b[Mat.Epoxy].Box(s * 7.6, 0, -57.4, 1.5, 4.1, 1.6);                        // the two Hall switches
                var shaft = b.Rotating("shaft", P(0, 0, 0), V(0, 0, 1), P(0, 0, 9.5));
                shaft[Mat.Steel].Extrude(MeshBuilder.Circle(0, 0, 2.0, 24).Select(p => new Point(Math.Min(1.5, p.X), p.Y)).ToList(), 0.9, 9.5, true);
            }

            b[Mat.Plastic(0xECECE6u, 0.2)].Box(0, 58.2, c - 10, 17, 3.6, 5.0);
            for (int i = 0; i < 6; i++)
            {
                double x = -6.35 + i * 2.54;
                b[Mat.Gold].Box(x, 59.0, c - 10, 0.64, 4, 0.64);
                b.Anchor(PadFor(r, EncoderPins[i]), P(x, 61, c - 10), V(0, 1, 0));
            }

            b.Heat(P(0, 36, 25));
        }

        /// <summary>N20 gear motor with its encoder: open brass gears between two plates, a flat-sided can, the encoder's board across its back.</summary>
        private static void EncoderMotorN20(PartBuilder b, ModelRequest r)
        {
            const double c = 5;
            b.Solid(-6, 0, 0, 6, 25.6, 10);
            foreach (double y in new[] { 0.5, 4.6, 8.6 }) b[Mat.Metal(0xC9A85Cu, 0.8, 45)].Box(0, y, c, 12, 0.9, 10);
            using (b.At(FacingY(0, 0, c)))
            {
                b[Mat.Brass].CylinderZ(-1.6, 0.8, -8.2, -0.9, 3.4, 24);
                b[Mat.Brass].CylinderZ(3.0, -1.2, -8.2, -0.9, 2.2, 20);
                foreach (var (x, y) in new[] { (-4.8, 3.8), (4.8, -3.8) }) b[Mat.Steel].CylinderZ(x, y, -9, 0, 0.7, 10);
                var flat = MeshBuilder.Circle(0, 0, 6.0, 36).Select(p => new Point(p.X, Math.Max(-5.0, Math.Min(5.0, p.Y)))).ToList();
                b.MetalBody(0xC8CACFu).Extrude(flat, -24, -9, true);
                b[Mat.Steel].Cylinder(2.0, 0, 0.6, 16);
                var shaft = b.Rotating("shaft", P(0, 0, 0), V(0, 0, 1), P(0, 0, 10));
                shaft[Mat.Steel].Extrude(MeshBuilder.Circle(0, 0, 1.5, 20).Select(p => new Point(Math.Min(1.0, p.X), p.Y)).ToList(), 0, 10, true);
                b[Mat.Plastic(0x2B2B2Eu, 0.3)].Cylinder(3.0, -27.6, -25.8, 18);
            }

            b[Mat.Plastic(0x1D6B3Au, 0.15)].Box(0, 24.8, 5.75, 13, 1.6, 11.5);
            foreach (int s in new[] { -1, 1 }) b[Mat.Epoxy].Box(s * 4.3, 26.2, c, 1.4, 1.2, 2.9);
            for (int i = 0; i < 6; i++)
            {
                double x = -5 + i * 2.0;
                b[Mat.Plastic(0xECECE6u, 0.2)].Box(x, 26, c + 7.0, 1.9, 2.4, 1.6);
                b[Mat.Gold].Box(x, 26, c + 7.5, 0.5, 0.5, 5);
                b.Anchor(PadFor(r, EncoderPins[i]), P(x, 26, c + 10), V(0, 0, 1));
            }

            b.Heat(P(0, 16.5, 10));
        }
    }
}
