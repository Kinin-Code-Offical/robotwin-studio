using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kart-donus] Random boards with everything a board can hold, and random changes to one.</summary>
    internal sealed class RandomBoards
    {
        private readonly Random _r;

        public RandomBoards(int seed) => _r = new Random(seed);

        private double At(double most) => Math.Round(_r.NextDouble() * most, 2);
        private double Between(double a, double b) => Math.Round(a + _r.NextDouble() * (b - a), 2);
        private T One<T>(params T[] of) => of[_r.Next(of.Length)];
        private T One<T>(IReadOnlyList<T> of) => of[_r.Next(of.Count)];
        private bool Chance(double p) => _r.NextDouble() < p;
        private static readonly string[] Nets = { "GND", "VCC", "PWM", "SDA", "N$7", "Çıkış" };
        private string Net() => One(Nets);
        private string? Group() => Chance(0.15) ? One("A", "Güç katı", "b/2") : null;
        private GraphicLayer Paint() => (GraphicLayer)_r.Next(5);

        public BoardDocument Board()
        {
            var b = new BoardDocument { Width = Between(30, 120), Height = Between(25, 90), CornerRadius = Chance(0.3) ? 0 : Between(0.5, 6) };
            b.Stackup.CopperLayers = One(2, 2, 4, 6);
            if (Chance(0.4))
            {
                b.Stackup.Thickness = One(0.8, 1.0, 2.0);
                b.Stackup.Finish = One("ENIG", "OSP", "HAL SnPb");
                b.Stackup.MaskColor = One(BoardStackup.MaskColors);
                b.Stackup.InnerCopperUm = One(17.5, 35);
                b.Stackup.PrepregThickness = One(0.1, 0.2);
                b.Stackup.DielectricConstant = One(4.2, 4.5);
                b.Stackup.Dielectric = One("FR4", "Rogers 4350B");
                b.Rules.CopperThicknessUm = One(35.0, 70);
            }

            if (Chance(0.4)) Shape(b);
            for (int i = 0, n = 2 + _r.Next(8); i < n; i++) b.Components.Add(Part(b, "R" + (i + 1)));
            for (int i = 0, n = _r.Next(30); i < n; i++) b.Tracks.Add(Track(b));
            for (int i = 0, n = _r.Next(10); i < n; i++) b.Vias.Add(Via(b));
            for (int i = 0, n = _r.Next(4); i < n; i++) b.Zones.Add(Pour(b));
            for (int i = 0, n = _r.Next(3); i < n; i++) b.RuleAreas.Add(Area(b));
            for (int i = 0, n = _r.Next(5); i < n; i++) b.MountingHoles.Add(Hole(b));
            for (int i = 0, n = _r.Next(5); i < n; i++) b.Texts.Add(Text(b));
            for (int i = 0, n = _r.Next(7); i < n; i++) b.Graphics.Add(Drawing(b));
            for (int i = 0, n = _r.Next(5); i < n; i++) b.Dimensions.Add(Dimension(b));
            if (Chance(0.3)) b.AuxOrigin = new PcbPoint(At(b.Width), At(b.Height));
            if (Chance(0.3)) b.GridOrigin = new PcbPoint(At(b.Width), At(b.Height));
            return b;
        }

        private void Shape(BoardDocument b)
        {
            int n = 3 + _r.Next(6);
            double off = Chance(0.3) ? Between(1, 9) : 0;
            var p = new List<OutlinePoint>();
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * (i + 0.4 * _r.NextDouble()) / n, far = 0.55 + 0.45 * _r.NextDouble();
                p.Add(new OutlinePoint(Math.Round(b.Width / 2 * (1 + far * Math.Cos(a)), 2), Math.Round(b.Height / 2 * (1 + far * Math.Sin(a)), 2), Chance(0.5) ? Between(0.5, 12) : 0));
            }

            b.Outline = p;
            var ring = b.OutlinePolygon();
            double x0 = ring.Min(q => q.X) - off, y0 = ring.Min(q => q.Y) - off;
            foreach (var q in p) (q.X, q.Y) = (q.X - x0, q.Y - y0);
            ring = b.OutlinePolygon();
            (b.Width, b.Height) = (Math.Round(ring.Max(q => q.X), 4), Math.Round(ring.Max(q => q.Y), 4));
        }

        private static readonly string[] Footprints = FootprintLibrary.KnownIds.ToArray();

        private BoardComponent Part(BoardDocument b, string name)
        {
            var c = new BoardComponent { RefDes = name, FootprintId = One(Footprints), Value = One("10k", "4,7 µF", "LM\"358\"", "a\\b"), X = At(b.Width), Y = At(b.Height), Rotation = 90 * _r.Next(4), Side = Chance(0.3) ? CopperLayer.Bottom : CopperLayer.Top, Locked = Chance(0.2), Group = Group() };
            foreach (var pad in FootprintLibrary.Get(c.FootprintId)!.Pads.Where(p => !p.NonPlated)) if (Chance(0.7)) c.PadNets[pad.Name] = Net();
            return c;
        }

        private Track Track(BoardDocument b) => new Track { X1 = At(b.Width), Y1 = At(b.Height), X2 = At(b.Width), Y2 = At(b.Height), Width = One(0.2, 0.3, 1.25), Layer = One(b.CopperLayers()), Net = Chance(0.05) ? "" : Net(), Group = Group() };

        private Via Via(BoardDocument b)
        {
            var v = new Via { X = At(b.Width), Y = At(b.Height), Diameter = One(0.6, 0.9), Drill = One(0.3, 0.45), Net = Chance(0.05) ? "" : Net(), Group = Group() };
            if (b.LayerCount > 2 && Chance(0.4))
            {
                var stack = b.CopperLayers();
                int i = _r.Next(stack.Count - 1), j = i + 1 + _r.Next(stack.Count - 1 - i);
                (v.StartLayer, v.EndLayer) = (stack[i], stack[j]);
            }

            return v;
        }

        private List<PcbPoint> Ring(BoardDocument b, int n)
        {
            double x = Between(5, b.Width - 5), y = Between(5, b.Height - 5), r = Between(2, 15);
            return Enumerable.Range(0, n).Select(i => new PcbPoint(Math.Round(x + r * Math.Cos(6.2831 * i / n), 2), Math.Round(y + r * Math.Sin(6.2831 * i / n), 2))).ToList();
        }

        private Zone Pour(BoardDocument b)
        {
            var z = new Zone { Net = Net(), Layer = One(b.CopperLayers()), Name = Chance(0.4) ? One("dolgu", "güç \"A\"") : "", Priority = _r.Next(3), Clearance = Chance(0.5) ? Between(0.15, 1) : 0, MinWidth = One(0.2, 0.25, 0.4), PadConnection = (ZonePadConnection)_r.Next(3), IslandRemoval = (IslandRemoval)_r.Next(3), Group = Group() };
            if (Chance(0.6)) z.Outline = Ring(b, 3 + _r.Next(5));
            if (Chance(0.5)) (z.ThermalGap, z.ThermalSpokeWidth, z.MinIslandArea) = (Between(0.2, 1), Between(0.3, 1), Between(1, 20));
            return z;
        }

        private RuleArea Area(BoardDocument b)
        {
            var a = new RuleArea { Name = One("", "anten", "a b"), Outline = Ring(b, 3 + _r.Next(5)), NoTracks = Chance(0.6), NoVias = Chance(0.6), NoPour = Chance(0.6), NoParts = Chance(0.4) };
            if (Chance(0.6)) a.Layers = b.CopperLayers().Where(_ => Chance(0.5)).DefaultIfEmpty(CopperLayer.Top).ToList();
            return a;
        }

        private MountingHole Hole(BoardDocument b)
        {
            var h = new MountingHole { X = At(b.Width), Y = At(b.Height), Drill = One(2.2, 3.2, 4.3), Group = Group() };
            if (Chance(0.5)) (h.PadDiameter, h.Net) = (h.Drill + One(1.0, 2.5), Chance(0.7) ? Net() : "");
            return h;
        }

        private BoardText Text(BoardDocument b)
        {
            var t = new BoardText { Text = One("RobotWin v1.2", "ışık", "a\\b \"c\"", "R1", "5 V  →", "iki\nsatır yazı", "bir uzun satır daha ve sonu"), X = At(b.Width), Y = At(b.Height), Size = One(0.8, 1, 1.5, 2.2), Thickness = One(0.12, 0.15, 0.3), Layer = Paint(), Rotation = 90 * _r.Next(4), Group = Group() };
            if (Chance(0.3)) t.BoxWidth = Between(8, 30);
            if (Chance(0.2)) t.Border = true;
            return t;
        }

        private BoardGraphic Drawing(BoardDocument b)
        {
            PcbPoint P() => new PcbPoint(At(b.Width), At(b.Height));
            var g = new BoardGraphic { Shape = One(GraphicShape.Line, GraphicShape.Rectangle, GraphicShape.Circle, GraphicShape.Arc, GraphicShape.Polygon, GraphicShape.Bezier, GraphicShape.Table), Layer = Paint(), Width = One(0.1, 0.15, 0.4), Group = Group() };
            if (g.Shape == GraphicShape.Table)
            {
                g = BoardGraphic.Table(At(b.Width), At(b.Height), 1 + _r.Next(3), 1 + _r.Next(3), Between(5, 15), Between(2, 5), Paint());
                g.Group = Group();
                g.TextSize = One(0, 0.8);
                for (int i = 0; i < g.Rows * g.Columns; i++) if (Chance(0.7)) g.SetCell(i / g.Columns, i % g.Columns, One("a", "iki\nsatır", "x y"));
                return g;
            }

            int n = g.Shape switch { GraphicShape.Arc => 3, GraphicShape.Bezier => 4, GraphicShape.Polygon => 3 + _r.Next(5), _ => 2 };
            for (int i = 0; i < n; i++) g.Points.Add(P());
            if (g.Shape is GraphicShape.Rectangle or GraphicShape.Circle or GraphicShape.Polygon) g.Filled = Chance(0.4);
            return g;
        }

        private BoardDimension Dimension(BoardDocument b)
        {
            var d = new BoardDimension { X1 = At(b.Width), Y1 = At(b.Height), X2 = At(b.Width), Y2 = At(b.Height), Offset = Between(-8, 8), TextSize = One(0.8, 1, 1.5), Layer = Paint(), Kind = (DimensionKind)_r.Next(5), Group = Group() };
            if (d.Kind == DimensionKind.Orthogonal) d.Vertical = Chance(0.5);
            if (d.Kind == DimensionKind.Leader || Chance(0.2)) d.Text = One("tornavida yeri", "≥ 5", "R");
            return d;
        }

        /// <summary>One change of the kind someone makes in an editor; null when the board has nothing of the kind drawn.</summary>
        public string? Change(BoardDocument b)
        {
            T? Some<T>(List<T> of) where T : class => of.Count == 0 ? null : of[_r.Next(of.Count)];
            string? Do(object? item, Action act, string what)
            {
                if (item == null) return null;
                act();
                return what;
            }

            var c = Some(b.Components);
            var t = Some(b.Tracks);
            var v = Some(b.Vias);
            var z = Some(b.Zones);
            var a = Some(b.RuleAreas);
            var h = Some(b.MountingHoles);
            var x = Some(b.Texts);
            var g = Some(b.Graphics);
            var d = Some(b.Dimensions);
            switch (_r.Next(40))
            {
                case 0: return Do(c, () => c!.X += 1.27, "part x");
                case 1: return Do(c, () => c!.Rotation = (c.Rotation + 90 * (1 + _r.Next(3))) % 360, "part turned");
                case 2: return Do(c, () => c!.Side = PcbLayers.Opposite(c.Side), "part flipped");
                case 3: return Do(c, () => c!.Locked = !c.Locked, "part locked");
                case 4: return Do(c, () => c!.Group = c.Group == null ? "yeni" : null, "part's group");
                case 5: return Do(t, () => t!.X2 += 0.5, "track end");
                case 6: return Do(t, () => t!.Width += 0.1, "track width");
                case 7: return Do(t, () => b.Tracks.Remove(t!), "track gone");
                case 8: return Do(t, () => t!.Net = t.Net == "GND" ? "VCC" : "GND", "track net");
                case 9: return Do(b, () => b.Tracks.Add(Track(b)), "track new");
                case 10: return Do(v, () => v!.Y += 0.5, "via moved");
                case 11: return Do(v, () => v!.Drill += 0.05, "via drill");
                case 12: return Do(v, () => b.Vias.Remove(v!), "via gone");
                case 13: return Do(b, () => b.Vias.Add(Via(b)), "via new");
                case 14: return Do(z, () => z!.Priority += 1, "pour priority");
                case 15: return Do(z, () => z!.Outline = Ring(b, 4), "pour outline");
                case 16: return Do(z, () => z!.PadConnection = (ZonePadConnection)(((int)z.PadConnection + 1) % 3), "pour pads");
                case 17: return Do(z, () => z!.ThermalGap += 0.1, "pour gap");
                case 18: return Do(z, () => z!.Name += "x", "pour name");
                case 19: return Do(z, () => b.Zones.Remove(z!), "pour gone");
                case 20: return Do(b, () => b.Zones.Add(Pour(b)), "pour new");
                case 21: return Do(a, () => a!.NoTracks = !a.NoTracks, "area rule");
                case 22: return Do(b, () => b.RuleAreas.Add(Area(b)), "area new");
                case 23: return Do(h, () => h!.Drill += 0.3, "hole drill");
                case 24: return Do(b, () => b.MountingHoles.Add(Hole(b)), "hole new");
                case 25: return Do(x, () => x!.Text += " x", "text");
                case 26: return Do(x, () => x!.Rotation = (x.Rotation + 90) % 360, "text turned");
                case 27: return Do(b, () => b.Texts.Add(Text(b)), "text new");
                case 28: return Do(g, () => g!.Width += 0.05, "drawing width");
                case 29: return Do(b, () => b.Graphics.Add(Drawing(b)), "drawing new");
                case 30: return Do(g, () => b.Graphics.Remove(g!), "drawing gone");
                case 31: return Do(d, () => d!.X1 += 0.7, "dimension moved");
                case 32: return Do(b, () => b.Dimensions.Add(Dimension(b)), "dimension new");
                case 33: return Do(b, () => { b.Outline = new List<OutlinePoint>(); b.Width += 5; }, "width");
                case 34: return Do(b, () => Shape(b), "shape");
                case 35: return Do(b, () => b.Stackup.Thickness += 0.2, "thickness");
                case 36: return Do(b, () => b.Stackup.Finish = b.Stackup.Finish == "ENIG" ? "OSP" : "ENIG", "finish");
                case 37: return Do(b, () => b.Stackup.CopperLayers += 2, "layers");
                case 38: return Do(b, () => b.AuxOrigin = b.AuxOrigin == null ? new PcbPoint(3, 4) : (PcbPoint?)null, "origin");
                default: return Do(b, () => b.Stackup.MaskColor = b.Stackup.MaskColor == "Red" ? "Blue" : "Red", "mask");
            }
        }
    }
}
