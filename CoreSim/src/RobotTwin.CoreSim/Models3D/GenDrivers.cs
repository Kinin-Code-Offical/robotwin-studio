using System;
using System.Globalization;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [govde-tek] The stepper motor, its drivers' carriers, the switching regulator modules, a multimeter and the supply posts, each
    /// standing on its own with its terminals; and the carriers and modules as they are plugged into a board.
    /// </summary>
    public static partial class Gen
    {
        /// <summary>One of these standing on its own; false for another part.</summary>
        internal static bool TryDriver(PartBuilder b, ModelRequest r)
        {
            if (r.Id == MotionParts.StepperId) Stepper(b, r);
            else if (MotionParts.IsDriver(r.Id))
            {
                // on its header pins, a plug on the solder joint of each
                A4988Carrier(b, CarrierColour(r.Id));
                b.Solid(-7.62, -10.16, 0, 7.62, 10.16, 15);
                for (int k = 0; k < 8; k++)
                {
                    double y = -8.89 + 2.54 * k;
                    b.Anchor((k + 1).ToString(CultureInfo.InvariantCulture), P(-6.35, y, 10.4), V(0, 0, 1));
                    b.Anchor((16 - k).ToString(CultureInfo.InvariantCulture), P(6.35, y, 10.4), V(0, 0, 1));
                }
            }
            else if (PowerParts.IsModule(r.Id))
            {
                string model = WorldModels.RegulatorModel(r.P);
                RegulatorModule(b, model);
                var (l, w, pads) = RegulatorBoard(model);
                b.Solid(-l / 2, -w / 2, 0, l / 2, w / 2, 14);
                string[] pins = { "IN+", "IN-", "OUT+", "OUT-" };
                for (int i = 0; i < pins.Length; i++) b.Anchor(PadFor(r, pins[i]), P(pads[i].X, -pads[i].Y, 1.7), V(0, 0, 1));
            }
            else if (r.Id == "multimeter") HandMeter(b, r);
            else if (r.Id == "ground") Post(b, 0x1E1F23u, PadFor(r, "GND"));
            else if (r.Id == "power-rail") Post(b, 0xB3261Eu, PadFor(r, "PWR"));
            else return false;
            return true;
        }

        /// <summary>
        /// A carrier or a module as it sits on the board it is plugged into, over the pads of its own footprint
        /// (<see cref="FootprintLibrary.CarrierId"/> and the regulators'); false for another part or another footprint.
        /// </summary>
        internal static bool TryDriverOnBoard(PartBuilder b, ModelRequest r)
        {
            if (FootprintLibrary.IsCarrier(r.FpId))
            {
                using (b.At(6.35, 8.89, 0)) A4988Carrier(b, CarrierColour(r.Id), ModZ, Tail);
            }
            else if (FootprintLibrary.RegulatorOf(r.FpId) is { } model)
            {
                var (_, _, pads) = RegulatorBoard(model);
                using (b.At(-pads[0].X, pads[0].Y, 0))
                {
                    foreach (var (x, y) in pads)
                    {
                        b[Mat.Plastic(0x1C1C1Fu, 0.08)].Tapered(x, y, 0, 2.5, 2.5, ModZ, 0.1);
                        SquarePin(b, x, y, Tail, ModZ + 2.3, 0.64, Mat.Gold);
                    }

                    using (b.At(0, 0, ModZ)) RegulatorModule(b, model);
                }
            }
            else return false;
            foreach (var pad in r.Pads) b.Anchor(pad.Name, P(pad.X, pad.Y, Tail), V(0, 0, -1));
            return true;
        }

        /// <summary>The colour of the maker's board: a green A4988, a purple DRV8825, a black TMC2209.</summary>
        private static uint CarrierColour(string id) => id switch
        {
            MotionParts.Drv8825Id => 0x4B2A7Au,
            MotionParts.Tmc2209Id => 0x1C1D21u,
            _ => 0x1B6B3Au
        };

        /// <summary>A NEMA 17 on its rear cap, its shaft up, the four leads' plug at its side.</summary>
        private static void Stepper(PartBuilder b, ModelRequest r)
        {
            double length = WorldModels.StepperLength(r.P), cap = Math.Min(8.5, length * 0.25);
            StepperBody(b, length);
            StepperShaft(b.Rotating("shaft", P(0, 0, length + 2), V(0, 0, 1), P(0, 0, length + 24)), length);
            b.Solid(-21.15, -21.15, 0, 21.15, 21.15, length + 2);
            string[] coil = { "A+", "A-", "B+", "B-" };
            for (int i = 0; i < coil.Length; i++) b.Anchor(PadFor(r, coil[i]), P(27, 3 - 2 * i, cap / 2), V(1, 0, 0));
        }

        /// <summary>A handheld meter on its back, 75 × 148 × 36 mm: display, range switch and its four sockets.</summary>
        private static void HandMeter(PartBuilder b, ModelRequest r)
        {
            const double top = 36;
            b.Body(0x2A2D32u, 0.2).RoundedBox(0, 0, 0, 75, 148, top, 7, 5);
            foreach (int x in new[] { -1, 1 })
                foreach (int y in new[] { -1, 1 }) b[Mat.Plastic(0xC4622Du, 0.2)].RoundedBox(x * 30.5, y * 66, 2, 16, 18, top - 1, 6, 4);   // the holster's corners
            b[Mat.Plastic(0x15171Au, 0.35)].RoundedBox(0, -42, top - 1, 62, 38, 1.6, 0.7, 3);
            b[Mat.Plastic(0xA3AE96u, 0.5)].Box(0, -42, top + 0.7, 54, 29, 0.3);
            for (int i = 0; i < 4; i++) b[Mat.Plastic(0x8A8F97u, 0.2)].RoundedBox(-24 + 16 * i, -15, top - 1, 10, 6, 2.4, 1, 3);
            var dial = b[Mat.Plastic(0x17181Bu, 0.25)];
            dial.CylinderZ(0, 17, top, top + 2, 21, 48);
            dial.CylinderZ(0, 17, top + 2, top + 8, 14, 48);
            b[Mat.WhitePlastic].Box(0, 8.5, top + 8.1, 1.6, 10, 0.3);
            for (int i = 0; i < 9; i++)
            {
                double t = (-120 + 30 * i) * Math.PI / 180;
                b[Mat.WhitePlastic].CylinderZ(18 * Math.Sin(t), 17 - 18 * Math.Cos(t), top + 2, top + 2.15, 0.8, 10);
            }

            string[] sockets = { "A", "mA", "COM", "VΩ" };
            for (int i = 0; i < sockets.Length; i++)
            {
                double x = -24 + 16 * i, y = 57;
                using (b.At(x, y, 0))
                    b[Mat.Plastic(sockets[i] == "COM" ? 0x0E0F11u : 0xB3261Eu, 0.25)].Lathe(new[] { new Point(5.6, top), new Point(5.6, top + 2), new Point(2.6, top + 2), new Point(2.6, top + 0.05), new Point(0, top + 0.05) }, 28);
                b.Anchor(PadFor(r, sockets[i]), P(x, y, top + 2), V(0, 0, 1));
            }
        }

        /// <summary>A binding post on its foot, 20 × 16 × 16 mm: black for ground, red for a supply; the wire goes through its stud.</summary>
        private static void Post(PartBuilder b, uint colour, string pad)
        {
            b.Body(0x2F3238u, 0.2).RoundedBox(0, 0, 0, 20, 16, 5, 1.2, 4);
            b.Solid(-10, -8, 0, 10, 8, 16);
            foreach (int x in new[] { -1, 1 }) b[Mat.Metal(0xB9BDC2u, 0.8, 40)].CylinderZ(x * 7.6, 0, 5, 5.7, 1.6, 6);
            b[Mat.Metal(0xC9CDD2u, 0.9, 60)].CylinderZ(0, 0, 5, 9, 2.4, 24);
            var knob = b[Mat.Plastic(colour, 0.35)];
            knob.CylinderZ(0, 0, 9, 16, 4.6, 24);
            for (int i = 0; i < 16; i++) knob.CylinderZ(4.6 * Math.Cos(i * Math.PI / 8), 4.6 * Math.Sin(i * Math.PI / 8), 9.4, 15.6, 0.6, 8);
            b.Anchor(pad, P(0, 2.4, 7), V(0, 1, 0));
        }
    }
}
