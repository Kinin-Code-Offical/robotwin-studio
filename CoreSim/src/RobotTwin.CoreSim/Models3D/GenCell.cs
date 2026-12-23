using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [hucre-model] A robot cell's parts, in millimetres in the part's own frame (+X forward, +Z up; a tool's +Z is its approach):
    /// three arms with a piece for each link, tools whose fingers and cup move, a conveyor with its belt, light curtain, pallet,
    /// fence, pedestal, pneumatics, hydraulics, PLC, remote I/O and the safety parts. What moves is a piece of its own, named as
    /// <see cref="CellState"/> places it; "state" is the lamp it colours. The numbers are the ones the physics holds the parts by.
    /// </summary>
    public static partial class Gen
    {
        // off-white castings, graphite drives, a steel-blue accent
        private const uint CellWhite = 0xE4E6E9, CellGraphite = 0x2B2D31, CellDark = 0x44474D, CellAccent = 0x2F7FA8, CellSteel = 0xB4B8BF, CellAlu = 0xC3C7CD, CellBlack = 0x1B1C1F,
            CellYellow = 0xE2B93B, CellBlue = 0x22416E, CellTerminal = 0x3F8F4E, CellGold = 0xD9B04C;

        /// <summary>The parameters a cell part's shape hangs on: any other (a program, a speed) leaves its model as it is.</summary>
        private static readonly string[] CellShapeKeys =
        {
            "model", "stroke", "diameter", "cups", "length", "width", "height", "feed", "box", "opening", "opening_w", "size_x", "size_y", "size", "bore", "rod", "plate", "tank"
        };

        internal static bool ShapesCell(string parameter) => CellShapeKeys.Contains(parameter, StringComparer.OrdinalIgnoreCase);

        /// <summary>A robot cell's part; false for any other.</summary>
        internal static bool TryCell(PartBuilder b, ModelRequest r)
        {
            if (r.Def == null || !CellParts.IsCellPart(r.Id)) return false;
            Cell(b, new CellMaker(b, r.Def, r.P));
            return true;
        }

        /// <summary>A feeder's carton, centred: brown board, tape over its top, a white label.</summary>
        internal static void Carton(PartBuilder b, double sx, double sy, double sz)
        {
            using (b.At(Mx.S(1, -1, 1)))
            {
                b[Mat.Plastic(0xB88A57u, 0.05)].Box(0, 0, 0, sx, sy, sz);
                b[Mat.Plastic(0xD8B886u, 0.3)].Box(0, 0, sz / 2 + 0.05, sx + 0.8, Math.Min(50, sy * 0.35), 0.3);
                foreach (int s in new[] { -1, 1 }) b[Mat.Plastic(0xD8B886u, 0.3)].Box(s * (sx / 2 + 0.2), 0, sz / 2 - 15, 0.4, Math.Min(50, sy * 0.35), 30);
                b[Mat.Plastic(0xF0F0ECu, 0.05)].Box(sx * 0.12, -sy / 2 - 0.2, 0, sx * 0.45, 0.4, sz * 0.45);
                b[Mat.Plastic(0x222224u, 0)].Box(sx * 0.12, -sy / 2 - 0.5, -sz * 0.08, sx * 0.3, 0.3, sz * 0.06);
                foreach (double z in new[] { 0.10, 0.03 }) b[Mat.Plastic(0x222224u, 0)].Box(sx * 0.06, -sy / 2 - 0.5, sz * z, sx * 0.22, 0.3, sz * 0.025);
            }
        }

        /// <summary>What a cell part is drawn with: painted faces by colour, bars along an axis, and its terminals by name.</summary>
        private readonly struct CellMaker
        {
            private readonly PartDefinition _def;

            public CellMaker(PartBuilder b, PartDefinition def, IReadOnlyDictionary<string, string> p) => (B, _def, P) = (b, def, p);

            public PartBuilder B { get; }

            public IReadOnlyDictionary<string, string> P { get; }

            public string Id => _def.Id;

            public CellMaker On(PartBuilder piece) => new CellMaker(piece, _def, P);

            /// <summary>A piece that moves by itself.</summary>
            public CellMaker Piece(string name) => On(B.Rotating(name, P(0, 0, 0), V(0, 0, 1)));

            public double Num(string key, double fallback) => CellParts.Num(P, key, fallback);

            public MeshBuilder this[uint rgb] => B[Mat.Plastic(rgb, 0.18, 24)];

            public MeshBuilder Metal(uint rgb) => B[Mat.Metal(rgb, 0.6, 40)];

            /// <summary>Turned or ground steel.</summary>
            public MeshBuilder Bright(uint rgb = CellSteel) => B[Mat.Metal(rgb, 0.8, 60)];

            /// <summary>Painted castings.</summary>
            public MeshBuilder Cast => B[Mat.Plastic(CellWhite, 0.32, 30)];

            public void Box(uint c, double cx, double cy, double cz, double sx, double sy, double sz) => this[c].Box(cx, cy, cz, sx, sy, sz);

            public void CylX(uint c, double x0, double x1, double cy, double cz, double r, int seg = 28) => this[c].Rod(P(x0, cy, cz), P(x1, cy, cz), r, seg);

            public void CylY(uint c, double cx, double y0, double y1, double cz, double r, int seg = 28) => this[c].Rod(P(cx, y0, cz), P(cx, y1, cz), r, seg);

            public void CylZ(uint c, double cx, double cy, double z0, double z1, double r, int seg = 28) => this[c].CylinderZ(cx, cy, z0, z1, r, seg);

            /// <summary>A drive's housing from a to b: ribbed to cool, its cover's rim rounded, a cap in the accent's colour on its end.</summary>
            public void Drive(Point3D a, Point3D b, double r)
            {
                double l = (b - a).Length, c = r * 0.12, rib = Math.Max(1.2, r * 0.05);
                using (B.At(Mx.Along(a, b)))
                {
                    var rim = Enumerable.Range(0, 6).Select(i => i * Math.PI / 10).Select(t => new Point(r - c + c * Math.Cos(t), l - c + c * Math.Sin(t)));
                    this[CellGraphite].Lathe(new[] { new Point(0, 0), new Point(r, 0), new Point(r, 0) }.Concat(rim).Concat(new[] { new Point(0, l), new Point(0, l) }).ToList(), 36);
                    for (double z = l * 0.18; z < l * 0.72; z += rib * 2.6) this[CellGraphite].Cylinder(r + rib * 0.6, z, z + rib, 36);
                    this[CellAccent].Cylinder(r * 0.62, l - 0.2, l + r * 0.03, 30);
                }
            }

            public void Terminals(IEnumerable<string> pins, Func<int, Point3D> at, Vector3D way)
            {
                int i = 0;
                foreach (string pin in pins)
                {
                    string pad = _def.FindPin(pin) is { } d ? _def.ResolvePad(d, P) : pin;
                    B.Anchor(pad, at(i++), way);
                }
            }

            /// <summary>The lamp that shows what the machine is doing.</summary>
            public MeshBuilder Lamp => B.Lamp(CellState.LampName);
        }

        private static void Cell(PartBuilder b, CellMaker k)
        {
            if (CellGeometry.BoxOf(k.Id, k.P) is { } box) b.Solid(box.Min.X * 1000, -box.Min.Y * 1000, box.Min.Z * 1000, box.Max.X * 1000, -box.Max.Y * 1000, box.Max.Z * 1000);
            using (b.At(Mx.S(1, -1, 1)))   // (a part's own frame, not a footprint's)
            {
                switch (k.Id)
                {
                    case CellParts.ArmId: Arm(k); break;
                    case CellParts.GripperId: Gripper(k); break;
                    case CellParts.VacuumId: VacuumTool(k); break;
                    case CellParts.ConveyorId: Conveyor(k); break;
                    case CellParts.CurtainId: LightCurtain(k); break;
                    case CellParts.PalletId: Pallet(k); break;
                    case CellParts.FenceId: Fence(k); break;
                    case CellParts.ModbusIoId: RemoteIo(k); break;
                    case CellParts.PhotoId: PhotoEye(k); break;
                    case CellParts.LimitId: LimitSwitch(k); break;
                    case CellParts.EstopId: EmergencyStop(k); break;
                    case CellParts.SafetyRelayId: SafetyRelay(k); break;
                    case CellParts.DoorSwitchId: DoorSwitch(k); break;
                    case CellParts.RotaryId: RotaryActuator(k); break;
                    case CellParts.CylinderId: PneumaticCylinder(k); break;
                    case CellParts.HydraulicCylinderId: HydraulicCylinder(k); break;
                    case CellParts.PlcId: Plc(k); break;
                    case CellParts.CompressorId: Compressor(k); break;
                    case CellParts.HydraulicUnitId: HydraulicUnit(k); break;
                    default: Pedestal(k); break;
                }
            }
        }

        // ================================================================ arms

        private static void Arm(CellMaker k)
        {
            var model = ArmCatalog.Get(k.P.TryGetValue("model", out var id) ? id : null);
            bool small = model.Id == ArmCatalog.Desktop6;
            Point3D first;
            double step;
            var links = Enumerable.Range(1, model.Dof).Select(i => k.Piece(CellState.Link(i))).ToArray();
            switch (model.Id)
            {
                case ArmCatalog.Scara:
                    ScaraArm(k, links);
                    (first, step) = (P(-121, -60, 60), 9);
                    break;
                case ArmCatalog.Desktop6:
                    DesktopArm(k, links);
                    (first, step) = (P(-70, -40, 14), 6.2);
                    break;
                default:
                    IndustrialArm(k, links);
                    (first, step) = (P(-171, -52, 60), 8);
                    break;
            }

            // its controller's terminals on the back of the base: inputs, and outputs with 0 V under them
            double size = small ? 3 : 5;
            for (int row = 0; row < 2; row++)
            {
                double down = row * (small ? 7 : 14);
                var names = row == 0 ? CellParts.ArmInputs : CellParts.ArmOutputs.Append("GND").ToArray();
                for (int i = 0; i < names.Length; i++) k.Metal(CellGold).Box(first.X - 1, first.Y + step * 2 * i, first.Z - down, 2, size, size);
                k.Terminals(names, i => P(first.X - 2, first.Y + step * 2 * i, first.Z - down), V(-1, 0, 0));
            }

            k.Lamp.Sphere(first.X + 6, first.Y - 6, first.Z + (small ? 14 : 34), small ? 3 : 6, 16);
        }

        private static double Slab(Point3D p, double x, double y, double z, double hx, double hy, double hz, double r) => Blend.Box(p, P(x, y, z), V(hx, hy, hz), r);

        /// <summary>A six-axis arm of 850 mm (shoulder 330 up and 75 forward, upper arm 365, forearm 35 up and 405 out, flange 80 on).</summary>
        private static void IndustrialArm(CellMaker b, CellMaker[] l)
        {
            Vector3D x = V(1, 0, 0), y = V(0, 1, 0), z = V(0, 0, 1);

            // base: foot plate and bolts, a casting that runs into its connector box behind, the first bearing
            b[CellDark].RoundedBox(0, 0, 0, 270, 270, 18, 30);
            foreach (var (u, v) in new[] { (-105.0, -105.0), (105.0, -105.0), (-105.0, 105.0), (105.0, 105.0) }) b.Bright().CylinderZ(u, v, 18, 26, 9, 6);
            Blend.Skin(b.Cast, p =>
            {
                double d = Blend.Drum(p, P(0, 0, 84), z, 103, 66, 8);
                d = Blend.Join(d, Blend.Drum(p, P(0, 0, 22), z, 120, 10, 5), 34);
                d = Blend.Join(d, Slab(p, -118, 0, 78, 46, 68, 58, 10), 26);
                return Blend.Cut(d, 18 - p.Z, 1);
            }, new Rect3D(-172, -126, 14, 300, 252, 142), 7);
            b.CylZ(CellAccent, 0, 0, 128, 134, 104.5, 48);
            b.CylZ(CellGraphite, 0, 0, 149, 165, 98, 48);
            b[CellGraphite].RoundedBox(-163.5, 0, 26, 10, 126, 104, 4);

            // first link: turntable, column and the two cheeks the upper arm turns between
            var c = l[0];
            Blend.Skin(c.Cast, p =>
            {
                double d = Blend.Drum(p, P(0, 0, 184), z, 103, 19, 7);
                d = Blend.Join(d, Slab(p, 14, 0, 250, 84, 90, 66, 26), 30);
                foreach (int s in new[] { -1, 1 }) d = Blend.Join(d, Blend.Drum(p, P(75, s * 76, 330), y, 83, 20, 8), 22);
                double slot = Math.Min(Blend.Drum(p, P(75, 0, 330), y, 90, 56, 4), Slab(p, 180, 0, 400, 105, 56, 150, 4));
                return Blend.Cut(d, -slot, 6);
            }, new Rect3D(-108, -108, 160, 272, 216, 258), 7);
            c.Drive(P(75, -94, 330), P(75, -156, 330), 52);
            c.Drive(P(-74, 0, 196), P(-74, 0, 302), 41);
            c.CylY(CellGraphite, 75, 95, 99, 330, 56, 40);
            Ring(c, P(75, 99, 330), y, 46, 8, 3.2);

            // upper arm: one casting from shoulder to elbow with a pocket in each side
            var u2 = l[1];
            Blend.Skin(u2.Cast, p =>
            {
                double t = Math.Max(0, Math.Min(1, (p.Z - 330) / 365));
                double d = Slab(p, 75, 0, 512, 60 - 14 * t, 46 - 4 * t, 180, 20);
                d = Blend.Join(d, Blend.Drum(p, P(75, 0, 330), y, 76, 53, 9), 34);
                d = Blend.Join(d, Blend.Drum(p, P(75, 0, 695), y, 61, 49, 8), 30);
                foreach (int s in new[] { -1, 1 }) d = Blend.Cut(d, -Slab(p, 75, s * 52, 512, 27, 14, 104, 12), 5);
                return d;
            }, new Rect3D(-6, -58, 250, 162, 116, 512), 7);
            foreach (int s in new[] { -1, 1 }) u2[CellDark].Box(75, s * 37.6, 512, 40, 0.6, 150);

            // elbow: its cheeks beside the upper arm, the third drive on one, the fourth behind
            var e = l[2];
            Blend.Skin(e.Cast, p =>
            {
                double d = Slab(p, 140, 0, 728, 78, 66, 55, 20);
                foreach (int s in new[] { -1, 1 }) d = Blend.Join(d, Blend.Drum(p, P(75, s * 67, 695), y, 61, 15.5, 6), 16);
                d = Blend.Join(d, Blend.Drum(p, P(58, 0, 730), x, 45, 24, 6), 18);
                d = Blend.Join(d, Blend.Drum(p, P(212, 0, 730), x, 50, 12, 5), 12);
                double slot = Math.Min(Blend.Drum(p, P(75, 0, 695), y, 66, 51, 3), Slab(p, 75, 0, 610, 66, 51, 85, 3));
                return Blend.Cut(d, -slot, 5);
            }, new Rect3D(10, -86, 630, 218, 172, 158), 6);
            e.Drive(P(75, 82, 695), P(75, 134, 695), 44);
            e.Drive(P(40, 0, 730), P(-34, 0, 730), 39);
            Ring(e, P(75, -82.5, 695), V(0, -1, 0), 40, 8, 2.8);

            // forearm: the tube and the fork that holds the wrist
            var f = l[3];
            f.CylX(CellGraphite, 222, 231, 0, 730, 46, 40);
            Blend.Skin(f.Cast, p =>
            {
                double d = Blend.Drum(p, P(338, 0, 730), x, 42 - 0.02 * (p.X - 230), 108, 7);
                d = Blend.Join(d, Slab(p, 440, 0, 730, 16, 51, 35, 12), 22);
                foreach (int s in new[] { -1, 1 })
                {
                    d = Blend.Join(d, Slab(p, 460, s * 45.5, 730, 22, 6.5, 34, 5), 8);
                    d = Blend.Join(d, Blend.Drum(p, P(480, s * 45.5, 730), y, 35, 6.5, 3), 4);
                }

                return Blend.Cut(d, -Blend.Drum(p, P(480, 0, 730), y, 40, 38.6, 2), 3);
            }, new Rect3D(226, -56, 680, 294, 112, 100), 5);
            foreach (int s in new[] { -1, 1 })
            {
                f.CylY(CellGraphite, 480, s * 51.5, s * 55, 730, 24, 32);
                Ring(f, P(480, s * 55, 730), V(0, s, 0), 19, 6, 1.7);
            }

            // wrist and its nose
            var w = l[4];
            Blend.Skin(w.Cast, p => Blend.Join(Blend.Drum(p, P(480, 0, 730), y, 36, 37, 5), Blend.Drum(p, P(506, 0, 730), x, 31, 24, 4), 12), new Rect3D(442, -38, 692, 90, 76, 76), 4);
            w.CylX(CellAccent, 526, 532, 0, 730, 31.6, 40);

            // tool flange: its bolt circle, the dowel, the centring recess
            var t6 = l[5];
            t6.Bright().Rod(P(532, 0, 730), P(560, 0, 730), 31.5, 44);
            foreach (var (v, q) in new[] { (18.0, 0.0), (-18.0, 0.0), (0.0, 18.0), (0.0, -18.0) }) t6.CylX(CellBlack, 559.6, 560.2, v, 730 + q, 3.2, 12);
            t6.CylX(CellBlack, 559.6, 560.1, 0, 730, 10, 28);
            t6.Bright(0x8C9097).Rod(P(559.5, 12.7, 742.7), P(563, 12.7, 742.7), 2.5, 12);
        }

        /// <summary>Screw heads in a circle about an axis.</summary>
        private static void Ring(CellMaker k, Point3D at, Vector3D axis, double radius, int count, double screw)
        {
            using (k.B.At(Mx.Along(at, at + axis * 10)))
                for (int i = 0; i < count; i++)
                {
                    double t = 2 * Math.PI * (i + 0.5) / count;
                    k.Bright(0x9A9EA5).CylinderZ(radius * Math.Cos(t), radius * Math.Sin(t), 0, screw * 0.5, screw, 6);
                }
        }

        /// <summary>A SCARA of 250 + 250 mm, its quill 500 out.</summary>
        private static void ScaraArm(CellMaker b, CellMaker[] l)
        {
            var z = V(0, 0, 1);
            b[CellDark].RoundedBox(0, 0, 0, 240, 280, 15, 20);
            foreach (var (u, v) in new[] { (-105.0, -125.0), (105.0, -125.0), (-105.0, 125.0), (105.0, 125.0) }) b.Bright().CylinderZ(u, v, 15, 22, 6, 6);
            Blend.Skin(b.Cast, p =>
            {
                double d = Slab(p, -20, 0, 176, 100, 120, 162, 28);
                d = Blend.Join(d, Blend.Drum(p, P(0, 0, 326), z, 98, 14, 5), 26);
                return Blend.Cut(d, 15 - p.Z, 1);
            }, new Rect3D(-124, -124, 10, 226, 248, 336), 7);
            b.Box(CellGraphite, 79.6, 0, 180, 2, 150, 190);
            b.Box(CellAccent, 80, 0, 290, 2.4, 150, 8);
            b[CellGraphite].RoundedBox(-119.4, 0, 28, 4, 140, 76, 1.5);
            b.CylZ(CellGraphite, 0, 0, 339, 400, 90, 48);

            // inner arm, a flat casting between the two axes
            var a1 = l[0];
            Blend.Skin(a1.Cast, p =>
            {
                double t = Math.Max(0, Math.Min(1, p.X / 250));
                double d = Slab(p, 125, 0, 433, 110, 74 - 16 * t, 30, 10);
                d = Blend.Join(d, Blend.Drum(p, P(0, 0, 433), z, 95, 33, 9), 40);
                return Blend.Join(d, Blend.Drum(p, P(250, 0, 433), z, 68, 33, 9), 34);
            }, new Rect3D(-98, -98, 398, 420, 196, 70), 6);
            a1.CylZ(CellDark, 0, 0, 465.8, 468.5, 60, 44);
            Ring(a1, P(0, 0, 466), z, 74, 8, 3.2);
            a1.Box(CellAccent, 136, 0, 466.2, 110, 26, 1.2);

            // outer arm with the drives' cover over the quill
            var a2 = l[1];
            a2.CylZ(CellGraphite, 250, 0, 466, 477, 62, 44);
            Blend.Skin(a2.Cast, p =>
            {
                double d = Slab(p, 380, 0, 507, 130, 55, 30, 12);
                d = Blend.Join(d, Blend.Drum(p, P(250, 0, 507), z, 62, 31, 8), 26);
                return Blend.Join(d, Slab(p, 505, 0, 525, 68, 61, 84, 26), 28);
            }, new Rect3D(184, -66, 436, 394, 132, 178), 6);
            a2.CylZ(CellGraphite, 500, 0, 607, 640, 32, 36);
            a2.Box(CellAccent, 572.2, 0, 525, 1.6, 66, 12);
            a2.CylZ(CellDark, 500, 0, 436, 443, 24, 32);

            var q = l[2];
            q.B[Mat.Metal(0xD5D8DDu, 0.9, 60)].CylinderZ(500, 0, 180, 640, 10, 28);
            q.CylZ(CellGraphite, 500, 0, 640, 652, 15, 28);

            var t4 = l[3];
            t4.Bright().CylinderZ(500, 0, 168, 180, 25, 36);
            t4.Box(CellGraphite, 515, 0, 186, 6, 6, 12);
        }

        /// <summary>A desktop arm on hobby servos (shoulder 72 up, upper arm 105, forearm 98, flange 35 on): folded brackets round them.</summary>
        private static void DesktopArm(CellMaker b, CellMaker[] l)
        {
            void Servo(CellMaker k, double x, double y, double z, double sx, double sy, double sz)
            {
                k[CellBlue].Box(x, y, z, sx, sy, sz);
                k[0x16294Au].Box(x, y, z + sz * 0.28, sx + 0.4, sy + 0.4, 1.0);   // where its case is split
                k[0x16294Au].Box(x, y, z - sz * 0.28, sx + 0.4, sy + 0.4, 1.0);
            }

            void Hub(CellMaker k, double x, double y0, double y1, double z, double r)
            {
                k.CylY(CellWhite, x, y0, y1, z, r, 24);
                double top = Math.Abs(y1) > Math.Abs(y0) ? y1 : y0;
                k.Bright(0x9A9EA5).Rod(P(x, top, z), P(x, top + Math.Sign(top) * 0.8, z), r * 0.32, 12);
            }

            b.CylZ(0x26272B, 0, 0, 0, 40, 62, 48);
            b.Metal(CellAlu).CylinderZ(0, 0, 40, 45, 56, 48);
            b[0x26272B].RoundedBox(-58, 0, 2, 22, 70, 30, 4);

            var t = l[0];
            t.CylZ(CellWhite, 0, 0, 45, 52, 48, 40);
            foreach (int s in new[] { -1, 1 }) t.Metal(CellAlu).Box(0, s * 27, 66, 30, 3, 30);
            Servo(t, 0, -12, 71, 40, 20, 38);

            var u = l[1];
            foreach (int s in new[] { -1, 1 })
            {
                u.Metal(CellAlu).Box(0, s * 23.5, 124.5, 22, 3, 115);
                Hub(u, 0, s * 20, s * 22, 72, 10);
                Hub(u, 0, s * 25, s * 26.4, 177, 7);
            }

            u.Metal(CellAlu).Box(0, 0, 100, 18, 44, 3);

            var e = l[2];
            Servo(e, 6, 0, 177, 38, 20, 40);
            Hub(e, 0, 10, 13, 177, 9);
            e.Metal(CellAlu).Box(32, 0, 177, 18, 34, 3);

            var f = l[3];
            Servo(f, 52, 0, 177, 30, 22, 36);
            foreach (int s in new[] { -1, 1 }) f.Metal(CellAlu).Box(82, s * 15, 177, 36, 3, 22);

            var w = l[4];
            w.CylY(CellWhite, 98, -13, 13, 177, 9, 24);
            Servo(w, 112, 0, 177, 24, 22, 30);

            l[5].Metal(CellAlu).Rod(P(124, 0, 177), P(133, 0, 177), 14, 32);
        }

        // ================================================================ tools

        private static void Gripper(CellMaker k)
        {
            double stroke = Math.Max(4, k.Num("stroke", 60)), hx = ToolGeometry.GripperHousingX * 1000, hy = ToolGeometry.GripperHousingY * 1000, hz = ToolGeometry.GripperHousingZ * 1000;
            k.Bright().CylinderZ(0, 0, 0, 8, 31.5, 40);
            k[CellGraphite].RoundedBox(0, 0, 8, hx, hy, hz - 11, 8);
            k.Box(CellAccent, 0, -hy / 2 - 0.5, 40, 56, 1, 8);
            k.Bright().Box(0, 0, hz - 1.5, 80, 22, 3);   // the fingers' rail
            foreach (int sx in new[] { -1, 1 })
                foreach (int sy in new[] { -1, 1 }) k.Bright(0x9A9EA5).CylinderZ(sx * (hx / 2 - 9), sy * (hy / 2 - 9), hz - 3, hz - 1.6, 3.2, 6);
            double gap = ToolGeometry.FingerMinGap * 1000 + stroke, fy = ToolGeometry.FingerY * 1000, fz = ToolGeometry.FingerZ * 1000, fx = ToolGeometry.FingerX * 1000;
            for (int i = 0; i < 2; i++)
            {
                double side = i == 0 ? -1 : 1;
                var f = k.Piece(CellState.Finger(i));
                using (k.B.At(Mx.T(0, side * (gap / 2 + fy / 2), hz + fz / 2)))
                {
                    f.Metal(CellAlu).Box(0, 0, 0, fx, fy, fz);
                    f.Box(CellBlack, 0, -side * (fy / 2 + 0.8), fz / 2 - 22, fx - 4, 1.6, 36);   // its pad
                    for (int g = 0; g < 6; g++) f.Box(0x101113, 0, -side * (fy / 2 + 1.6), fz / 2 - 37 + 6 * g, fx - 5, 0.4, 2);
                }
            }
        }

        private static void VacuumTool(CellMaker k)
        {
            double d = Math.Max(10, k.Num("diameter", 50));
            var layout = ToolGeometry.CupLayout((int)Math.Max(1, k.Num("cups", 1)), d / 1000);
            double mount = ToolGeometry.VacuumMountZ * 1000, stem = ToolGeometry.VacuumStemZ * 1000, cup = ToolGeometry.VacuumCupZ * 1000;
            k.Bright().CylinderZ(0, 0, 0, 10, 31.5, 40);
            k.CylZ(CellGraphite, 0, 0, 10, layout.Count > 1 ? mount - 10 : mount, 30, 40);   // (under the plate of several)
            k.CylZ(CellAccent, 0, 0, 28, 33, 31, 40);
            k.Metal(CellGold).Rod(P(0, 29, mount - 12), P(0, 40, mount - 12), 4, 14);   // its hose fitting
            if (layout.Count > 1)
            {
                double x0 = layout.Min(c => c.X) * 1000 - 10, x1 = layout.Max(c => c.X) * 1000 + 10, y0 = layout.Min(c => c.Y) * 1000 - 10, y1 = layout.Max(c => c.Y) * 1000 + 10;
                k.Metal(CellAlu).Box((x0 + x1) / 2, (y0 + y1) / 2, mount - 5, x1 - x0, y1 - y0, 10);
            }

            foreach (var (x, y) in layout) k.Bright().CylinderZ(x * 1000, y * 1000, mount, mount + stem, 7, 20);
            var c0 = k.Piece(CellState.Cup);
            double z0 = mount + stem;
            foreach (var (x, y) in layout)
                using (k.B.At(Mx.T(x * 1000, y * 1000, 0)))
                {
                    // (its bellows' folds, and the lip that seals)
                    c0[CellBlack].Frustum(d * 0.22, d * 0.30, z0, z0 + cup * 0.25, 36);
                    c0[CellBlack].Frustum(d * 0.38, d * 0.30, z0 + cup * 0.25, z0 + cup * 0.5, 36);
                    c0[CellBlack].Frustum(d * 0.30, d * 0.40, z0 + cup * 0.5, z0 + cup * 0.75, 36);
                    c0[0x30343A].Frustum(d * 0.40, d * 0.5, z0 + cup * 0.75, z0 + cup, 40);
                }
        }

        // ================================================================ conveyor, light curtain, what only stands there

        private static void Conveyor(CellMaker k)
        {
            double L = k.Num("length", 1.6) * 1000, W = k.Num("width", 0.3) * 1000, H = k.Num("height", 0.6) * 1000;
            bool feed = k.P.TryGetValue("feed", out var fd) && fd.StartsWith("kut", StringComparison.OrdinalIgnoreCase);
            var (bx, by, bz) = CellParts.Size3(k.P, "box", (0.16, 0.12, 0.10));
            var alu = k.B[Mat.Metal(CellAlu, 0.5, 30)];
            foreach (double s in new[] { -1.0, 1.0 })
            {
                alu.Box(0, s * (W / 2 + 15), H - 32, L, 30, 64);
                k.Box(CellDark, 0, s * (W / 2 + 30.5), H - 32, L - 20, 1, 20);   // the profile's groove
            }

            k.Box(0x2A2B2F, 0, 0, H - 6, L - 40, W, 12);
            foreach (double s in new[] { -1.0, 1.0 }) k.CylY(CellSteel, s * (L / 2 - 22), -W / 2, W / 2, H - 30, 30, 32);
            foreach (double x in new[] { -(L / 2 - 120), L / 2 - 120 })
            {
                foreach (double s in new[] { -1.0, 1.0 })
                {
                    alu.Box(x, s * (W / 2 + 15), (H - 64) / 2, 40, 40, H - 64);
                    k.Box(CellDark, x, s * (W / 2 + 15), 4, 90, 70, 8);
                }

                alu.Box(x, 0, 220, 30, W + 30, 30);
            }

            if (L > 1300) alu.Box(0, 0, 220, L - 240, 30, 30);

            // [d9-11] the guides, broken over the reject gate when there is one
            double gap = (feed ? Math.Min(W / 1000, by + 0.03) : W / 1000) * 1000, openW = k.Num("opening_w", 0) * 1000, openAt = k.Num("opening", 0) * 1000;
            var rails = openW > 0
                ? new[] { (From: -L / 2 + 10, To: openAt - openW / 2), (From: openAt + openW / 2, To: L / 2 - 10) }
                : new[] { (From: -L / 2 + 10, To: L / 2 - 10) };
            foreach (double s in new[] { -1.0, 1.0 })
            {
                foreach (var (from, to) in rails)
                    if (to - from > 10) k.Box(0xEDEDEA, (from + to) / 2, s * (gap / 2 + 6), H + 25, to - from, 12, 46);
                for (double x = -L / 2 + 150; x < L / 2 - 100; x += 400)
                    if (rails.Any(r => x > r.From + 10 && x < r.To - 10)) alu.Box(x, s * (gap / 2 + 12 + (W / 2 + 15 - gap / 2 - 12) / 2), H + 20, 20, W / 2 + 15 - gap / 2 - 12, 10);
            }

            k.Box(CellYellow, L / 2 - 10, 0, H + 40, 20, W + 20, 80);   // the end stop
            k.Box(CellGraphite, L / 2 - 60, -(W / 2 + 34), H + 25, 24, 20, 34);   // the photo-eye, and its reflector across the belt
            k.Box(0xC8423A, L / 2 - 60, W / 2 + 33, H + 25, 22, 3, 30);
            k.Drive(P(L / 2 - 80, -(W / 2 + 42), H - 80), P(L / 2 - 80, -(W / 2 + 152), H - 80), 46);
            k.Box(CellDark, L / 2 - 80, -(W / 2 + 36), H - 80, 110, 12, 110);
            k[CellGraphite].Box(L / 2 - 240, -(W / 2 + 52), H - 130, 90, 44, 70);   // the terminals' box
            if (feed)
            {
                // the feeder's magazine over the infeed end
                double fx = -L / 2 + 30 + bx * 500, hx = bx * 500 + 25, hy = by * 500 + 25, top = H + bz * 1000 + 260;
                foreach (double sx in new[] { -1.0, 1.0 })
                {
                    foreach (double sy in new[] { -1.0, 1.0 }) k.Box(CellYellow, fx + sx * hx, sy * hy, (H + top) / 2 + 30, 16, 16, top - H - 60);
                    k.Box(CellYellow, fx, sx * hy, top - 8, 2 * hx + 16, 16, 16);
                    k.Box(CellYellow, fx + sx * hx, 0, top - 8, 16, 2 * hy, 16);
                }
            }

            // marks across the belt, a pitch apart, that go with it
            var belt = k.Piece(CellState.Belt);
            const double pitch = CellState.BeltPitch * 1000;
            for (double x = -L / 2 + 30; x <= L / 2 - 30 - pitch; x += pitch) belt.Box(0x46474D, x, 0, H + 0.4, 8, W - 12, 0.8);

            k.Lamp.Box(L / 2 - 60, -(W / 2 + 34), H + 45, 8, 8, 6);
            for (int i = 0; i < 3; i++) k.Metal(CellGold).Box(L / 2 - 270 + i * 30, -(W / 2 + 75), H - 130, 6, 2, 6);
            k.Terminals(new[] { "RUN", "SENSOR", "GND" }, i => P(L / 2 - 270 + i * 30, -(W / 2 + 76), H - 130), V(0, -1, 0));
        }

        private static void LightCurtain(CellMaker k)
        {
            double W = k.Num("width", 0.9) * 1000, Hc = k.Num("height", 1.2) * 1000, low = WorldPhysics.CurtainBase * 1000, top = low + Hc + 80;
            foreach (double s in new[] { -1.0, 1.0 })
            {
                double y = s * (W / 2 + 25);
                k.Box(CellDark, 0, y, 5, 130, 130, 10);
                k.Box(CellYellow, 0, y, top / 2 + 5, 50, 50, top - 10);
                k.Box(0x3A1414, 0, s * (W / 2 - 0.5), low + Hc / 2, 28, 1, Hc + 20);   // the window its light goes through
                k.Box(CellGraphite, 0, y, top + 6, 54, 54, 12);
            }

            k.Lamp.Box(0, -(W / 2 + 25), top + 14, 30, 30, 4);
            for (int i = 0; i < 2; i++) k.Metal(CellGold).Box(25.5, -(W / 2 + 25) - 8 + i * 16, 120, 2, 6, 6);
            k.Terminals(new[] { "OSSD", "GND" }, i => P(26, -(W / 2 + 25) - 8 + i * 16, 120), V(1, 0, 0));
        }

        private static void Pallet(CellMaker k)
        {
            const uint wood = 0xC9A16B, dark = 0xAE8753;
            double X = k.Num("size_x", 0.8) * 1000, Y = k.Num("size_y", 0.6) * 1000, H = k.Num("height", 0.144) * 1000, t = 22, block = H - 2 * t - 22;
            int boards = Math.Max(3, (int)Math.Round(Y / 120));
            double bw = Math.Min(140, (Y - (boards - 1) * 20) / boards);
            for (int i = 0; i < boards; i++)
            {
                double y = -Y / 2 + bw / 2 + i * (Y - bw) / (boards - 1);
                k.Box(i % 2 == 0 ? wood : 0xC29A64u, 0, y, H - t / 2, X, bw, t);
                foreach (double sx in new[] { -1.0, 0.0, 1.0 })
                    foreach (int n in new[] { -1, 1 }) k.Bright(0x8C8F94).CylinderZ(sx * (X / 2 - 50), y + n * bw * 0.28, H - 0.2, H + 0.05, 3.5, 10);   // nails
            }

            foreach (double sy in new[] { -1.0, 0.0, 1.0 })
            {
                double y = sy * (Y / 2 - 50);
                k.Box(dark, 0, y, H - t - 11, X, 100, 22);
                k.Box(wood, 0, y, t / 2, X, 100, t);
                foreach (double sx in new[] { -1.0, 0.0, 1.0 }) k.Box(dark, sx * (X / 2 - 50), y, t + block / 2, 100, 100, block);
            }
        }

        private static void Fence(CellMaker k)
        {
            double W = k.Num("width", 1.0) * 1000, H = k.Num("height", 1.6) * 1000;
            foreach (double s in new[] { -1.0, 1.0 })
            {
                k.Box(CellYellow, s * (W / 2 - 30), 0, H / 2, 50, 50, H);
                k.Box(CellDark, s * (W / 2 - 30), 0, 4, 110, 110, 8);
            }

            double x0 = -W / 2 + 60, x1 = W / 2 - 60, z0 = 120, z1 = H - 30;
            k.Box(CellGraphite, 0, 0, z0, x1 - x0, 22, 22);
            k.Box(CellGraphite, 0, 0, z1, x1 - x0, 22, 22);
            k.Box(CellGraphite, x0 + 8, 0, (z0 + z1) / 2, 16, 22, z1 - z0);
            k.Box(CellGraphite, x1 - 8, 0, (z0 + z1) / 2, 16, 22, z1 - z0);
            for (double x = x0 + 50; x < x1 - 20; x += 50) k.Box(0x3A3D42, x, 0, (z0 + z1) / 2, 3, 3, z1 - z0);
            for (double z = z0 + 50; z < z1 - 20; z += 50) k.Box(0x3A3D42, 0, 3, z, x1 - x0, 3, 3);
        }

        private static void Pedestal(CellMaker k)
        {
            double H = k.Num("height", 0.4) * 1000, S = k.Num("size", 0.4) * 1000;
            k[CellDark].RoundedBox(0, 0, 0, S, S, 20, 10);
            k[0x3A3D42].RoundedBox(0, 0, 20, S - 110, S - 110, H - 40, 20);
            k[CellDark].RoundedBox(0, 0, H - 20, S - 40, S - 40, 20, 10);
            foreach (var (x, y) in new[] { (-1.0, -1.0), (1.0, -1.0), (-1.0, 1.0), (1.0, 1.0) })
            {
                k.Bright().CylinderZ(x * (S / 2 - 25), y * (S / 2 - 25), 20, 34, 10, 6);
                k.Box(CellYellow, x * (S / 2 - 70), y * (S / 2 - 70), H / 2, 6, 6, H - 60);
            }
        }

        // ================================================================ control cabinet: remote I/O, PLC, safety relay

        /// <summary>A row of screw terminals along X, their wires going in at <paramref name="side"/>·Y.</summary>
        private static void TerminalRow(CellMaker k, int count, double x0, double pitch, double y, double z, double side)
        {
            for (int i = 0; i < count; i++)
            {
                double x = x0 + i * pitch;
                k.Box(CellTerminal, x, y, z, 8.6, 8, 14);
                k.Box(CellBlack, x, y + side * 3.8, z - 1, 5, 0.6, 5);
                k.Metal(CellSteel).CylinderZ(x, y, z + 7, z + 8.2, 2.2, 12);
            }
        }

        /// <summary>A DIN-rail I/O module, 100 × 70 × 60 mm: eight inputs on one side, eight outputs with GND on the other, an RJ45 socket; the serial header and the analog terminals on top.</summary>
        private static void RemoteIo(CellMaker k)
        {
            const double L = 100, W = 70, H = 60, pitch = 10, first = -L / 2 + 10;
            k[CellDark].Box(0, 0, 3.5, L - 10, 35, 7);   // rail clip
            k[0xC9CCD1].RoundedBox(0, 0, 7, L, W - 16, H - 7, 3);
            k[0x9EA3AA].Box(0, 0, H + 0.5, L - 12, W - 30, 1);
            k.Box(CellBlack, -L / 2 + 16, 0, H - 4, 16, 14, 9);   // RJ45
            TerminalRow(k, 8, first, pitch, -(W / 2 - 4), H - 14, -1);
            TerminalRow(k, 9, first, pitch, W / 2 - 4, H - 14, 1);
            var inner = new[] { "RX", "TX" }.Concat(CellParts.ModbusAnalogInputs).ToArray();
            double innerY = W / 2 - 12;
            void Plug(double x, double y, uint colour)
            {
                k.Box(colour, x, y, H + 4, 8.6, 6, 8);
                k.Metal(CellSteel).CylinderZ(x, y, H + 8, H + 9.2, 2.2, 12);
            }

            for (int i = 0; i < inner.Length; i++) Plug(first + i * pitch, -innerY, i < 2 ? 0x8A8F96u : 0x3F6E8Fu);
            for (int i = 0; i < CellParts.ModbusAnalogOutputs.Length; i++) Plug(first + i * pitch, innerY, 0x3F6E8Fu);
            k.Lamp.Box(14, 0, H + 1.5, 5, 5, 2);
            k.Terminals(CellParts.ModbusInputs, i => P(first + i * pitch, -W / 2, H - 14), V(0, -1, 0));
            k.Terminals(CellParts.ModbusOutputs.Append("GND"), i => P(first + i * pitch, W / 2, H - 14), V(0, 1, 0));
            k.Terminals(inner, i => P(first + i * pitch, -innerY, H + 8), V(0, 0, 1));
            k.Terminals(CellParts.ModbusAnalogOutputs, i => P(first + i * pitch, innerY, H + 8), V(0, 0, 1));
        }

        /// <summary>A compact PLC, 90 × 100 × 75 mm: its inputs along one side, its outputs along the other.</summary>
        private static void Plc(CellMaker k)
        {
            k[CellDark].Box(0, 0, 3.5, 80, 35, 7);   // rail clip
            k[0xD5D8DD].RoundedBox(0, 0, 7, 90, 84, 68, 3);
            k[0x9EA3AA].Box(0, 0, 75.5, 70, 50, 1);
            k.Box(CellBlack, 30, 0, 70, 14, 16, 12.6);   // programming port
            TerminalRow(k, 8, -40, 10, -46, 60, -1);
            TerminalRow(k, 9, -40, 10, 46, 60, 1);
            k.Lamp.Box(-30, 15, 76.6, 6, 6, 1.6);
            k.Terminals(CellParts.PlcInputs, i => P(-40 + i * 10, -50, 60), V(0, -1, 0));
            k.Terminals(CellParts.PlcOutputs.Append("GND"), i => P(-40 + i * 10, 50, 60), V(0, 1, 0));
        }

        /// <summary>A yellow safety relay, 22.5 mm on a DIN rail, its terminals in two rows.</summary>
        private static void SafetyRelay(CellMaker k)
        {
            k[CellDark].Box(0, 0, 3.5, 20, 35, 7);
            k[CellYellow].RoundedBox(0, 0, 7, 22.5, 114, 93, 2);
            k[CellGraphite].Box(11.4, 0, 60, 0.6, 26, 46);
            for (int i = 0; i < 4; i++)
                foreach (double side in new[] { -1.0, 1.0 })
                {
                    k[CellTerminal].Box(0, side * (40 + i * 4.5), 96.4, 5.4, 4, 8);
                    k.Metal(CellSteel).CylinderZ(0, side * (40 + i * 4.5), 100.4, 100.9, 1.5, 10);
                }

            k.Lamp.Box(11.9, 0, 70, 1, 5, 5);
            k.Terminals(new[] { "A1", "S11", "S12", "S21", "S22", "S33", "S34", "A2" }, i => P(0, -48 + i * 4.5, 100), V(0, 0, 1));
            k.Terminals(new[] { "13", "14", "23", "24", "31", "32" }, i => P(0, 24 + i * 4.5, 100), V(0, 0, 1));
        }

        // ================================================================ switches

        /// <summary>A photoelectric sensor, 30 × 20 × 50 mm, its lens on +X.</summary>
        private static void PhotoEye(CellMaker k)
        {
            k[CellGraphite].RoundedBox(0, 0, 0, 30, 20, 50, 2);
            k.Box(0x101114, 15.1, 0, 25, 0.8, 14, 30);
            foreach (double z in new[] { 17.0, 33.0 }) k.B[Mat.Clear(Color.FromArgb(0x70, 0x80, 0x20, 0x20), 0.6)].Rod(P(15, 0, z), P(15.9, 0, z), 5, 24);
            k.Box(CellDark, -15.5, 0, 8, 3, 12, 12);   // cable gland
            k.Lamp.Box(-6, 0, 50.6, 6, 6, 1.6);
            k.Terminals(new[] { "OUT", "GND" }, i => P(-17, -3 + i * 6, 8), V(-1, 0, 0));
        }

        /// <summary>A roller-lever limit switch, 30 × 30 × 60 mm, its lever along +X.</summary>
        private static void LimitSwitch(CellMaker k)
        {
            k.Metal(CellAlu).Box(0, 0, 22, 30, 30, 44);
            k[CellGraphite].Box(0, 0, 50, 22, 22, 12);
            k.Bright().Rod(P(0, -12, 52), P(0, 12, 52), 5, 20);
            k.Metal(CellSteel).Box(14, 0, 52, 24, 4, 6);
            k.CylY(CellBlack, 27, -5, 5, 52, 8, 28);
            k.Bright().Rod(P(27, -5.6, 52), P(27, 5.6, 52), 2.2, 12);
            k.Box(CellYellow, 0, -15.2, 22, 18, 0.6, 18);
            foreach (var (x, z) in new[] { (-11.0, 4.0), (11.0, 4.0), (-11.0, 40.0), (11.0, 40.0) }) k.Bright(0x9A9EA5).Rod(P(x, -15, z), P(x, -15.8, z), 2, 10);
            k.Terminals(new[] { "C", "NO", "NC" }, i => P(-15.5, -8 + i * 8, 10), V(-1, 0, 0));
        }

        /// <summary>An emergency stop: its yellow box and the red Ø40 mm mushroom; the lamp shows it pressed.</summary>
        private static void EmergencyStop(CellMaker k)
        {
            k[CellYellow].RoundedBox(0, 0, 0, 70, 70, 70, 4);
            k.CylZ(CellDark, 0, 0, 70, 78, 15, 32);
            var red = k.B[Mat.Plastic(0xC8262Bu, 0.5, 40)];
            var rim = Enumerable.Range(0, 8).Select(i => i * Math.PI / 14).Select(t => new Point(12 + 8 * Math.Cos(t), 87 + 8 * Math.Sin(t))).ToList();
            red.Lathe(new[] { new Point(0, 78), new Point(17, 78), new Point(17, 78), new Point(20, 81), new Point(20, 87) }.Concat(rim.Skip(1)).Append(new Point(0, 95)).ToList(), 44);
            k.Lamp.Box(0, -35.4, 55, 30, 1, 6);
            k.Terminals(new[] { "11", "12", "21", "22" }, i => P(-24 + i * 16, 35.5, 20), V(0, 1, 0));
        }

        /// <summary>A guard door's switch: the slot in its head takes the door's tongue from +X.</summary>
        private static void DoorSwitch(CellMaker k)
        {
            k[CellYellow].RoundedBox(0, 0, 0, 30, 30, 70, 2);
            k[CellGraphite].Box(0, 0, 80, 30, 30, 20);
            k.Box(CellBlack, 13, 0, 80, 5, 18, 4);
            foreach (double y in new[] { -10.0, 10.0 }) k.Bright(0x9A9EA5).Rod(P(15, y, 66), P(15.8, y, 66), 2, 10);
            k.Lamp.Box(15.4, 0, 60, 1, 6, 6);
            k.Terminals(new[] { "11", "12", "21", "22" }, i => P(-15.5, -9 + i * 6, 10), V(-1, 0, 0));
        }

        // ================================================================ pneumatics

        /// <summary>[d9-8] A rack-and-pinion rotary actuator: its body with the valve, the round table that turns on top.</summary>
        private static void RotaryActuator(CellMaker k)
        {
            k.Metal(CellAlu).RoundedBox(0, 0, 0, 110, 60, 50, 3);
            foreach (double end in new[] { -1.0, 1.0 })
            {
                k[0x5A5E66].RoundedBox(end * 52, 0, 0, 8, 61, 50.5, 1.5);
                foreach (var (y, z) in new[] { (-24.0, 7.0), (24.0, 7.0), (-24.0, 43.0), (24.0, 43.0) }) k.Bright(0x9A9EA5).Rod(P(end * 56, y, z), P(end * 57, y, z), 2.6, 6);
            }

            k[CellGraphite].Box(-30, 0, 57, 40, 30, 14);   // valve and coil
            k[CellBlue].Box(-58, 0, 59, 16, 24, 16);
            var table = k.Piece(CellState.Table);
            table.Metal(CellAlu).CylinderZ(0, 0, 51, 59, 25, 48);
            foreach (var (x, y) in new[] { (0.0, 17.0), (0.0, -17.0), (-17.0, 0.0) }) table[CellBlack].CylinderZ(x, y, 58.9, 59.1, 2.5, 12);
            table[CellDark].Box(18, 0, 60, 10, 4, 2);
            k.Lamp.Box(-58, 0, 67.8, 6, 6, 1.6);
            k.Terminals(new[] { "SOL", "SOL2", "EXT", "RET", "GND" }, i => P(-40 + i * 12, -30.5, 25), V(0, -1, 0));
        }

        /// <summary>[pneu] A profile cylinder with its 5/2 valve and coil on top; the rod slides out along +X.</summary>
        private static void PneumaticCylinder(CellMaker k)
        {
            double stroke = k.Num("stroke", 100), bore = k.Num("bore", 20), rod = k.Num("rod", 8), L = stroke + 60, S = bore + 12, front = L / 2, valve = Math.Min(46, L / 2);
            k.Metal(CellAlu).RoundedBox(0, 0, 0, L - 16, S, S, 2.5);
            foreach (double y in new[] { -1.0, 1.0 }) k.Box(0x6A6E75, 0, y * S / 2, S * 0.5, L - 17, 0.6, 3);   // the switches' grooves
            foreach (double end in new[] { -1.0, 1.0 }) k[0x5A5E66].RoundedBox(end * (L / 2 - 4), 0, 0, 8, S + 1, S + 0.5, 1.5);
            k[CellGraphite].Box(-L / 4, 0, S + 7, valve, S * 0.8, 14);
            k[CellBlue].Box(-L / 4 - valve / 2 - 9, 0, S + 9, 18, S * 0.75, 18);
            k.CylY(CellAccent, -L / 4 + 10, -S * 0.4, S * 0.4, S + 15, 2.5, 16);
            var r = k.Piece(CellState.Rod);
            double length = stroke + 30;
            r.Bright(0xD0D4D9).Rod(P(front + 20 - length, 0, S / 2), P(front + 20, 0, S / 2), rod / 2, 24);
            r.Metal(CellDark).Rod(P(front + 20, 0, S / 2), P(front + 26, 0, S / 2), rod * 0.9, 6);
            var (plateW, plateH) = WorldPhysics.PlateSize(k.P);
            if (plateW > 0) r.Metal(CellSteel).Box(front + 25, 0, S / 2, 10, plateW * 1000, plateH * 1000);   // [d9-11] the push plate
            k.Lamp.Box(-L / 4 - valve / 2 - 9, 0, S + 18.8, 6, 6, 1.6);
            k.Terminals(new[] { "SOL", "SOL2", "EXT", "RET", "GND" }, i => P(-L / 2 + 10 + i * 8, -(S / 2 + 0.5), S / 2), V(0, -1, 0));
        }

        /// <summary>[pneu] A compressor by its tank's volume: the tank on four feet, motor and pump on a plate over it, the pressure switch with its gauge.</summary>
        private static void Compressor(CellMaker k)
        {
            double s = Math.Pow(Math.Max(1, k.Num("tank", 24)) / 24, 1.0 / 3), L = 600 * s, R = 120 * s, axis = 40 * s + R, top = axis + R;
            var red = k.B[Mat.Plastic(0xB22A26u, 0.5, 40)];
            using (k.B.At(Mx.Along(P(-L / 2 + 6, 0, axis), P(L / 2 - 6, 0, axis))))
            {
                // the tank, its ends dished
                double l = L - 12, dish = 34 * s;
                var side = Enumerable.Range(0, 9).Select(i => i * Math.PI / 16).Select(t => new Point(R * Math.Cos(t), dish * Math.Sin(t))).ToList();
                red.Lathe(side.AsEnumerable().Reverse().Select(p => new Point(p.X, dish - p.Y)).Concat(side.Select(p => new Point(p.X, l - dish + p.Y))).ToList(), 48);
                foreach (double z in new[] { dish, l - dish }) red.Cylinder(R + 0.8 * s, z - 3 * s, z + 3 * s, 48);   // welds
            }

            foreach (var (x, y) in new[] { (-1.0, -1.0), (1.0, -1.0), (-1.0, 1.0), (1.0, 1.0) })
            {
                k.Box(CellDark, x * (L / 2 - 70 * s), y * R * 0.7, 27 * s, 30 * s, 20 * s, 54 * s);
                k.CylZ(CellBlack, x * (L / 2 - 70 * s), y * R * 0.7, 0, 8 * s, 14 * s, 20);
            }

            k.Metal(CellSteel).Box(-L * 0.1, 0, top + 4 * s, L * 0.55, R * 1.2, 8 * s);
            k.Drive(P(-L * 0.08, 0, top + 63 * s), P(-L * 0.32, 0, top + 63 * s), 53 * s);
            k.Metal(CellAlu).Box(L * 0.04, 0, top + 68 * s, 70 * s, 80 * s, 120 * s);   // the pump and its fins
            for (int f = 0; f < 6; f++) k.Metal(CellAlu).Box(L * 0.04, 0, top + 78 * s + f * 14 * s, 82 * s, 92 * s, 4 * s);
            k[CellBlue].Box(L * 0.3, 0, top + 30 * s, 70 * s, 60 * s, 60 * s);   // pressure switch, gauge
            k.Bright().Rod(P(L * 0.3, -30 * s, top + 40 * s), P(L * 0.3, -42 * s, top + 40 * s), 22 * s, 36);
            k.CylY(0xF2F2F2, L * 0.3, -42 * s, -43 * s, top + 40 * s, 19 * s, 36);
            k.Box(CellBlack, L * 0.3 + 4 * s, -43.3 * s, top + 44 * s, 1.6 * s, 0.6 * s, 14 * s);
            k.Metal(0xC9A227).Rod(P(L * 0.42 - 20 * s, -R * 0.9, axis), P(L * 0.42 - 20 * s, -R - 12 * s, axis), 8 * s, 20);   // outlet coupling
            // its signals in a box on the frame's side, where cables reach them from outside
            double face = 140 * s;
            k[CellBlue].Box(-L * 0.25, face - 9 * s, axis - 20 * s, 80 * s, 18 * s, 50 * s);
            k.Metal(CellDark).Box(-L * 0.25, (R * 0.9 + face - 18 * s) / 2, axis - 20 * s, 40 * s, face - 18 * s - R * 0.9 + 2, 30 * s);
            for (int i = 0; i < 3; i++)
            {
                k.Box(CellTerminal, -L * 0.25 - 20 * s + i * 20 * s, face - 1 * s, axis - 25 * s, 14 * s, 4 * s, 14 * s);
                k.Metal(CellSteel).CylinderZ(-L * 0.25 - 20 * s + i * 20 * s, face, axis - 18 * s, axis - 17 * s, 3 * s, 10);
            }

            k.Lamp.Box(L * 0.3, 0, top + 61 * s, 8, 8, 2);
            k.Terminals(new[] { "RUN", "PS", "GND" }, i => P(-L * 0.25 - 20 * s + i * 20 * s, face + 1 * s, axis - 25 * s), V(0, 1, 0));
            k.Metal(CellDark).Box(-60 * s, (R * 0.9 + face - 18 * s) / 2, axis - 20 * s, 30 * s, face - 18 * s - R * 0.9 + 2, 30 * s);
            Mains(k, -60 * s, face, axis - 25 * s, s);
        }

        /// <summary>The motor's supply: a box with its two terminals, its face at y = <paramref name="face"/>.</summary>
        private static void Mains(CellMaker k, double x, double face, double z, double s, double proud = 0)
        {
            k[0x8C9096].Box(x, face - 9 * s + proud, z + 5 * s, 60 * s, 18 * s, 50 * s);
            foreach (int side in new[] { -1, 1 })
            {
                k.Box(CellGraphite, x + side * 12 * s, face - 1 * s, z, 18 * s, 4 * s, 18 * s);
                k.Metal(CellSteel).CylinderZ(x + side * 12 * s, face, z + 9 * s, z + 10 * s, 4 * s, 10);
            }

            k.Terminals(new[] { CellParts.SupplyLine, CellParts.SupplyNeutral }, i => P(x + (i * 24 - 12) * s, face + 1 * s, z), V(0, 1, 0));
        }

        // ================================================================ hydraulics

        /// <summary>[hydr] A tie-rod cylinder by its bore and stroke: the barrel between square caps, its 4/3 valve with a coil at each end on top, a hose to each port.</summary>
        private static void HydraulicCylinder(CellMaker k)
        {
            double stroke = k.Num("stroke", 200), bore = k.Num("bore", 40), rod = k.Num("rod", 22), L = stroke + 120, S = bore + 30, axis = S / 2, front = L / 2;
            k.B[Mat.Plastic(0x1E3550u, 0.4, 36)].Rod(P(-L / 2 + 18, 0, axis), P(L / 2 - 18, 0, axis), bore / 2 + 8, 40);
            foreach (double end in new[] { -1.0, 1.0 })
            {
                k.Metal(0x3A3F46).Box(end * (L / 2 - 9), 0, axis, 18, S, S);
                k.Metal(0x5A5E66).Box(end * (L / 2 - 9), 0, S + 4, 14, 14, 8);
            }

            foreach (var (y, z) in new[] { (-1.0, -1.0), (1.0, -1.0), (-1.0, 1.0), (1.0, 1.0) })
            {
                var (a, b) = (P(-L / 2, y * (S / 2 - 6), axis + z * (S / 2 - 6)), P(L / 2, y * (S / 2 - 6), axis + z * (S / 2 - 6)));
                k.Bright().Rod(a, b, 2.5, 14);
                foreach (var (at, way) in new[] { (a, -1), (b, 1) }) k.Bright(0x9A9EA5).Rod(at, P(at.X + way * 4, at.Y, at.Z), 4.6, 6);   // nuts
            }

            double valve = Math.Min(54, L * 0.35), top = S + 22;
            k.Metal(CellSteel).Box(0, 0, top, valve + 10, S * 0.8, 8);
            k.Metal(0x5A5E66).Box(0, 0, (S + top - 4) / 2 - 1, valve * 0.7, S * 0.4, top - S);
            k[0x2E3238].Box(0, 0, top + 14, valve, S * 0.7, 20);
            foreach (double end in new[] { -1.0, 1.0 })
            {
                double cx = end * (valve / 2 + 17);
                k[CellBlue].Box(cx, 0, top + 14, 34, S * 0.62, 26);   // coil (A at the −X end, B at the +X end) and its plug
                k[0x1A1A1A].Box(cx + end * 6, 0, top + 30, 20, S * 0.4, 8);
                double from = end * (L / 2 - 9), to = end * (valve / 2 - 2);
                k[0x1A1A1A].Tube(new[] { P(from, 0, S + 6), P(from, 0, S + 14), P(from + (to - from) * 0.12, 0, top - 2), P(to, 0, top) }, 4.5, 14);   // hose to the port
            }

            var r = k.Piece(CellState.Rod);
            double length = stroke + 50;
            r.Bright(0xD8DCE0).Rod(P(front + 30 - length, 0, axis), P(front + 30, 0, axis), rod / 2, 32);
            r.Metal(CellDark).Box(front + 38, 0, axis, 16, rod * 1.6, rod * 1.6);
            r.Bright(0x9A9EA5).Rod(P(front + 38, -rod * 0.9, axis), P(front + 38, rod * 0.9, axis), rod * 0.3, 20);   // the clevis' pin
            k.Lamp.Box(0, 0, top + 24.8, 6, 6, 1.6);
            k.Terminals(new[] { "SOLA", "SOLB", "EXT", "RET", "GND" }, i => P(-L / 2 + 26 + i * 8, -(S / 2 + 0.5), axis), V(0, -1, 0));
        }

        /// <summary>[hydr] A power unit by its tank's volume: the tank and lid, the motor on its bell housing, the manifold with relief valve and gauge, filler, return filter, sight glass, the P and T outlets.</summary>
        private static void HydraulicUnit(CellMaker k)
        {
            double s = Math.Pow(Math.Max(1, k.Num("tank", 20)) / 20, 1.0 / 3), X = 250 * s, Y = 175 * s, H = 300 * s, lid = H + 10 * s, mx = -70 * s, vx = 140 * s;
            k.B[Mat.Plastic(0x3C4A3Eu, 0.4, 36)].RoundedBox(0, 0, 0, 2 * X, 2 * Y, H, 6 * s);
            k.Metal(CellSteel).Box(0, 0, H + 5 * s, 2 * X + 6 * s, 2 * Y + 6 * s, 10 * s);
            for (int i = -2; i <= 2; i++)
                foreach (int side in new[] { -1, 1 }) k.Bright(0x9A9EA5).CylinderZ(i * X * 0.46, side * (Y - 8 * s), lid, lid + 4 * s, 5 * s, 6);
            k.Metal(CellAlu).CylinderZ(mx, 0, lid, lid + 50 * s, 58 * s, 40);   // bell housing, motor, fan cover
            var blue = k.B[Mat.Plastic(0x2E5C8Au, 0.4, 36)];
            blue.CylinderZ(mx, 0, lid + 50 * s, lid + 200 * s, 70 * s, 44);
            for (int i = 0; i < 24; i++)
            {
                double t = 2 * Math.PI * i / 24;
                using (k.B.At(Mx.T(mx, 0, 0)))
                using (k.B.At(Mx.Rz(t * 180 / Math.PI))) blue.Box(72 * s, 0, lid + 122 * s, 6 * s, 2.4 * s, 130 * s);   // fins
            }

            k[CellDark].CylinderZ(mx, 0, lid + 200 * s, lid + 225 * s, 70 * s, 44);
            blue.Box(mx, -92 * s, lid + 150 * s, 50 * s, 36 * s, 50 * s);
            k.Metal(0x5A5E66).Box(vx, 0, lid + 32 * s, 100 * s, 90 * s, 64 * s);   // manifold, relief valve and its knob
            k.Bright().CylinderZ(vx + 25 * s, 20 * s, lid + 64 * s, lid + 98 * s, 11 * s, 24);
            k[0xC9A227].CylinderZ(vx + 25 * s, 20 * s, lid + 98 * s, lid + 112 * s, 16 * s, 12);
            k.Bright().Rod(P(vx - 20 * s, -45 * s, lid + 40 * s), P(vx - 20 * s, -60 * s, lid + 40 * s), 30 * s, 40);   // gauge
            k.CylY(0xF2F2F2, vx - 20 * s, -60 * s, -61 * s, lid + 40 * s, 26 * s, 40);
            k.Box(CellBlack, vx - 15 * s, -61.3 * s, lid + 46 * s, 2 * s, 0.6 * s, 20 * s);
            k[CellDark].CylinderZ(200 * s, 120 * s, lid, lid + 30 * s, 26 * s, 28);   // filler and breather
            k.Metal(0xB8BCC2).CylinderZ(40 * s, 120 * s, lid, lid + 80 * s, 30 * s, 32);   // return filter
            k[0x8FC8E8].Box(160 * s, -Y - 1, 150 * s, 24 * s, 2, 90 * s);   // sight glass
            k[0xC98A2A].Box(160 * s, -Y - 2.1, 138 * s, 16 * s, 0.4, 56 * s);   // the oil behind it
            foreach (double y in new[] { -22.0, 22.0 }) k[0x1A1A1A].Rod(P(vx + 50 * s, y * s, lid + 32 * s), P(X, y * s, lid + 32 * s), 9 * s, 20);
            k[CellBlue].Box(-150 * s, Y - 8.4 * s, 210 * s, 80 * s, 18 * s, 50 * s);   // (0.6 mm out of the tank's face)
            for (int i = 0; i < 3; i++)
            {
                k.Box(CellTerminal, -170 * s + i * 20 * s, Y - 1 * s, 205 * s, 14 * s, 4 * s, 14 * s);
                k.Metal(CellSteel).CylinderZ(-170 * s + i * 20 * s, Y, 212 * s, 213 * s, 3 * s, 10);
            }

            k.Lamp.Box(-150 * s, Y + 0.6 * s, 227 * s, 8, 3, 5);   // on the box's face: its top is in the tank
            k.Terminals(new[] { "RUN", "PS", "GND" }, i => P(-170 * s + i * 20 * s, Y + 1 * s, 205 * s), V(0, 1, 0));
            Mains(k, -60 * s, Y, 205 * s, s, 0.6 * s);
        }
    }
}
