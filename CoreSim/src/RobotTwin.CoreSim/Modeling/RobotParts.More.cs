using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [model-kutuphane] The library's further parts, each to the measures of the thing it holds or drives: board plates on
    /// the Arduino Uno's and the Raspberry Pi's own hole patterns, a hex standoff and a spacer for M3, an HC-SR04 holder, an
    /// N20 motor clamp, a cable clip, an 18650 cell holder, a spur gear with involute teeth, a GT2 pulley and a shaft coupler.
    /// </summary>
    public static partial class RobotParts
    {
        private static PartTemplate[] More() => new[]
        {
            new PartTemplate("uno-plate", "Arduino Uno montaj plakası", "Uno'nun kendi dört deliğinde (13,97/2,54 · 15,24/50,8 · 66,04/7,62 · 66,04/35,56 mm) ara ayaklı plaka, köşelerinde M3 delikleri.", "PLA", "#2E9E9E", new[]
            {
                new ParamSpec("x", "Genişlik", "mm", 80, 72, 200), new ParamSpec("y", "Derinlik", "mm", 62, 56, 200), new ParamSpec("t", "Kalınlık", "mm", 3, 1.5, 8),
                new ParamSpec("h", "Ayak yüksekliği", "mm", 5, 2, 20), new ParamSpec("hole", "Ayak deliği", "mm", 2.6, 1.5, 3.5)
            }, UnoPlate) { Category = "chassis" },
            new PartTemplate("rpi-plate", "Raspberry Pi montaj plakası", "Pi 3/4/5'in 58 × 49 mm delik deseninde (kenarlardan 3,5 mm) ara ayaklı plaka.", "PLA", "#C2457E", new[]
            {
                new ParamSpec("x", "Genişlik", "mm", 92, 88, 200), new ParamSpec("y", "Derinlik", "mm", 64, 60, 200), new ParamSpec("t", "Kalınlık", "mm", 3, 1.5, 8),
                new ParamSpec("h", "Ayak yüksekliği", "mm", 5, 2, 20), new ParamSpec("hole", "Ayak deliği", "mm", 2.6, 1.5, 3.5)
            }, RpiPlate) { Category = "chassis" },
            new PartTemplate("hex-standoff", "Altıgen ara parça (M3)", "Anahtar ağzı 5,5 mm altıgen; içinden M3 diş açılacak 2,5 mm delik.", "PLA", "#B9BFC9", new[]
            {
                new ParamSpec("s", "Anahtar ağzı", "mm", 5.5, 3, 20), new ParamSpec("l", "Boy", "mm", 10, 2, 80), new ParamSpec("hole", "Delik çapı", "mm", 2.5, 0, 12)
            }, HexStandoff),
            new PartTemplate("spacer", "Ara burç", "Vidaya geçen yuvarlak ara burç.", "PLA", "#8E98A8", new[]
            {
                new ParamSpec("od", "Dış çap", "mm", 7, 3, 40), new ParamSpec("id", "İç çap", "mm", 3.2, 1, 30), new ParamSpec("l", "Boy", "mm", 5, 1, 60)
            }, Spacer),
            new PartTemplate("hcsr04-holder", "HC-SR04 tutucu", "İki Ø16 dönüştürücü için 26 mm aralıklı Ø16,4 delikli ön plaka, iki M3 delikli taban ve destekler.", "PETG", "#2A2D34", new[]
            {
                new ParamSpec("w", "Genişlik", "mm", 50, 46, 80), new ParamSpec("h", "Ön plaka yüksekliği", "mm", 24, 20, 40), new ParamSpec("d", "Taban derinliği", "mm", 20, 12, 40),
                new ParamSpec("t", "Kalınlık", "mm", 2.5, 1.5, 5), new ParamSpec("spacing", "Delik aralığı", "mm", 26, 20, 40), new ParamSpec("hole", "Delik çapı", "mm", 16.4, 14, 20)
            }, Hcsr04Holder),
            new PartTemplate("n20-clamp", "N20 motor kelepçesi", "12 × 10 mm N20 dişli motor gövdesini tutan köprü, 18 mm aralıklı iki M2 delikli.", "PETG", "#5A6273", new[]
            {
                new ParamSpec("bw", "Gövde genişliği", "mm", 12.2, 8, 30), new ParamSpec("bh", "Gövde yüksekliği", "mm", 10.2, 6, 30), new ParamSpec("l", "Kelepçe boyu", "mm", 10, 4, 30),
                new ParamSpec("t", "Duvar kalınlığı", "mm", 1.6, 1, 4), new ParamSpec("spacing", "Delik aralığı", "mm", 18, 14, 40), new ParamSpec("hole", "Delik çapı", "mm", 2.2, 1.5, 3.5)
            }, N20Clamp),
            new PartTemplate("cable-clip", "Kablo klipsi", "Bir M3 vidayla yüzeye tutturulan, üstten geçmeli kablo klipsi.", "PETG", "#E8E4D8", new[]
            {
                new ParamSpec("d", "Kablo çapı", "mm", 6, 2, 20), new ParamSpec("w", "Genişlik", "mm", 8, 4, 20), new ParamSpec("t", "Kalınlık", "mm", 1.6, 1, 4),
                new ParamSpec("hole", "Vida deliği", "mm", 3.2, 2, 5)
            }, CableClip),
            new PartTemplate("cell-18650", "18650 pil yatağı", "Yan yana 18650 hücreleri için oluklu yatak; uçlarda kontak yuvaları.", "PETG", "#4A5060", new[]
            {
                new ParamSpec("n", "Hücre sayısı", "", 2, 1, 6, true), new ParamSpec("d", "Hücre çapı", "mm", 18.6, 14, 34), new ParamSpec("len", "Hücre boyu", "mm", 65.5, 40, 80),
                new ParamSpec("wall", "Duvar kalınlığı", "mm", 2, 1.2, 4)
            }, Cell18650) { Category = "power" },
            new PartTemplate("spur-gear", "Düz dişli", "Evolvent dişli (20° basınç açısı): modül ve diş sayısından adım dairesi m·z, diş üstü m·(z + 2).", "Naylon", "#E0A030", new[]
            {
                new ParamSpec("m", "Modül", "mm", 1, 0.3, 5), new ParamSpec("z", "Diş sayısı", "", 20, 8, 150, true), new ParamSpec("t", "Kalınlık", "mm", 6, 1, 50),
                new ParamSpec("bore", "Mil deliği", "mm", 5, 0, 60)
            }, SpurGear) { Category = "motion" },
            new PartTemplate("gt2-pulley", "GT2 kasnağı", "GT2 kayış (2 mm adım) için dişli kasnak: 20 dişte adım dairesi 12,73 mm; iki flanş ve setuskur delikli göbek.", "PLA", "#8E6CC8", new[]
            {
                new ParamSpec("z", "Diş sayısı", "", 20, 12, 60, true), new ParamSpec("belt", "Kayış genişliği", "mm", 6, 3, 15), new ParamSpec("bore", "Mil deliği", "mm", 5, 2, 12),
                new ParamSpec("hub", "Göbek boyu", "mm", 7, 0, 20)
            }, Gt2Pulley) { Category = "motion" },
            new PartTemplate("coupler", "Mil kaplini", "İki mili uç uca bağlayan kaplin; her yarısında bir M3 setuskur deliği.", "Alüminyum", "#B9BFC9", new[]
            {
                new ParamSpec("od", "Dış çap", "mm", 19, 8, 50), new ParamSpec("l", "Boy", "mm", 25, 10, 80), new ParamSpec("d1", "Birinci mil", "mm", 5, 1, 30),
                new ParamSpec("d2", "İkinci mil", "mm", 8, 1, 30)
            }, Coupler) { Category = "motion" },
        };

        // ------------------------------------------------------------------ board plates

        private static PolyMesh BoardPlate(Func<string, double> p, (double X, double Y)[] holes, double boardX, double boardY)
        {
            double x = p("x"), y = p("y"), t = p("t"), h = p("h"), hole = p("hole");
            // the board centred on the plate, its own holes measured from its lower left corner
            var at = holes.Select(c => (c.X - boardX / 2, c.Y - boardY / 2)).ToArray();
            var corners = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(c => SketchShape.Circle(3.2, c.Item1 * (x / 2 - 4.5), c.Item2 * (y / 2 - 4.5))).ToList();
            var plate = Slab(x, y, 3, 0, t, corners);
            var feet = at.Select(c => Cyl(6, 2, t - 0.01, t + h, c.Item1, c.Item2, 24)).ToArray();
            var body = Csg.Apply(plate, feet, BooleanOp.Union);
            return Subtract(body, at.Select(c => Cyl(hole, 2, t * 0.5, t + h + 1, c.Item1, c.Item2, 20)));
        }

        // Arduino Uno R3: 68.6 × 53.3 mm, its four holes from the board's lower left corner (Arduino's drawing).
        private static PolyMesh UnoPlate(Func<string, double> p) =>
            BoardPlate(p, new[] { (13.97, 2.54), (15.24, 50.8), (66.04, 7.62), (66.04, 35.56) }, 68.6, 53.3);

        // Raspberry Pi 3/4/5: 85 × 56 mm, holes 3.5 mm in from its corner end, 58 × 49 apart.
        private static PolyMesh RpiPlate(Func<string, double> p) =>
            BoardPlate(p, new[] { (3.5, 3.5), (61.5, 3.5), (3.5, 52.5), (61.5, 52.5) }, 85, 56);

        // ------------------------------------------------------------------ fasteners and holders

        private static PolyMesh HexStandoff(Func<string, double> p)
        {
            double s = p("s"), l = p("l"), hole = Math.Min(p("hole"), s * 0.8);
            var hex = Cyl(s / Math.Cos(Math.PI / 6), 2, 0, l, 0, 0, 6);   // across the flats s: the corners on the circumscribed circle
            return hole > 0 ? Csg.Difference(hex, Cyl(hole, 2, -1, l + 1, 0, 0, 24)) : hex;
        }

        private static PolyMesh Spacer(Func<string, double> p)
        {
            double od = p("od"), id = Math.Min(p("id"), od - 0.8), l = p("l");
            return Csg.Difference(Cyl(od, 2, 0, l, 0, 0, 40), Cyl(id, 2, -1, l + 1, 0, 0, 32));
        }

        private static PolyMesh Hcsr04Holder(Func<string, double> p)
        {
            double w = p("w"), h = p("h"), d = p("d"), t = p("t"), spacing = Math.Min(p("spacing"), w - p("hole") - 2), hole = p("hole");
            // the front plate stands at y = 0 … t, the base runs back to y = d
            var front = Box(-w / 2, 0, 0, w / 2, t, h);
            var foot = Box(-w / 2, 0, 0, w / 2, d, t);
            double g = Math.Min(d - t, h - t) * 0.6;
            var g1 = GussetYZ(new Vec2(t, t), new Vec2(t + g, t), new Vec2(t, t + g), -w / 2, -w / 2 + t);
            var g2 = GussetYZ(new Vec2(t, t), new Vec2(t + g, t), new Vec2(t, t + g), w / 2 - t, w / 2);
            var body = UnionAll(front, foot, g1, g2);
            double zc = t + (h - t) / 2;
            var cuts = new List<PolyMesh>
            {
                Cyl(hole, 1, -1, t + 1, -spacing / 2, zc, 48),
                Cyl(hole, 1, -1, t + 1, spacing / 2, zc, 48),
                Cyl(3.2, 2, -1, t + 1, -w / 4, (d + t) / 2),
                Cyl(3.2, 2, -1, t + 1, w / 4, (d + t) / 2)
            };
            return Subtract(body, cuts);
        }

        private static PolyMesh N20Clamp(Func<string, double> p)
        {
            double bw = p("bw"), bh = p("bh"), l = p("l"), t = p("t"), spacing = Math.Max(p("spacing"), bw + 2 * t + 4), hole = p("hole");
            // a bridge over the motor body (along Y), feet out to the screw holes on either side
            double fw = spacing + 6;
            var feet = Box(-fw / 2, -l / 2, 0, fw / 2, l / 2, t);
            var arch = Box(-bw / 2 - t, -l / 2, 0, bw / 2 + t, l / 2, bh + t);
            var body = Csg.Union(feet, arch);
            var cuts = new List<PolyMesh>
            {
                Box(-bw / 2, -l / 2 - 1, -1, bw / 2, l / 2 + 1, bh),
                Cyl(hole, 2, -1, t + 1, -spacing / 2, 0, 20),
                Cyl(hole, 2, -1, t + 1, spacing / 2, 0, 20)
            };
            return Subtract(body, cuts);
        }

        private static PolyMesh CableClip(Func<string, double> p)
        {
            double d = p("d"), w = p("w"), t = p("t"), hole = p("hole");
            // a ring round the cable (along Y) open at the top, standing on a tab with the screw hole
            double ro = d / 2 + t, tab = hole + 5;
            var ring = Csg.Difference(Cyl(2 * ro, 1, -w / 2, w / 2, 0, ro, 40), Cyl(d, 1, -w / 2 - 1, w / 2 + 1, 0, ro, 40));
            var open = Box(-d * 0.35, -w / 2 - 1, ro + d * 0.2, d * 0.35, w / 2 + 1, 2 * ro + 1);   // the gap the cable is pressed through
            ring = Csg.Difference(ring, open);
            var foot = Box(-ro, -w / 2, 0, ro + tab, w / 2, t);
            var body = Csg.Union(ring, foot);
            return Csg.Difference(body, Cyl(hole, 2, -1, t + 1, ro + tab / 2, 0, 20));
        }

        private static PolyMesh Cell18650(Func<string, double> p)
        {
            int n = (int)Math.Round(p("n"));
            double d = p("d") + 0.4, len = p("len") + 4, wall = p("wall");
            double pitch = d + wall, x = n * pitch + wall, y = len + 2 * wall, z = wall + d * 0.6;
            var body = Box(-x / 2, -y / 2, 0, x / 2, y / 2, z);
            var cuts = new List<PolyMesh>();
            for (int i = 0; i < n; i++)
            {
                double cx = -x / 2 + wall + d / 2 + i * pitch;
                cuts.Add(Cyl(d, 1, -len / 2, len / 2, cx, wall + d / 2, 40));          // the cell's trough
                cuts.Add(Box(cx - d * 0.35, -y / 2 - 1, wall + 2, cx + d * 0.35, -len / 2 + 0.5, z + 1));   // contact slots at each end
                cuts.Add(Box(cx - d * 0.35, len / 2 - 0.5, wall + 2, cx + d * 0.35, y / 2 + 1, z + 1));
            }

            return Subtract(body, cuts);
        }

        // ------------------------------------------------------------------ motion

        /// <summary>
        /// A spur gear's outline: involute flanks (20° pressure angle) from the root (or the base circle) to the tip, the
        /// tip and the root as arcs; addendum m, dedendum 1.25 m.
        /// </summary>
        internal static List<Vec2> GearOutline(double m, int z, double pressureDeg = 20)
        {
            double a = pressureDeg * Math.PI / 180;
            double rp = m * z / 2, rb = rp * Math.Cos(a), ra = rp + m, rf = Math.Max(0.5 * m, rp - 1.25 * m);
            static double Inv(double x) => Math.Tan(x) - x;
            double half = Math.PI / (2 * z) + Inv(a);   // the half tooth angle at the base circle, as the involute leaves it
            double Theta(double r) => r <= rb ? half : half - Inv(Math.Acos(rb / r));
            var pts = new List<Vec2>();
            const int flank = 8;
            double r0 = Math.Max(rf, rb);
            for (int i = 0; i < z; i++)
            {
                double c = 2 * Math.PI * i / z;
                void At(double r, double ang) => pts.Add(new Vec2(r * Math.Cos(ang), r * Math.Sin(ang)));
                if (rf < rb) At(rf, c - half);
                for (int k = 0; k <= flank; k++)
                {
                    double r = r0 + (ra - r0) * k / flank;
                    At(r, c - Theta(r));
                }

                for (int k = 1; k < 3; k++) At(ra, c - Theta(ra) + 2 * Theta(ra) * k / 3);
                for (int k = flank; k >= 0; k--)
                {
                    double r = r0 + (ra - r0) * k / flank;
                    At(r, c + Theta(r));
                }

                if (rf < rb) At(rf, c + half);
                double next = 2 * Math.PI * (i + 1) / z - half;
                At(rf, (c + half + next) / 2);   // the root between this tooth and the next
            }

            return pts;
        }

        private static PolyMesh SpurGear(Func<string, double> p)
        {
            double m = p("m"), t = p("t");
            int z = (int)Math.Round(p("z"));
            double bore = Math.Min(p("bore"), m * z - 2.5 * m - 2);
            var holes = new List<List<Vec2>>();
            if (bore > 0) holes.Add(SketchShape.Circle(bore).ToPolygon(40));
            return PrimitiveBuilder.Extrude(GearOutline(m, z), holes, t).Translate(new Vec3(0, 0, t / 2));
        }

        private static PolyMesh Gt2Pulley(Func<string, double> p)
        {
            int z = (int)Math.Round(p("z"));
            double belt = p("belt"), bore = p("bore"), hub = p("hub");
            double pd = z * 2.0 / Math.PI, od = pd - 0.508;   // GT2: 2 mm pitch, the pitch line 0.254 mm out from the teeth
            double flange = od + 4, ft = 1, toothed = belt + 1;
            double z0 = hub, z1 = z0 + ft, z2 = z1 + toothed, z3 = z2 + ft;
            var parts = new List<PolyMesh> { Cyl(flange, 2, z0, z1, 0, 0, 64), Cyl(od, 2, z1 - 0.01, z2 + 0.01, 0, 0, 96), Cyl(flange, 2, z2, z3, 0, 0, 64) };
            if (hub > 0) parts.Add(Cyl(Math.Max(od, 12), 2, 0, z0 + 0.01, 0, 0, 48));
            var body = Csg.Apply(parts[0], parts.Skip(1), BooleanOp.Union);
            // the belt's teeth sit in round-bottomed grooves (0.75 mm deep, 1.1 mm wide)
            var cuts = new List<PolyMesh>();
            for (int i = 0; i < z; i++)
            {
                double ang = 2 * Math.PI * i / z;
                double rr = od / 2 + 0.55 - 0.75;
                cuts.Add(Cyl(1.1, 2, z1, z2, rr * Math.Cos(ang) + 0.0, rr * Math.Sin(ang), 12));
            }

            cuts.Add(Cyl(bore, 2, -1, z3 + 1, 0, 0, 32));
            if (hub > 4) cuts.Add(Cyl(2.6, 0, 0, Math.Max(od, 12) / 2 + 1, 0, hub / 2, 20));   // M3 set screw in the hub
            return Subtract(body, cuts);
        }

        private static PolyMesh Coupler(Func<string, double> p)
        {
            double od = p("od"), l = p("l"), d1 = Math.Min(p("d1"), od - 3), d2 = Math.Min(p("d2"), od - 3);
            var body = Cyl(od, 2, 0, l, 0, 0, 48);
            var cuts = new List<PolyMesh>
            {
                Cyl(d1, 2, -1, l / 2, 0, 0, 32),
                Cyl(d2, 2, l / 2, l + 1, 0, 0, 32),
                Cyl(2.6, 0, 0, od / 2 + 1, 0, l / 4, 20),
                Cyl(2.6, 0, 0, od / 2 + 1, 0, 3 * l / 4, 20)
            };
            return Subtract(body, cuts);
        }
    }
}
