using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [canli-kirilma] A part that broke, drawn as its pieces where the physics has them, each the mesh the cut left, in the part's own
    /// material; stopped, it is the whole part again.
    /// </summary>
    public sealed partial class WorldScene
    {
        private sealed class BrokenLook
        {
            public Model3DGroup Holder = null!;   // the whole part, put away
            public readonly List<(MeshModel Mesh, Model3D Model, Rect3D Box, MatrixTransform3D At)> Pieces = new List<(MeshModel, Model3D, Rect3D, MatrixTransform3D)>();
            public List<Model3D>? Board;   // [kirilma-kart] what stood on the whole board, as it stood
        }

        private readonly Dictionary<string, BrokenLook> _brokenLooks = new Dictionary<string, BrokenLook>(StringComparer.OrdinalIgnoreCase);

        private void UpdateBroken(IEngineView? run)
        {
            var cracked = Playback == null ? run?.CrackedIds ?? Array.Empty<string>() : Array.Empty<string>();
            foreach (var id in _crackLooks.Keys.ToList()) Unmark(id, cracked.Contains(id, StringComparer.OrdinalIgnoreCase) ? run!.CracksLocal(id) : null);
            // a replay's pieces as they were recorded, a running world's as its physics has them now
            var broken = Playback is { } shown ? shown.BrokenIds : run?.PartedIds ?? Array.Empty<string>();
            IReadOnlyList<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? Pieces(string id)
            {
                if (Playback is not { } replay) return run?.PiecesLocal(id);
                if (replay.BrokenAt(id) is not { } world || replay.PoseOf(id) is not { } pose) return null;
                var back = pose.Orientation.Conjugate;
                return world.Select(p => (p.Mesh, back.Rotate(p.Position - pose.Position), (back * p.Orientation).Normalized())).ToList();
            }

            foreach (var id in _brokenLooks.Keys.Where(id => !broken.Contains(id, StringComparer.OrdinalIgnoreCase) || Pieces(id) == null).ToList()) Mend(id);
            foreach (string id in broken)
            {
                if (Pieces(id) is not { } pieces || !_items.TryGetValue(id, out var it) || it.Visual.Content is not Model3DGroup group) continue;
                if (!_brokenLooks.TryGetValue(id, out var look) || !group.Children.Contains(look.Holder))
                {
                    look = _brokenLooks[id] = new BrokenLook { Holder = new Model3DGroup { Transform = new MatrixTransform3D(Hidden) } };
                    foreach (var child in group.Children.ToList())
                    {
                        group.Children.Remove(child);
                        look.Holder.Children.Add(child);
                    }

                    group.Children.Add(look.Holder);
                }

                if (look.Pieces.Count != pieces.Count || look.Pieces.Where((p, i) => !ReferenceEquals(p.Mesh, pieces[i].Mesh)).Any())
                {
                    // it broke, or broke again
                    foreach (var p in look.Pieces) group.Children.Remove(p.Model);
                    MendBoard(it, look);
                    look.Pieces.Clear();
                    var boards = BoardPieces(it, look, pieces.Select(p => p.Mesh).ToList());
                    var (front, back) = MaterialOf(it.Model.Body);
                    foreach (var (mesh, _, _) in pieces)
                    {
                        var at = new MatrixTransform3D();
                        var whole = Triangles(mesh, Enumerable.Range(0, mesh.TriangleCount));
                        Model3D model = boards != null ? boards[look.Pieces.Count] : Covered(it, mesh, whole) ?? new GeometryModel3D(whole, front) { BackMaterial = back };
                        model.Transform = at;
                        group.Children.Add(model);
                        look.Pieces.Add((mesh, model, whole.Bounds, at));
                    }
                }

                for (int i = 0; i < pieces.Count; i++)
                {
                    var (_, position, turn) = pieces[i];
                    var m = Matrix3D.Identity;
                    m.Rotate(new Quaternion(turn.X, turn.Y, turn.Z, turn.W));
                    m.Translate(new Vector3D(position.X, position.Y, position.Z));
                    look.Pieces[i].At.Matrix = m;
                }
            }

            foreach (string id in cracked)
                if (run!.CracksLocal(id) is { } cracks && _items.TryGetValue(id, out var it) && it.Visual.Content is Model3DGroup group) Mark(id, it, group, cracks);
        }

        /// <summary>[yarim-catlak] The cracks that stopped in a part: a dark line where each shows.</summary>
        private sealed class CrackLook
        {
            public Model3DGroup In = null!;
            public readonly List<(object Lines, Model3D Model, MatrixTransform3D At)> Cracks = new List<(object, Model3D, MatrixTransform3D)>();
        }

        private readonly Dictionary<string, CrackLook> _crackLooks = new Dictionary<string, CrackLook>(StringComparer.OrdinalIgnoreCase);

        /// <summary>--selftest: pieces and cracks as this run has them.</summary>
        internal void ShowBroken(IEngineView run) => UpdateBroken(run);

        /// <summary>--selftest: where a part's cracks are drawn (its object's frame), one box a crack.</summary>
        internal IReadOnlyList<Rect3D> CracksDrawn(string objectId) =>
            _crackLooks.TryGetValue(objectId, out var look) ? look.Cracks.Where(c => look.In.Children.Contains(c.Model)).Select(c => c.Model.Bounds).ToList() : Array.Empty<Rect3D>();

        /// <summary>Takes away the lines of cracks that went on or are gone, before the part they are on is put away for its pieces.</summary>
        private void Unmark(string id, IReadOnlyList<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>? now)
        {
            var look = _crackLooks[id];
            bool same = now != null && now.Count == look.Cracks.Count && !now.Where((c, i) => !ReferenceEquals(c.Lines, look.Cracks[i].Lines)).Any()
                && _items.TryGetValue(id, out var it) && ReferenceEquals(it.Visual.Content, look.In) && look.In.Children.Contains(look.Cracks[0].Model);
            if (same) return;
            foreach (var c in look.Cracks) look.In.Children.Remove(c.Model);
            _crackLooks.Remove(id);
        }

        private void Mark(string id, Item it, Model3DGroup group, IReadOnlyList<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)> cracks)
        {
            if (!_crackLooks.TryGetValue(id, out var look))
            {
                look = _crackLooks[id] = new CrackLook { In = group };
                var colour = ObjectModels.ParseColor(it.Object.Color, ObjectModels.MaterialColor(it.Object.Material));
                bool dark = 0.299 * colour.R + 0.587 * colour.G + 0.114 * colour.B < 70;
                var ink = new DiffuseMaterial(new System.Windows.Media.SolidColorBrush(dark ? System.Windows.Media.Color.FromRgb(0xC8, 0xC8, 0xC8) : System.Windows.Media.Color.FromRgb(0x14, 0x14, 0x14)));
                foreach (var (lines, depth, _, _) in cracks)
                {
                    // a ribbon as wide as a hundredth of the depth, a hair off the surface
                    double wide = Math.Clamp(0.006 * depth, 0.0001, 0.003), off = 0.2 * wide;
                    var mesh = new MeshGeometry3D();
                    foreach (var (from, to, way) in lines)
                    {
                        var along = (to - from).Normalized();
                        var across = along.Cross(way) * wide;
                        int k = mesh.Positions.Count;
                        foreach (var p in new[] { from - along * wide - across, to + along * wide - across, to + along * wide + across, from - along * wide + across })
                        {
                            mesh.Positions.Add(new Point3D(p.X + way.X * off, p.Y + way.Y * off, p.Z + way.Z * off));
                            mesh.Normals.Add(new Vector3D(way.X, way.Y, way.Z));
                        }

                        foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(k + i);
                    }

                    var at = new MatrixTransform3D();
                    var model = new GeometryModel3D(mesh, ink) { BackMaterial = ink, Transform = at };
                    group.Children.Add(model);
                    look.Cracks.Add((lines, model, at));
                }
            }

            for (int i = 0; i < cracks.Count; i++)
            {
                var (_, _, position, turn) = cracks[i];
                var m = Matrix3D.Identity;
                m.Rotate(new Quaternion(turn.X, turn.Y, turn.Z, turn.W));
                m.Translate(new Vector3D(position.X, position.Y, position.Z));
                look.Cracks[i].At.Matrix = m;
            }
        }

        /// <summary>[kirik-yuzey] A piece in its part's finish, the pattern going on where it ran over the whole part; null where the finish has none. (Laid on without its places it was one plain colour.)</summary>
        private static Model3D? Covered(Item it, MeshModel mesh, MeshGeometry3D skin)
        {
            if (mesh.InWhole is not { } at || it.Object.Kind is not (WorldObjectKind.Body or WorldObjectKind.Model)) return null;
            var off = new Vector3D(at.X, at.Y, at.Z);
            var placed = new MeshGeometry3D { Positions = new Point3DCollection(skin.Positions.Select(p => p + off)), Normals = skin.Normals, TriangleIndices = skin.TriangleIndices };
            var colour = ObjectModels.ParseColor(it.Object.Color, ObjectModels.MaterialColor(it.Object.Material));
            var plain = new DiffuseMaterial(new System.Windows.Media.SolidColorBrush(colour));
            var inner = new Model3DGroup { Children = { new GeometryModel3D(placed, plain) { BackMaterial = plain } } };
            SurfaceLook.Apply(inner, it.Object, colour, it.Model.Heat);
            if (inner.Children.Count == 1 && ReferenceEquals(((GeometryModel3D)inner.Children[0]).Material, plain)) return null;
            inner.Transform = new TranslateTransform3D(-off);
            return new Model3DGroup { Children = { inner } };
        }

        /// <summary>[secim-cizgi] An object's frame in its own axes: its box, or each piece's where it broke.</summary>
        private IEnumerable<(Point3D, Point3D)> FrameOf(Item it, Rect3D whole)
        {
            if (!_brokenLooks.TryGetValue(it.Object.Id, out var look) || look.Pieces.Count == 0) return BoxEdges(whole);
            return look.Pieces.SelectMany(p => BoxEdges(p.Box).Select(e => (p.At.Matrix.Transform(e.Item1), p.At.Matrix.Transform(e.Item2))));
        }

        /// <summary>
        /// [kirilma-kart] A board's pieces: each its laminate with the copper and print its faces had there, and the parts that stand on
        /// it. The parts are moved, not copied: a lit LED goes on being the one the circuit lights. Null for anything but a board with
        /// its parts drawn, or a piece that does not say where it was.
        /// </summary>
        private static List<Model3DGroup>? BoardPieces(Item it, BrokenLook look, IReadOnlyList<MeshModel> pieces)
        {
            if (it.Model.Board is not { Root: var board } scene || board.Children.Count == 0 || board.Children[0] is not Model3DGroup laminate || laminate.Children.Count < 3 || pieces.Any(p => p.InWhole == null)) return null;
            if (laminate.Children[0] is not GeometryModel3D side || laminate.Children[1] is not GeometryModel3D top || laminate.Children[2] is not GeometryModel3D under) return null;
            var size = side.Geometry.Bounds;   // mm, centred
            const double mm = 1e-3, flat = 1e-6;
            var boards = pieces.Where(p => !p.IsPart).ToList();   // [parca-kopma] (a part that came off reaches higher than the board's face)
            if (boards.Count == 0) return null;
            double hi = boards.Max(p => p.Vertices.Max(v => v.Z + p.InWhole!.Value.Z)), lo = boards.Min(p => p.Vertices.Min(v => v.Z + p.InWhole!.Value.Z));
            var caps = new List<List<(Vec3 A, Vec3 B, Vec3 C)>>();
            var made = new List<Model3DGroup>();
            foreach (var mesh in pieces)
            {
                var c = mesh.InWhole!.Value;
                MeshGeometry3D faces = new MeshGeometry3D(), above = new MeshGeometry3D(), below = new MeshGeometry3D();
                var cap = new List<(Vec3, Vec3, Vec3)>();
                for (int t = 0; t < mesh.TriangleCount && !mesh.IsPart; t++)
                {
                    var corners = Enumerable.Range(0, 3).Select(k => mesh.Vertices[mesh.Indices[3 * t + k]]).ToArray();
                    bool up = corners.All(v => v.Z + c.Z > hi - flat), down = corners.All(v => v.Z + c.Z < lo + flat);
                    var into = up ? above : down ? below : faces;
                    foreach (var v in corners)
                    {
                        into.TriangleIndices.Add(into.Positions.Count);
                        into.Positions.Add(new Point3D(v.X, v.Y, v.Z));
                        if (up || down) into.TextureCoordinates.Add(new System.Windows.Point((v.X + c.X) / mm / size.SizeX + 0.5, 0.5 - (v.Y + c.Y) / mm / size.SizeY));
                    }

                    if (up) cap.Add((corners[0] + c, corners[1] + c, corners[2] + c));
                }

                var one = new Model3DGroup();
                foreach (var (geometry, material) in new[] { (faces, side.Material), (above, top.Material), (below, under.Material) })
                    if (geometry.Positions.Count > 0) one.Children.Add(new GeometryModel3D(geometry, material) { BackMaterial = side.Material });
                made.Add(one);
                caps.Add(cap);
            }

            // the piece whose face is under a point (mm), or else the nearest one's
            int Under(double x, double y)
            {
                var p = new Vec3(x * mm, y * mm, 0);
                int best = 0;
                double least = double.PositiveInfinity;
                for (int i = 0; i < caps.Count; i++)
                    foreach (var (a, b, c) in caps[i])
                    {
                        double Edge(Vec3 q, Vec3 r) => (r.X - q.X) * (p.Y - q.Y) - (r.Y - q.Y) * (p.X - q.X);
                        if (Edge(a, b) >= 0 && Edge(b, c) >= 0 && Edge(c, a) >= 0) return i;
                        double dx = (a.X + b.X + c.X) / 3 - p.X, dy = (a.Y + b.Y + c.Y) / 3 - p.Y;
                        if (dx * dx + dy * dy < least) (best, least) = (i, dx * dx + dy * dy);
                    }

                return best;
            }

            // the piece a part is on, or the part's own: as the physics has it, or in a recording that does not say, by what is under it
            int With(string? refDes, double x, double y)
            {
                for (int i = 0; refDes != null && i < pieces.Count; i++)
                    if (pieces[i].Carries?.Contains(refDes, StringComparer.OrdinalIgnoreCase) == true) return i;
                return Under(x, y);
            }

            var on = pieces.Select(p =>
            {
                var m = Matrix3D.Identity;
                m.Scale(new Vector3D(mm, mm, mm));
                m.Translate(new Vector3D(-p.InWhole!.Value.X, -p.InWhole.Value.Y, -p.InWhole.Value.Z));
                return new Model3DGroup { Transform = new MatrixTransform3D(m) };
            }).ToList();
            look.Board = board.Children.ToList();
            foreach (var child in look.Board.Skip(1))
            {
                if (child is GeometryModel3D { Geometry: MeshGeometry3D solder } joints)
                {
                    // the solder is one mesh: each piece its own joints
                    var own = pieces.Select(_ => new MeshGeometry3D()).ToList();
                    for (int t = 0, part = 0; t + 2 < solder.TriangleIndices.Count; t += 3)
                    {
                        while (part < scene.Joints.Count && t / 3 >= scene.Joints[part].Until) part++;
                        var first = solder.Positions[solder.TriangleIndices[t]];
                        var into = own[With(part < scene.Joints.Count ? scene.Joints[part].RefDes : null, first.X, first.Y)];
                        for (int k = 0; k < 3; k++)
                        {
                            into.TriangleIndices.Add(into.Positions.Count);
                            into.Positions.Add(solder.Positions[solder.TriangleIndices[t + k]]);
                        }
                    }

                    for (int i = 0; i < own.Count; i++)
                        if (own[i].Positions.Count > 0) on[i].Children.Add(new GeometryModel3D(own[i], joints.Material));
                    continue;
                }

                var box = child.Bounds;
                if (box.IsEmpty) continue;
                board.Children.Remove(child);
                on[With(scene.Stands.FirstOrDefault(s => ReferenceEquals(s.Model, child)).RefDes, box.X + box.SizeX / 2, box.Y + box.SizeY / 2)].Children.Add(child);
            }

            for (int i = 0; i < made.Count; i++) made[i].Children.Add(on[i]);
            return made;
        }

        /// <summary>A board's parts back on the whole board.</summary>
        private static void MendBoard(Item it, BrokenLook look)
        {
            if (look.Board is not { } was || it.Model.Board is not { Root: var board }) return;
            look.Board = null;
            foreach (var p in look.Pieces)
                if (p.Model is Model3DGroup g)
                    foreach (var on in g.Children.OfType<Model3DGroup>()) on.Children.Clear();
            board.Children.Clear();
            foreach (var child in was) board.Children.Add(child);
        }

        /// <summary>[parca-kopma] A point an object's part had while it was whole (the object's frame, m), where the piece that part is on has it now: a cable stays in the header that came off with it.</summary>
        private Point3D OnPiece(string objectId, string pin, Point3D local)
        {
            if (pin.IndexOf('.') is not (> 0 and var dot) || !_brokenLooks.TryGetValue(objectId, out var look)) return local;
            foreach (var (mesh, _, _, at) in look.Pieces)
                if (mesh.InWhole is { } was && mesh.Carries?.Contains(pin.Substring(0, dot), StringComparer.OrdinalIgnoreCase) == true)
                    return at.Matrix.Transform(local - new Vector3D(was.X, was.Y, was.Z));
            return local;
        }

        /// <summary>Where each part of a board is drawn: its model's middle (world, m).</summary>
        internal IEnumerable<(string RefDes, Point3D At)> BoardPartsDrawn(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Model.Board is not { } scene) yield break;
            _brokenLooks.TryGetValue(objectId, out var look);
            var held = (look?.Pieces ?? new()).SelectMany(p => p.Model is Model3DGroup g ? g.Children.OfType<Model3DGroup>().Select(on => (On: on, p.At)) : Array.Empty<(Model3DGroup, MatrixTransform3D)>()).ToList();
            foreach (var (name, model) in scene.Stands)
            {
                var box = model.Bounds;
                if (box.IsEmpty) continue;
                var middle = new Point3D(box.X + box.SizeX / 2, box.Y + box.SizeY / 2, box.Z + box.SizeZ / 2);
                if (scene.Root.Children.Contains(model)) yield return (name, it.Current.Transform(new Point3D(middle.X / 1000, middle.Y / 1000, middle.Z / 1000)));
                else
                    foreach (var (on, at) in held)
                        if (on.Children.Contains(model)) yield return (name, it.Current.Transform(at.Matrix.Transform(on.Transform.Transform(middle))));
            }
        }

        /// <summary>How much of a board in pieces is drawn with its upper face's print, and with its lower face's (m²); null for a whole one.</summary>
        internal (double Top, double Under)? PrintedAreaOf(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Model.Board is not { Root: var board } || !_brokenLooks.TryGetValue(objectId, out var look) || board.Children[0] is not Model3DGroup laminate) return null;
            double Of(int face)
            {
                var print = ((GeometryModel3D)laminate.Children[face]).Material;
                double area = 0;
                foreach (var piece in look.Pieces)
                    if (piece.Model is Model3DGroup g)
                        foreach (var model in g.Children.OfType<GeometryModel3D>().Where(m => ReferenceEquals(m.Material, print)))
                            if (model.Geometry is MeshGeometry3D mesh)
                                for (int t = 0; t + 2 < mesh.TriangleIndices.Count; t += 3)
                                    area += Vector3D.CrossProduct(mesh.Positions[mesh.TriangleIndices[t + 1]] - mesh.Positions[mesh.TriangleIndices[t]], mesh.Positions[mesh.TriangleIndices[t + 2]] - mesh.Positions[mesh.TriangleIndices[t]]).Length / 2;
                return area;
            }

            return (Of(1), Of(2));
        }

        /// <summary>The whole part again.</summary>
        private void Mend(string id)
        {
            if (!_brokenLooks.Remove(id, out var look) || !_items.TryGetValue(id, out var it) || it.Visual.Content is not Model3DGroup group || !group.Children.Contains(look.Holder)) return;
            foreach (var p in look.Pieces) group.Children.Remove(p.Model);
            MendBoard(it, look);
            group.Children.Remove(look.Holder);
            foreach (var child in look.Holder.Children.ToList())
            {
                look.Holder.Children.Remove(child);
                group.Children.Add(child);
            }
        }
    }
}
