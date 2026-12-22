using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Models3D
{
    /// <summary>
    /// [eyleyici-model] The wired parts that stand beside a board: fans, heaters, Peltier modules, pumps, solenoid valves,
    /// solenoids, holding magnets, coils and an ESC, as large as the physics takes them (CoreSim Automation/WorldGeometry.cs).
    /// The housing is the model's body, its leads hang out of it; a fan blows, a magnet pulls and a pump gives out through +Z.
    /// </summary>
    internal static partial class Gen
    {
        /// <summary>A wired actuator's own model; false for a part without one.</summary>
        internal static bool TryActuator(PartBuilder b, ModelRequest r)
        {
            switch (r.Id)
            {
                case "fan": CasedFan(b, r); return true;
                case "heater": Heater(b, r); return true;
                case "peltier": PeltierModule(b, r); return true;
                case "pump": LiquidPump(b, r); return true;
                case "solenoid-valve": SolenoidValve(b, r); return true;
                case "solenoid": PullSolenoid(b, r); return true;
                case "electromagnet": HoldingMagnet(b, r); return true;
                case "coil": AirCoil(b, r); return true;
                case "esc": Esc(b, r); return true;
                default: return false;
            }
        }

        private static string Plus(ModelRequest r) => PadOfPin(r, r.Def?.FindPin("+") != null ? "+" : r.Def?.FindPin("A") != null ? "A" : "1", "1");
        private static string Minus(ModelRequest r) => PadOfPin(r, r.Def?.FindPin("-") != null ? "-" : r.Def?.FindPin("B") != null ? "B" : "2", "2");

        /// <summary>One insulated wire straight out of a housing, bared over its last 2 mm.</summary>
        private static void Wire(PartBuilder b, Point3D from, Vector3D dir, double length, uint colour, double radius, string pad)
        {
            var end = from + dir * length;
            b[Mat.Plastic(colour, 0.35, 30)].Rod(from, end, radius, 12);
            b[Mat.Tin].Rod(end, end + dir * 2.0, radius * 0.6, 8);
            b.Anchor(pad, end + dir * 2.0, dir);
        }

        private static void CasedFan(PartBuilder b, ModelRequest r)
        {
            // "4010": 40 mm square, 10 mm deep; the blades' ring and hub as the physics takes them (Sandbox/WorldPhysics.Fans.cs)
            string body = r.Text("body", "4010");
            double s = 40, h = 10;
            if (body.Length >= 4 && int.TryParse(body.Substring(0, body.Length - 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int side) &&
                int.TryParse(body.Substring(body.Length - 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int deep) && side > 9 && deep > 4)
            {
                s = side;
                h = deep;
            }

            double ring = 0.475 * s, hub = 0.4 * ring, strut = Math.Max(0.8, 0.02 * s);
            var frame = b.Body(0x1F2023u, 0.15);
            frame.PlateWithHole(-s / 2, -s / 2, s / 2, s / 2, 0, h, 0, 0, ring, 48);
            frame.CylinderZ(0, 0, h - 1.6, h, hub, 32);
            for (int k = 0; k < 4; k++)
                using (b.At(Mx.Rz(45 + 90 * k)))
                    frame.BoxZ((hub + ring) / 2, 0, h - 1.4, ring - hub + 1.0, 2 * strut, 1.4);

            double hole = s < 50 ? 16 : s < 70 ? 25 : s < 100 ? 35.75 : 52.5;   // the screws' pattern: 32, 50, 71.5, 105 mm
            foreach (double x in new[] { -hole, hole })
                foreach (double y in new[] { -hole, hole })
                    b[Mat.Plastic(0x08080Au, 0.05)].CylinderZ(x, y, 0, h + 0.02, s < 50 ? 1.7 : 2.2, 16);

            var blade = Mat.Plastic(0x34363Bu, 0.3, 30);
            b[blade].CylinderZ(0, 0, 0.8, h - 1.8, hub - 0.4, 32);
            double low = 1.4, high = h - 2.6, tip = ring - 0.5, thick = Math.Max(0.6, 0.012 * s);
            const int blades = 7, sections = 5;
            for (int k = 0; k < blades; k++)
                using (b.At(Mx.Rz(360.0 * k / blades)))
                {
                    Point3D[] Section(int i)
                    {
                        double t = (double)i / (sections - 1), rr = hub - 0.6 + t * (tip - hub + 0.6), c = rr * Math.Sin(0.36), turn = 0.12 * t * tip;
                        return new[]
                        {
                            P(rr, -c + turn, low), P(rr, c + turn, high - thick), P(rr, c + turn, high), P(rr, -c + turn, low + thick)
                        };
                    }

                    for (int i = 0; i + 1 < sections; i++)
                    {
                        var a = Section(i);
                        var z = Section(i + 1);
                        b[blade].Hexa(a[0], a[1], a[2], a[3], z[0], z[1], z[2], z[3], i + 2 == sections, i == 0);
                    }
                }

            TopLabel(b, $"DC {F(r.Num("voltage", 5))}V", 0, 0, h + 0.02, hub * 1.5, hub * 0.5, Color.FromRgb(0xD8, 0xDA, 0xDE), 0, true);
            Leads(b, P(s / 2, s / 2 - 5, 2.2), V(1, 0, 0), 25, Plus(r), Minus(r), 0.6, 1.8);
            b.Heat(P(0, 0, h));
        }

        private static void Heater(PartBuilder b, ModelRequest r)
        {
            string rating = $"{F(r.Num("voltage", 12))}V {F(r.Num("power", 40))}W";
            if (r.Text("body", "cartridge-6x20").StartsWith("pad", StringComparison.OrdinalIgnoreCase))
            {
                b.Body(0xC9602Au, 0.1).RoundedBox(0, 0, 0, 50, 50, 1.5, 3, 5);
                b[Mat.Plastic(0xB4521Fu, 0.1)].RoundedBox(20.5, 0, 1.5, 7, 12, 1.2, 1.5, 4);   // the leads' patch
                TopLabel(b, rating, -4, 0, 1.52, 30, 8, Color.FromRgb(0x2A, 0x14, 0x0A), 0, true);
                Leads(b, P(24, 0, 1.4), V(1, 0, 0), 30, Plus(r), Minus(r), 0.7, 3);
                b.Heat(P(0, 0, 1.5));
                return;
            }

            // a cartridge lying along x: a stainless tube, its ceramic plug and two glass-sleeved wires
            using (b.At(Mx.Ry(90) * Mx.T(-10, 0, 3)))
            {
                b.Body(0xC4C8CEu, 0.85).Lathe(new[] { new Point(0, 0), new Point(2.7, 0), new Point(3.0, 0.3), new Point(3.0, 20), new Point(2.5, 20) }, 32);
                b[Mat.WhitePlastic].Cylinder(2.5, 19.0, 19.8, 28, false, true);
            }

            foreach (var (y, pad) in new[] { (-1.1, Plus(r)), (1.1, Minus(r)) }) Wire(b, P(9.7, y, 3), V(1, 0, 0), 24, 0xE6E2D6u, 0.75, pad);
            b.Heat(P(0, 0, 6));
        }

        private static void PeltierModule(PartBuilder b, ModelRequest r)
        {
            const double s = 40, h = 3.9, plate = 0.75;
            var ceramic = b.Body(0xF2F2EEu, 0.25);
            ceramic.BoxZ(0, 0, 0, s, s, plate);
            ceramic.BoxZ(0, 0, h - plate, s, s, plate);
            // 127 couples between them: the outer rows are all one sees
            var legs = b[Mat.Metal(0x8A8E96, 0.5, 30)];
            const int n = 16;
            const double pitch = 2.4;
            for (int i = 0; i < n; i++)
                for (int k = 0; k < n; k++)
                    if (i == 0 || k == 0 || i == n - 1 || k == n - 1)
                        legs.BoxZ((i - (n - 1) / 2.0) * pitch, (k - (n - 1) / 2.0) * pitch, plate, 1.4, 1.4, h - 2 * plate);
            TopLabel(b, r.Num("imax", 6.4) < 4 ? "TEC1-12703" : "TEC1-12706", 0, 0, h + 0.02, 26, 5, Color.FromRgb(0x3A, 0x3C, 0x42), 0, true);
            Leads(b, P(s / 2 - 1, 0, h / 2), V(1, 0, 0), 30, Plus(r), Minus(r), 0.75, 24);
            b.Heat(P(0, 0, h));
        }

        private static void LiquidPump(PartBuilder b, ModelRequest r)
        {
            // 40 × 30 × 35 mm: the motor's case, the impeller's chamber with its inlet on −X, the hose's barb up
            double barb = Math.Max(1.5, Math.Min(7, r.Num("hose.d", 8) / 2));
            var body = b.Body(0x24272Eu, 0.2);
            body.RoundedBox(0, 0, 0, 40, 30, 26, 3, 5);
            var up = new List<Point> { new Point(barb, 26) };
            for (int i = 0; i < 3; i++)
            {
                up.Add(new Point(barb, 27.2 + 2.4 * i));
                up.Add(new Point(barb + 0.5, 27.2 + 2.4 * i));
                up.Add(new Point(barb, 29.4 + 2.4 * i));
            }

            up.Add(new Point(barb, 35));
            up.Add(new Point(barb - 1.0, 35));
            using (b.At(-11, 0, 0)) body.Lathe(up, 28);
            b[Mat.Plastic(0x08080Au, 0.05)].CylinderZ(-11, 0, 34.4, 34.6, barb - 1.0, 24);
            for (int i = 0; i < 5; i++) b[Mat.Plastic(0x08080Au, 0.05)].Box(-20, 0, 6 + 3.2 * i, 0.3, 16, 1.4);   // the inlet's slots
            TopLabel(b, $"DC {F(r.Num("voltage", 12))}V\n{F(r.Num("flow", 240))} L/h", 7, 0, 26.02, 20, 12, Color.FromRgb(0xD8, 0xDA, 0xDE), 0, true);
            Leads(b, P(19.5, 0, 20), V(1, 0, 0), 25, Plus(r), Minus(r), 0.8, 2.2);
            b.Heat(P(8, 0, 26));
        }

        private static void SolenoidValve(PartBuilder b, ModelRequest r)
        {
            // 35 × 25 × 30 mm: its ports along x, the seat between them, the coil over it on the armature's tube
            var body = b.Body(0xE9E9E4u, 0.2);
            body.RoundedBox(0, 0, 0, 19, 25, 12, 2, 4);
            foreach (int way in new[] { -1, 1 })
            {
                body.Rod(P(way * 9, 0, 7), P(way * 17.5, 0, 7), 5.6, 28);
                for (int i = 0; i < 4; i++) body.Rod(P(way * (11.4 + 1.5 * i), 0, 7), P(way * (12.1 + 1.5 * i), 0, 7), 6.0, 28);   // threads
                b[Mat.Plastic(0x08080Au, 0.05)].Rod(P(way * 17.5, 0, 7), P(way * 17.54, 0, 7), 3.8, 24);
            }

            body.CylinderZ(0, 0, 12, 30, 3.2, 24);
            b[Mat.Plastic(0x1B1C1Fu, 0.25)].CylinderZ(0, 0, 13.2, 27.0, 9.6, 36);
            var yoke = b[Mat.Steel];
            yoke.BoxZ(0, 0, 12, 14, 21, 1.2);
            yoke.BoxZ(0, 0, 27, 14, 21, 1.2);
            yoke.BoxZ(0, -10.5, 12, 14, 1.2, 16.2);
            yoke.BoxZ(0, 10.5, 12, 14, 1.2, 16.2);
            b[Mat.Nickel].Extrude(MeshBuilder.Circle(0, 0, 4.6, 6), 28.2, 29.8);
            Leads(b, P(9, 0, 24), V(1, 0, 0), 25, Plus(r), Minus(r), 0.7, 3);
            b.Heat(P(0, 0, 28));
        }

        private static void PullSolenoid(PartBuilder b, ModelRequest r)
        {
            // 10.2 × 8 × 16 mm open frame, its bore up: the plunger is the steel pin the world puts in it
            var frame = b.Body(0xB9BEC6u, 0.8);
            frame.BoxZ(0, 0, 0, 10.2, 8, 1.2);
            frame.PlateWithHole(-5.1, -4, 5.1, 4, 14.8, 16, 0, 0, 2.1, 28);
            frame.BoxZ(-4.5, 0, 0, 1.2, 8, 16);
            frame.BoxZ(4.5, 0, 0, 1.2, 8, 16);
            b[Mat.Plastic(0xB5522Bu, 0.35)].CylinderZ(0, 0, 1.2, 14.6, 3.8, 32);
            b[Mat.Plastic(0x08080Au, 0.05)].CylinderZ(0, 0, 14.6, 14.7, 2.1, 24);
            Leads(b, P(5.0, 0, 3), V(1, 0, 0), 13, Plus(r), Minus(r), 0.45, 1.6);
            b.Heat(P(0, 0, 16));
        }

        private static void HoldingMagnet(PartBuilder b, ModelRequest r)
        {
            // a steel cup and its pole, the coil potted between them: the face that holds is up
            double d = Math.Max(5, r.Num("diameter", 20)), h = d == 20 ? 15 : 0.8 * d, o = d / 2, pole = 0.27 * d, lip = Math.Max(0.6, 0.07 * d);
            b.Body(0xC4C8CEu, 0.85).Lathe(new[]
            {
                new Point(0, 0), new Point(o - 0.4, 0), new Point(o, 0.4), new Point(o, h), new Point(o - lip, h), new Point(o - lip, h - 0.8), new Point(pole, h - 0.8),
                new Point(pole, h), new Point(0, h)
            }, 40);
            b[Mat.Plastic(0x16171Au, 0.3)].Lathe(new[] { new Point(o - lip, h - 0.3), new Point(pole, h - 0.3) }, 40);
            Leads(b, P(o - 0.3, 0, 3), V(1, 0, 0), 25, Plus(r), Minus(r), 0.6, 1.8);
            b.Heat(P(0, 0, h));
        }

        private static void AirCoil(PartBuilder b, ModelRequest r)
        {
            // as wound: its layers from its wire and length (Sandbox/WorldPhysics.Induction.cs), open from end to end
            var o = new WorldObject { Kind = WorldObjectKind.Component, PartId = "coil" };
            foreach (var kv in r.P) o.Parameters[kv.Key] = kv.Value;
            var (outer, wall, length, _) = WorldPhysics.CoilBody(o);
            double ro = outer * 500, ri = Math.Max(0.2, ro - wall * 1000), l = length * 1000, rim = Math.Min(1, l / 6), inset = Math.Min(0.4, (ro - ri) * 0.3);
            b.Body(0xE4E2DAu, 0.15).Lathe(new[]
            {
                new Point(ri, 0), new Point(ro, 0), new Point(ro, rim), new Point(ro - inset, rim), new Point(ro - inset, l - rim), new Point(ro, l - rim), new Point(ro, l),
                new Point(ri, l), new Point(ri, 0)
            }, 48);
            int turns = Math.Max(3, Math.Min(20, (int)((l - 2 * rim) / 0.35)));
            var winding = new List<Point> { new Point(ro - inset + 0.02, rim) };
            for (int i = 0; i < turns; i++)
            {
                double z0 = rim + (l - 2 * rim) * i / turns, dz = (l - 2 * rim) / turns;
                winding.Add(new Point(ro - inset + 0.02 + Math.Min(0.12, inset * 0.4), z0 + dz / 2));
                winding.Add(new Point(ro - inset + 0.02, z0 + dz));
            }

            b[Mat.Copper].Lathe(winding, 48);
            Leads(b, P(ro - 0.3, 0, rim / 2 + 0.3), V(1, 0, 0), Math.Min(25, 2.2 * ro), Plus(r), Minus(r), 0.45, 2);
            b.Heat(P(0, 0, l));
        }

        private static void Esc(PartBuilder b, ModelRequest r)
        {
            // 30 × 16 × 6 mm in its shrink wrap: the battery's wires and the signal lead on −X, the motor's on +X
            b.Body(0x17181Bu, 0.45).RoundedBox(0, 0, 0, 30, 16, 6, 2, 5);
            TopLabel(b, $"{F(r.Num("imax", 20))}A ESC\nBLHeli_S", 0, 0, 6.02, 22, 10, Color.FromRgb(0xE8, 0xEA, 0xEE), 0, true);
            foreach (var (pin, fallback, x, y, colour, radius) in new[]
                     {
                         ("B+", "1", -1, 5.2, 0xC8282Cu, 1.1), ("B-", "2", -1, -5.2, 0x1E1E22u, 1.1), ("SIG", "3", -1, 1.0, 0xE8E8E2u, 0.55), ("5V", "4", -1, -1.0, 0xC8282Cu, 0.55),
                         ("M+", "5", 1, 3.5, 0xC8282Cu, 1.0), ("M-", "6", 1, -3.5, 0x1E1E22u, 1.0)
                     })
                Wire(b, P(x * 14.5, y, 3), V(x, 0, 0), 18, colour, radius, PadOfPin(r, pin, fallback));
            b.Heat(P(0, 0, 6));
        }
    }
}
