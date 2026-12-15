using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [api-cad] Standard parts by their sizes: hexagon (ISO 4017), socket head cap (ISO 4762) and countersunk socket (ISO 10642)
    /// screws, set screws (ISO 4026), nuts (ISO 4032), washers (ISO 7089), threaded rod, and deep groove ball bearings (ISO 15).
    /// Their threads are real (ISO 68-1), or a plain bar of the pitch diameter, which has the same volume, when the part is to
    /// be light. A size is picked from the standard's, never made up between two of them.
    /// </summary>
    public static partial class RobotParts
    {
        private static readonly (double Value, string Name)[] MetricSizes = ScrewThread.Sizes.Select(s => (s.D, s.Name)).ToArray();
        private static readonly (double Value, string Name)[] FlatHeadSizes = ScrewThread.Sizes.Where(s => s.FlatHead > 0).Select(s => (s.D, s.Name)).ToArray();

        private static ParamSpec Size((double Value, string Name)[] sizes, double @default) =>
            new ParamSpec("d", "Anma ölçüsü", "", @default, sizes[0].Value, sizes[sizes.Length - 1].Value) { Choices = sizes };

        private static ParamSpec Thread() => new ParamSpec("thread", "Gerçek diş (1/0)", "", 1, 0, 1, true);

        private static ParamSpec Play() => new ParamSpec("clr", "Diş boşluğu (çapta)", "mm", 0, 0, 1);

        private static PartTemplate[] Standard() => new[]
        {
            new PartTemplate("hex-bolt", "Altıgen cıvata (ISO 4017)", "Altıgen başlı cıvata; boyu başın altından ölçülür.", "ÇELİK", "#A9B0BA", new[]
            {
                Size(MetricSizes, 6), new ParamSpec("l", "Boy", "mm", 20, 2, 300), new ParamSpec("b", "Diş boyu (0: tamamı)", "mm", 0, 0, 300), Thread(), Play()
            }, p => Bolt(p, BoltHead.Hexagon)) { Category = "fastener" },
            new PartTemplate("cap-screw", "Silindir başlı cıvata (ISO 4762)", "İçten altıgen anahtarlı silindir başlı cıvata; boyu başın altından ölçülür.", "ÇELİK", "#4C525C", new[]
            {
                Size(MetricSizes, 3), new ParamSpec("l", "Boy", "mm", 10, 2, 300), new ParamSpec("b", "Diş boyu (0: tamamı)", "mm", 0, 0, 300), Thread(), Play()
            }, p => Bolt(p, BoltHead.Cap)) { Category = "fastener" },
            new PartTemplate("flat-screw", "Havşa başlı cıvata (ISO 10642)", "İçten altıgen anahtarlı, 90° havşa başlı cıvata; boyu başıyla birlikte ölçülür.", "ÇELİK", "#4C525C", new[]
            {
                Size(FlatHeadSizes, 3), new ParamSpec("l", "Boy", "mm", 10, 4, 300), Thread(), Play()
            }, p => Bolt(p, BoltHead.Flat)) { Category = "fastener" },
            new PartTemplate("set-screw", "Setuskur (ISO 4026)", "Başsız, içten altıgen anahtarlı sıkma vidası.", "ÇELİK", "#4C525C", new[]
            {
                Size(MetricSizes, 3), new ParamSpec("l", "Boy", "mm", 4, 2, 100), Thread(), Play()
            }, SetScrew) { Category = "fastener" },
            new PartTemplate("hex-nut", "Altıgen somun (ISO 4032)", "Dişi cıvatanınkiyle aynı profilden; cıvata yan yüzeylerine oturur.", "ÇELİK", "#A9B0BA", new[]
            {
                Size(MetricSizes, 6), Thread(), Play()
            }, HexNut) { Category = "fastener" },
            new PartTemplate("washer", "Pul (ISO 7089)", "Düz pul.", "ÇELİK", "#B9BFC9", new[] { Size(MetricSizes, 6) }, Washer) { Category = "fastener" },
            new PartTemplate("threaded-rod", "Saplama (dişli mil)", "Boydan boya metrik dişli mil; hatvesi seçilebilir (0: normal hatve).", "ÇELİK", "#A9B0BA", new[]
            {
                new ParamSpec("d", "Anma çapı", "mm", 8, 1, 100), new ParamSpec("p", "Hatve (0: normal)", "mm", 0, 0, 12), new ParamSpec("l", "Boy", "mm", 50, 2, 500), Thread(), Play()
            }, ThreadedRod) { Category = "fastener" },
            new PartTemplate("ball-bearing", "Sabit bilyalı rulman", "ISO 15 ana ölçülerinde rulman: dış ve iç bilezik, yuvarlanma yolları ve bilyalar.", "ÇELİK", "#C9CED6", new[]
            {
                new ParamSpec("no", "Rulman", "", 608, 604, 6205) { Choices = Bearings.Select(b => ((double)b.No, b.No.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray() }
            }, BallBearing) { Category = "motion" }
        };

        private static PartTemplate[] ThreadTools()
        {
            ParamSpec[] Measures() => new[]
            {
                new ParamSpec("d", "Anma çapı", "mm", 6, 1, 200), new ParamSpec("p", "Hatve (0: normal)", "mm", 0, 0, 12), new ParamSpec("l", "Boy", "mm", 10, 0.5, 1000),
                new ParamSpec("clr", "Diş boşluğu (çapta)", "mm", 0, 0, 1)
            };
            double Pitch(Func<string, double> p) => Math.Min(p("p") > 0 ? p("p") : CoarsePitch(p("d")), 0.5 * p("d"));
            return new[]
            {
                new PartTemplate("thread-tap", "Kılavuz (iç diş)", "Deliğe metrik diş açar.", "ÇELİK", "#A9B0BA", Measures(),
                    p => ScrewThread.Tap(p("d"), Pitch(p), p("l"), Segments(p("d")), p("clr"))) { Tool = true },
                new PartTemplate("thread-die", "Pafta (dış diş)", "Mile metrik diş açar.", "ÇELİK", "#A9B0BA", Measures(),
                    p => ScrewThread.Die(p("d"), Pitch(p), p("l"), Segments(p("d")), p("clr"))) { Tool = true }
            };
        }

        // ------------------------------------------------------------------ bearings

        /// <summary>A deep groove ball bearing's number and its boundary dimensions (ISO 15): bore, outside, width.</summary>
        internal static readonly (int No, double Bore, double Outside, double Width)[] Bearings =
        {
            (604, 4, 12, 4), (605, 5, 14, 5), (606, 6, 17, 6), (607, 7, 19, 6), (608, 8, 22, 7), (623, 3, 10, 4), (624, 4, 13, 5), (625, 5, 16, 5), (626, 6, 19, 6),
            (688, 8, 16, 4), (6000, 10, 26, 8), (6001, 12, 28, 8), (6002, 15, 32, 9), (6003, 17, 35, 10), (6004, 20, 42, 12), (6005, 25, 47, 12),
            (6200, 10, 30, 9), (6201, 12, 32, 10), (6202, 15, 35, 11), (6203, 17, 40, 12), (6204, 20, 47, 14), (6205, 25, 52, 15)
        };

        private static PolyMesh BallBearing(Func<string, double> p)
        {
            int no = (int)Math.Round(p("no"));
            var (_, bore, outside, width) = Bearings.OrderBy(b => Math.Abs(b.No - no)).First();
            // the balls of a light deep groove bearing: three tenths of the section across, their middles half-way
            double ball = Math.Min(0.3 * (outside - bore), 0.75 * width), middle = (bore + outside) / 4, r = ball / 2;
            double groove = 0.52 * ball, land = 0.22 * ball, edge = Math.Min(0.3, 0.06 * width);   // the race's radius (ISO 15: a little over the ball's), how deep the ring holds the ball
            PolyMesh RingOf(double from, double to, bool inner)
            {
                // the ring's section: its race an arc whose bottom just clears the ball
                double wall = inner ? middle - r + land : middle + r - land;   // the land beside the race
                double bottom = inner ? middle - r - 1e-3 : middle + r + 1e-3, centre = inner ? bottom + groove : bottom - groove;
                double half = Math.Sqrt(Math.Max(0, groove * groove - (wall - centre) * (wall - centre)));
                half = Math.Min(half, width / 2 - edge);
                double sweep = Math.Asin(half / groove);
                var race = Enumerable.Range(0, 13).Select(i =>
                {
                    double a = -sweep + 2 * sweep * i / 12;
                    return new Vec2(centre + (inner ? -1 : 1) * groove * Math.Cos(a), groove * Math.Sin(a));
                }).ToList();
                double side = race[0].X;
                var pts = new List<Vec2>();
                if (inner)
                {
                    pts.Add(new Vec2(from + edge, -width / 2));
                    pts.Add(new Vec2(side, -width / 2));
                    pts.AddRange(race);
                    pts.Add(new Vec2(side, width / 2));
                    pts.Add(new Vec2(from + edge, width / 2));
                    pts.Add(new Vec2(from, width / 2 - edge));
                    pts.Add(new Vec2(from, -width / 2 + edge));
                }
                else
                {
                    pts.Add(new Vec2(to - edge, width / 2));
                    pts.Add(new Vec2(side, width / 2));
                    pts.AddRange(Enumerable.Reverse(race));
                    pts.Add(new Vec2(side, -width / 2));
                    pts.Add(new Vec2(to - edge, -width / 2));
                    pts.Add(new Vec2(to, -width / 2 + edge));
                    pts.Add(new Vec2(to, width / 2 - edge));
                }

                return PrimitiveBuilder.Revolve(pts, 360, 64);
            }

            var m = RingOf(bore / 2, 0, true);
            m.Append(RingOf(0, outside / 2, false));
            int balls = Math.Max(5, (int)Math.Floor(0.62 * Math.PI / Math.Asin(ball / (2 * middle))));   // filled to about sixty percent, as a deep groove bearing is
            for (int i = 0; i < balls; i++)
            {
                double a = 2 * Math.PI * i / balls;
                m.Append(PrimitiveBuilder.Sphere(r, 20, 10).Translate(new Vec3(middle * Math.Cos(a), middle * Math.Sin(a), 0)));
            }

            return m.Translate(new Vec3(0, 0, width / 2));
        }

        // ------------------------------------------------------------------ screws and nuts

        private enum BoltHead
        {
            Hexagon,
            Cap,
            Flat
        }

        private const int Round = 48;   // a head's points round (a multiple of six, so a hexagon's corners are among them)

        private static ScrewSize SizeOf(double d) => ScrewThread.Find(d) ?? ScrewThread.Sizes.OrderBy(s => Math.Abs(s.D - d)).First();

        private static int Segments(double d) => d < 5 ? 24 : d < 12 ? 32 : 40;

        /// <summary>A hexagon's radius at an angle, <paramref name="flats"/> across, a corner on +X.</summary>
        private static double Hexagon(double flats, double angle)
        {
            double sector = Math.PI / 3, a = angle - Math.Floor(angle / sector) * sector - sector / 2;
            return flats / 2 / Math.Cos(a);
        }

        /// <summary>A hexagon socket from a face at <paramref name="top"/> down, the face between it and <paramref name="rim"/> filled.</summary>
        private static void Socket(PolyMesh m, int[] rim, double key, double top, double depth)
        {
            var mouth = ScrewThread.Ring(m, a => Hexagon(key, a), _ => top, 6);
            var floor = ScrewThread.Ring(m, a => Hexagon(key, a), _ => top - depth, 6);
            ScrewThread.Cap(m, rim, mouth, true);
            ScrewThread.Wall(m, floor, mouth, inward: true);
            ScrewThread.Cap(m, floor, null, true);
        }

        /// <summary>The bar of a screw hanging from z = <paramref name="top"/> down to −length: threaded over <paramref name="threaded"/>, plain above it; returns its top ring.</summary>
        private static int[] Shank(PolyMesh m, ScrewSize s, double top, double length, double threaded, bool real, double clearance)
        {
            int n = Segments(s.D);
            double bottom = top - length;
            threaded = threaded <= 0 || threaded > length - 0.5 * s.Pitch ? length : Math.Max(Math.Min(length, 1.5 * s.Pitch), threaded);
            var (end, start) = real ? ScrewThread.Screw(m, s.D, s.Pitch, bottom, bottom + threaded, n, clearance)
                : ScrewThread.Screw(m, ScrewThread.PitchDiameter(s.D, s.Pitch) - clearance, 0, bottom, bottom + threaded, n);
            ScrewThread.Cap(m, end, null, false);
            if (threaded >= length) return start;
            var low = ScrewThread.Ring(m, s.D / 2, bottom + threaded, n);
            var high = ScrewThread.Ring(m, s.D / 2, top, n);
            ScrewThread.Cap(m, low, start, false);
            ScrewThread.Wall(m, low, high);
            return high;
        }

        /// <summary>A screw with its head's bearing face on z = 0 (a flat head's upper face), the shank down.</summary>
        private static PolyMesh Bolt(Func<string, double> p, BoltHead head)
        {
            var s = SizeOf(p("d"));
            double l = p("l"), play = p("clr");
            bool real = p("thread") >= 0.5;
            var m = new PolyMesh();
            if (head == BoltHead.Flat)
            {
                // the head's cone down to just over the shank, the length measured with the head
                double neck = s.D / 2 * 1.02, deep = s.FlatHead / 2 - neck;
                l = Math.Max(l, deep + 1.5 * s.Pitch);
                var start = Shank(m, s, -deep, l - deep, 0, real, play);
                var low = ScrewThread.Ring(m, neck, -deep, Round);
                var rim = ScrewThread.Ring(m, s.FlatHead / 2, 0, Round);
                ScrewThread.Cap(m, low, start, false);
                ScrewThread.Wall(m, low, rim);
                Socket(m, rim, s.FlatKey, 0, s.FlatKeyDepth);
                return m;
            }

            var top = Shank(m, s, 0, l, p("b"), real, play);
            if (head == BoltHead.Hexagon)
            {
                double k = s.HexHeight, flat = 0.475 * s.HexKey, tan = Math.Tan(Math.PI / 6);   // the top face's circle, its edge bevelled at 30°
                double R(double a) => Hexagon(s.HexKey, a);
                var low = ScrewThread.Ring(m, R, _ => 0, Round);
                var high = ScrewThread.Ring(m, R, a => k - Math.Max(0, R(a) - flat) * tan, Round);
                var face = ScrewThread.Ring(m, flat, k, Round);
                ScrewThread.Cap(m, low, top, false);
                ScrewThread.Wall(m, low, high);
                ScrewThread.Wall(m, high, face);
                ScrewThread.Cap(m, face, null, true);
            }
            else
            {
                double r = s.CapHead / 2, k = s.D, edge = 0.06 * s.D;
                var low = ScrewThread.Ring(m, r, 0, Round);
                var high = ScrewThread.Ring(m, r, k - edge, Round);
                var rim = ScrewThread.Ring(m, r - edge, k, Round);
                ScrewThread.Cap(m, low, top, false);
                ScrewThread.Wall(m, low, high);
                ScrewThread.Wall(m, high, rim);
                Socket(m, rim, s.CapKey, k, s.CapKeyDepth);
            }

            return m;
        }

        private static PolyMesh SetScrew(Func<string, double> p)
        {
            var s = SizeOf(p("d"));
            double l = Math.Max(p("l"), 1.5 * s.Pitch), play = p("clr");
            bool real = p("thread") >= 0.5;
            var m = new PolyMesh();
            var (end, top) = real ? ScrewThread.Screw(m, s.D, s.Pitch, 0, l, Segments(s.D), play)
                : ScrewThread.Screw(m, ScrewThread.PitchDiameter(s.D, s.Pitch) - play, 0, 0, l, Segments(s.D));
            ScrewThread.Cap(m, end, null, false);
            Socket(m, top, s.SetKey, l, Math.Min(s.SetKeyDepth, 0.7 * l));
            return m;
        }

        private static PolyMesh HexNut(Func<string, double> p)
        {
            var s = SizeOf(p("d"));
            double h = s.NutHeight, play = p("clr"), flat = 0.475 * s.HexKey, tan = Math.Tan(Math.PI / 6);
            bool real = p("thread") >= 0.5;
            var m = new PolyMesh();
            var (bottom, top) = real ? ScrewThread.Hole(m, s.D, s.Pitch, 0, h, Segments(s.D), play)
                : ScrewThread.Hole(m, ScrewThread.PitchDiameter(s.D, s.Pitch) + play, 0, 0, h, Segments(s.D));
            double R(double a) => Hexagon(s.HexKey, a);
            double Bevel(double a) => Math.Max(0, R(a) - flat) * tan;
            var face0 = ScrewThread.Ring(m, flat, 0, Round);
            var low = ScrewThread.Ring(m, R, Bevel, Round);
            var high = ScrewThread.Ring(m, R, a => h - Bevel(a), Round);
            var face1 = ScrewThread.Ring(m, flat, h, Round);
            ScrewThread.Cap(m, face0, bottom, false);
            ScrewThread.Wall(m, face0, low);
            ScrewThread.Wall(m, low, high);
            ScrewThread.Wall(m, high, face1);
            ScrewThread.Cap(m, face1, top, true);
            return m;
        }

        private static PolyMesh Washer(Func<string, double> p)
        {
            var s = SizeOf(p("d"));
            return PrimitiveBuilder.Extrude(SketchShape.Circle(s.WasherOuter).ToPolygon(Round), new List<List<Vec2>> { SketchShape.Circle(s.WasherHole).ToPolygon(Round) }, s.WasherThick)
                .Translate(new Vec3(0, 0, s.WasherThick / 2));
        }

        /// <summary>The coarse pitch of a diameter: its size's, or the nearest size's between two of them.</summary>
        internal static double CoarsePitch(double d) => ScrewThread.Find(d) is { } s ? s.Pitch
            : d < 2 ? 0.2 * d
            : d > 20 ? Math.Min(6, 0.6 * Math.Sqrt(d))
            : ScrewThread.Sizes.OrderBy(x => Math.Abs(x.D - d)).First().Pitch;

        private static PolyMesh ThreadedRod(Func<string, double> p)
        {
            double d = p("d"), pitch = p("p"), l = p("l"), play = p("clr");
            if (pitch <= 0) pitch = CoarsePitch(d);
            pitch = Math.Min(pitch, 0.5 * d);   // a thread deeper than its bar is none
            bool real = p("thread") >= 0.5;
            return real ? ScrewThread.Bar(d, pitch, l, Segments(d), play) : ScrewThread.Bar(ScrewThread.PitchDiameter(d, pitch) - play, 0, l, Segments(d));
        }
    }
}
