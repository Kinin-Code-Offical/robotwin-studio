using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [parca-kopma] The electronic parts come off a board that is shaken, struck or pulled at harder than their solder and leads hold
    /// (Pcb/PartMount.cs). A part carries its own weight and inertia, what touches it and the cable plugged into it. A blow has to bring
    /// the energy of parting as well, and what it loses to that is heat; a load that stays has to stay. What came off is a body of its own
    /// with its share of the heat and its cable; the board is the lighter for it and lower there, the circuit goes on without the part.
    /// <para>
    /// Limits: a part's own body does not break, nor is it seen to swing on its leads; what screws or a connector's housing hold besides
    /// is not counted; a board that stands fixed in the world keeps its parts.
    /// </para>
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>A part still on its board, and how long in a row a load that stays has been past what holds it (s).</summary>
        private sealed class Mounted
        {
            public PartMount On = null!;
            public BoardComponent Component = null!;
            public double Over, OverWas;
        }

        /// <summary>What comes off one body in one look.</summary>
        private sealed class Torn
        {
            public Item Item = null!;
            public SceneBody Body = null!;
            public readonly List<(Mounted Part, double Used, double Holds, bool Knock, bool Struck)> Off = new List<(Mounted, double, double, bool, bool)>();
            public bool Again;
        }

        /// <summary>How far from a part's box a touch still is on it (m): the collision body is a little larger than the part.</summary>
        private const double OnPart = 2.5e-3;

        /// <summary>SAC305 melts here (°C); its strength is measured at the other.</summary>
        private const double SolderMelts = 217, SolderCold = 25;

        private readonly Dictionary<string, List<Mounted>> _mounted = new Dictionary<string, List<Mounted>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<(SceneBody Part, SceneBody Board, double Work)> _pulledOff = new List<(SceneBody, SceneBody, double)>();
        private List<Item>? _boardItems;
        private int _boardItemsOf = -1;

        /// <summary>The parts soldered to a board as it is now.</summary>
        private List<Mounted> MountedOn(Item it)
        {
            if (_mounted.TryGetValue(it.Object.Id, out var known)) return known;
            var list = new List<Mounted>();
            if (!it.StandIn && BoardOf(it.Object) is { } board && LaminateOf(it) != null)
            {
                var weighs = new Automation.ApproximateGeometry(_world, PartLibrary.Default).PartMasses(it.Object);
                double all = weighs.Values.Sum(), fit = all > 0.9 * it.Body.Mass ? 0.9 * it.Body.Mass / all : 1;   // (a board given a weight of its own)
                foreach (var on in board.Components)
                    if (weighs.TryGetValue(on.RefDes, out double mass) && PartMount.Of(board, on, mass * fit) is { } mount) list.Add(new Mounted { On = mount, Component = on });
            }

            return _mounted[it.Object.Id] = list;
        }

        /// <summary>
        /// [kart-agirlik] A board balances as its laminate and each part standing on it weigh, a relay at one end or a transformer. It balanced
        /// as one solid of even weight as high as what stands on it: with a 10 g relay at the end of an 80 mm board 9 mm nearer its middle.
        /// </summary>
        private void Balance(Item it, SceneBody body)
        {
            it.Body = body;
            if (LaminateOf(it) is not { } laminate) return;
            var all = new List<MassPart>();
            double left = body.Mass;
            foreach (var m in MountedOn(it))
            {
                all.Add(new MassPart(MassProperties.Box(m.On.Mass, m.On.High - m.On.Low, m.On.Middle), Vec3.Zero));
                left -= m.On.Mass;
            }

            all.Add(new MassPart(MassProperties.FromMeshWithMass(laminate, left), it.Centre));   // (its mesh is in the body's frame)
            var whole = MassProperties.Combine(all);
            body.ShiftCentreOfMass(whole.CenterOfMass - it.Centre);
            body.SetMassProperties(whole);
            it.Centre = whole.CenterOfMass;
        }

        /// <summary>The parts that ride on one body of a board: all of them on a whole one.</summary>
        private List<Mounted> CarriedOn(Item it, SceneBody body)
        {
            var all = MountedOn(it);
            var carries = _brokenBoards.TryGetValue(it.Object.Id, out var b) && b.Carries.Count > 0 ? b.Carries : null;
            return all.Where(m => ReferenceEquals(carries != null && carries.TryGetValue(m.On.RefDes, out var on) ? on : it.Body, body)).ToList();
        }

        /// <summary>The same as masses in the body's frame.</summary>
        private List<MassProperties>? RidersOn(Item it, SceneBody body)
        {
            var on = CarriedOn(it, body);
            if (on.Count == 0) return null;
            var (back, centre) = (it.ShapeTurn.Conjugate, OwnerOf(it, body).Centre);
            return on.Select(m => MassProperties.Box(m.On.Mass, m.On.High - m.On.Low).Transformed(back, back.Rotate(m.On.Middle - centre))).ToList();
        }

        /// <summary>
        /// A board breaking in pieces: each part goes with the piece its middle is on, whose weight, balance and solid are then its laminate's
        /// and its parts'. They were the laminate's alone, the parts' weight spread over it: the halves of a board with a heavy part at one
        /// end flew off with 5 % more momentum than it had. For each part, its piece.
        /// </summary>
        private int[] Share(Item it, SceneBody body, List<Mounted> riders, Vec3 at, Vec3 normal, List<SceneBody> pieces, List<MeshModel> laminates)
        {
            var (back, centre) = (it.ShapeTurn.Conjugate, OwnerOf(it, body).Centre);
            var way = it.ShapeTurn.Rotate(normal);
            bool across = way.X * way.X + way.Y * way.Y >= 0.1;   // (as Sandbox/WorldPhysics.Boards.cs cuts the copper)
            var on = new int[riders.Count];
            for (int r = 0; r < riders.Count; r++)
            {
                var foot = back.Rotate(riders[r].On.Foot - centre);
                double side = (foot - at).Dot(normal), least = double.PositiveInfinity;
                on[r] = -1;
                for (int pass = across ? 0 : 1; pass < 2 && on[r] < 0; pass++)
                    for (int i = 0; i < pieces.Count; i++)
                    {
                        if (pass == 0 && (pieces[i].ModelOffset - at).Dot(normal) >= 0 != side >= 0) continue;
                        double d = Apart(pieces[i], foot - pieces[i].ModelOffset);
                        if (d < least) (on[r], least) = (i, d);
                    }
            }

            for (int i = 0; i < pieces.Count; i++)
            {
                var mine = riders.Where((_, r) => on[r] == i).Select(m => m.On).ToList();
                if (mine.Count == 0) continue;
                var piece = pieces[i];
                var whole = MassProperties.Combine(mine.Select(m => new MassPart(MassProperties.Box(m.Mass, m.High - m.Low), back.Rotate(m.Middle - centre), back))
                    .Append(new MassPart(MassProperties.FromTensor(piece.Mass, piece.ModelOffset, piece.InertiaTensor()), Vec3.Zero)));
                piece.ShiftCentreOfMass(whole.CenterOfMass - piece.ModelOffset);
                piece.SetMassProperties(whole);
                Shape(piece, ConvexDecomposition.Decompose(laminates[i]).Select(p => p.ToList())
                    .Concat(BoardBody.Standing(mine, Array.Empty<PartMount>()).Select(p => p.Select(v => back.Rotate(v - centre)).ToList())));
            }

            return on;
        }

        /// <summary>A body's solid as convex blocks given where its middle is an offset (<see cref="SceneBody.ModelOffset"/>).</summary>
        private static void Shape(SceneBody body, IEnumerable<List<Vec3>> blocks)
        {
            var all = blocks.Select(p => p.Select(v => v - body.ModelOffset).ToList()).ToList();
            body.Shape = CollisionShape.ConvexHull(all.SelectMany(p => p).ToList(), 64);
            body.Pieces = all.Count > 1 ? CollisionShape.WithShared(all.Select(p => CollisionShape.ConvexHull(p, 64)).ToArray()) : null;
        }

        /// <summary>How much of its strength the solder of a body has at its temperature: none left where it melts but what its skin holds.</summary>
        private double Solder(SceneBody body) => _thermalByBody.TryGetValue(body, out var n) ? Math.Clamp((SolderMelts - n.T) / (SolderMelts - SolderCold), 0.03, 1) : 1;

        /// <summary>The parts this step's loads take off their boards; null where all hold.</summary>
        private List<Torn>? PartsTorn(bool struck, HashSet<SceneBody>? only)
        {
            if (_boardItems == null || _boardItemsOf != _items.Count) (_boardItems, _boardItemsOf) = (_items.Values.Where(it => it.Object.Kind == WorldObjectKind.Board).ToList(), _items.Count);
            List<Torn>? torn = null;
            foreach (var it in _boardItems)
            {
                if (MountedOn(it) is not { Count: > 0 } parts) continue;
                if (_brokenBoards.TryGetValue(it.Object.Id, out var broken) && broken.On.Count > 1)
                    foreach (var on in broken.On.Keys) Look(it, on, CarriedOn(it, on));
                else Look(it, it.Body, parts);
            }

            return torn;

            void Look(Item it, SceneBody body, IEnumerable<Mounted> parts)
            {
                if (body.IsStatic || body.IsKinematic || only != null && !only.Contains(body)) return;
                double dt = Scene.StepTime, share = 1, energy = 0, soft = Solder(body);
                bool hit = struck && _groups.TryGetValue(body, out int group);
                if (hit) (share, energy) = (Math.Max(1, _struckGroups[_groups[body]].Share), _struckGroups[_groups[body]].Energy);
                var centre = OwnerOf(it, body).Centre;
                var was = body.StepFrom;
                // what a step changes is the way of its middle: on a board that spins, half a step's turn from its end
                var (from, to) = (was.Orientation, body.Orientation);
                double same = from.W * to.W + from.X * to.X + from.Y * to.Y + from.Z * to.Z < 0 ? -1 : 1;
                var turned = new Quat(to.W + same * from.W, to.X + same * from.X, to.Y + same * from.Y, to.Z + same * from.Z).Normalized();
                double pushed = _breakLoad.TryGetValue(body, out var load) ? load.Force : 0;
                List<(Mounted? On, Vec3 At, Vec3 Force, Vec3 Torque, bool Struck)>? direct = null;
                var all = parts as List<Mounted> ?? parts.ToList();
                Torn? here = null;
                foreach (var part in all)
                {
                    var on = part.On;
                    if (only == null) part.OverWas = part.Over;
                    else part.Over = part.OverWas;
                    // its own weight and inertia: as the board's motion takes it along
                    var arm = it.ShapeTurn.Conjugate.Rotate(on.Middle - centre);
                    var change = body.Velocity + body.AngularVelocity.Cross(body.Orientation.Rotate(arm)) - body.StepFromVelocity - was.Spin.Cross(was.Orientation.Rotate(arm));
                    var force = it.ShapeTurn.Rotate(turned.InverseRotate(Scene.Gravity - change * (share / dt))) * on.Mass;
                    bool pressed = pushed > 0 && pushed * (hit ? share * 2 : 1) * on.PerNewton >= 0.5 * soft;
                    if (!pressed && force.Length * on.PerNewton < soft)
                    {
                        if (!hit) part.Over = 0;
                        continue;
                    }

                    var moment = (on.Middle - on.Foot).Cross(force);
                    double brings = hit ? 0.5 * on.Mass * change.LengthSquared : 0;
                    bool touched = false;
                    if (pressed)
                        foreach (var l in direct ??= DirectLoads(it, body, centre, all, hit))
                        {
                            if (!ReferenceEquals(l.On, part)) continue;
                            force += l.Force;
                            moment += (l.At - on.Foot).Cross(l.Force) + l.Torque;
                            touched |= l.Struck;
                        }

                    double used = on.Used(force, moment) / soft;
                    if (!hit)
                    {
                        part.Over = used >= 1 ? part.Over + dt : 0;
                        if (!HasStayed(part.Over)) continue;
                    }
                    else
                    {
                        if (touched) brings += energy;
                        if (!(used >= 1) || !(brings >= on.Work * soft)) continue;
                        if (touched) energy = Math.Max(0, energy - on.Work * soft);
                    }

                    if (here == null) (torn ??= new List<Torn>()).Add(here = new Torn { Item = it, Body = body, Again = hit });
                    here.Off.Add((part, used, force.Length / used, hit, touched));
                }
            }
        }

        /// <summary>What presses or pulls straight at a board's parts (the board's frame): touches, a hand, the cables plugged into them.</summary>
        private List<(Mounted? On, Vec3 At, Vec3 Force, Vec3 Torque, bool Struck)> DirectLoads(Item it, SceneBody body, Vec3 centre, List<Mounted> parts, bool hit)
        {
            _breakLoads.Clear();
            LoadsOn(body);
            var list = new List<(Mounted?, Vec3, Vec3, Vec3, bool)>();
            Vec3 In(Vec3 way) => it.ShapeTurn.Rotate(body.Orientation.InverseRotate(way));
            foreach (var l in _breakLoads)
            {
                if (l.Source is not (LoadSource.Contact or LoadSource.Rope or LoadSource.Applied)) continue;
                var at = centre + In(l.Point - body.Position);
                Vec3 force = l.Force, torque = l.Torque;
                bool struck = false;
                Mounted? on = l.Rope != null && PluggedInto(l.Rope, body, l.Point) is { } name ? parts.Find(p => string.Equals(p.On.RefDes, name, StringComparison.OrdinalIgnoreCase)) : PartAt(parts, at);
                if (on == null) continue;
                if (hit && l.Source == LoadSource.Contact)
                {
                    double kept = CalmShare(_breakContacts[l.Contact]), times = _meetings[l.Contact].Force > 0 ? _meetings[l.Contact].Share : 1, whole = kept + (1 - kept) * times;
                    (force, torque, struck) = (force * whole, torque * whole, _meetings[l.Contact].Force > 0);
                }

                list.Add((on, on.On.Nearest(at), In(force), In(torque), struck));
            }

            return list;
        }

        /// <summary>The part a point of the board's body is on; null for the laminate and for the empty room between tall parts.</summary>
        private static Mounted? PartAt(List<Mounted> parts, Vec3 at)
        {
            Mounted? best = null;
            double least = OnPart * OnPart;
            foreach (var p in parts)
            {
                double up = p.On.Under ? p.On.Foot.Z - at.Z : at.Z - p.On.Foot.Z;
                if (up < 1e-4) continue;
                double d = (p.On.Nearest(at) - at).LengthSquared;
                if (d < least) (best, least) = (p, d);
            }

            return best;
        }

        /// <summary>The part a cable's pull at a board comes to: its plug's.</summary>
        private string? PluggedInto(SceneTether rope, SceneBody body, Vec3 at)
        {
            foreach (var c in _cables)
            {
                if (!ReferenceEquals(c.Rope.Tether, rope)) continue;
                bool a = ReferenceEquals(c.Rope.A.Body, body) && (!ReferenceEquals(c.Rope.B.Body, body) || (c.Rope.A.World - at).LengthSquared <= (c.Rope.B.World - at).LengthSquared);
                return PartOf(a ? c.Cable.A : c.Cable.B);
            }

            return null;
        }

        /// <summary>The part of a board a cable's end is plugged into; null for any other object's.</summary>
        internal static string? PartOf(CableEnd end) => end.Pin.IndexOf('.') is > 0 and var dot ? end.Pin.Substring(0, dot) : null;

        /// <summary>The parts of <paramref name="t"/> as bodies of their own, the board's body as what is left.</summary>
        private void ComeOff(Torn t)
        {
            var (it, body) = (t.Item, t.Body);
            if (BoardOf(it.Object) is not { } board) return;
            var b = BrokenOf(it, board, body);
            var centre = OwnerOf(it, body).Centre;
            var back = it.ShapeTurn.Conjugate;
            var laminate = _broken.TryGetValue(it.Object.Id, out var list) ? list.Find(x => ReferenceEquals(x.Body, body))?.Mesh : null;
            bool cut = laminate != null && b.On.Count > 1;
            laminate ??= LaminateOf(it)!;
            var plugs = _cables.Where(c => c.Rope.LiftPlugs(body)).ToList();   // [tel-ucu]
            double all = t.Off.Sum(x => x.Part.On.Mass), fit = Math.Min(1, 0.9 * body.Mass / all), soft = Solder(body);
            var off = new List<(SceneBody Body, MeshModel Mesh, Mounted Part)>();
            foreach (var (part, _, _, _, _) in t.Off)
            {
                var mesh = part.On.Body();
                for (int v = 0; v < mesh.Vertices.Count; v++) mesh.Vertices[v] = back.Rotate(mesh.Vertices[v] - centre);
                var one = SceneBody.FromMesh(body.Id, mesh, null, part.On.Mass * fit, body.Material);
                MoveWith(one, body);
                for (int v = 0; v < mesh.Vertices.Count; v++) mesh.Vertices[v] -= one.ModelOffset;
                off.Add((one, mesh, part));
                b.Cuts.Lose(part.On.RefDes);
                b.Off[part.On.RefDes] = one;
                b.Lost.Add(part.On);
                MountedOn(it).Remove(part);
                b.Carries.Remove(part.On.RefDes);
            }

            // what is left: the board's mass and inertia less the parts', and its solid without them
            var left = Without(body, off.Select(x => x.Body));
            var rest = new SceneBody(body.Id) { Material = body.Material, DragArea = body.DragArea, DragRound = body.DragRound, ModelOffset = left.CenterOfMass };
            rest.SetMassProperties(left);
            if (body.DirectionalDrag) rest.SetDirectionalDrag(body.DragForward, body.DragBackward);
            var stands = CarriedOn(it, body).Select(m => m.On).ToList();
            IEnumerable<List<Vec3>> In(List<List<Vec3>> solids) => solids.Select(p => p.Select(v => back.Rotate(v - centre)).ToList());
            Shape(rest, cut ? ConvexDecomposition.Decompose(laminate).Select(p => p.ToList()).Concat(In(BoardBody.Standing(stands, b.Lost))) : In(BoardBody.Blocks(board, stands, b.Lost)));
            MoveWith(rest, body);

            // each cable's end where its plug is, all else on the part it is on or on the board
            var bodies = new List<SceneBody> { body };
            bodies.AddRange(off.Select(x => x.Body));
            Vec3 Middle(int i) => i == 0 ? rest.ModelOffset : off[i - 1].Body.ModelOffset;
            int PieceAt(Vec3 local) => PartAt(off.Select(x => x.Part).ToList(), centre + it.ShapeTurn.Rotate(local)) is { } on ? 1 + off.FindIndex(x => ReferenceEquals(x.Part, on)) : 0;
            (SceneBody On, Vec3 At) Piece(Vec3 local) => PieceAt(local) is var i ? (bodies[i], local - Middle(i)) : default;
            foreach (var j in Scene.Joints)
            {
                if (ReferenceEquals(j.ParentBody, body)) j.Rebind(true, body, rest.ModelOffset);
                if (ReferenceEquals(j.ChildBody, body)) j.Rebind(false, body, rest.ModelOffset);
            }

            var tethers = new HashSet<SceneTether>();
            foreach (var c in _cables)
            {
                (SceneBody On, Vec3 At) End(CableEnd end, Vec3 local)
                {
                    int i = PartOf(end) is { } name ? 1 + off.FindIndex(x => string.Equals(x.Part.On.RefDes, name, StringComparison.OrdinalIgnoreCase)) : 0;
                    return (bodies[i], local - Middle(i));
                }

                if (c.Rope.Tether is { } own && tethers.Add(own))
                {
                    if (ReferenceEquals(own.A, body)) (own.A, own.LocalA) = End(c.Cable.A, own.LocalA);
                    if (ReferenceEquals(own.B, body)) (own.B, own.LocalB) = End(c.Cable.B, own.LocalB);
                }

                c.Rope.PartBroke(body, Piece);
                if (ReferenceEquals(c.Rope.A.Body, body)) (c.Rope.A.Body, c.Rope.A.Local) = End(c.Cable.A, c.Rope.A.Local);
                if (ReferenceEquals(c.Rope.B.Body, body)) (c.Rope.B.Body, c.Rope.B.Local) = End(c.Cable.B, c.Rope.B.Local);
            }

            foreach (var r in Scene.Tethers)
            {
                if (!tethers.Contains(r))
                {
                    if (ReferenceEquals(r.A, body)) (r.A, r.LocalA) = Piece(r.LocalA);
                    if (ReferenceEquals(r.B, body)) (r.B, r.LocalB) = Piece(r.LocalB);
                }

                foreach (var w in r.Wraps)
                    if (ReferenceEquals(w.Body, body)) (w.Body, w.LocalCentre) = Piece(w.LocalCentre);
            }

            LoadsOnPieces(it, body, PieceAt, bodies, Middle);
            if (!_broken.ContainsKey(it.Object.Id) && body.EffectiveShape is { } whole) _wholes[it.Object.Id] = (whole, body.Mass, centre);
            var offsets = new List<Vec3> { rest.ModelOffset };
            offsets.AddRange(off.Select(x => x.Body.ModelOffset));
            body.Become(rest);
            foreach (var c in plugs) c.Rope.PlugBack();
            _breakables.Remove(body);
            if (list == null) _broken[it.Object.Id] = list = new List<BrokenPiece>();
            list.RemoveAll(x => ReferenceEquals(x.Body, body));
            var stays = new MeshModel();
            foreach (var v in laminate.Vertices) stays.Vertices.Add(v - offsets[0]);
            stays.Indices.AddRange(laminate.Indices);
            var made = new List<BrokenPiece> { new BrokenPiece { Body = body, Mesh = stays, Number = ++_pieces } };
            foreach (var (one, mesh, part) in off)
            {
                made.Add(new BrokenPiece { Body = one, Mesh = mesh, Number = ++_pieces, Part = part.On.RefDes });
                one.Tag = body.Tag;
                one.CollisionLayer = body.CollisionLayer;
                one.LinearDrag = body.LinearDrag;
                one.AngularDrag = body.AngularDrag;
                Scene.AddBody(one);
                if (_lives != null && _lives.Contains(body)) _lives.Add(one);
                (it.Broken ??= new List<SceneBody>()).Add(one);
            }

            list.AddRange(made);
            Settle(it, body, bodies, offsets);
            foreach (var x in made)
            {
                x.Stood(OwnerOf(it, x.Body).Centre);
                if (x.Part == null) LookOf(it, x);
                else LookOfPart(it, x, off.Find(o => ReferenceEquals(o.Body, x.Body)).Part.On);
                Scene.Wake(x.Body);
            }

            b.Waiting = true;
            GiveDevices(b);
            for (int i = 0; i < t.Off.Count; i++)
            {
                var (part, used, holds, knock, struck) = t.Off[i];
                if (knock && !struck) _pulledOff.Add((off[i].Body, body, part.On.Work * soft));
                var at = off[i].Body.Position;
                string name = part.On.RefDes;
                _breaks.Add(new PartBreak { ObjectId = it.Object.Id, Part = name, Time = Scene.Time, Point = at, Normal = body.Orientation.Rotate(back.Rotate(Vec3.UnitZ * (part.On.Under ? -1 : 1))), Used = used, Energy = part.On.Work * soft, Knock = knock, Pieces = list.Count });
                Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Information, EventCodes.PartCameOff,
                    $"{name} karttan koptu: {holds * used:0.#} N, {holds:0.#} N taşıyordu", FormattableString.Invariant($"{name} came off the board: {holds * used:0.#} N where it holds {holds:0.#} N"), holds * used, true)
                {
                    Data = new Dictionary<string, double> { ["x_m"] = at.X, ["y_m"] = at.Y, ["z_m"] = at.Z, ["holds_n"] = holds, ["energy_j"] = part.On.Work * soft },
                });
            }
        }

        /// <summary>After the step is lived for good: what came off by its own inertia has pulled its joints apart, and is so much slower off the board.</summary>
        private void HoldBack()
        {
            foreach (var (part, board, work) in _pulledOff)
            {
                var away = part.Velocity - board.Velocity - board.AngularVelocity.Cross(part.Position - board.Position);
                if (away.LengthSquared > 1e-12) Scene.Spend(part, new ContactSample(part, board, part.Position, away.Normalized() * -1, Vec3.Zero), work);
            }

            _pulledOff.Clear();
        }

        /// <summary>A piece of a part, turned and moving as it does.</summary>
        private static void MoveWith(SceneBody piece, SceneBody whole)
        {
            piece.Orientation = whole.Orientation;
            piece.Position = whole.Position + whole.Orientation.Rotate(piece.ModelOffset);
            piece.Velocity = whole.Velocity + whole.AngularVelocity.Cross(piece.Position - whole.Position);
            piece.AngularVelocity = whole.AngularVelocity;
            piece.ShareStep(whole);
        }

        /// <summary>A body's mass, middle (its frame until now) and inertia without some parts of it.</summary>
        private static MassProperties Without(SceneBody body, IEnumerable<SceneBody> parts)
        {
            static Mat3 Far(double m, Vec3 r) => (Mat3.Diagonal(new Vec3(1, 1, 1) * r.LengthSquared) - Mat3.Outer(r, r)) * m;
            double mass = body.Mass;
            var first = Vec3.Zero;
            Mat3 whole = Mat3.RotatedDiagonal(body.PrincipalAxes, body.Inertia), inertia = whole;
            foreach (var p in parts)
            {
                mass -= p.Mass;
                first -= p.ModelOffset * p.Mass;
                inertia -= Mat3.RotatedDiagonal(p.PrincipalAxes, p.Inertia) + Far(p.Mass, p.ModelOffset);
            }

            var middle = first / mass;
            var left = MassProperties.FromTensor(mass, middle, inertia - Far(mass, middle));
            var m = left.PrincipalMoments;
            double least = Math.Min(m.X, Math.Min(m.Y, m.Z)), most = Math.Max(m.X, Math.Max(m.Y, m.Z));
            // (what weighed more than the hull it stood in has room for: the board keeps the shape of its inertia)
            return least > 0.02 * most && m.X + m.Y + m.Z > 2 * most ? left : MassProperties.FromTensor(mass, middle, whole * (mass / body.Mass));
        }
    }
}
