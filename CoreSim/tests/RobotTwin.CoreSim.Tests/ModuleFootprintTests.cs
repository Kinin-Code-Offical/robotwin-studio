using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [modul-alan] A breakout board standing on its header takes the room its board does: the placer keeps other parts out
    /// from under it and the whole of it on the board, and the rules see what stands too near.
    /// </summary>
    public class ModuleFootprintTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public ModuleFootprintTests(ITestOutputHelper output) => _out = output;

        /// <summary>The app's model of every module (Sandbox/pin-places.txt) lies in its footprint's courtyard.</summary>
        [Fact]
        public void AModulesBoardLiesInItsCourtyard()
        {
            int seen = 0;
            var wrong = new List<string>();
            foreach (var (def, preset) in Lib.Parts.Select(d => (d, (PartPreset?)null)).Concat(Lib.Presets.Select(p => (Lib.Get(p.PartId), (PartPreset?)p))))
            {
                string id = def.ResolveFootprint(Lib.ResolveParameters(def, preset, null));
                if (!FootprintLibrary.IsModule(id)) continue;
                var fp = FootprintLibrary.Get(id)!;
                Assert.Equal(def.Pins.Select(p => def.ResolvePad(p, Lib.ResolveParameters(def, preset, null))).Count(p => fp.FindPad(p) != null), def.Pins.Count);
                if (PinTable.Find(new WorldObject { Kind = WorldObjectKind.Component, PartId = def.Id, PresetId = preset?.Id }) is not { } drawn) continue;
                seen++;
                // the model's y runs against the footprint's
                double x0 = drawn.Min.X * 1000, x1 = drawn.Max.X * 1000, y0 = -drawn.Max.Y * 1000, y1 = -drawn.Min.Y * 1000;
                if (x0 < fp.CourtyardMinX || x1 > fp.CourtyardMaxX || y0 < fp.CourtyardMinY || y1 > fp.CourtyardMaxY)
                    wrong.Add(FormattableString.Invariant($"{def.Id}|{preset?.Id} {id}: {x0:0.0}..{x1:0.0} x {y0:0.0}..{y1:0.0}, courtyard {fp.CourtyardMinX}..{fp.CourtyardMaxX} x {fp.CourtyardMinY}..{fp.CourtyardMaxY}"));
            }

            foreach (var line in wrong) _out.WriteLine(line);
            Assert.Empty(wrong);
            Assert.True(seen > 20, seen + " modules looked at");
        }

        [Fact]
        public void ThePlacerKeepsOtherPartsOutFromUnderAModule()
        {
            var s = new Schematic { Title = "modül" };
            var drv = s.AddPart(Lib, "drv8833", new GridPoint(0, 0));
            for (int i = 0; i < 12; i++) s.AddPart(Lib, "res-470", new GridPoint(30, 4 * i));
            var board = BoardDocument.Synchronize(s, Lib);
            board.Width = 60;
            board.Height = 45;
            AutoPlacer.Place(board);
            var module = board.Find(drv.RefDes)!;
            Assert.Equal("HDR-1x10-DRV8833", module.FootprintId);
            var box = module.Courtyard(FootprintLibrary.Get(module.FootprintId)!);
            Assert.True(box.MinX >= 0 && box.MinY >= 0 && box.MaxX <= board.Width && box.MaxY <= board.Height, "the module's board stays on the board");
            foreach (var other in board.Components.Where(c => c != module))
            {
                var o = other.Courtyard(FootprintLibrary.Get(other.FootprintId)!);
                Assert.False(o.MinX < box.MaxX && o.MaxX > box.MinX && o.MinY < box.MaxY && o.MaxY > box.MinY, other.RefDes + " is under the module");
            }
        }
    }
}
