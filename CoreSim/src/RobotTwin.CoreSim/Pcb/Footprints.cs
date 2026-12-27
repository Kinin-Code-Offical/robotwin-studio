using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace RobotTwin.CoreSim.Pcb
{
    public enum PadShape
    {
        Circle,
        Rect,
        Oval,
        RoundRect
    }

    /// <summary>
    /// Copper layers. Top/Bottom keep their historic values (files store the names);
    /// inner layers exist on boards of 4 to 32 layers (KiCad's range). Stack order is Top,
    /// In1..In30, Bottom (see <see cref="PcbLayers"/>). Also used for the mounting side of a component.
    /// </summary>
    public enum CopperLayer
    {
        Top = 0,
        Bottom = 1,
        In1 = 2,
        In2 = 3,
        In3 = 4,
        In4 = 5,
        In5 = 6,
        In6 = 7,
        In7 = 8,
        In8 = 9,
        In9 = 10,
        In10 = 11,
        In11 = 12,
        In12 = 13,
        In13 = 14,
        In14 = 15,
        In15 = 16,
        In16 = 17,
        In17 = 18,
        In18 = 19,
        In19 = 20,
        In20 = 21,
        In21 = 22,
        In22 = 23,
        In23 = 24,
        In24 = 25,
        In25 = 26,
        In26 = 27,
        In27 = 28,
        In28 = 29,
        In29 = 30,
        In30 = 31
    }

    /// <summary>A copper pad. Positions in millimetres relative to the footprint origin, Y pointing down.</summary>
    public sealed class Pad
    {
        public string Name { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public PadShape Shape { get; set; } = PadShape.Circle;

        /// <summary>Drill diameter; 0 for a surface-mount pad.</summary>
        public double Drill { get; set; }

        /// <summary>Layer of an SMD pad (through-hole pads are on every copper layer).</summary>
        public CopperLayer Layer { get; set; } = CopperLayer.Top;

        /// <summary>Corner radius of a <see cref="PadShape.RoundRect"/> pad as a fraction of the shorter side.</summary>
        public double CornerRatio { get; set; } = 0.25;

        /// <summary>A through-hole pad without copper (non-plated hole).</summary>
        public bool NonPlated { get; set; }

        public bool IsThroughHole => Drill > 0.0;

        public Pad Clone() => (Pad)MemberwiseClone();
    }

    /// <summary>Graphic layer of footprint and board drawings.</summary>
    public enum GraphicLayer
    {
        SilkTop,
        SilkBottom,
        FabTop,
        FabBottom,
        Drawings
    }

    /// <summary>Text drawn by a footprint (footprint-local position).</summary>
    public sealed class FootprintText
    {
        public string Text { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }
        public double Size { get; set; } = 1.0;

        /// <summary>SilkTop or FabTop (mirrored with the part when it sits on the bottom).</summary>
        public GraphicLayer Layer { get; set; } = GraphicLayer.SilkTop;
    }

    public struct Segment2
    {
        public Segment2(double x1, double y1, double x2, double y2)
        {
            X1 = x1;
            Y1 = y1;
            X2 = x2;
            Y2 = y2;
        }

        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
    }

    public sealed partial class Footprint
    {
        public string Id { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<Pad> Pads { get; } = new List<Pad>();

        /// <summary>Keep-out rectangle around the part, used for placement and courtyard DRC.</summary>
        public double CourtyardMinX { get; set; }
        public double CourtyardMinY { get; set; }
        public double CourtyardMaxX { get; set; }
        public double CourtyardMaxY { get; set; }

        public List<Segment2> Silkscreen { get; } = new List<Segment2>();

        /// <summary>Silkscreen circles: centre and radius.</summary>
        public List<(double X, double Y, double R)> SilkCircles { get; } = new List<(double, double, double)>();

        /// <summary>Fabrication-layer outline (body drawing); empty means "courtyard inset".</summary>
        public List<Segment2> FabLines { get; } = new List<Segment2>();

        /// <summary>Extra silkscreen/fab texts drawn by the footprint (the reference designator is always drawn).</summary>
        public List<FootprintText> Texts { get; } = new List<FootprintText>();

        /// <summary>Component body height in mm (for the 3D view and clearance).</summary>
        public double Height { get; set; } = 3.0;

        /// <summary>Deep copy (pads, graphics) with a new id, for editing a library footprint.</summary>
        public Footprint Clone(string newId)
        {
            var fp = new Footprint
            {
                Id = newId, Description = Description, Height = Height,
                CourtyardMinX = CourtyardMinX, CourtyardMinY = CourtyardMinY, CourtyardMaxX = CourtyardMaxX, CourtyardMaxY = CourtyardMaxY
            };
            foreach (var p in Pads) fp.Pads.Add(p.Clone());
            fp.Silkscreen.AddRange(Silkscreen);
            fp.SilkCircles.AddRange(SilkCircles);
            fp.FabLines.AddRange(FabLines);
            foreach (var t in Texts) fp.Texts.Add(new FootprintText { Text = t.Text, X = t.X, Y = t.Y, Size = t.Size, Layer = t.Layer });
            return fp;
        }

        /// <summary>[k4-k5] Takes another footprint's pads and graphics (deep copies) and keeps its own id: an editor's undo.</summary>
        public void CopyFrom(Footprint other)
        {
            Description = other.Description;
            Height = other.Height;
            CourtyardMinX = other.CourtyardMinX;
            CourtyardMinY = other.CourtyardMinY;
            CourtyardMaxX = other.CourtyardMaxX;
            CourtyardMaxY = other.CourtyardMaxY;
            Pads.Clear();
            foreach (var p in other.Pads) Pads.Add(p.Clone());
            Silkscreen.Clear();
            Silkscreen.AddRange(other.Silkscreen);
            SilkCircles.Clear();
            SilkCircles.AddRange(other.SilkCircles);
            FabLines.Clear();
            FabLines.AddRange(other.FabLines);
            Texts.Clear();
            foreach (var t in other.Texts) Texts.Add(new FootprintText { Text = t.Text, X = t.X, Y = t.Y, Size = t.Size, Layer = t.Layer });
        }

        /// <summary>Sets the courtyard to the bounding box of pads and graphics plus a margin (IPC-7351: 0.25 mm).</summary>
        public void FitCourtyard(double margin = 0.25)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            void Grow(double x0, double y0, double x1, double y1)
            {
                minX = Math.Min(minX, Math.Min(x0, x1));
                minY = Math.Min(minY, Math.Min(y0, y1));
                maxX = Math.Max(maxX, Math.Max(x0, x1));
                maxY = Math.Max(maxY, Math.Max(y0, y1));
            }

            foreach (var p in Pads) Grow(p.X - p.Width / 2, p.Y - p.Height / 2, p.X + p.Width / 2, p.Y + p.Height / 2);
            foreach (var s in Silkscreen) Grow(s.X1, s.Y1, s.X2, s.Y2);
            foreach (var s in FabLines) Grow(s.X1, s.Y1, s.X2, s.Y2);
            foreach (var (x, y, r) in SilkCircles) Grow(x - r, y - r, x + r, y + r);
            if (double.IsInfinity(minX))
            {
                minX = minY = -0.5;
                maxX = maxY = 0.5;
            }

            CourtyardMinX = Math.Round(minX - margin, 4);
            CourtyardMinY = Math.Round(minY - margin, 4);
            CourtyardMaxX = Math.Round(maxX + margin, 4);
            CourtyardMaxY = Math.Round(maxY + margin, 4);
        }

        public Pad? FindPad(string name)
        {
            foreach (var pad in Pads)
            {
                if (string.Equals(pad.Name, name, StringComparison.OrdinalIgnoreCase)) return pad;
            }

            return null;
        }

        internal Footprint Rect(double minX, double minY, double maxX, double maxY, bool silk = true, double margin = 0.25)
        {
            CourtyardMinX = minX - margin;
            CourtyardMinY = minY - margin;
            CourtyardMaxX = maxX + margin;
            CourtyardMaxY = maxY + margin;
            if (silk)
            {
                Silkscreen.Add(new Segment2(minX, minY, maxX, minY));
                Silkscreen.Add(new Segment2(maxX, minY, maxX, maxY));
                Silkscreen.Add(new Segment2(maxX, maxY, minX, maxY));
                Silkscreen.Add(new Segment2(minX, maxY, minX, minY));
            }

            return this;
        }

        internal Footprint Tht(string name, double x, double y, double size, double drill, PadShape shape = PadShape.Circle, double height = 0)
        {
            Pads.Add(new Pad { Name = name, X = x, Y = y, Width = size, Height = height > 0 ? height : size, Drill = drill, Shape = shape });
            return this;
        }

        /// <summary>
        /// [silk-pads] A circle's arc on the legend, left out where it would cross a pad (as KiCad's LED and TO-92 outlines
        /// are): segments every 6° between the angles (degrees, counter-clockwise from +X), each kept only when it stays
        /// <paramref name="clearance"/> clear of every pad. A full circle through a 3 mm LED's pads was clipped in the Gerber
        /// and flagged by the DRC on every new board.
        /// </summary>
        internal Footprint SilkArc(double cx, double cy, double r, double fromDeg = 0, double toDeg = 360, double clearance = 0.3)
        {
            int n = Math.Max(2, (int)Math.Ceiling(Math.Abs(toDeg - fromDeg) / 6));
            bool Clear(double x, double y) => Pads.All(p =>
            {
                double dx = Math.Max(0, Math.Abs(x - p.X) - p.Width / 2), dy = Math.Max(0, Math.Abs(y - p.Y) - p.Height / 2);
                return dx * dx + dy * dy >= clearance * clearance;
            });
            for (int i = 0; i < n; i++)
            {
                double a0 = (fromDeg + (toDeg - fromDeg) * i / n) * Math.PI / 180, a1 = (fromDeg + (toDeg - fromDeg) * (i + 1) / n) * Math.PI / 180;
                double x0 = cx + r * Math.Cos(a0), y0 = cy + r * Math.Sin(a0), x1 = cx + r * Math.Cos(a1), y1 = cy + r * Math.Sin(a1);
                if (Clear(x0, y0) && Clear(x1, y1) && Clear((x0 + x1) / 2, (y0 + y1) / 2)) Silkscreen.Add(new Segment2(x0, y0, x1, y1));
            }

            return this;
        }

        internal Footprint Smd(string name, double x, double y, double w, double h)
        {
            Pads.Add(new Pad { Name = name, X = x, Y = y, Width = w, Height = h, Shape = PadShape.RoundRect, Layer = CopperLayer.Top });
            return this;
        }
    }

    /// <summary>
    /// Parametric footprint generator. Ids encode the package: "AXIAL-400" (pitch in mil),
    /// "RADIAL-2.5", "CP-6.3-2.5" (diameter-pitch, mm), "DIP-8", "HDR-1x4", "TERM-2", "TO92",
    /// "TO220", "TO126", "SOT23", "SOT223", "R0805", "LED-5MM", "ARDUINO-UNO"...
    /// </summary>
    public static class FootprintLibrary
    {
        private const double Mil = 0.0254;
        private static readonly Dictionary<string, Footprint> Cache = new Dictionary<string, Footprint>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Gate = new object();

        public static IEnumerable<string> KnownIds => new[]
        {
            "AXIAL-300", "AXIAL-400", "AXIAL-500", "AXIAL-600", "AXIAL-800", "RADIAL-2.5", "RADIAL-5.0",
            "CP-5-2.0", "CP-6.3-2.5", "CP-8-3.5", "CP-10-5.0", "CP-13-5.0", "IND-8.7-5.0", "IND-11.7-7.0", "DO35", "DO41", "DO201",
            "LED-3MM", "LED-5MM", "LED0805", "R0805", "C0805", "TO92", "TO126", "TO220", "SOT23", "SOT223",
            "DIP-8", "DIP-14", "DIP-16", "HDR-1x2", "HDR-1x3", "HDR-1x4", "HDR-1x6", "HDR-1x8", "TERM-2", "TERM-3",
            "TACT-6", "SW-2", "POT-RV09", "TRIM-3296", "RELAY-SRD", "BUZZER-12", "WIRE-2", "ARDUINO-UNO", "ARDUINO-NANO",
            "ESP32-DEVKITC", "ESP32-DEVKIT-V1", "RPI-PICO", "STM32-BLUEPILL", "STM32-NUCLEO64"
        }.Concat(Modules.Select(m => m.Id)).Append(CarrierId).Concat(Regulators.Select(m => ModulePrefix + m)).Append(L298nId).Append(Tb6612Id);

        /// <summary>
        /// [modul-alan] Breakout boards that stand on a pin header: the header's pads with the board they carry as their
        /// courtyard (mm from pad 1, y along the row) and its top over the board it is plugged into. A header alone took
        /// 2.5 mm: the placer put parts under a module or the module over the board's edge, and no rule saw it.
        /// </summary>
        private static readonly (string Id, double X0, double Y0, double X1, double Y1, double Height)[] Modules =
        {
            ("HDR-1x6-GY-BMP280", -1.8, -1.3, 9.7, 14.0, 5.2), ("HDR-1x7-GY-63", -1.8, -1.9, 11.2, 17.1, 5.2),
            ("HDR-1x6-ADXL375", -2.0, -6.4, 15.8, 19.1, 5.2), ("HDR-1x8-GY-521", -1.8, -1.7, 14.6, 19.5, 5.2),
            ("HDR-1x6-ZS-040", -1.8, -1.4, 35.5, 14.1, 6.6), ("HDR-1x6-SN65HVD230", -1.8, -1.9, 11.4, 14.6, 5.7),
            ("HDR-1x9-MCP2515", -2.0, -3.9, 38.0, 24.2, 14.4), ("HDR-1x10-DRV8833", -1.8, -1.8, 16.0, 24.7, 10.5),
            ("HDR-1x4-TB6612", -1.3, -6.4, 19.0, 14.0, 5.7), ("HDR-1x4-L298N", -3.0, -17.7, 40.1, 25.4, 29.1),
            ("HDR-1x4-OLED-096", -2.2, -9.8, 25.6, 17.5, 5.5), ("HDR-1x4-OLED-091", -2.0, -2.2, 36.0, 9.9, 5.3),
            ("HDR-1x4-LCD-1602", -3.5, -5.5, 76.5, 30.5, 20.2), ("HDR-1x4-LCD-2004", -3.5, -5.5, 94.5, 54.5, 22.7),
            ("HDR-1x4-HC-SR04", -14.9, -18.7, 1.3, 26.4, 23.2), ("HDR-1x3-SENSOR", -2.5, -5.0, 18.5, 10.1, 5.7),
            ("HDR-1x3-FC-51", -2.5, -4.5, 34.6, 9.6, 9.6), ("HDR-1x3-TCRT5000", -2.5, -4.5, 29.8, 9.6, 12.4),
            ("HDR-1x3-HC-SR501", -2.5, -9.5, 29.5, 14.6, 17.1), ("HDR-1x3-JOYSTICK", -2.5, -10.5, 31.5, 15.6, 23.9),
            ("HDR-1x3-MIC", -2.5, -5.0, 32.9, 10.1, 10.9), ("HDR-1x6-FC-BRUSHED", -4.2, -6.7, 25.6, 19.4, 7.5),
        };

        /// <summary>True for a board standing on its own pin header, not a header alone.</summary>
        public static bool IsModule(string? id) =>
            id != null && Array.Exists(Modules, m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) || IsCarrier(id) || RegulatorOf(id) != null || IsBridge(id);

        private const string ModulePrefix = "MODULE-";

        /// <summary>[surucu-ayak] A stepper driver's carrier: two rows of eight 12.7 mm apart, numbered round like a DIP.</summary>
        public const string CarrierId = "MODULE-2x8-STEPSTICK";

        /// <summary>[cift-kopru] The L298N board, 43 × 43 mm: a hole under each screw of its three terminals and under its six control pins.</summary>
        public const string L298nId = "MODULE-L298N";

        /// <summary>[cift-kopru] The TB6612FNG board, 20.3 × 20.3 mm: two rows of eight 17.78 mm apart, numbered round like a DIP.</summary>
        public const string Tb6612Id = "MODULE-TB6612FNG";

        public static bool IsBridge(string? id) => string.Equals(id, L298nId, StringComparison.OrdinalIgnoreCase) || string.Equals(id, Tb6612Id, StringComparison.OrdinalIgnoreCase);

        /// <summary>What each hole of the L298N board carries, in the order of its numbers.</summary>
        internal static readonly string[] L298nPads = { "12V", "GND", "5V", "ENA", "IN1", "IN2", "IN3", "IN4", "ENB", "OUT1", "OUT2", "OUT3", "OUT4" };

        /// <summary>What each pin of the TB6612FNG board carries, down one row and up the other.</summary>
        internal static readonly string[] Tb6612Pads = { "VM", "VCC", "GND", "AO1", "AO2", "BO2", "BO1", "GND2", "GND3", "PWMB", "BIN2", "BIN1", "STBY", "AIN1", "AIN2", "PWMA" };

        /// <summary>Where the L298N board's holes lie, from its middle (mm, y down as in a footprint; the heat sink stands at the far edge).</summary>
        internal static (double X, double Y) L298nHole(int pad) => pad switch
        {
            <= 3 => (-12.0 + 5.08 * (pad - 1), 17.0),            // 12V, GND, 5V along the near edge
            <= 9 => (3.2 + 2.54 * (pad - 4), 18.6),              // ENA … ENB beside them
            <= 11 => (-17.5, 3.54 - 5.08 * (pad - 10)),          // OUT1, OUT2 on the left
            _ => (17.5, -1.54 + 5.08 * (pad - 12))               // OUT3, OUT4 on the right
        };

        /// <summary>[surucu-ayak] The regulator modules, a hole in each corner of their boards.</summary>
        private static readonly string[] Regulators = { "LM2596", "MP1584", "XL4015", "MT3608", "XL6009" };

        public static bool IsCarrier(string? id) => string.Equals(id, CarrierId, StringComparison.OrdinalIgnoreCase);

        /// <summary>The regulator whose board a footprint is; null for another footprint.</summary>
        public static string? RegulatorOf(string? id) =>
            id != null && id.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase) ? Array.Find(Regulators, m => string.Equals(m, id.Substring(ModulePrefix.Length), StringComparison.OrdinalIgnoreCase)) : null;

        /// <summary>The footprint of a regulator module by its model ("MP1584EN" → its board's holes).</summary>
        public static string RegulatorFootprint(string model) => ModulePrefix + (Array.Find(Regulators, m => model.StartsWith(m, StringComparison.OrdinalIgnoreCase)) ?? Regulators[0]);

        private static Footprint? Module(string id)
        {
            if (IsCarrier(id))
            {
                var two = new Footprint { Description = "Step motor sürücü kartı, 2×8, 12,7 mm", Height = 9.2 };
                for (int i = 0; i < 8; i++)
                {
                    two.Tht((i + 1).ToString(CultureInfo.InvariantCulture), 0, i * 2.54, 1.7, 1.0, i == 0 ? PadShape.Rect : PadShape.Oval);
                    two.Tht((16 - i).ToString(CultureInfo.InvariantCulture), 12.7, i * 2.54, 1.7, 1.0, PadShape.Oval);
                }

                return two.Rect(-1.4, -1.4, 14.1, 19.2);
            }

            if (string.Equals(id, Tb6612Id, StringComparison.OrdinalIgnoreCase))
            {
                var two = new Footprint { Description = "TB6612FNG motor sürücü kartı, 2×8, 17,78 mm", Height = 5.7 };
                for (int i = 0; i < 8; i++)
                {
                    two.Tht((i + 1).ToString(CultureInfo.InvariantCulture), 0, i * 2.54, 1.7, 1.0, i == 0 ? PadShape.Rect : PadShape.Oval);
                    two.Tht((16 - i).ToString(CultureInfo.InvariantCulture), 17.78, i * 2.54, 1.7, 1.0, PadShape.Oval);
                }

                return two.Rect(-1.4, -1.4, 19.2, 19.2);
            }

            if (string.Equals(id, L298nId, StringComparison.OrdinalIgnoreCase))
            {
                var bridge = new Footprint { Description = "L298N motor sürücü kartı, 43 × 43 mm", Height = 29.1 };
                var (ox, oy) = L298nHole(1);
                for (int pad = 1; pad <= L298nPads.Length; pad++)
                {
                    var (hx, hy) = L298nHole(pad);
                    bool screw = pad is <= 3 or > 9;
                    bridge.Tht(pad.ToString(CultureInfo.InvariantCulture), hx - ox, hy - oy, screw ? 2.6 : 1.7, screw ? 1.3 : 1.0, pad == 1 ? PadShape.Rect : PadShape.Oval);
                }

                return bridge.Rect(-21.7 - ox, -21.7 - oy, 21.7 - ox, 21.7 - oy);
            }

            if (RegulatorOf(id) is not { } model) return null;
            var (l, w, pads) = Models3D.Gen.RegulatorBoard(model);
            double x = -pads[0].X, y = pads[0].Y;   // (hole 1, IN+, at the origin; the rest round: IN−, OUT−, OUT+)
            var fp = new Footprint { Description = $"{model} modülü, {l.ToString("0.#", CultureInfo.InvariantCulture)} × {w.ToString("0.#", CultureInfo.InvariantCulture)} mm", Height = model switch { "MP1584" => 7.2, "XL4015" => 17.2, _ => 16.5 } }
                .Tht("1", 0, 0, 2.4, 1.2, PadShape.Rect).Tht("2", 0, 2 * y, 2.4, 1.2).Tht("3", 2 * x, 2 * y, 2.4, 1.2).Tht("4", 2 * x, 0, 2.4, 1.2);
            return fp.Rect(x - l / 2 - 0.2, y - w / 2 - 0.2, x + l / 2 + 0.2, y + w / 2 + 0.2);
        }

        public static Footprint? Get(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (Gate)
            {
                if (Cache.TryGetValue(id, out var cached)) return cached;
                Footprint? fp = null;
                try
                {
                    fp = Create(id.Trim().ToUpperInvariant());
                }
                catch (Exception ex) when (ex is FormatException || ex is IndexOutOfRangeException || ex is ArgumentException || ex is OverflowException)
                {
                    // a name that only begins like one of the program's own ("DIP-14 KENDI"): not known, as any other
                }

                if (fp != null)
                {
                    fp.Id = id;
                    Cache[id] = fp;
                }

                return fp;
            }
        }

        /// <summary>Adds or replaces a footprint (user libraries, imported parts).</summary>
        public static void Register(Footprint footprint)
        {
            if (string.IsNullOrWhiteSpace(footprint.Id)) throw new ArgumentException("Footprint'in bir kimliği (adı) olmalı.");
            lock (Gate)
            {
                Cache[footprint.Id] = footprint;
                if (User.TryAdd(footprint.Id, 0)) _userIds = null;
            }
        }

        /// <summary>A registered footprint gone again, as on a computer that never had it (tests).</summary>
        internal static void Forget(string id)
        {
            lock (Gate)
            {
                Cache.Remove(id);
                if (User.TryRemove(id, out _)) _userIds = null;
            }
        }

        private static readonly ConcurrentDictionary<string, byte> User = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        private static volatile HashSet<string>? _userIds;

        /// <summary>
        /// Footprints registered at run time (a snapshot, made again when it is read after one was registered: read it, do not change
        /// it). For one name <see cref="IsUser"/> asks without the set.
        /// </summary>
        public static HashSet<string> UserIds
        {
            get
            {
                if (_userIds is { } read) return read;
                lock (Gate) return _userIds ??= new HashSet<string>(User.Keys, StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>Whether a footprint of this name was registered at run time.</summary>
        public static bool IsUser(string id) => User.ContainsKey(id);

        /// <summary>Built-in and registered footprint ids (built-in first), for pickers.</summary>
        public static IReadOnlyList<string> AllIds
        {
            get
            {
                lock (Gate)
                {
                    var list = new List<string>(KnownIds);
                    var known = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
                    foreach (var id in UserIds.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                        if (known.Add(id)) list.Add(id);
                    return list;
                }
            }
        }

        /// <summary>True for ids generated by this library (they cannot be overwritten by the footprint editor).</summary>
        public static bool IsBuiltIn(string id) => KnownIds.Contains(id, StringComparer.OrdinalIgnoreCase) && !IsUser(id);

        private static double Num(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        /// <summary>
        /// [b57-ayak-izi-projede] A name that only begins like one of the program's own ("HDR-1x6-BENIM", "TO220-OZEL") is another
        /// footprint, not known: it was drawn as the one it begins like, with that one's pads and holes.
        /// </summary>
        private static bool SaysMore(string id, string[] parts) =>
            parts.Length > (parts[0] switch
            {
                "CP" or "IND" => 3,
                "AXIAL" or "RADIAL" or "LED" or "DIP" or "HDR" or "TERM" or "TACT" or "SW" or "POT" or "TRIM" or "RELAY" or "BUZZER" or "WIRE" => 2,
                "DO35" or "DO41" or "DO201" or "LED0805" or "R0805" or "C0805" or "TO92" or "TO126" or "TO220" or "SOT23" or "SOT223" => 1,
                _ => int.MaxValue   // whole names
            }) && !KnownIds.Contains(id, StringComparer.OrdinalIgnoreCase);

        private static Footprint? Create(string id)
        {
            string[] parts = id.Split('-');
            if (SaysMore(id, parts)) return null;
            switch (parts[0])
            {
                case "AXIAL":
                {
                    double pitch = Num(parts[1]) * Mil;
                    double bodyHalf = Math.Min(pitch / 2 - 1.2, 3.2);
                    var fp = new Footprint { Description = $"Eksenel, {pitch:0.##} mm aralık", Height = 2.5 }
                        .Tht("1", 0, 0, 1.6, 0.8, PadShape.Rect).Tht("2", pitch, 0, 1.6, 0.8);
                    fp.Rect(pitch / 2 - bodyHalf, -1.25, pitch / 2 + bodyHalf, 1.25);
                    fp.CourtyardMinX = -1.05;
                    fp.CourtyardMaxX = pitch + 1.05;
                    return fp;
                }

                case "RADIAL":
                {
                    double pitch = Num(parts[1]);
                    var fp = new Footprint { Description = $"Radyal, {pitch} mm", Height = 5 }
                        .Tht("1", 0, 0, 1.6, 0.8, PadShape.Rect).Tht("2", pitch, 0, 1.6, 0.8);
                    return fp.Rect(-1.3, -1.6, pitch + 1.3, 1.6);
                }

                case "CP":
                {
                    double d = Num(parts[1]), pitch = Num(parts[2]);
                    double drill = d >= 10 ? 1.0 : 0.8, pad = d >= 10 ? 2.0 : 1.6;
                    var fp = new Footprint { Description = $"Elektrolitik Ø{d} mm", Height = d * 1.6 }
                        .Tht("1", 0, 0, pad, drill, PadShape.Rect).Tht("2", pitch, 0, pad, drill);
                    double cx = pitch / 2, r = d / 2;
                    fp.SilkCircles.Add((cx, 0, r));
                    fp.Silkscreen.Add(new Segment2(cx - r - 0.8, -r * 0.6, cx - r - 0.8, -r * 0.6 + 1.2));
                    fp.Silkscreen.Add(new Segment2(cx - r - 1.4, -r * 0.6 + 0.6, cx - r - 0.2, -r * 0.6 + 0.6));
                    fp.CourtyardMinX = cx - r - 0.5;
                    fp.CourtyardMaxX = cx + r + 0.5;
                    fp.CourtyardMinY = -r - 0.5;
                    fp.CourtyardMaxY = r + 0.5;
                    return fp;
                }

                case "IND":
                {
                    // [makara-govde] a wound drum standing on its two leads: IND-<Ø>-<pitch>, 12 mm high (Bourns RLB: 0.65 mm leads, 0.8 on the wider ones)
                    double d = Num(parts[1]), pitch = Num(parts[2]);
                    double drill = d > 10 ? 1.1 : 0.9, pad = d > 10 ? 2.2 : 1.8;
                    var fp = new Footprint { Description = $"Makara bobin Ø{d} mm", Height = 13 }
                        .Tht("1", 0, 0, pad, drill, PadShape.Rect).Tht("2", pitch, 0, pad, drill);
                    fp.SilkCircles.Add((pitch / 2, 0, d / 2 + 0.2));
                    fp.CourtyardMinX = pitch / 2 - d / 2 - 0.5;
                    fp.CourtyardMaxX = pitch / 2 + d / 2 + 0.5;
                    fp.CourtyardMinY = -d / 2 - 0.5;
                    fp.CourtyardMaxY = d / 2 + 0.5;
                    return fp;
                }

                case "DO35":
                    return Diode(7.62, 0.8, 1.8, 4.0, 1.0);
                case "DO41":
                    return Diode(10.16, 1.0, 2.2, 5.2, 1.35);
                case "DO201":
                    return Diode(15.24, 1.4, 3.0, 9.5, 2.7);

                case "LED":
                {
                    double d = parts[1] == "3MM" ? 3.0 : 5.0;
                    var fp = new Footprint { Description = $"LED {d} mm", Height = d * 1.7 }
                        .Tht("1", 0, 0, 1.8, 0.9, PadShape.Rect).Tht("2", 2.54, 0, 1.8, 0.9);
                    fp.SilkArc(1.27, 0, d / 2 + 0.4);   // [silk-pads] whole on a 5 mm LED, broken over a 3 mm one's pads
                    if (d / 2 + 0.4 - 1.27 - 0.9 > 0.3) fp.Silkscreen.Add(new Segment2(1.27 - d / 2 - 0.4, -1.0, 1.27 - d / 2 - 0.4, 1.0));
                    fp.CourtyardMinX = 1.27 - d / 2 - 0.9;
                    fp.CourtyardMaxX = 1.27 + d / 2 + 0.9;
                    fp.CourtyardMinY = -d / 2 - 0.9;
                    fp.CourtyardMaxY = d / 2 + 0.9;
                    return fp;
                }

                case "LED0805":
                case "R0805":
                case "C0805":
                {
                    var fp = new Footprint { Description = "SMD 0805", Height = 0.6 }
                        .Smd("1", -0.95, 0, 1.0, 1.25).Smd("2", 0.95, 0, 1.0, 1.25);
                    fp.Silkscreen.Add(new Segment2(-0.3, -0.85, 0.3, -0.85));
                    fp.Silkscreen.Add(new Segment2(-0.3, 0.85, 0.3, 0.85));
                    fp.CourtyardMinX = -1.7;
                    fp.CourtyardMaxX = 1.7;
                    fp.CourtyardMinY = -1.0;
                    fp.CourtyardMaxY = 1.0;
                    return fp;
                }

                case "TO92":
                {
                    var fp = new Footprint { Description = "TO-92", Height = 5 }
                        .Tht("1", 0, 0, 1.5, 0.75, PadShape.Rect).Tht("2", 2.54, 0, 1.5, 0.75).Tht("3", 5.08, 0, 1.5, 0.75);
                    fp.Silkscreen.Add(new Segment2(-0.5, 1.6, 5.58, 1.6));
                    fp.SilkArc(2.54, 0, 2.6, 180, 360);   // [silk-pads] the round back, broken where the outer pads are
                    return fp.Rect(-0.8, -2.4, 5.88, 1.8, silk: false);
                }

                case "TO126":
                    return TransistorRow(2.28, 1.1, 8.0, 3.2, "TO-126");
                case "TO220":
                    return TransistorRow(2.54, 1.2, 10.2, 4.6, "TO-220");

                case "SOT23":
                {
                    var fp = new Footprint { Description = "SOT-23", Height = 1.1 }
                        .Smd("1", -0.95, 1.0, 0.6, 0.8).Smd("2", 0.95, 1.0, 0.6, 0.8).Smd("3", 0, -1.0, 0.6, 0.8);
                    return fp.Rect(-1.5, -1.6, 1.5, 1.6, silk: false);
                }

                case "SOT223":
                {
                    var fp = new Footprint { Description = "SOT-223", Height = 1.8 }
                        .Smd("1", -2.3, 3.15, 1.0, 1.6).Smd("2", 0, 3.15, 1.0, 1.6).Smd("3", 2.3, 3.15, 1.0, 1.6)
                        .Smd("4", 0, -3.15, 3.4, 1.6);
                    return fp.Rect(-3.4, -1.8, 3.4, 1.8).Rect(-3.6, -4.2, 3.6, 4.2, silk: false);
                }

                case "DIP":
                {
                    int n = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    return Dip(n, 7.62);
                }

                case "MODULE":
                    return Module(id);

                case "HDR":
                {
                    int n = int.Parse(parts[1].Substring(2), CultureInfo.InvariantCulture);
                    var fp = new Footprint { Description = $"Erkek header 1×{n}", Height = 8.5 };
                    for (int i = 0; i < n; i++)
                    {
                        fp.Tht((i + 1).ToString(CultureInfo.InvariantCulture), 0, i * 2.54, 1.7, 1.0, i == 0 ? PadShape.Rect : PadShape.Oval);
                    }

                    int module = Array.FindIndex(Modules, m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
                    if (module < 0) return fp.Rect(-1.27, -1.27, 1.27, (n - 1) * 2.54 + 1.27);
                    var on = Modules[module];
                    fp.Description = $"{id.Substring(id.IndexOf('-', 4) + 1)} modülü, header 1×{n}";
                    fp.Height = on.Height;
                    return fp.Rect(on.X0, on.Y0, on.X1, on.Y1);
                }

                case "TERM":
                {
                    int n = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    var fp = new Footprint { Description = $"Vidalı klemens {n}'li, 5.08 mm", Height = 10 };
                    for (int i = 0; i < n; i++)
                    {
                        fp.Tht((i + 1).ToString(CultureInfo.InvariantCulture), i * 5.08, 0, 2.6, 1.3, i == 0 ? PadShape.Rect : PadShape.Circle);
                    }

                    return fp.Rect(-2.54, -4.0, (n - 1) * 5.08 + 2.54, 4.0);
                }

                case "TACT":
                {
                    var fp = new Footprint { Description = "Tactile buton 6×6 mm", Height = 5 }
                        .Tht("1", 0, 0, 2.0, 1.1).Tht("2", 6.5, 0, 2.0, 1.1).Tht("3", 0, 4.5, 2.0, 1.1).Tht("4", 6.5, 4.5, 2.0, 1.1);
                    fp.SilkCircles.Add((3.25, 2.25, 1.75));
                    // [silk-pads] the 6 × 6 mm body's sides between its corner pads (a rectangle through them was clipped)
                    fp.Silkscreen.Add(new Segment2(1.3, -0.75, 5.2, -0.75));
                    fp.Silkscreen.Add(new Segment2(1.3, 5.25, 5.2, 5.25));
                    fp.Silkscreen.Add(new Segment2(0.25, 1.3, 0.25, 3.2));
                    fp.Silkscreen.Add(new Segment2(6.25, 1.3, 6.25, 3.2));
                    return fp.Rect(-1.0, -1.0, 7.5, 5.5, silk: false, margin: 0);
                }

                case "SW":
                {
                    var fp = new Footprint { Description = "Anahtar, 2 bacak 5 mm", Height = 8 }
                        .Tht("1", 0, 0, 2.2, 1.2, PadShape.Rect).Tht("2", 5.0, 0, 2.2, 1.2);
                    return fp.Rect(-2.0, -3.0, 7.0, 3.0);
                }

                case "POT":
                {
                    var fp = new Footprint { Description = "Potansiyometre RV09", Height = 7 }
                        .Tht("1", 0, 0, 1.8, 1.0, PadShape.Rect).Tht("2", 2.5, 0, 1.8, 1.0).Tht("3", 5.0, 0, 1.8, 1.0);
                    return fp.Rect(-2.4, -9.5, 7.4, 1.5);
                }

                case "TRIM":
                {
                    var fp = new Footprint { Description = "Trimpot 3296W", Height = 10 }
                        .Tht("1", 0, 0, 1.6, 0.8, PadShape.Rect).Tht("2", 2.54, 0, 1.6, 0.8).Tht("3", 5.08, 0, 1.6, 0.8);
                    return fp.Rect(-2.3, -2.5, 7.4, 2.5);
                }

                case "RELAY":
                {
                    // Songle SRD-xxVDC-SL-C: coil 1/2, COM 3, NO 4, NC 5 (mm grid of the real part).
                    var fp = new Footprint { Description = "Röle SRD (Songle)", Height = 15.5 }
                        .Tht("3", 0, 0, 2.6, 1.3, PadShape.Rect).Tht("1", 2.0, 6.0, 2.4, 1.2).Tht("2", 2.0, -6.0, 2.4, 1.2)
                        .Tht("4", 14.2, -6.0, 2.6, 1.3).Tht("5", 14.2, 6.0, 2.6, 1.3);
                    return fp.Rect(-1.8, -7.8, 17.2, 7.8);
                }

                case "BUZZER":
                {
                    var fp = new Footprint { Description = "Buzzer Ø12 mm", Height = 9.5 }
                        .Tht("1", 0, 0, 2.0, 1.0, PadShape.Rect).Tht("2", 7.6, 0, 2.0, 1.0);
                    fp.SilkCircles.Add((3.8, 0, 6.2));
                    fp.CourtyardMinX = -2.6;
                    fp.CourtyardMaxX = 10.2;
                    fp.CourtyardMinY = -6.4;
                    fp.CourtyardMaxY = 6.4;
                    return fp;
                }

                case "WIRE":
                {
                    var fp = new Footprint { Description = "Kablo bağlantısı, 2 ped", Height = 2 }
                        .Tht("1", 0, 0, 2.4, 1.2, PadShape.Rect).Tht("2", 3.96, 0, 2.4, 1.2);
                    return fp.Rect(-1.8, -1.8, 5.76, 1.8);
                }

                case "ARDUINO":
                    return parts[1] == "NANO" ? ArduinoNano() : ArduinoUnoShield();

                case "ESP32":
                    return parts.Length > 1 && parts[1] == "DEVKITC" ? Esp32DevKitC() : Esp32DevKitV1();

                case "RPI" when parts.Length > 1 && parts[1] == "PICO":
                    return RaspberryPiPico();

                case "STM32" when parts.Length > 1 && parts[1] == "BLUEPILL":
                    return BluePill();

                case "STM32" when parts.Length > 1 && parts[1] == "NUCLEO64":
                    return Nucleo64();
            }

            return null;
        }

        private static Footprint Diode(double pitch, double drill, double bodyD, double bodyL, double pad)
        {
            var fp = new Footprint { Description = $"Diyot, {pitch:0.##} mm", Height = bodyD }
                .Tht("1", 0, 0, pad * 1.6, drill, PadShape.Rect).Tht("2", pitch, 0, pad * 1.6, drill);
            double x0 = (pitch - bodyL) / 2;
            fp.Rect(x0, -bodyD / 2, x0 + bodyL, bodyD / 2);
            // Cathode band.
            fp.Silkscreen.Add(new Segment2(x0 + 0.6, -bodyD / 2, x0 + 0.6, bodyD / 2));
            fp.Silkscreen.Add(new Segment2(x0 + 0.8, -bodyD / 2, x0 + 0.8, bodyD / 2));
            fp.CourtyardMinX = -pad;
            fp.CourtyardMaxX = pitch + pad;
            // [silk-pads] and their height: a DO-201's 4.3 mm pads stand above its 3 mm body, and the reference set above the
            // body's courtyard landed on pad 1
            fp.CourtyardMinY = Math.Min(fp.CourtyardMinY, -pad * 0.8 - 0.25);
            fp.CourtyardMaxY = Math.Max(fp.CourtyardMaxY, pad * 0.8 + 0.25);
            return fp;
        }

        private static Footprint TransistorRow(double pitch, double drill, double bodyW, double bodyH, string name)
        {
            var fp = new Footprint { Description = name, Height = name == "TO-220" ? 15 : 10 }
                .Tht("1", 0, 0, drill * 1.8, drill, PadShape.Rect, drill * 2.4)
                .Tht("2", pitch, 0, drill * 1.8, drill, PadShape.Oval, drill * 2.4)
                .Tht("3", 2 * pitch, 0, drill * 1.8, drill, PadShape.Oval, drill * 2.4);
            double cx = pitch;
            // [silk-pads] the body's front edge clear of the pads (TO-220's 2.9 mm tall pads reached past it at 1.5 mm)
            double front = Math.Max(1.5, drill * 1.2 + 0.35);
            fp.Rect(cx - bodyW / 2, front - bodyH, cx + bodyW / 2, front);
            if (name == "TO-220") fp.Silkscreen.Add(new Segment2(cx - bodyW / 2, front - bodyH + 1.1, cx + bodyW / 2, front - bodyH + 1.1));
            return fp;
        }

        private static Footprint Dip(int pins, double rowSpacing)
        {
            var fp = new Footprint { Description = $"DIP-{pins}", Height = 4.5 };
            int half = pins / 2;
            for (int i = 0; i < half; i++)
            {
                fp.Tht((i + 1).ToString(CultureInfo.InvariantCulture), 0, i * 2.54, 1.6, 0.8, i == 0 ? PadShape.Rect : PadShape.Oval, 2.0);
                fp.Tht((pins - i).ToString(CultureInfo.InvariantCulture), rowSpacing, i * 2.54, 1.6, 0.8, PadShape.Oval, 2.0);
            }

            double len = (half - 1) * 2.54;
            fp.Rect(1.0, -1.3, rowSpacing - 1.0, len + 1.3);
            fp.Silkscreen.Add(new Segment2(rowSpacing / 2 - 0.8, -1.3, rowSpacing / 2, -0.5));
            fp.Silkscreen.Add(new Segment2(rowSpacing / 2, -0.5, rowSpacing / 2 + 0.8, -1.3));
            fp.CourtyardMinX = -1.1;
            fp.CourtyardMaxX = rowSpacing + 1.1;
            return fp;
        }

        /// <summary>Arduino Uno R3 shield: real header positions (0.1 in grid, 160 mil offset on the digital header).</summary>
        private static Footprint ArduinoUnoShield()
        {
            var fp = new Footprint { Description = "Arduino Uno R3 shield başlıkları", Height = 8.5 };
            const double H = 53.34; // 2.1 in: header Y measured from the bottom edge, PCB Y points down.
            void Hole(string name, double xIn, double yIn) =>
                fp.Tht(name, xIn * 25.4, H - yIn * 25.4, 1.7, 1.0, name == "D0" || name == "A0" || name == "VIN" ? PadShape.Rect : PadShape.Circle);

            // The R3 headers against the board's holes at (0.55, 0.1), (0.6, 2.0), (2.6, 1.4) and (2.6, 0.3) in: the power header's
            // first pin 0.55 in past the first hole, SCL 0.14 in past the second, D0 and A5 0.1 in short of the third (as ST's
            // Nucleo-64 drawing dimensions them from the same holes, UM1724 Figure 5)
            string[] power = { "NC", "IOREF", "RESET", "3V3", "5V", "GND2", "GND3", "VIN" };
            for (int i = 0; i < power.Length; i++) Hole(power[i], 1.1 + 0.1 * i, 0.1);
            for (int i = 0; i < 6; i++) Hole("A" + i.ToString(CultureInfo.InvariantCulture), 2.0 + 0.1 * i, 0.1);
            for (int i = 0; i <= 7; i++) Hole("D" + i.ToString(CultureInfo.InvariantCulture), 2.5 - 0.1 * i, 2.0);
            for (int i = 8; i <= 13; i++) Hole("D" + i.ToString(CultureInfo.InvariantCulture), 1.64 - 0.1 * (i - 8), 2.0);
            Hole("GND1", 1.04, 2.0);
            Hole("AREF", 0.94, 2.0);
            Hole("SDA", 0.84, 2.0);
            Hole("SCL", 0.74, 2.0);

            // Board outline 2.7 x 2.1 in.
            fp.Rect(0, 0, 68.58, 53.34, margin: 0);
            return fp;
        }

        /// <summary>Arduino Nano as a 0.6 in DIP-30 module.</summary>
        /// <summary>ESP32-DevKitC V4: two 1×19 headers, 2.54 mm pitch, rows 25.4 mm apart; board 54.4 × 27.9 mm, antenna end up.</summary>
        private static Footprint Esp32DevKitC()
        {
            var fp = new Footprint { Description = "ESP32-DevKitC V4 (2×19, 25.4 mm)", Height = 11 };
            string[] left = { "3V3", "EN", "VP", "VN", "IO34", "IO35", "IO32", "IO33", "IO25", "IO26", "IO27", "IO14", "IO12", "GND1", "IO13", "SD2", "SD3", "CMD", "5V" };
            string[] right = { "GND2", "IO23", "IO22", "TX", "RX", "IO21", "GND3", "IO19", "IO18", "IO5", "IO17", "IO16", "IO4", "IO0", "IO2", "IO15", "SD1", "SD0", "CLK" };
            for (int i = 0; i < 19; i++)
            {
                fp.Tht(left[i], 0, i * 2.54, 1.7, 1.0, i == 0 ? PadShape.Rect : PadShape.Circle);
                fp.Tht(right[i], 25.4, i * 2.54, 1.7, 1.0);
            }

            // Board outline; the WROOM module (antenna) overhangs the first header pin.
            fp.Rect(-1.25, -5.5, 26.65, 48.9, margin: 0.25);
            fp.Silkscreen.Add(new Segment2(3.5, -5.5, 3.5, 19.0));
            fp.Silkscreen.Add(new Segment2(21.9, -5.5, 21.9, 19.0));
            fp.Silkscreen.Add(new Segment2(3.5, 19.0, 21.9, 19.0));
            return fp;
        }

        /// <summary>DOIT ESP32 DevKit V1 (30 pin): two 1×15 headers, 2.54 mm pitch, rows 25.4 mm apart; board ≈ 51.5 × 28.3 mm.</summary>
        private static Footprint Esp32DevKitV1()
        {
            var fp = new Footprint { Description = "ESP32 DevKit V1 DOIT (2×15, 25.4 mm)", Height = 11 };
            string[] left = { "EN", "VP", "VN", "IO34", "IO35", "IO32", "IO33", "IO25", "IO26", "IO27", "IO14", "IO12", "IO13", "GND1", "VIN" };
            string[] right = { "IO23", "IO22", "TX", "RX", "IO21", "IO19", "IO18", "IO5", "IO17", "IO16", "IO4", "IO2", "IO15", "GND2", "3V3" };
            for (int i = 0; i < 15; i++)
            {
                fp.Tht(left[i], 0, i * 2.54, 1.7, 1.0, i == 0 ? PadShape.Rect : PadShape.Circle);
                fp.Tht(right[i], 25.4, i * 2.54, 1.7, 1.0);
            }

            fp.Rect(-1.45, -12.7, 26.85, 38.8, margin: 0.25);
            fp.Silkscreen.Add(new Segment2(3.5, -12.7, 3.5, 12.0));
            fp.Silkscreen.Add(new Segment2(21.9, -12.7, 21.9, 12.0));
            fp.Silkscreen.Add(new Segment2(3.5, 12.0, 21.9, 12.0));
            return fp;
        }

        /// <summary>
        /// [rp2040] Raspberry Pi Pico: two 1×20 rows at 2.54 mm, 17.78 mm (0.7") apart, on a 51 × 21 mm board with the USB
        /// at the pin-1 end; pin 1 top left, 40 top right (its datasheet's mechanical drawing).
        /// </summary>
        private static Footprint RaspberryPiPico()
        {
            var fp = new Footprint { Description = "Raspberry Pi Pico (2×20, 17.78 mm)", Height = 3.9 };
            // pads numbered as the datasheet numbers the pins: 1–20 down the left, 21–40 up the right
            for (int i = 0; i < 20; i++)
            {
                fp.Tht((i + 1).ToString(CultureInfo.InvariantCulture), 0, i * 2.54, 1.6, 1.0, i == 0 ? PadShape.Rect : PadShape.Circle);
                fp.Tht((40 - i).ToString(CultureInfo.InvariantCulture), 17.78, i * 2.54, 1.6, 1.0);
            }

            fp.Rect(-1.61, -1.37, 19.39, 49.63, margin: 0.25);
            return fp;
        }

        /// <summary>[stm32] The Blue Pill: 2×20 at 2.54 mm, its rows 15.24 mm apart (600 mil), on its 53 × 22.5 mm board.</summary>
        private static Footprint BluePill()
        {
            var fp = new Footprint { Description = "STM32 Blue Pill (2×20, 15.24 mm)", Height = 4.5 };
            for (int i = 0; i < 20; i++)
            {
                fp.Tht((i + 1).ToString(CultureInfo.InvariantCulture), 0, i * 2.54, 1.6, 1.0, i == 0 ? PadShape.Rect : PadShape.Circle);
                fp.Tht((40 - i).ToString(CultureInfo.InvariantCulture), 15.24, i * 2.54, 1.6, 1.0);
            }

            fp.Rect(-3.63, -2.37, 18.87, 50.63, margin: 0.25);
            return fp;
        }

        /// <summary>
        /// [stm32] An STM32 Nucleo-64 (MB1136) by its ST morpho connectors as UM1724's Figure 5 dimensions them: CN7 and CN10 2 × 19
        /// at 2.54 mm, their outer rows 63.50 mm apart, the board 70.00 × 82.50 mm with the ST-LINK above the snap line. CN7's
        /// odd pins on its outer row, CN10's on its inner row (24 pitches from CN7 pin 1). The ARDUINO headers CN5/CN6/CN8/CN9
        /// (48.26 mm apart, 10.87 mm in from the edges) carry the same signals; they are drawn, the morpho pins are the pads.
        /// Pad CN7-1 is the origin.
        /// </summary>
        private static Footprint Nucleo64()
        {
            var fp = new Footprint { Description = "STM32 Nucleo-64 (ST morpho 2 × (2 × 19), 70 × 82.5 mm)", Height = 11 };
            for (int pin = 1; pin <= 38; pin++)
            {
                double y = (pin - 1) / 2 * 2.54;
                string n = pin.ToString(CultureInfo.InvariantCulture);
                fp.Tht("CN7-" + n, pin % 2 == 1 ? 0 : 2.54, y, 1.7, 1.0, pin == 1 ? PadShape.Rect : PadShape.Circle);
                fp.Tht("CN10-" + n, pin % 2 == 1 ? 60.96 : 63.50, y, 1.7, 1.0, pin == 1 ? PadShape.Rect : PadShape.Circle);
            }

            // the board: 3.25 mm from CN7's outer row to the left edge, its top 31.74 mm above pin 1, its main bottom edge 3.04 mm
            // under the last row and the tab under the third hole 2 mm lower
            const double left = -3.25, right = 66.75, topEdge = -31.74, bottom = 48.76, tab = 50.76;
            fp.Rect(left, topEdge, right, tab, margin: 0.25);
            fp.Silkscreen.Add(new Segment2(left, -6.78, right, -6.78));   // the ST-LINK's snap line
            fp.Silkscreen.Add(new Segment2(left, bottom, 10.40, bottom));
            fp.Silkscreen.Add(new Segment2(43.46, bottom, right, bottom));
            void Header(double x, double y0, int pins)
            {
                double y1 = y0 + (pins - 1) * 2.54;
                fp.Silkscreen.Add(new Segment2(x - 1.27, y0 - 1.27, x + 1.27, y0 - 1.27));
                fp.Silkscreen.Add(new Segment2(x - 1.27, y1 + 1.27, x + 1.27, y1 + 1.27));
                fp.Silkscreen.Add(new Segment2(x - 1.27, y0 - 1.27, x - 1.27, y1 + 1.27));
                fp.Silkscreen.Add(new Segment2(x + 1.27, y0 - 1.27, x + 1.27, y1 + 1.27));
            }

            Header(7.62, 10.16, 8);     // CN6: NC … VIN, beside CN7's rows 5–12
            Header(7.62, 33.02, 6);     // CN8: A0 … A5, rows 14–19
            Header(55.88, 1.016, 10);   // CN5: SCL … D8, its D8 4.06 mm above D7
            Header(55.88, 27.94, 8);    // CN9: D7 … D0, rows 12–19
            return fp;
        }

        private static Footprint ArduinoNano()
        {
            var fp = new Footprint { Description = "Arduino Nano (DIP-30, 15.24 mm)", Height = 8 };
            string[] left = { "D1", "D0", "RESET", "GND1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9", "D10", "D11", "D12" };
            string[] right = { "VIN", "GND2", "RESET2", "5V", "A7", "A6", "A5", "A4", "A3", "A2", "A1", "A0", "AREF", "3V3", "D13" };
            for (int i = 0; i < 15; i++)
            {
                fp.Tht(left[i], 0, i * 2.54, 1.7, 1.0, i == 0 ? PadShape.Rect : PadShape.Circle);
                fp.Tht(right[i], 15.24, i * 2.54, 1.7, 1.0);
            }

            return fp.Rect(-1.3, -6.0, 16.54, 14 * 2.54 + 4.0);
        }
    }
}
