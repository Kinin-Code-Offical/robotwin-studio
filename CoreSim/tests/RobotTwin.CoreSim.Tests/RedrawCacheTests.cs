using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[cizim-onbellek] What the schematic and the board keep between draws says the same as reading it all again.</summary>
    public class RedrawCacheTests
    {
        [Fact]
        public void AnOpenPinIsTheOneNothingElseTouches()
        {
            var lib = PartLibrary.Default;
            var ids = new[] { "resistor", "capacitor", "led", "gnd" }.Where(i => lib.Find(i) != null).ToArray();
            Assert.NotEmpty(ids);
            var r = new Random(3);
            var doc = new Schematic();
            for (int i = 0; i < 120; i++)
                doc.Parts.Add(new SchematicPart { PartId = ids[r.Next(ids.Length)], RefDes = "P" + i, Position = new GridPoint(r.Next(30), r.Next(20)), Rotation = 90 * r.Next(4), Sheet = r.Next(4) == 0 ? "b" : null });
            for (int i = 0; i < 60; i++)
            {
                var w = new SchematicWire { Sheet = r.Next(4) == 0 ? "b" : null };
                // some corners a hair off the grid, on both sides of the tolerance
                for (int k = 0; k < 3; k++) w.Points.Add(new GridPoint(r.Next(30) + (r.Next(5) - 2) * 0.0006, r.Next(20) + (r.Next(5) - 2) * 0.0006));
                doc.Wires.Add(w);
            }

            int touched = 0, open = 0;
            foreach (string? sheet in new[] { null, "b" })
            {
                var points = new ConnectionPoints(doc, lib, sheet);
                foreach (var part in doc.Parts.Where(p => Schematic.SameSheet(p.Sheet, sheet)))
                    foreach (var pin in lib.Find(part.PartId)!.Pins)
                    {
                        var tip = part.Transform(pin.X, pin.Y);
                        bool read = doc.Wires.Any(w => Schematic.SameSheet(w.Sheet, sheet) && w.Points.Any(p => p.Equals(tip)))
                                    || doc.Parts.Any(o => o != part && Schematic.SameSheet(o.Sheet, sheet) && lib.Find(o.PartId)!.Pins.Any(q => o.Transform(q.X, q.Y).Equals(tip)));
                        Assert.Equal(read, points.Touches(tip, part));
                        if (read) touched++;
                        else open++;
                    }
            }

            Assert.True(touched > 20 && open > 20, $"{touched} touched, {open} open");
        }

        [Fact]
        public void TheBoardsStampChangesWithEverythingItsConnectionsRead()
        {
            var b = new BoardDocument { Width = 60, Height = 40 };
            var twoPads = FootprintLibrary.KnownIds.Where(i => FootprintLibrary.Get(i)?.Pads.Count == 2).ToList();
            var fp = FootprintLibrary.Get(twoPads[0])!;
            for (int i = 0; i < 4; i++)
            {
                var c = new BoardComponent { RefDes = "R" + i, FootprintId = twoPads[0], X = 10 + 10 * i, Y = 20 };
                c.PadNets[fp.Pads[0].Name] = "A";
                c.PadNets[fp.Pads[1].Name] = "B";
                b.Components.Add(c);
            }

            b.Tracks.Add(new Track { Net = "A", X1 = 1, Y1 = 1, X2 = 5, Y2 = 1 });
            b.Vias.Add(new Via { Net = "A", X = 5, Y = 1 });
            b.MountingHoles.Add(new MountingHole { Net = "A", X = 3, Y = 3, PadDiameter = 6 });
            b.Zones.Add(new Zone { Net = "B" });
            var seen = new HashSet<long> { BoardConnectivity.Stamp(b) };
            Assert.Contains(BoardConnectivity.Stamp(b), seen);   // the same board, the same number

            var changes = new Action[]
            {
                () => b.Components[1].X += 0.1, () => b.Components[1].Y += 0.1, () => b.Components[1].Rotation = 90, () => b.Components[1].Side = CopperLayer.Bottom,
                () => b.Components[2].PadNets[fp.Pads[0].Name] = "C", () => b.Components[2].FootprintId = twoPads[^1],
                () => b.Tracks[0].X1 = 2, () => b.Tracks[0].Y1 = 2, () => b.Tracks[0].X2 = 6, () => b.Tracks[0].Y2 = 2, () => b.Tracks[0].Net = "B", () => b.Tracks[0].Layer = CopperLayer.Bottom, () => b.Tracks[0].Width = 1,
                () => b.Vias[0].X = 6, () => b.Vias[0].Y = 2, () => b.Vias[0].Net = "B", () => b.Vias[0].Diameter = 2, () => b.Vias[0].EndLayer = CopperLayer.Top,
                () => b.MountingHoles[0].X = 4, () => b.MountingHoles[0].Y = 4, () => b.MountingHoles[0].Net = "B", () => b.MountingHoles[0].PadDiameter = 7, () => b.MountingHoles[0].Drill = 7,
                () => b.Zones[0].Fill = new List<ZoneFillIsland> { new ZoneFillIsland { Outline = new double[] { 0, 0, 9, 0, 9, 9 } } }, () => b.Zones[0].Net = "A", () => b.Zones[0].Layer = CopperLayer.Top,
                () => b.Tracks.Add(new Track { Net = "A" }), () => b.Components.RemoveAt(3), () => b.Zones.Clear(),
            };
            for (int i = 0; i < changes.Length; i++)
            {
                changes[i]();
                Assert.True(seen.Add(BoardConnectivity.Stamp(b)), $"change {i} is not in the stamp");
            }
        }
    }
}
