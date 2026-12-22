using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [api-fis] Where a cable plugs into a world object, in the object's own frame (metres), from what the core knows of it:
    /// a design board's connectors and headers from its PCB (the same places the app's board model gives, from this one
    /// function), a part standing on its own from its footprint's pads laid over its package's body. A headless run without
    /// the app's baked geometry plugs its cables there, so they hang, pull and snag as ropes as they do in the app.
    /// </summary>
    public static class PinPlaces
    {
        /// <summary>Board thickness the board models use (mm).</summary>
        public const double BoardThickness = 1.6;

        /// <summary>
        /// A connector's or a board header's pins on a design board, in the board object's frame (mm): over the pad, 6 mm
        /// above the part's body (its footprint's height, 1–25 mm), where a jumper's plug sits on the pin; [govde-zarf] where the
        /// app's model has them when the table does (<see cref="PinTable.OnBoard"/>: a terminal block takes its wires at the side).
        /// </summary>
        public static IEnumerable<(string Name, double X, double Y, double Z)> ConnectorPins(
            BoardComponent comp, Footprint fp, PartDefinition def, IReadOnlyDictionary<string, string>? parameters, double width, double height)
        {
            if (def.Symbol != SymbolKind.Connector && def.Symbol != SymbolKind.Board) yield break;
            double body = BodyHeight(fp);
            foreach (var pin in def.Pins)
            {
                string padName = parameters != null ? def.ResolvePad(pin, parameters) : pin.Pad;
                var pad = fp.FindPad(padName);
                if (pad == null) continue;
                if (PinTable.OnBoard(comp.FootprintId, def.Id, padName) is { } at)
                {
                    var (ax, ay) = comp.ToBoard(at.X * 1e3, -at.Y * 1e3);
                    yield return (pin.Name, ax - width / 2, height / 2 - ay, comp.Side == CopperLayer.Bottom ? -at.Z * 1e3 : BoardThickness + at.Z * 1e3);
                    continue;
                }

                var bp = comp.ToBoard(pad.X, pad.Y);
                yield return (pin.Name, bp.X - width / 2, height / 2 - bp.Y, BoardThickness + body + 6);
            }
        }

        /// <summary>A footprint's part body height on the board as the board models draw it (mm).</summary>
        public static double BodyHeight(Footprint fp) => Math.Max(1.0, Math.Min(fp.Height, 25));

        /// <summary>
        /// [kart-kutle] How high a board stands (mm): its laminate and its tallest part's body. A toggle's lever or a socketed
        /// module's pins do not raise the box the whole board collides as, and only the wires of a battery beside it are on it.
        /// </summary>
        public static double BoardHeight(BoardDocument? board)
        {
            double top = 0;
            foreach (var on in board?.Components ?? new List<BoardComponent>())
            {
                if (on.FootprintId.StartsWith("WIRE-", StringComparison.OrdinalIgnoreCase)) continue;
                if (FootprintLibrary.Get(on.FootprintId) is { } footprint) top = Math.Max(top, BodyHeight(footprint));
            }

            return BoardThickness + top;
        }

        /// <summary>
        /// The board a design shows in the world: its PCB, or when it has none laid out yet, its parts synchronised and placed
        /// as the board models place them.
        /// </summary>
        public static BoardDocument? BoardOf(Schematic schematic, PartLibrary library)
        {
            var board = schematic.Board;
            if (board == null || board.Components.Count == 0)
            {
                board = BoardDocument.Synchronize(schematic, library);
                AutoPlacer.Place(board);
            }

            return board;
        }

        /// <summary>Every plug place on a design board object ("RefDes.Pin" → its place, metres).</summary>
        public static Dictionary<string, Vec3> OfBoard(WorldDocument world, WorldObject o, PartLibrary library)
        {
            var places = new Dictionary<string, Vec3>(StringComparer.OrdinalIgnoreCase);
            var sch = world.FindDesign(o.DesignId)?.Package.Schematic;
            if (sch == null) return places;
            var board = BoardOf(sch, library);
            if (board == null) return places;
            foreach (var comp in board.Components)
            {
                var fp = FootprintLibrary.Get(comp.FootprintId);
                var part = sch.FindPart(comp.RefDes);
                var def = part != null ? library.Find(part.PartId) : null;
                if (fp == null || def == null) continue;
                var parameters = sch.ResolveParameters(library, part!);
                foreach (var (name, x, y, z) in ConnectorPins(comp, fp, def, parameters, board.Width, board.Height))
                    places[comp.RefDes + "." + name] = new Vec3(x, y, z) * 1e-3;
            }

            return places;
        }

        /// <summary>
        /// A part standing on its own: the pin's pad where its footprint has it, its pads' spread laid over the body's top
        /// (a part's leads, terminals and header pins sit in the pattern its footprint does); null when the part or the pin is
        /// not known.
        /// </summary>
        public static Vec3? OfComponent(WorldObject o, string pin, PartLibrary library, WorldBodyGeometry body)
        {
            var def = o.PartId != null ? library.Find(o.PartId) : null;
            var pinDef = def?.FindPin(pin);
            if (def == null || pinDef == null) return null;
            var fp = FootprintLibrary.Get(def.Footprint);
            var pad = fp?.FindPad(pinDef.Pad);
            var centre = new Vec3((body.Min.X + body.Max.X) / 2, (body.Min.Y + body.Max.Y) / 2, body.Max.Z);
            if (fp == null || pad == null || fp.Pads.Count < 2) return centre;
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
            foreach (var p in fp.Pads)
            {
                x0 = Math.Min(x0, p.X);
                x1 = Math.Max(x1, p.X);
                y0 = Math.Min(y0, p.Y);
                y1 = Math.Max(y1, p.Y);
            }

            // the pad's place in the pads' spread (−1 … 1 each way), on 90 % of the body's half sizes; footprint Y points down
            double u = x1 > x0 ? (2 * pad.X - x0 - x1) / (x1 - x0) : 0, v = y1 > y0 ? (2 * pad.Y - y0 - y1) / (y1 - y0) : 0;
            double hx = 0.45 * (body.Max.X - body.Min.X), hy = 0.45 * (body.Max.Y - body.Min.Y);
            return new Vec3(centre.X + u * hx, centre.Y - v * hy, centre.Z);
        }
    }
}
