using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Models3D;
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

        /// <summary>The model of every module lies in its footprint's courtyard, and its pins are as far apart as the pads.</summary>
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
                if (ModelBody.Of(new WorldObject { Kind = WorldObjectKind.Component, PartId = def.Id, PresetId = preset?.Id }) is not { } drawn) continue;
                seen++;
                // the model's y runs against the footprint's; a carrier standing on its own has its middle for an origin, not its first pin
                var p = Lib.ResolveParameters(def, preset, null);
                var (px, py) = Centre(fp, def.ResolvePad(def.Pins[0], p));
                double dx = px - drawn.Pins[def.Pins[0].Name].X * 1000, dy = py + drawn.Pins[def.Pins[0].Name].Y * 1000;
                foreach (var pin in def.Pins)
                {
                    if (pin.Name is "CANH" or "CANL") continue;   // the bus's own screw terminal, at the board's far end
                    var (x, y) = Centre(fp, def.ResolvePad(pin, p));
                    var plug = drawn.Pins[pin.Name];
                    if (Math.Abs(plug.X * 1000 + dx - x) > 0.05 || Math.Abs(-plug.Y * 1000 + dy - y) > 0.05)
                        wrong.Add(FormattableString.Invariant($"{def.Id}|{preset?.Id} {id}: {pin.Name} at {plug.X * 1000 + dx:0.00}, {-plug.Y * 1000 + dy:0.00}, its pad at {x:0.00}, {y:0.00}"));
                }

                double x0 = drawn.Min.X * 1000 + dx, x1 = drawn.Max.X * 1000 + dx, y0 = -drawn.Max.Y * 1000 + dy, y1 = -drawn.Min.Y * 1000 + dy;
                if (x0 < fp.CourtyardMinX || x1 > fp.CourtyardMaxX || y0 < fp.CourtyardMinY || y1 > fp.CourtyardMaxY)
                    wrong.Add(FormattableString.Invariant($"{def.Id}|{preset?.Id} {id}: {x0:0.0}..{x1:0.0} x {y0:0.0}..{y1:0.0}, courtyard {fp.CourtyardMinX}..{fp.CourtyardMaxX} x {fp.CourtyardMinY}..{fp.CourtyardMaxY}"));
            }

            foreach (var line in wrong) _out.WriteLine(line);
            Assert.Empty(wrong);
            Assert.True(seen > 20, seen + " modules looked at");

            static (double X, double Y) Centre(Footprint fp, string pad)
            {
                var at = fp.FindPad(pad)!;
                return (at.X, at.Y);
            }
        }

        /// <summary>[surucu-ayak] A stepper driver's carrier has two rows of eight 12.7 mm apart, a regulator module a hole at each corner of its board.</summary>
        [Theory]
        [InlineData("a4988", null, 16, 12.7, 17.78)]
        [InlineData("drv8825-stepper", null, 16, 12.7, 17.78)]
        [InlineData("tmc2209", null, 16, 12.7, 17.78)]
        [InlineData("buck-module", null, 4, 39, 15)]
        [InlineData("buck-module", "mp1584-module", 4, 19, 12)]
        [InlineData("buck-module", "xl4015-module", 4, 47, 20)]
        [InlineData("boost-module", null, 4, 33, 12)]
        [InlineData("boost-module", "xl6009-module", 4, 39, 15)]
        public void ACarriersPadsAreWhereItsPinsAre(string part, string? preset, int pads, double across, double along)
        {
            var def = Lib.Get(part);
            var p = Lib.ResolveParameters(def, preset == null ? null : Lib.FindPreset(preset), null);
            var fp = FootprintLibrary.Get(def.ResolveFootprint(p))!;
            Assert.Equal(pads, fp.Pads.Count);
            Assert.Equal(across, fp.Pads.Max(x => x.X) - fp.Pads.Min(x => x.X), 6);
            Assert.Equal(along, fp.Pads.Max(x => x.Y) - fp.Pads.Min(x => x.Y), 6);

            // on a board it stands over those pads, in its courtyard, no higher than the footprint says
            var model = PartModels.OnBoard(fp, def, p, string.Empty, "U1");
            var box = model.Bounds;
            Assert.InRange(box.X, fp.CourtyardMinX, fp.CourtyardMaxX);
            Assert.InRange(box.X + box.SizeX, fp.CourtyardMinX, fp.CourtyardMaxX);
            Assert.InRange(-box.Y - box.SizeY, fp.CourtyardMinY, fp.CourtyardMaxY);
            Assert.InRange(-box.Y, fp.CourtyardMinY, fp.CourtyardMaxY);
            _out.WriteLine(FormattableString.Invariant($"{part} {preset}: top {box.Z + box.SizeZ:0.00}, footprint {fp.Height}"));
            Assert.InRange(box.Z + box.SizeZ, fp.Height - 3.5, fp.Height + 0.1);
            Assert.InRange(box.Z, -3.5, -2.5);
            Assert.All(fp.Pads, pad => Assert.Contains(model.Anchors, a => a.Pad == pad.Name && Math.Abs(a.Position.X - pad.X) < 1e-9 && Math.Abs(a.Position.Y + pad.Y) < 1e-9));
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
