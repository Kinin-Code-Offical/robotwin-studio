using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>[cift-kopru] The dual H-bridge boards over the holes of their own footprints: the red L298N board and the TB6612FNG on 2 × 8 pins.</summary>
    public static partial class Gen
    {
        /// <summary>One of the two boards, on its own or on the board that carries it; false for another part or another footprint.</summary>
        internal static bool TryBridge(PartBuilder b, ModelRequest r)
        {
            if (!FootprintLibrary.IsBridge(r.FpId)) return false;
            string[] names = NamesByPad(r);
            if (string.Equals(r.FpId, FootprintLibrary.Tb6612Id, StringComparison.OrdinalIgnoreCase)) Tb6612Board(b, r, names);
            else L298nBoard(b, r, names);
            return true;
        }

        /// <summary>What each pad carries by the part's own pins, pad 1 first.</summary>
        private static string[] NamesByPad(ModelRequest r) =>
            r.Pads.OrderBy(p => int.TryParse(p.Name, out int n) ? n : int.MaxValue)
                .Select(p => r.Def?.Pins.FirstOrDefault(d => string.Equals(r.Def.ResolvePad(d, r.P), p.Name, StringComparison.OrdinalIgnoreCase))?.Name ?? p.Name).ToArray();

        private static void Tb6612Board(PartBuilder b, ModelRequest r, string[] names)
        {
            const double c = 8.89, half = 10.16;
            double top = ModZ + 1.6;
            var left = Enumerable.Range(0, 8).Select(i => ((i + 1).ToString(), i * 2.54)).ToList();
            var right = Enumerable.Range(0, 8).Select(i => ((16 - i).ToString(), i * 2.54)).ToList();
            ModulePins(b, left);
            ModulePins(b, right, x: 2 * c);
            Pcb(b, c - half, c - half, c + half, c + half, ModZ, 0x5B2C8Eu, Keyed("tb6612fng", names), dc =>
            {
                for (int i = 0; i < 8; i++)
                {
                    PadRing(dc, 0, i * 2.54, 0.85, 0.5, i == 0);
                    PadRing(dc, 2 * c, i * 2.54, 0.85, 0.5);
                    if (i < names.Length) SilkText(dc, names[i], 2.6, i * 2.54, 0.85, true);
                    if (15 - i < names.Length) SilkText(dc, names[15 - i], 2 * c - 2.6, i * 2.54, 0.85, true);
                }
            }, 1.6, 0.6);
            Soic(b, c, c, top, 24, 0.65, 5.3, 90, "TB6612");
            b.Heat(P(c, c, top + 1.5));
            SmdScatter(b, top, (c, 1.0, 0, true), (c - 1.8, 2 * c - 1.0, 0, true), (c + 1.8, 2 * c - 1.0, 0, false));
            foreach (var pad in r.Pads) b.Anchor(pad.Name, P(pad.X, pad.Y, Tail), V(0, 0, -1));
        }

        private static void L298nBoard(PartBuilder b, ModelRequest r, string[] names)
        {
            const double half = 21.5;
            double top = ModZ + 1.6;
            var (ox, oy) = FootprintLibrary.L298nHole(1);
            using (b.At(-ox, -oy, 0))   // from here on, from the board's middle
            {
                var holes = Enumerable.Range(1, names.Length).Select(FootprintLibrary.L298nHole).ToArray();
                bool Screw(int i) => i is < 3 or > 8;
                for (int i = 0; i < holes.Length; i++)
                {
                    var (x, y) = holes[i];
                    if (Screw(i)) b[Mat.Tin].CylinderZ(x, y, Tail, ModZ, 0.6, 12);
                    else SquarePin(b, x, y, Tail, ModZ, 0.64, Mat.Gold);
                }

                Pcb(b, -half, -half, half, half, ModZ, 0xB22A2Eu, Keyed("l298n-2", names), dc =>
                {
                    foreach (int x in new[] { -1, 1 })
                        foreach (int y in new[] { -1, 1 }) MountHole(dc, x * 18.5, y * 18.5, 3.0);
                    for (int i = 0; i < holes.Length; i++)
                    {
                        var (x, y) = holes[i];
                        if (i < 3) SilkText(dc, names[i], x, y - 6.4, 1.0, true);
                        else if (i < 9) SilkText(dc, names[i], x, y - 6.0, 0.8, true, -90);
                        else SilkText(dc, names[i], x + (x < 0 ? 6.6 : -6.6), y, 1.0, true, -90);
                    }

                    SilkText(dc, "L298N", 0, 7.2, 1.6, true, 0, true);
                }, 1.6, 1.0);

                // the finned heat sink at the far edge, the Multiwatt-15 chip standing against it
                var sink = b.Body(0x1E1E21u, 0.35);
                sink.BoxZ(0, -9.0, top, 23.0, 3.0, 25.0);
                for (int i = 0; i < 8; i++) sink.BoxZ(-10.6 + i * 3.03, -15.0, top + 0.3, 1.2, 9.4, 24.7);
                b.Heat(P(0, -9.0, top + 25));
                b[Mat.Epoxy].BoxZ(0, -5.4, top + 3.5, 20.0, 4.2, 17.0);
                for (int i = 0; i < 15; i++) b[Mat.Tin].Box(-8.9 + i * 1.27, i % 2 == 0 ? -4.6 : -1.0, top + 1.8, 0.5, 0.4, 3.6);

                foreach (var (count, x, y, rot) in new[] { (3, -12.0 + 5.08, 17.0, 0.0), (2, -17.5, 1.0, 90.0), (2, 17.5, 1.0, 270.0) }) TerminalBlock(b, x, y, top, count, rot);
                foreach (int x in new[] { -1, 1 })
                    using (b.At(x * 12.5, 8.4, top))
                    {
                        b[Mat.Plastic(0x1D2C55u, 0.3)].Lathe(new[] { new Point(2.95, 0.2), new Point(3.0, 0.6), new Point(3.0, 10.6), new Point(2.7, 11.0), new Point(2.6, 11.0) }, 24);
                        b[Mat.Aluminium].Cylinder(2.6, 10.8, 10.95, 24, false, true);
                    }

                b[Mat.Epoxy].BoxZ(-3.0, 3.4, top, 6.5, 6.0, 2.3);   // the 78M05
                b[Mat.Tin].BoxZ(-3.0, 0.0, top, 5.2, 1.4, 0.5);
                MaleHeaderPins(b, Enumerable.Range(3, 6).Select(i => holes[i]), top, top + 8.5, top - 1.0);
                foreach (int i in new[] { 3, 8 }) MaleHeaderPins(b, new[] { (holes[i].X, holes[i].Y - 2.54) }, top, top + 8.5, top - 1.0);   // the 5 V pins the jumpers bridge to
                SmdLed(b, 6.0, 9.6, top, 0xE02020u);
            }

            foreach (var pad in r.Pads) b.Anchor(pad.Name, P(pad.X, pad.Y, Tail), V(0, 0, -1));
        }

        /// <summary>A blue screw terminal of <paramref name="n"/> poles 5.08 mm apart, its openings turned by <paramref name="rot"/>.</summary>
        private static void TerminalBlock(PartBuilder b, double tx, double ty, double top, int n, double rot)
        {
            using (b.At(Mx.Rz(rot) * Mx.T(tx, ty, top)))
                for (int i = 0; i < n; i++)
                {
                    double x = (i - (n - 1) / 2.0) * 5.08;
                    using (b.At(Mx.Frame(P(x - 2.48, 0, 0), V(0, 1, 0), V(0, 0, 1), V(1, 0, 0))))
                        b[Mat.Plastic(0x1D64C8u, 0.25)].Extrude(new[] { new Point(-3.6, 0), new Point(4.0, 0), new Point(4.0, 7.4), new Point(3.0, 10.0), new Point(-3.6, 10.0) }, 0, 4.96);
                    b[Mat.Steel].CylinderZ(x, -0.3, 9.4, 10.25, 1.6, 16);
                    b[Mat.Plastic(0x0A0A0Bu, 0)].Block(x - 1.3, 4.02, 2.7, x + 1.3, 4.04, 5.5);
                }
        }
    }
}
