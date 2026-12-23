using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [bas-isik] The wireless and USB things a world holds beside its boards (a game controller, a laptop, a server, a router, a
    /// beacon, an IR remote) and the addressable LED strip, in millimetres (footprint coordinates: model +Y is −y here).
    /// </summary>
    public static partial class Gen
    {
        /// <summary>The anchor of a laptop's USB-A port: where its cable to a board leaves it.</summary>
        public const string UsbPort = "usb";

        /// <summary>Wireless and USB gear, an addressable strip; false for a part that is not one of them.</summary>
        internal static bool TryRadioGear(PartBuilder b, ModelRequest r)
        {
            switch (r.Id)
            {
                case WirelessParts.GamepadId: Gamepad(b, r.Text("model", "DualSense").IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) >= 0); return true;
                case WirelessParts.UsbHostId: Laptop(b); return true;
                case WirelessParts.NetServerId: SmallServer(b); return true;
                case WirelessParts.RouterId: Router(b); return true;
                case WirelessParts.BeaconId: Beacon(b); return true;
                case WirelessParts.IrRemoteId: IrRemote(b); return true;
                case LedStripWiring.PartId: PixelStrip(b, r); return true;
                default: return false;
            }
        }

        /// <summary>Two-stick game controller, 150 × 84 mm: shell with its grips, touchpad between the light bars, sticks, cross, four buttons, shoulders.</summary>
        private static void Gamepad(PartBuilder b, bool dark)
        {
            // its grips hang 8 mm under its middle's underside: it stands on them
            const double lift = 8;
            uint shellColour = dark ? 0x242428u : 0xEEEEF0u;
            var black = Mat.Plastic(0x1A1A1Eu, 0.3);
            b.Solid(-75, -38, 0, 75, 46, 38.4);
            using (b.At(0, 0, lift))
            {
                var shell = b.Body(shellColour, 0.35);
                Blend.Skin(shell, p =>
                {
                    // one moulding: the middle, the two pads the thumb controls sit on, the grips leaning down and out; its face is flat
                    var q = P(Math.Abs(p.X), p.Y, p.Z);
                    double d = Blend.Box(q, P(0, -7, 12.5), V(58, 22, 9.5), 8);
                    d = Blend.Join(d, Blend.Drum(q, P(51, 0, 12.5), V(0, 0, 1), 23, 9.5, 7), 6);
                    d = Blend.Join(d, Blend.Rod(q, P(55, 6, 7.6), P(61, 32, 6.2), 15.5, 14), 10);
                    return Blend.Cut(d, q.Z - 22, 3);
                }, new Rect3D(-76, -38, -8, 152, 84, 31), 2.0);
                b[black].RoundedBox(0, 7, 21.5, 62, 24, 2.0, 9, 6);                                            // centre face between the sticks
                b[Mat.Plastic(dark ? 0x1C1C20u : 0xE2E2E6u, 0.45, 40)].RoundedBox(0, -16, 22, 44, 22, 1.8, 3, 5);   // touchpad
                foreach (int s in new[] { -1, 1 })
                {
                    b.Lamp("bar").RoundedBox(s * 23.6, -16, 22.2, 1.6, 20, 1.5, 0.7, 3);                              // light bar
                    b[black].CylinderZ(s * 20, 12, 21, 24.6, 9.4, 36);                                           // stick's well
                    b[Mat.Plastic(0x101013u, 0.1)].CylinderZ(s * 20, 12, 24, 28, 3.4, 20);
                    using (b.At(s * 20, 12, 27))
                        b[Mat.Plastic(0x2A2A2Eu, 0.2)].Lathe(new[] { new Point(0, 0), new Point(8.2, 0), new Point(9.2, 0.8), new Point(9.2, 2.6), new Point(8.4, 3.4), new Point(7.2, 3.4), new Point(5.0, 2.5), new Point(0, 2.2) }, 36);
                    using (b.At(Mx.T(s * 46, -26, 0))) Blend.Skin(b[black], p => Blend.Box(p, P(0, 0, 16), V(14, 5.5, 3.6), 3), new Rect3D(-14, -6, 12, 28, 12, 8), 1.2);       // L1, R1
                    using (b.At(Mx.T(s * 46, -26, 0))) Blend.Skin(b[black], p => Blend.Join(Blend.Box(p, P(0, 0, 8), V(12.5, 7, 3.2), 3), Blend.Rod(p, P(-9, -7.5, 5), P(9, -7.5, 5), 3.2, 3.2), 5), new Rect3D(-13, -11, 1, 26, 19, 11), 1.2);          // L2, R2
                    b[Mat.Plastic(dark ? 0x3A3A40u : 0xC9C9CEu, 0.3)].RoundedBox(s * 30, -20, 22, 3.0, 7, 1.6, 1.4, 5);      // share, options
                }

                foreach (var (x, y, c) in dark
                    ? new[] { (52.0, -10.0, 0xE8B030u), (62.0, 0.0, 0xE04A40u), (52.0, 10.0, 0x4CB050u), (42.0, 0.0, 0x3A7BD5u) }
                    : new[] { (52.0, -10.0, 0x3CC8A0u), (62.0, 0.0, 0xE5484Du), (52.0, 10.0, 0x5A8CF0u), (42.0, 0.0, 0xE07CC8u) })
                {
                    using (b.At(x, y, 21.5)) b[Mat.Plastic(dark ? 0x17171Au : 0xF6F6F8u, 0.5, 40)].Lathe(new[] { new Point(0, 0), new Point(4.4, 0), new Point(4.4, 0), new Point(4.4, 2.2), new Point(3.8, 2.7), new Point(0, 2.9) }, 24);
                    b[Mat.Image("pad-key|" + c, () => PadKey(c), 0.3, true)].TopQuad(x, y, 24.42, 5.4, 5.4);
                }

                var cross = b[Mat.Plastic(dark ? 0x17171Au : 0xF6F6F8u, 0.4, 40)];                              // the direction pad: four keys round a hollow
                for (int k = 0; k < 4; k++)
                    using (b.At(Mx.Rz(90 * k) * Mx.T(-52, 0, 21.5)))
                        cross.Extrude(new[] { new Point(2.0, 0), new Point(5.0, -3.4), new Point(11.4, -3.4), new Point(12, -2.8), new Point(12, 2.8), new Point(11.4, 3.4), new Point(5.0, 3.4) }, 0, 2.6);
            }

            b.Heat(P(0, -7, lift + 23));
        }

        /// <summary>The print on a controller's face button, known by its colour: a triangle, a circle, a cross or a square; or Y, B, A or X.</summary>
        private static ModelPicture PadKey(uint colour) => Tex.Render(64, 64, dc =>
        {
            var pen = new Pen(new SolidColorBrush(Mat.C(colour)), 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            void Lines(params Point[] p)
            {
                for (int i = 0; i + 1 < p.Length; i++) dc.DrawLine(pen, p[i], p[i + 1]);
            }

            switch (colour)
            {
                case 0x3CC8A0u: Lines(new Point(32, 13), new Point(51, 46), new Point(13, 46), new Point(32, 13)); break;
                case 0xE5484Du: dc.DrawEllipse(null, pen, new Point(32, 32), 19, 19); break;
                case 0x5A8CF0u:
                case 0x3A7BD5u:
                    Lines(new Point(16, 16), new Point(48, 48));
                    Lines(new Point(48, 16), new Point(16, 48));
                    break;
                case 0xE8B030u:
                    Lines(new Point(16, 14), new Point(32, 32), new Point(48, 14));
                    Lines(new Point(32, 32), new Point(32, 51));
                    break;
                case 0xE04A40u:
                    Lines(new Point(37, 32), new Point(44, 23), new Point(37, 14), new Point(20, 14), new Point(20, 51), new Point(39, 51), new Point(47, 41), new Point(39, 32), new Point(20, 32));
                    break;
                case 0x4CB050u:
                    Lines(new Point(15, 51), new Point(32, 13), new Point(49, 51));
                    Lines(new Point(22, 38), new Point(42, 38));
                    break;
                default: Lines(new Point(16, 16), new Point(48, 16), new Point(48, 48), new Point(16, 48), new Point(16, 16)); break;
            }
        });

        /// <summary>Laptop, 300 × 205 mm, opened about 105°, its USB ports on its right side.</summary>
        private static void Laptop(PartBuilder b)
        {
            b.Solid(-150, -157, 0, 150, 103, 215);
            var alu = Mat.Metal(0xA6AAB2u, 0.45, 30);
            b.Body(0x9A9EA6u, 0.4).RoundedBox(0, 0, 1.5, 300, 205, 14.5, 9, 6);
            foreach (var (x, y) in new[] { (-130.0, -85.0), (130.0, -85.0), (-130.0, 85.0), (130.0, 85.0) }) b[Mat.Rubber].CylinderZ(x, y, 0, 1.6, 6, 20);
            b[Mat.Plastic(0x24262Au, 0.15)].RoundedBox(0, -27, 16, 272, 100, 0.25, 4, 4);
            var key = b[Mat.Plastic(0x34363Bu, 0.2)];
            for (int row = 0; row < 6; row++)
            {
                double y = -27 - 41 + row * 16.4;
                if (row == 5)
                {
                    // the bottom row: four small keys, the space bar, the arrows
                    foreach (double x in new[] { -124.0, -105.0, -86.0, -67.0, 67.0, 86.0, 105.0, 124.0 }) key.Tapered(x, y, 16.25, 16.6, 14, 1.2, 0.5);
                    key.Tapered(0, y, 16.25, 112, 14, 1.2, 0.5);
                    continue;
                }

                for (int k = 0; k < 14; k++) key.Tapered(-123.5 + k * 19.0, y, 16.25, 16.6, row == 0 ? 9 : 14, 1.2, 0.5);
            }

            b[Mat.Metal(0x8E929Au, 0.35, 30)].RoundedBox(0, 63, 16, 106, 62, 0.15, 3, 4);                       // touchpad
            using (b.At(Mx.Rx(15) * Mx.T(0, -98, 15)))
            {
                // the lid seen from the front: x right, y down
                using (b.At(Mx.Frame(P(0, 2.5, 102), V(1, 0, 0), V(0, 0, -1), V(0, 1, 0))))
                {
                    b[alu].RoundedBox(0, 0, -5, 300, 200, 5, 8, 6);
                    b[Mat.Plastic(0x0B0C10u, 0.7, 60)].RoundedBox(0, 0, 0, 293, 193, 0.2, 6, 6);
                    b[Mat.Glowing(0x182C50u, 0x183058u)].BoxZ(0, -2, 0.2, 282, 176, 0.1);
                    b[Mat.Plastic(0x20242Cu, 0.8)].CylinderZ(0, -93.5, 0.2, 0.35, 1.4, 16);                     // its camera
                }
            }

            b[Mat.Plastic(0x222428u, 0.2)].Rod(P(-110, -98, 14.5), P(110, -98, 14.5), 4.5, 16);                 // hinge
            b[Mat.Plastic(0x08080Au, 0.1)].Box(149.4, 30, 9, 1.6, 13.1, 5.2);                                   // USB-A
            b[Mat.WhitePlastic].Box(149.6, 30, 10.1, 1.4, 11.4, 1.6);
            using (b.At(FacingX(148.8, 50, 9))) b[Mat.Plastic(0x08080Au, 0.1)].RoundedBox(0, 0, 0, 8.9, 3.2, 1.5, 1.5, 6);   // USB-C
            b.Anchor(UsbPort, P(152, 30, 8), V(1, 0, 0));
            b.Heat(P(0, -90, 17));
        }

        /// <summary>A small server, 220 × 160 × 48 mm: steel case, a front panel with two drive bays, its lamps and a grille, the network port at the back.</summary>
        private static void SmallServer(PartBuilder b)
        {
            b.Solid(-110, -82, 0, 110, 82, 48);
            b.Body(0x2B2E33u, 0.35).RoundedBox(0, 0, 2, 220, 160, 46, 3, 3);
            foreach (var (x, y) in new[] { (-95.0, -65.0), (95.0, -65.0), (-95.0, 65.0), (95.0, 65.0) }) b[Mat.Rubber].CylinderZ(x, y, 0, 2, 7, 20);
            b[Mat.Plastic(0x1C1E22u, 0.3)].Box(0, 80.6, 25, 216, 1.2, 43);
            foreach (double x in new[] { -60.0, -10.0 })
            {
                b[Mat.Metal(0x4A4E55u, 0.5, 30)].Box(x, 81.4, 26, 44, 1, 14);                                    // drive bays, each with its catch
                b[Mat.Plastic(0x15161Au, 0.2)].Box(x + 17, 82.0, 26, 5, 0.6, 9);
            }

            for (int i = 0; i < 6; i++) b[Mat.Plastic(0x0C0D0Fu, 0.05)].Box(36 + i * 8, 81.4, 26, 4, 1, 28);     // vent grille
            using (b.At(FacingY(92, 81.2, 36)))
                foreach (var (y, lens, glow) in new[] { (0.0, 0x3CD064u, 0x1E803Au), (-14.0, 0xF2A33Bu, 0x805010u) })
                    b[Mat.Glowing(lens, glow)].CylinderZ(0, y, -1.2, 0, 2.2, 20);
            b[Mat.Nickel].Box(-60, -80.6, 30, 16, 1.4, 13.5);                                                    // network port
            b[Mat.Plastic(0x08080Au, 0)].Box(-60, -81.2, 29.6, 12, 0.6, 9);
            b.Heat(P(0, 0, 48));
        }

        private static void Router(PartBuilder b)
        {
            b.Solid(-90, -65, 0, 90, 60, 180);
            b.Body(0x1E1E22u, 0.3).RoundedBox(0, 0, 2, 180, 120, 27, 14, 8);
            foreach (var (x, y) in new[] { (-74.0, -45.0), (74.0, -45.0), (-74.0, 45.0), (74.0, 45.0) }) b[Mat.Rubber].CylinderZ(x, y, 0, 2, 6, 20);
            b[Mat.Plastic(0x141417u, 0.55, 45)].RoundedBox(0, -6, 29, 150, 84, 1.0, 10, 6);
            foreach (double x in new[] { -70.0, 0.0, 70.0 })
            {
                b[Mat.Plastic(0x17171Au, 0.25)].CylinderZ(x, -55, 14, 40, 6.5, 20);                              // an antenna's knuckle and its paddle
                b[Mat.Plastic(0x17171Au, 0.25)].RoundedBox(x, -55, 38, 12, 6.5, 142, 3, 6);
            }

            var led = b[Mat.Glowing(0x2CB458u, 0x20A040u)];
            for (int i = 0; i < 4; i++) led.Box(-40 + i * 12, 60.1, 20, 5, 0.6, 2);
            for (int i = 0; i < 4; i++)
            {
                b[Mat.Nickel].Box(-34 + i * 18, -60.1, 14, 15.5, 0.8, 13);                                       // four network ports at the back
                b[Mat.Plastic(0x08080Au, 0)].Box(-34 + i * 18, -60.6, 13.6, 12, 0.5, 9);
            }

            b.Heat(P(0, 0, 30));
        }

        private static void Beacon(PartBuilder b)
        {
            b.Solid(-15, -15, 0, 15, 15, 7);
            var side = new List<Point> { new Point(0, 0), new Point(12.4, 0) };
            for (int i = 1; i <= 10; i++) side.Add(new Point(12.4 + 2.6 * Math.Sin(Math.PI / 20 * i), 2.6 - 2.6 * Math.Cos(Math.PI / 20 * i)));
            for (int i = 1; i <= 10; i++) side.Add(new Point(11.0 + 4.0 * Math.Cos(Math.PI / 20 * i), 2.6 + 3.8 * Math.Sin(Math.PI / 20 * i)));
            side.Add(new Point(0, 6.6));
            b.Body(0xF2F2F4u, 0.3).Lathe(side, 72);
            b[Mat.Glowing(0x3E8EF7u, 0x104090u)].CylinderZ(0, 0, 6.4, 7.0, 4, 24);
            b.Heat(P(0, 0, 7));
        }

        /// <summary>TV-style remote, 140 × 40 × 18 mm, its IR LED at the +X end.</summary>
        private static void IrRemote(PartBuilder b)
        {
            b.Solid(-70, -20, 0, 73, 20, 20);
            b.Body(0x1C1C20u, 0.25).RoundedBox(0, 0, 0, 140, 40, 18, 8, 6);
            for (int row = 0; row < 7; row++)
                for (int c = 0; c < 3; c++)
                {
                    bool power = row == 0 && c == 1;
                    b[Mat.Plastic(power ? 0xC03030u : 0x5A5A62u, 0.2)].RoundedBox(45 - row * 14, c * 11 - 11, 17.6, 9, 7, 2.0, 2, 4);
                    if (row is > 0 and < 5) TopLabel(b, row < 4 ? ((row - 1) * 3 + c + 1).ToString(CultureInfo.InvariantCulture) : c == 0 ? "−" : c == 1 ? "0" : "+", 45 - row * 14, c * 11 - 11, 19.62, 4.6, 4.6, Color.FromRgb(0xF0, 0xF0, 0xF2), 90);
                }

            b[Mat.Clear(0x403050u, 220, 0.9)].Sphere(70, 0, 9, 3, 18);
            b.Heat(P(0, 0, 18));
        }

        /// <summary>
        /// [neopixel] A WS2812B strip as sold: a black flex board 10 mm wide with 60 LEDs a metre (5050 packages, the first 256
        /// drawn), the VDD, DIN and GND pads at the input end and DOUT at the far one. Each LED's lens is a light of its own.
        /// </summary>
        private static void PixelStrip(PartBuilder b, ModelRequest r)
        {
            int count = (int)Math.Max(1, Math.Min(1024, r.Num("count", 8)));
            const double pitch = 1000.0 / 60, width = 10, thick = 0.4, ends = 8;
            double length = 2 * ends + count * pitch, x0 = -length / 2;
            b.Solid(x0, -width / 2, 0, -x0, width / 2, thick + 2);
            b.Body(0x1C1C20u, 0.15).BoxZ(0, 0, 0, length, width, thick);
            var white = b[Mat.Plastic(0xEEEEEAu, 0.3)];
            var cap = b[Mat.Plastic(0xA88A5Au, 0.2)];
            var pads = b[Mat.Copper];
            int drawn = count;
            for (int i = 0; i < drawn; i++)
            {
                double x = x0 + ends + (i + 0.5) * pitch;
                white.BoxZ(x, 0, thick, 5, 5, 1.6);
                b.Lamp(i.ToString(CultureInfo.InvariantCulture)).CylinderZ(x, 0, thick + 1.6, thick + 1.9, 1.8, drawn > 64 ? 12 : 18);
                cap.BoxZ(x + 4.6, -2.4, thick, 1.2, 1.8, 0.6);
                if (i > 0)
                    for (int k = -1; k <= 1; k++) pads.BoxZ(x - pitch / 2, k * 3.0, thick, 2.4, 1.8, 0.05);             // where it is cut and joined
            }

            string[] inputs = { "VDD", "DIN", "GND" };
            for (int k = 0; k < inputs.Length; k++)
            {
                double y = (k - 1) * 3.0;
                pads.BoxZ(x0 + 3, y, thick, 3.5, 2.2, 0.1);
                b.Anchor(PadFor(r, inputs[k]), P(x0 + 3, y, thick + 0.1), V(0, 0, 1));
            }

            pads.BoxZ(-x0 - 3, 0, thick, 3.5, 2.2, 0.1);
            b.Anchor(PadFor(r, "DOUT"), P(-x0 - 3, 0, thick + 0.1), V(0, 0, 1));
            b.Heat(P(0, 0, thick + 2));
        }
    }
}
