using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [bas-isik] A board as it comes from its maker with its parts on it: the laminate cut to its outline, both faces printed from
    /// the layout (mask over its copper, bare pads and holes, the legend the production files carry), a joint under every lead, and
    /// each part's own model on its side, module boards on their pins included. In the board's frame: centred, its bottom at z = 0.
    /// </summary>
    internal static class BoardLook
    {
        private static readonly Color MaskOverLaminate = Color.FromRgb(0x1E, 0x56, 0x31), MaskOverCopper = Color.FromRgb(0x32, 0x78, 0x4A), Bare = Color.FromRgb(0xE2, 0xB5, 0x4A),
            Hole = Color.FromRgb(0x10, 0x10, 0x10), Legend = Color.FromRgb(0xF0, 0xF0, 0xEC), Laminate = Color.FromRgb(0xB9, 0xAE, 0x7E);

        /// <param name="off">The parts the chosen alternative leaves off: their pads stay bare.</param>
        public static LookMesh? Of(BoardDocument board, Schematic design, PartLibrary library, ICollection<string>? off = null)
        {
            if (!(board.Width > 0 && board.Height > 0)) return null;
            var look = new LookMesh.Builder();
            Add(look, board, design, library, Matrix3D.Identity, string.Empty, 0, off);
            return look.IsEmpty ? null : look.Build();
        }

        private static void Add(LookMesh.Builder look, BoardDocument board, Schematic design, PartLibrary library, Matrix3D place, string prefix, int depth, ICollection<string>? off = null)
        {
            double w = board.Width, h = board.Height, t = ThicknessOf(board);
            var outline = board.OutlinePolygon(0.02).Select(p => new Point(p.X - w / 2, h / 2 - p.Y)).ToList();
            if (outline.Count < 3) outline = new List<Point> { new Point(-w / 2, -h / 2), new Point(w / 2, -h / 2), new Point(w / 2, h / 2), new Point(-w / 2, h / 2) };
            double area = 0;
            for (int i = 0; i < outline.Count; i++) area += outline[i].X * outline[(i + 1) % outline.Count].Y - outline[(i + 1) % outline.Count].X * outline[i].Y;
            if (area < 0) outline.Reverse();
            var edge = new MeshBuilder(new Frame());
            edge.Extrude(outline, 0, t, false, false, false);
            look.Add(edge, Core(), place);
            foreach (var side in new[] { CopperLayer.Top, CopperLayer.Bottom })
            {
                bool up = side == CopperLayer.Top;
                var face = new MeshBuilder(new Frame());
                foreach (var p in outline) face.V(new Point3D(p.X, p.Y, up ? t : 0), new Vector3D(0, 0, up ? 1 : -1), new Point(p.X / w + 0.5, 0.5 - p.Y / h));
                foreach (var (a, b, c) in MeshBuilder.Triangulate(outline)) face.Tri(a, up ? b : c, up ? c : b);
                look.Add(face, Printed(board, side), place);
            }

            var solder = new MeshBuilder(new Frame());
            foreach (var comp in board.Components)
                if (off?.Contains(comp.RefDes) != true) AddPart(look, solder, comp, board, design, library, place, prefix, depth);
            if (!solder.IsEmpty) look.Add(solder, LookMaterial.Of(Mat.Solder), place);
        }

        private static double ThicknessOf(BoardDocument board) => board.Stackup is { Thickness: > 0 } s ? s.Thickness : PartModels.BoardThickness;

        private static LookMaterial Core() => new LookMaterial { Colour = LookMaterial.Share(Laminate), Rough = 0.7 };

        private static LookMaterial Printed(BoardDocument board, CopperLayer side) =>
            new LookMaterial { Colour = LookMaterial.Share(MaskOverLaminate), Rough = 0.32, Picture = Face(board, side) };

        /// <summary>A part's own model on its side of the board, and the joint under each of its leads.</summary>
        private static void AddPart(LookMesh.Builder look, MeshBuilder solder, BoardComponent comp, BoardDocument board, Schematic design, PartLibrary library, Matrix3D place, string prefix, int depth)
        {
            if (FootprintLibrary.Get(comp.FootprintId) is not { } fp) return;
            double w = board.Width, h = board.Height, t = ThicknessOf(board);
            bool bottom = comp.Side == CopperLayer.Bottom;
            foreach (var pad in fp.Pads.Where(x => x.IsThroughHole && !x.NonPlated))
            {
                var (bx, by) = comp.ToBoard(pad.X, pad.Y);
                double r = Math.Max(0.5, Math.Min(pad.Width, pad.Height) / 2 * 0.85);
                using (solder.Frame.At(bottom ? Mx.T(bx - w / 2, h / 2 - by, t) : Mx.Rx(180) * Mx.T(bx - w / 2, h / 2 - by, 0))) solder.Frustum(r, 0.36, 0, 0.75, 14, false, true);
            }

            var part = design.FindPart(comp.RefDes);
            var def = part != null ? library.Find(part.PartId) : null;
            IReadOnlyDictionary<string, string>? p = part != null && def != null ? design.ResolveParameters(library, part) : null;
            var at = PartModels.Placement(comp, w, h, t) * place;
            var inner = depth < 3 ? ModuleBuilder.SpecForFootprint(fp.Id)?.Inner() : null;
            if (inner?.Board != null && inner.Board.Components.Count > 0)
            {
                look.Add(ModulePins(fp), at, prefix + comp.RefDes);
                Add(look, inner.Board, inner, library, Mx.T(0, 0, ModuleLift) * at, prefix + comp.RefDes + "/", depth + 1);
                return;
            }

            double turned = p != null && p.TryGetValue("position", out var set) && SiValue.TryParse(set, out double k) ? (0.5 - Math.Max(0, Math.Min(1, k))) * 270 : 0;
            look.Add(PartModels.OnBoard(fp, def, p, comp.Value, comp.RefDes), at, prefix + comp.RefDes, m => m.Name == "knob" ? turned : 0);
        }

        /// <summary>
        /// [parca-kopma] The same board once it is in pieces: a piece's laminate with the print its faces had there, and each part by itself,
        /// all in the whole board's frame.
        /// </summary>
        public sealed class Broken
        {
            private readonly BoardDocument _board;
            private readonly Schematic _design;
            private readonly PartLibrary _library;
            private readonly LookMaterial _core = Core(), _solder = LookMaterial.Of(Mat.Solder), _top, _under;
            private readonly Dictionary<string, LookMesh?> _parts = new Dictionary<string, LookMesh?>(StringComparer.OrdinalIgnoreCase);
            private readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshModel, LookMesh> _pieces = new System.Runtime.CompilerServices.ConditionalWeakTable<MeshModel, LookMesh>();

            public Broken(BoardDocument board, Schematic design, PartLibrary library)
            {
                (_board, _design, _library) = (board, design, library);
                (_top, _under) = (Printed(board, CopperLayer.Top), Printed(board, CopperLayer.Bottom));
            }

            public LookMesh? Part(string refDes)
            {
                if (_parts.TryGetValue(refDes, out var known)) return known;
                var (look, solder) = (new LookMesh.Builder(), new MeshBuilder(new Frame()));
                if (_board.Components.Find(c => string.Equals(c.RefDes, refDes, StringComparison.OrdinalIgnoreCase)) is { } comp)
                    AddPart(look, solder, comp, _board, _design, _library, Matrix3D.Identity, string.Empty, 0);
                if (!solder.IsEmpty) look.Add(solder, _solder, Matrix3D.Identity);
                return _parts[refDes] = look.IsEmpty ? null : look.Build();
            }

            /// <param name="piece">Its laminate, which says where it was (<see cref="MeshModel.InWhole"/>).</param>
            public LookMesh Piece(MeshModel piece) => _pieces.GetValue(piece, Laminated);

            private LookMesh Laminated(MeshModel piece)
            {
                double w = _board.Width, h = _board.Height, t = ThicknessOf(_board);
                var at = piece.InWhole ?? Vec3.Zero;
                MeshBuilder edge = new MeshBuilder(new Frame()), top = new MeshBuilder(new Frame()), under = new MeshBuilder(new Frame());
                var corners = new Vec3[3];
                for (int i = 0; i + 2 < piece.Indices.Count; i += 3)
                {
                    for (int k = 0; k < 3; k++) corners[k] = (piece.Vertices[piece.Indices[i + k]] + at) * 1e3;
                    var n = (corners[1] - corners[0]).Cross(corners[2] - corners[0]);
                    if (!(n.Length > 1e-12)) continue;
                    bool up = Array.TrueForAll(corners, c => c.Z > t - 1e-3), down = Array.TrueForAll(corners, c => c.Z < 1e-3);
                    var into = up ? top : down ? under : edge;
                    int first = into.Positions.Count;
                    foreach (var c in corners) into.V(new Point3D(c.X, c.Y, c.Z), new Vector3D(n.X, n.Y, n.Z), new Point(c.X / w + 0.5, 0.5 - c.Y / h));
                    into.Tri(first, first + 1, first + 2);
                }

                var look = new LookMesh.Builder();
                if (!edge.IsEmpty) look.Add(edge, _core, Matrix3D.Identity);
                if (!top.IsEmpty) look.Add(top, _top, Matrix3D.Identity);
                if (!under.IsEmpty) look.Add(under, _under, Matrix3D.Identity);
                return look.Build();
            }
        }

        /// <summary>How far above its host a module's board stands on its pins (mm).</summary>
        public const double ModuleLift = 11;

        /// <summary>The pins a module's board stands on.</summary>
        public static PartModel ModulePins(Footprint fp)
        {
            var pins = new PartBuilder();
            foreach (var pad in fp.Pads)
            {
                pins[Mat.Plastic(0x1C1C1F, 0.08)].Tapered(pad.X, pad.Y, 0, 2.5, 2.5, 2.5, 0.1);
                pins[Mat.Gold].Box(pad.X, pad.Y, (PartModels.LeadTail + ModuleLift + 0.6) / 2, 0.64, 0.64, ModuleLift + 0.6 - PartModels.LeadTail);
            }

            return pins.Build();
        }

        /// <summary>A side's face as it is made, at most 2048 pixels along, seen from above the board (the bottom through it).</summary>
        public static PaintedPicture Face(BoardDocument board, CopperLayer side)
        {
            double fine = Math.Min(20, 2048 / Math.Max(board.Width, board.Height));
            int w = Math.Max(8, (int)Math.Round(board.Width * fine)), h = Math.Max(8, (int)Math.Round(board.Height * fine));
            double kx = w / board.Width, ky = h / board.Height;
            var on = new PicturePainter.Canvas(w, h, metal: true);
            Point P(double x, double y) => new Point(x * kx, y * ky);
            on.Fill(new[] { new[] { new Point(0, 0), new Point(w, 0), new Point(w, h), new Point(0, h) } }, MaskOverLaminate);
            foreach (var z in board.Zones.Where(z => z.Layer == side && z.IsFilled))
                foreach (var region in z.FilledRegions)
                    on.Fill(region.Contours().Select(c => c.Select(p => P(p.X, p.Y)).ToArray()).ToList(), MaskOverCopper, evenOdd: true);
            foreach (var tr in board.Tracks.Where(x => x.Layer == side)) on.Band(tr.X1 * kx, tr.Y1 * ky, tr.X2 * kx, tr.Y2 * ky, tr.Width * kx, MaskOverCopper);
            foreach (var drop in Teardrops.Of(board).Where(x => x.Layer == side)) on.Fill(new[] { drop.Outline.Select(p => P(p.X, p.Y)).ToArray() }, MaskOverCopper);
            foreach (var v in board.Vias) on.Disc(v.X * kx, v.Y * ky, v.Diameter / 2 * kx, MaskOverCopper);   // (under the mask, its hole too)
            foreach (var p in board.Pads())
            {
                if (p.OnLayer(side) && !(p.Pad.IsThroughHole && p.Pad.NonPlated)) on.Fill(new[] { BoardMesh.PadShapeOf(p.Pad).Select(q => p.Component.ToBoard(q.Item1, q.Item2)).Select(q => P(q.X, q.Y)).ToArray() }, Bare, false, 1);
                if (p.Pad.IsThroughHole) on.Disc(p.X * kx, p.Y * ky, p.Pad.Drill / 2 * kx, Hole);
            }

            foreach (var m in board.MountingHoles)
            {
                if (m.Plated) on.Disc(m.X * kx, m.Y * ky, m.PadDiameter / 2 * kx, Bare, 1);
                on.Disc(m.X * kx, m.Y * ky, m.Drill / 2 * kx, Hole);
            }

            foreach (var (stroke, width) in GerberExporter.SilkStrokes(board, side)) on.Band(stroke.X1 * kx, stroke.Y1 * ky, stroke.X2 * kx, stroke.Y2 * ky, width * kx, Legend);
            return on.Done();
        }
    }
}
