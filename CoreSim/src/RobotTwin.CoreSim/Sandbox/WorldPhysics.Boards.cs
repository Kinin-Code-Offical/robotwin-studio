using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kirilma-kart] A circuit board that breaks: its laminate parts like any other part ([canli-kirilma]: FR-4 of the board's outline
    /// and thickness, its mounting holes open), and the circuit with it. Copper over the crack conducts no more, each part stays on
    /// the piece under its middle, a lead over the crack is torn off its pad (Pcb/BoardCuts.cs); the pieces go on with what they
    /// still have: one that keeps its supply runs, one that lost it goes dark.
    /// <para>
    /// [kart-agirlik] Its parts weigh on it where they stand, and ride on the piece they are on. Limits: the parts and their solder do not
    /// stiffen the laminate, and a part's body over the crack does not break.
    /// </para>
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class BrokenBoard
        {
            public Item Item = null!;
            public BoardDocument Board = null!;
            public readonly BoardCuts Cuts = new BoardCuts();
            public readonly Dictionary<SceneBody, int> On = new Dictionary<SceneBody, int>();   // each piece's number in the cuts
            public readonly Dictionary<(string Net, string Part), int> Node = new Dictionary<(string, string), int>();   // where a part is, once off its net's first node
            public readonly List<SceneBody> Beside = new List<SceneBody>();   // two pieces of one side of a cut, the other now cut again
            public readonly Dictionary<string, SceneBody> Carries = new Dictionary<string, SceneBody>(StringComparer.OrdinalIgnoreCase);   // [kart-agirlik] which piece each part rides on, once in pieces
            public bool Waiting, Cracked;   // a change the circuit has not followed yet, and whether copper broke in it
            public readonly Dictionary<string, SceneBody> Off = new Dictionary<string, SceneBody>(StringComparer.OrdinalIgnoreCase);   // [parca-kopma] the parts that came off
            public readonly List<PartMount> Lost = new List<PartMount>();   // and where they were
        }

        private WorldDocument _world = new WorldDocument();   // the run's
        private readonly Dictionary<string, BrokenBoard> _brokenBoards = new Dictionary<string, BrokenBoard>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, BoardDocument?> _boardDocuments = new Dictionary<string, BoardDocument?>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The board an object is, as it is shown and weighed: a circuit with no board laid out has the one its parts are placed on. Only a
        /// laid-out one broke, and none of the ready worlds' other boards did at 100 m/s.
        /// </summary>
        private BoardDocument? BoardOf(WorldObject o)
        {
            if (o.Kind != WorldObjectKind.Board) return null;
            if (!_boardDocuments.TryGetValue(o.Id, out var board))
                _boardDocuments[o.Id] = board = _world.FindDesign(o.DesignId)?.Package.Schematic is { } drawn ? PinPlaces.BoardOf(drawn, PartLibrary.Default) : null;
            return board;
        }

        /// <summary>Which piece of a broken board each of its parts is on: the piece's body, by the part's designator. Null for a whole board.</summary>
        public Dictionary<string, SceneBody>? BoardPartsOn(string objectId)
        {
            if (!_brokenBoards.TryGetValue(objectId, out var b)) return null;
            var on = new Dictionary<string, SceneBody>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in b.Board.Components)
                if (PieceWith(b, part) is { } body) on[part.RefDes] = body;
            return on;
        }

        /// <summary>The body one of a broken board's parts is on, or the part's own where it came off.</summary>
        private static SceneBody? PieceWith(BrokenBoard b, BoardComponent part)
        {
            if (b.Off.TryGetValue(part.RefDes, out var body) || b.Carries.TryGetValue(part.RefDes, out body)) return body;
            int piece = b.Cuts.PieceOf(part);
            foreach (var kv in b.On)
                if (kv.Value == piece) body = kv.Key;
            return body;
        }

        /// <summary>
        /// [parca-kopma] Where an object's frame is for one of its board's parts: as the piece it is on carries it, or the part itself once it came off,
        /// so a point the part had on the whole board is where it is now. Any other part's, and a whole board's, is <see cref="PoseOf(string)"/>.
        /// </summary>
        public (Vec3 Position, Quat Orientation)? PoseOfPart(string objectId, string? refDes)
        {
            if (!_items.TryGetValue(objectId, out var it)) return null;
            if (refDes != null && _brokenBoards.TryGetValue(objectId, out var b)
                && b.Board.Components.Find(c => string.Equals(c.RefDes, refDes, StringComparison.OrdinalIgnoreCase)) is { } part && PieceWith(b, part) is { } body)
                return PoseOf(OwnerOf(it, body));
            return PoseOf(it);
        }

        /// <summary>A whole board's laminate as a closed mesh in its body's frame.</summary>
        private MeshModel? LaminateOf(Item it)
        {
            if (BoardOf(it.Object) is not { Width: > 0, Height: > 0 } board) return null;
            double t = (board.Stackup?.Thickness is > 0 and var made ? made : 1.6) * 1e-3;
            Vec2 At(double x, double y) => new Vec2((x - board.Width / 2) * 1e-3, (board.Height / 2 - y) * 1e-3);
            static double Area(List<Vec2> p)
            {
                double a = 0;
                for (int i = 0; i < p.Count; i++) a += p[i].X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * p[i].Y;
                return a / 2;
            }

            var outline = board.OutlinePolygon(0.05).Select(p => At(p.X, p.Y)).ToList();
            if (outline.Count < 3) outline = new List<Vec2> { At(0, 0), At(board.Width, 0), At(board.Width, board.Height), At(0, board.Height) };
            if (Area(outline) < 0) outline.Reverse();
            var holes = new List<IReadOnlyList<Vec2>>();
            foreach (var h in board.MountingHoles.Where(h => h.Drill > 1))
            {
                // (clockwise, as a hole's ring goes; one that runs over the edge is left out)
                var ring = Enumerable.Range(0, 12).Select(i => At(h.X + h.Drill / 2 * Math.Cos(2 * Math.PI * i / 12), h.Y + h.Drill / 2 * Math.Sin(2 * Math.PI * i / 12))).ToList();
                if (Area(ring) > 0) ring.Reverse();
                if (ring.All(p => Inside(outline, p))) holes.Add(ring);
            }

            var rings = new List<IReadOnlyList<Vec2>> { outline };
            rings.AddRange(holes);
            var flat = rings.SelectMany(r => r).ToList();
            var tris = Triangulator.Triangulate(outline, holes);
            var mesh = new MeshModel();
            var turn = it.ShapeTurn.Conjugate;
            foreach (double z in new[] { 0, t })
                foreach (var p in flat) mesh.Vertices.Add(turn.Rotate(new Vec3(p.X, p.Y, z) - it.Centre));
            int n = flat.Count;
            for (int k = 0; k + 2 < tris.Count; k += 3)
            {
                mesh.Indices.AddRange(new[] { n + tris[k], n + tris[k + 1], n + tris[k + 2] });
                mesh.Indices.AddRange(new[] { tris[k], tris[k + 2], tris[k + 1] });
            }

            int from = 0;
            foreach (var ring in rings)
            {
                for (int i = 0; i < ring.Count; i++)
                {
                    int a = from + i, b = from + (i + 1) % ring.Count;
                    mesh.Indices.AddRange(new[] { a, b, n + b, a, n + b, n + a });
                }

                from += ring.Count;
            }

            return mesh.AnalyzeTopology().IsClosed ? mesh : null;
        }

        private static bool Inside(List<Vec2> ring, Vec2 p)
        {
            bool inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                if (ring[i].Y > p.Y != ring[j].Y > p.Y && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) inside = !inside;
            return inside;
        }

        /// <summary>A board's piece is now <paramref name="pieces"/>, parted at a point across a direction (the piece's frame until now).</summary>
        private void CutBoard(Item it, SceneBody body, Vec3 centre, Vec3 normal, IReadOnlyList<(SceneBody Body, Vec3 Offset)> pieces)
        {
            if (BoardOf(it.Object) is not { } board) return;
            var b = BrokenOf(it, board, body);
            var whole = OwnerOf(it, body).Centre;
            int piece = b.On[body];
            foreach (var other in b.On.Where(kv => kv.Value == piece && !ReferenceEquals(kv.Key, body)).Select(kv => kv.Key).ToList()) b.Beside.Add(other);
            var at = whole + it.ShapeTurn.Rotate(centre);
            var n = it.ShapeTurn.Rotate(normal);
            if (n.X * n.X + n.Y * n.Y < 0.1)
            {
                foreach (var (other, _) in pieces) b.On[other] = piece;   // (come apart in its thickness: the copper is not cut across)
                return;
            }

            var (plus, minus) = b.Cuts.Add(piece, at.X * 1e3 + board.Width / 2, board.Height / 2 - at.Y * 1e3, n.X, -n.Y);
            foreach (var (other, offset) in pieces) b.On[other] = (offset - centre).Dot(normal) >= 0 ? plus : minus;
            foreach (var other in b.Beside)
            {
                var c = OwnerOf(it, other).Centre;
                b.On[other] = b.Cuts.PieceAt(c.X * 1e3 + board.Width / 2, board.Height / 2 - c.Y * 1e3);
            }

            b.Beside.Clear();
            b.Waiting = b.Cracked = true;
        }

        private BrokenBoard BrokenOf(Item it, BoardDocument board, SceneBody body)
        {
            if (_brokenBoards.TryGetValue(it.Object.Id, out var b)) return b;
            _brokenBoards[it.Object.Id] = b = new BrokenBoard { Item = it, Board = board };
            b.On[body] = BoardCuts.Whole;
            return b;
        }

        /// <summary>[parca-kopma] A part that came off, with its leads or its pads' solder under it.</summary>
        private static void LookOfPart(Item it, BrokenPiece x, PartMount on)
        {
            var (turn, centre) = (it.ShapeTurn.Conjugate, x.Mesh.InWhole!.Value);
            (x.Mesh.Carries, x.Mesh.IsPart) = (new[] { on.RefDes }, true);
            x.Mesh.Look = new Lazy<MeshModel>(() =>
            {
                var look = BoardMesh.Loose(on).Coloured();
                for (int i = 0; i < look.Vertices.Count; i++) look.Vertices[i] = turn.Rotate(look.Vertices[i] - centre);
                return look;
            });
        }

        /// <summary>[video-olay] A board's piece looks like the board it was: its copper, its print and the parts left on it.</summary>
        private void LookOf(Item it, BrokenPiece x)
        {
            if (!_brokenBoards.TryGetValue(it.Object.Id, out var b) || !b.On.TryGetValue(x.Body, out int piece) || x.Mesh.Look != null) return;
            var (mesh, turn, centre) = (x.Mesh, it.ShapeTurn, x.Mesh.InWhole!.Value);
            var off = new HashSet<string>(_world.FindDesign(it.Object.DesignId)?.Package.Schematic is { } design ? RobotTwin.CoreSim.Design.Variants.LeftOff(design) : Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);   // [varyant-her-yerde]
            x.Mesh.Carries = b.Board.Components.Where(c => !off.Contains(c.RefDes) && ReferenceEquals(PieceWith(b, c), x.Body)).Select(c => c.RefDes).ToList();
            foreach (var kv in b.Carries)
                if (!ReferenceEquals(kv.Value, x.Body)) off.Add(kv.Key);
            x.Mesh.Look = new Lazy<MeshModel>(() =>
            {
                var laminate = new MeshModel();
                foreach (var v in mesh.Vertices) laminate.Vertices.Add(turn.Rotate(v) + centre);
                laminate.Indices.AddRange(mesh.Indices);
                var look = BoardMesh.Build(b.Board, b.Cuts, piece, laminate, off).Coloured();
                for (int i = 0; i < look.Vertices.Count; i++) look.Vertices[i] = turn.Conjugate.Rotate(look.Vertices[i] - centre);
                return look;
            });
        }

        /// <summary>The circuit follows the boards that broke since the last step.</summary>
        private void OpenBoards(AnalogSimulator sim)
        {
            if (_circuit == null) return;
            foreach (var b in _brokenBoards.Values)
            {
                if (!b.Waiting) continue;
                bool cracked = b.Cracked;
                b.Waiting = b.Cracked = false;
                var compiled = _circuit.Compiled;
                string id = b.Item.Object.Id, prefix = WorldCircuit.Prefix(id);
                var cuts = new List<(int Node, string Name, IReadOnlyCollection<AnalogDevice> Devices)>();
                var moves = new List<(string Net, List<string> Parts, int From)>();
                var opened = new List<string>();
                foreach (var (net, groups) in b.Cuts.Parted(b.Board).Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                {
                    if (!compiled.NodeByNet.TryGetValue(prefix + net, out int first)) continue;
                    // (a piece that breaks again has groups of one node only: each node's largest group keeps it)
                    bool more = false;
                    foreach (var here in groups.GroupBy(g => b.Node.TryGetValue((net, g[0]), out int now) ? now : first))
                        foreach (var g in here.Skip(1))
                        {
                            var devices = new List<AnalogDevice>();
                            foreach (string part in g)
                            {
                                if (compiled.DevicesByPart.TryGetValue(prefix + part, out var own)) devices.AddRange(own);
                                // a cable plugged into the part goes with it
                                foreach (var cable in _world.Cables)
                                    foreach (var end in new[] { cable.A, cable.B })
                                        if (string.Equals(end.ObjectId, id, StringComparison.OrdinalIgnoreCase) && end.Pin.StartsWith(part + ".", StringComparison.OrdinalIgnoreCase) &&
                                            _circuit.NodeOf(end) == here.Key && _circuit.CableDevices.TryGetValue(cable.Id, out var wire)) devices.Add(wire);
                            }

                            cuts.Add((here.Key, prefix + net + "/" + g[0], devices));
                            moves.Add((net, g, here.Key));
                            more = true;
                        }

                    if (more) opened.Add(net);
                }

                if (cuts.Count == 0) continue;
                var made = sim.Separate(cuts);
                _circuit.Openings++;
                for (int k = 0; k < moves.Count; k++)
                    foreach (string part in moves[k].Parts)
                    {
                        b.Node[(moves[k].Net, part)] = made[k];
                        foreach (string pin in compiled.NodeByPin.Where(kv => kv.Value == moves[k].From && kv.Key.StartsWith(prefix + part + ".", StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList())
                            compiled.NodeByPin[pin] = made[k];
                    }

                GiveDevices(b);
                if (!cracked) continue;   // [parca-kopma] (that a part is off was told)
                string names = string.Join(", ", opened.Take(6)) + (opened.Count > 6 ? " …" : string.Empty);
                Scene.Report(new PhysicsEvent(Scene.Time, id, PhysicsEventKind.Information, EventCodes.BoardNetsOpened,
                    $"bakır koptu, açılan hatlar: {names}", $"copper broke, nets opened: {names}", opened.Count, true));
            }
        }

        /// <summary>What a board's parts give off warms the piece they are on.</summary>
        private void GiveDevices(BrokenBoard b)
        {
            if (_circuit == null || !_thermal.TryGetValue(b.Item.Object.Id, out var whole) || BoardPartsOn(b.Item.Object.Id) is not { } on) return;
            foreach (var (part, body) in on.Select(kv => (kv.Key, kv.Value)))
            {
                if (!_thermalByBody.TryGetValue(body, out var to) || !_circuit.Compiled.DevicesByPart.TryGetValue(WorldCircuit.Prefix(b.Item.Object.Id) + part, out var devices)) continue;
                foreach (var device in devices)
                    foreach (var from in NodesOf(whole).ToList())
                        if (!ReferenceEquals(from, to) && from.Devices.Remove(device)) to.Devices.Add(device);
            }
        }
    }
}
