using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [canli-kirilma] A rigid part parts where a section of it cannot carry what goes through it. One rule for everything: the loads on
    /// the part are known (Mechanics/BodyLoads.cs), what goes through each of its sections follows from them and its own mass
    /// (Mechanics/SectionStrength.cs), and the material says whether the section holds. A knock also has to bring the energy the break takes.
    /// The mesh is cut there and closed; each piece has its mass, inertia and shape from its own mesh and the speed the part had at
    /// its middle, so momentum and angular momentum stay as they were; what hung on the part hangs on the piece it is on. A piece can
    /// break again.
    /// <para>
    /// Limits: the part does not bend before it breaks, the sections stand across its three principal axes, and a sharp corner's
    /// rise of stress is not in a section's nominal stress.
    /// </para>
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>One piece of a broken part: its body, and its mesh in that body's frame (the origin its centre of mass).</summary>
        public sealed class BrokenPiece
        {
            public SceneBody Body { get; internal set; } = null!;
            public MeshModel Mesh { get; internal set; } = null!;
        }

        /// <summary>A break: when, where (world), across what, and what it took.</summary>
        public sealed class PartBreak
        {
            public string ObjectId { get; internal set; } = string.Empty;
            public double Time { get; internal set; }
            public Vec3 Point { get; internal set; }
            public Vec3 Normal { get; internal set; }

            /// <summary>The section's area (m²), the largest tension in it (Pa), the share of its strength used, and the energy the break took (J).</summary>
            public double Area { get; internal set; }

            public double Stress { get; internal set; }
            public double Used { get; internal set; }
            public double Energy { get; internal set; }

            /// <summary>A knock's peak parted it, not a load that stayed.</summary>
            public bool Knock { get; internal set; }

            public int Pieces { get; internal set; }
        }

        private sealed class Breakable
        {
            public Item Item = null!;
            public MeshModel Mesh = null!;
            public SolidSections Sections = null!;
            public PartingStrength Material;
            public int Over;   // steps in a row a load that stays has been past its strength
        }

        /// <summary>How many steps in a row a load that stays has to be past a section's strength: one step's push may be the solver's.</summary>
        private const int StepsOver = 3;

        private bool _fracture;
        private readonly Dictionary<SceneBody, Breakable?> _breakables = new Dictionary<SceneBody, Breakable?>();   // null: cannot break
        private readonly Dictionary<string, List<BrokenPiece>> _broken = new Dictionary<string, List<BrokenPiece>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<PartBreak> _breaks = new List<PartBreak>();
        private readonly List<ContactSample> _breakContacts = new List<ContactSample>();
        private readonly Dictionary<SceneBody, double> _breakLoad = new Dictionary<SceneBody, double>();
        private readonly List<BodyLoad> _breakLoads = new List<BodyLoad>();

        /// <summary>Whether rigid parts break under what they cannot carry (the environment's <c>Fracture</c>).</summary>
        public bool Fracture
        {
            get => _fracture;
            set
            {
                _fracture = value;
                if (value) Scene.KeepStepContacts = true;   // a knock lasts a substep or two: the whole step's force is needed
            }
        }

        /// <summary>The breaks since the world was built, the oldest first.</summary>
        public IReadOnlyList<PartBreak> Breaks => _breaks;

        /// <summary>A broken object's pieces as they are now; null for a whole one.</summary>
        public IReadOnlyList<BrokenPiece>? PiecesOf(string objectId) => _broken.TryGetValue(objectId, out var list) ? list : null;

        /// <summary>A broken object's pieces in the frame it is drawn in: each one's mesh, where its middle is and how it is turned; null for a whole one.</summary>
        public List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? PiecesLocal(string objectId)
        {
            if (!_broken.TryGetValue(objectId, out var list) || PoseOf(objectId) is not { } pose) return null;
            var back = pose.Orientation.Conjugate;
            return list.Select(p => (p.Mesh, back.Rotate(p.Body.Position - pose.Position), (back * p.Body.Orientation).Normalized())).ToList();
        }

        /// <summary>[kirilma-sonuclari] How warm a solid of a part is (°C): a broken part's pieces each their own, its heat over its capacity.</summary>
        public double PieceTemperature(SceneBody body) => _thermalByBody.TryGetValue(body, out var n) ? n.Field?.Mean() ?? n.T : _ambient;

        /// <summary>After the bodies' step: the parts whose loads may be past their strength looked at, at most one break a part.</summary>
        private void StepFracture()
        {
            if (!_fracture) return;
            _breakContacts.Clear();
            if (!LastStepContacts(_breakContacts)) return;

            // what pushes each part, all pushes added up whichever way they go (a vice's two jaws cancel in the sum)
            _breakLoad.Clear();
            void Note(SceneBody? b, double f)
            {
                if (b == null || b.IsStatic || !(f > 0)) return;
                _breakLoad[b] = (_breakLoad.TryGetValue(b, out double was) ? was : 0) + f;
            }

            foreach (var c in _breakContacts)
            {
                double f = c.ForceOnA.Length;
                Note(c.A, f);
                Note(c.B, f);
            }

            foreach (var j in Scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                double f = j.ReactionForce.Length;
                Note(j.ChildBody, f);
                Note(j.ParentBody, f);
            }

            List<(SceneBody Body, Breakable Part, SolidSection At, SolidSection.Load Load, double Work, bool Knock)>? parting = null;
            foreach (var (body, sum) in _breakLoad)
            {
                if (!_breakables.TryGetValue(body, out var part)) _breakables[body] = part = BreakableOf(body);
                if (part == null) continue;
                double knock = Math.Max(0, body.PeakImpactForce), torque = 0;
                foreach (var j in Scene.Joints)
                    if (j.Enabled && !j.Broken && (ReferenceEquals(j.ChildBody, body) || ReferenceEquals(j.ParentBody, body))) torque += j.ReactionTorque.Length + (j.Kind == JointKind.Hinge ? Math.Abs(j.MotorTorque) : 0);
                if (!part.Sections.Could(sum + knock, torque, part.Material.Ultimate))
                {
                    part.Over = 0;
                    continue;
                }

                if (WorstSection(body, part, knock) is not { } worst) continue;
                if (worst.Stays) part.Over++;
                else part.Over = 0;
                if (!(worst.Load.Used >= 1)) continue;
                double work = worst.At.Work(part.Material);
                // a knock breaks it at once if it brings the energy, however much of the step its push filled; any other push has to stay
                bool hit = knock > 0 && 0.5 * body.PeakImpactMass * body.PeakImpactSpeed * body.PeakImpactSpeed >= work;
                if (!hit && part.Over < StepsOver) continue;
                (parting ??= new List<(SceneBody, Breakable, SolidSection, SolidSection.Load, double, bool)>()).Add((body, part, worst.At, worst.Load, work, hit));
            }

            if (parting == null) return;
            if (parting.Any(p => p.Knock))
            {
                // the blow was worked out on a part that held: it comes again, less what the break takes, on the pieces
                Scene.TakeBack(parting.Where(p => p.Knock).Select(p => p.Body), _breakContacts);
                foreach (var p in parting.Where(p => p.Knock))
                {
                    var blow = _breakContacts.Where(c => ReferenceEquals(c.A, p.Body) && ReferenceEquals(c.B, p.Body.PeakImpactWith) || ReferenceEquals(c.B, p.Body) && ReferenceEquals(c.A, p.Body.PeakImpactWith))
                        .OrderByDescending(c => c.NormalForce).Cast<ContactSample?>().FirstOrDefault();
                    if (blow is { } b) Scene.Spend(p.Body, b, p.Work);
                }
            }

            foreach (var (body, part, at, load, work, hit) in parting) Part(body, part, at, load, work, hit);
        }

        /// <summary>
        /// The section nearest to parting under this step's loads. A knock's push lasts some tens of microseconds, not the step: its
        /// peak is looked at beside the step's mean, which is what stays (<c>Stays</c>: the mean alone is past the strength).
        /// </summary>
        private (SolidSection At, SolidSection.Load Load, bool Stays)? WorstSection(SceneBody body, Breakable part, double knock)
        {
            _breakLoads.Clear();
            BodyLoads.On(Scene, body, _breakContacts, _breakLoads);
            var local = new List<(Vec3 Point, Vec3 Force, Vec3 Torque)>(_breakLoads.Count);
            var gravity = body.Orientation.InverseRotate(Scene.Gravity);
            double met = 0;
            foreach (var l in _breakLoads)
                if (l.Source == LoadSource.Contact && ReferenceEquals(l.By, body.PeakImpactWith)) met += l.Force.Length;

            (SolidSection, SolidSection.Load)? Look(double scale)
            {
                local.Clear();
                var force = Vec3.Zero;
                var torque = Vec3.Zero;
                foreach (var l in _breakLoads)
                {
                    double s = l.Source == LoadSource.Contact && ReferenceEquals(l.By, body.PeakImpactWith) ? scale : 1;
                    var p = body.Orientation.InverseRotate(l.Point - body.Position);
                    var f = body.Orientation.InverseRotate(l.Force) * s;
                    var t = body.Orientation.InverseRotate(l.Torque) * s;
                    if (l.Joint is { Kind: JointKind.Fixed } fixing)
                    {
                        // the same force and moment, where the two parts are held together
                        var held = HeldAt(fixing, body);
                        t += (p - held).Cross(f);
                        p = held;
                    }

                    local.Add((p, f, t));
                    force += f;
                    torque += p.Cross(f) + t;
                }

                // how these loads alone move it: the balance then closes in every section, whatever the air does besides
                var spin = body.Orientation.InverseRotate(body.AngularVelocity);
                var inertia = Mat3.RotatedDiagonal(body.PrincipalAxes, body.Inertia);
                var spinning = inertia.Inverse() * (torque - spin.Cross(inertia * spin));
                return part.Sections.Worst(local, force / body.Mass + gravity, spin, spinning, gravity, part.Material);
            }

            var stays = Look(1);
            if (stays is { } s0 && s0.Item2.Used >= 1) return (s0.Item1, s0.Item2, true);
            if (!(knock > met) || !(met > 0)) return stays is { } s1 ? (s1.Item1, s1.Item2, false) : null;
            return Look(knock / met) is { } peak ? (peak.Item1, peak.Item2, false) : null;
        }

        /// <summary>
        /// Where a fixed joint holds a body, in the body's frame. Its anchor may be anywhere (halfway between the two middles when none
        /// was given): for how they move it makes no difference, for what goes through them it does. Where the two lie against each
        /// other, the anchor if it is there.
        /// </summary>
        private static Vec3 HeldAt(SceneJoint j, SceneBody body)
        {
            bool parent = ReferenceEquals(j.ParentBody, body);
            var anchor = parent ? j.AnchorP : j.AnchorC;
            if ((parent ? j.ChildBody : j.ParentBody) is not { } other || other.EffectiveShape is not { } its || body.EffectiveShape is not { } own) return anchor;
            var (lo, hi) = AssemblyDrag.LocalBounds(own);
            var (a, b) = AssemblyDrag.LocalBounds(its);
            Vec3 least = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), most = -least;
            for (int k = 0; k < 8; k++)
            {
                var p = body.Orientation.InverseRotate(other.Position + other.Orientation.Rotate(new Vec3((k & 1) == 0 ? a.X : b.X, (k & 2) == 0 ? a.Y : b.Y, (k & 4) == 0 ? a.Z : b.Z)) - body.Position);
                least = new Vec3(Math.Min(least.X, p.X), Math.Min(least.Y, p.Y), Math.Min(least.Z, p.Z));
                most = new Vec3(Math.Max(most.X, p.X), Math.Max(most.Y, p.Y), Math.Max(most.Z, p.Z));
            }

            // along each axis: the middle of what both span, or the side of this one that faces the other
            const double near = 1e-3;
            static double Axis(double at, double lo, double hi, double from, double to)
            {
                double l = Math.Max(lo, from), h = Math.Min(hi, to);
                if (at >= Math.Min(l, h) - near && at <= Math.Max(l, h) + near) return Math.Max(lo, Math.Min(hi, at));
                return Math.Max(lo, Math.Min(hi, (l + h) / 2));
            }

            return new Vec3(Axis(anchor.X, lo.X, hi.X, least.X, most.X), Axis(anchor.Y, lo.Y, hi.Y, least.Y, most.Y), Axis(anchor.Z, lo.Z, hi.Z, least.Z, most.Z));
        }

        /// <summary>A body as a solid that can break: a plain part of a known material, rigid and free; null for anything else.</summary>
        private Breakable? BreakableOf(SceneBody body)
        {
            if (body.IsStatic || !body.Collides || ItemOfBody(body) is not { } it || it.Flex != null || it.Pieces != null || it.Walls != null || it.Rotor != null || it.StandIn) return null;
            var o = it.Object;
            if (o.Kind is not (WorldObjectKind.Body or WorldObjectKind.Model) || WorldBuilding.IsProp(o) || _props.Any(p => p.It == it) || IsLiquid(o) || IsWing(o) || o.Shape == DriveParts.Shape || it.Body.Sheet != null) return null;
            if (!Analysis.Fem.StructuralMaterial.IsKnown(o.Material)) return null;
            var m = Analysis.Fem.StructuralMaterial.For(o.Material);
            if (!(m.Ultimate > 0)) return null;
            MeshModel? mesh = null;
            if (_broken.TryGetValue(o.Id, out var pieces)) mesh = pieces.FirstOrDefault(p => ReferenceEquals(p.Body, body))?.Mesh;
            mesh ??= SolidMeshOf(it, body);
            if (mesh == null || SolidSections.Of(mesh, body.PrincipalAxes, body.Mass) is not { } sections) return null;
            return new Breakable { Item = it, Mesh = mesh, Sections = sections, Material = new PartingStrength(m.Ultimate, m.Elongation, m.E, m.FractureToughness) };
        }

        private Item? ItemOfBody(SceneBody body)
        {
            string? id = IdOfBody(body);
            return id != null && _items.TryGetValue(id, out var it) ? it : null;
        }

        /// <summary>A whole part's closed mesh in its body's frame: its own when it has one, else its shape's.</summary>
        private static MeshModel? SolidMeshOf(Item it, SceneBody body)
        {
            if (it.Object.Mesh != null)
            {
                try
                {
                    var own = Automation.VisualMeshes.Centred(MeshModel.FromEmbedded(it.Object.Mesh));
                    if (own != null && own.AnalyzeTopology().IsClosed)
                    {
                        var m = new MeshModel();
                        var turn = it.ShapeTurn.Conjugate;
                        foreach (var v in own.Vertices) m.Vertices.Add(turn.Rotate(v - it.Centre));
                        m.Indices.AddRange(own.Indices);
                        return m;
                    }
                }
                catch (Exception ex) when (ex is FormatException || ex is System.IO.InvalidDataException)
                {
                }
            }

            return body.Pieces is { Length: > 0 } || body.EffectiveShape is not { } shape ? null : MeshOf(shape);
        }

        /// <summary>A box's, a cylinder's or a convex hull's faces as a closed mesh; null for the others.</summary>
        internal static MeshModel? MeshOf(CollisionShape s)
        {
            var m = new MeshModel();
            void Fan(IReadOnlyList<Vec3> ring)
            {
                int k = m.Vertices.Count;
                m.Vertices.AddRange(ring);
                for (int i = 1; i + 1 < ring.Count; i++) m.Indices.AddRange(new[] { k, k + i, k + i + 1 });
            }

            if (s.Kind == ShapeKind.Cylinder)
            {
                const int n = 48;
                // as much of it as the round one has: a polygon's own area is 0.3 % short
                double r = s.Radius * Math.Sqrt(2 * Math.PI / n / Math.Sin(2 * Math.PI / n));
                var up = s.LocalCentre + Vec3.UnitZ * s.HalfHeight;
                var down = s.LocalCentre - Vec3.UnitZ * s.HalfHeight;
                var rim = Enumerable.Range(0, n).Select(i => new Vec3(r * Math.Cos(2 * Math.PI * i / n), r * Math.Sin(2 * Math.PI * i / n), 0)).ToArray();
                Fan(rim.Select(p => up + p).ToArray());
                Fan(Enumerable.Reverse(rim).Select(p => down + p).ToArray());
                for (int i = 0; i < n; i++) Fan(new[] { down + rim[i], down + rim[(i + 1) % n], up + rim[(i + 1) % n], up + rim[i] });
                return m;
            }

            if (s.Kind is not (ShapeKind.Box or ShapeKind.ConvexHull) || s.Planes.Length < 4) return null;
            double near = 1e-4 * s.BoundingRadius + 1e-7;
            var done = new List<Vec3>();
            foreach (var plane in s.Planes)
            {
                var n = plane.Normal.Normalized();
                if (done.Any(d => d.Dot(n) > 1 - 1e-9)) continue;   // the same face again, as another of its triangles
                var ring = s.Vertices.Where(v => Math.Abs(plane.Distance(v)) < near).ToList();
                if (ring.Count < 3) continue;
                done.Add(n);
                var c = ring.Aggregate(Vec3.Zero, (a, b) => a + b) / ring.Count;
                var e1 = (ring[0] - c).Normalized();
                var e2 = n.Cross(e1);
                Fan(ring.OrderBy(v => Math.Atan2((v - c).Dot(e2), (v - c).Dot(e1))).ToArray());
            }

            return m;
        }

        /// <summary>The solid on each side of a plane, each closed on it, and each in as many pieces as it falls into.</summary>
        internal static List<MeshModel> CutApart(MeshModel mesh, Vec3 point, Vec3 normal)
        {
            const double mm = 1000;
            var whole = PolyMesh.FromMeshModel(mesh, mm, 1e-4);
            var list = new List<MeshModel>();
            foreach (var side in new[] { BisectMode.ClearPositive, BisectMode.ClearNegative })
            {
                var half = whole.Clone();
                MeshCut.Bisect(half, point * mm, normal, null, side, true);

                // faces that share a corner are one piece
                var root = Enumerable.Range(0, half.Vertices.Count).ToArray();
                int Root(int i)
                {
                    while (root[i] != i) i = root[i] = root[root[i]];
                    return i;
                }

                foreach (var f in half.Faces)
                    for (int i = 1; i < f.Length; i++) root[Root(f[i])] = Root(f[0]);
                foreach (var part in half.Faces.GroupBy(f => Root(f[0])))
                {
                    var one = new PolyMesh();
                    var index = new Dictionary<int, int>();
                    foreach (var f in part)
                        one.Faces.Add(f.Select(v =>
                        {
                            if (!index.TryGetValue(v, out int k)) index[v] = k = one.AddVertex(half.Vertices[v]);
                            return k;
                        }).ToArray());
                    list.Add(one.ToMeshModel(1 / mm));
                }
            }

            return list;
        }

        /// <summary>A part cut across a plane (its body's frame) as a break would, whatever goes through it; false when it cannot break there.</summary>
        internal bool BreakApart(SceneBody body, Vec3 at, Vec3 normal)
        {
            if (BreakableOf(body) is not { } part) return false;
            int before = _breaks.Count;
            Part(body, part, new SolidSection { Centre = at, Normal = normal }, default, 0, false);
            return _breaks.Count > before;
        }

        /// <summary>A part in two (or as many as the cut leaves): its own body goes on as the piece most of what holds it is on.</summary>
        private void Part(SceneBody body, Breakable part, SolidSection at, SolidSection.Load load, double work, bool knock)
        {
            var it = part.Item;
            var meshes = CutApart(part.Mesh, at.Centre, at.Normal);
            var made = new List<(MeshModel Mesh, MassProperties Mass)>();
            double volume = 0;
            foreach (var m in meshes)
            {
                var mp = MassProperties.FromMesh(m, 1);   // of unit density: its volume
                if (!(mp.Mass > 1e-12)) continue;
                volume += mp.Mass;
                made.Add((m, mp));
            }

            if (made.Count < 2) return;   // nothing came off (a cut along a face)

            // each piece as its own body, at the speed the part had at its middle
            double density = body.Mass / volume;
            var pieces = new List<SceneBody>();
            for (int i = 0; i < made.Count; i++)
            {
                var b = SceneBody.FromMesh(body.Id, made[i].Mesh, null, made[i].Mass.Mass * density, body.Material, default, 64, concave: true);
                var centre = b.ModelOffset;
                b.Orientation = body.Orientation;
                b.Position = body.Position + body.Orientation.Rotate(centre);
                b.Velocity = body.Velocity + body.AngularVelocity.Cross(b.Position - body.Position);
                b.AngularVelocity = body.AngularVelocity;
                pieces.Add(b);
                for (int v = 0; v < made[i].Mesh.Vertices.Count; v++) made[i].Mesh.Vertices[v] -= centre;   // in its own frame
            }

            // what holds the part: each joint, rope and plug on the piece its point lies in
            int PieceAt(Vec3 local)
            {
                int best = 0;
                double least = double.PositiveInfinity;
                for (int i = 0; i < pieces.Count; i++)
                {
                    double d = Apart(pieces[i], local - pieces[i].ModelOffset);
                    if (d < least) (best, least) = (i, d);
                }

                return best;
            }

            int PieceOf(SceneJoint j, bool parent) => PieceAt(j.Kind == JointKind.Fixed ? HeldAt(j, body) : parent ? j.AnchorP : j.AnchorC);
            var holds = new int[pieces.Count];
            foreach (var j in Scene.Joints)
            {
                if (ReferenceEquals(j.ParentBody, body)) holds[PieceOf(j, true)]++;
                if (ReferenceEquals(j.ChildBody, body)) holds[PieceOf(j, false)]++;
            }

            int main = Enumerable.Range(0, pieces.Count).OrderByDescending(i => holds[i]).ThenByDescending(i => pieces[i].Mass).First();
            var where = body.Position + body.Orientation.Rotate(at.Centre);
            var normal = body.Orientation.Rotate(at.Normal);
            var keep = pieces[main];
            foreach (var j in Scene.Joints)
            {
                if (ReferenceEquals(j.ParentBody, body)) j.Rebind(true, PieceOf(j, true) is var p && p == main ? body : pieces[p], pieces[p].ModelOffset);
                if (ReferenceEquals(j.ChildBody, body)) j.Rebind(false, PieceOf(j, false) is var c && c == main ? body : pieces[c], pieces[c].ModelOffset);
            }

            foreach (var t in Scene.Tethers)
            {
                if (ReferenceEquals(t.A, body)) (t.A, t.LocalA) = PieceAt(t.LocalA) is var p && p == main ? (body, t.LocalA - keep.ModelOffset) : (pieces[p], t.LocalA - pieces[p].ModelOffset);
                if (ReferenceEquals(t.B, body)) (t.B, t.LocalB) = PieceAt(t.LocalB) is var p && p == main ? (body, t.LocalB - keep.ModelOffset) : (pieces[p], t.LocalB - pieces[p].ModelOffset);
            }

            foreach (var cable in _cables)
                foreach (var end in new[] { cable.Rope.A, cable.Rope.B })
                    if (ReferenceEquals(end.Body, body)) (end.Body, end.Local) = PieceAt(end.Local) is var p && p == main ? (body, end.Local - keep.ModelOffset) : (pieces[p], end.Local - pieces[p].ModelOffset);

            LoadsOnPieces(it, body, PieceAt, Enumerable.Range(0, pieces.Count).Select(i => i == main ? body : pieces[i]).ToList(), i => pieces[i].ModelOffset);   // [yuk-cizelgesi]

            // the part's own body becomes the piece it goes on as, where that stands: everything that knows it by its body still does
            body.Become(keep);
            _breakables.Remove(body);
            if (!_broken.TryGetValue(it.Object.Id, out var list)) _broken[it.Object.Id] = list = new List<BrokenPiece>();
            list.RemoveAll(x => ReferenceEquals(x.Body, body));
            for (int i = 0; i < pieces.Count; i++)
            {
                var b = i == main ? body : pieces[i];
                list.Add(new BrokenPiece { Body = b, Mesh = made[i].Mesh });
                if (i == main) continue;
                b.Tag = body.Tag;
                b.CollisionLayer = body.CollisionLayer;
                b.LinearDrag = body.LinearDrag;
                b.AngularDrag = body.AngularDrag;
                Scene.AddBody(b);
                (it.Broken ??= new List<SceneBody>()).Add(b);
            }

            var order = new[] { main }.Concat(Enumerable.Range(0, pieces.Count).Where(i => i != main)).ToList();
            Settle(it, body, order.Select(i => i == main ? body : pieces[i]).ToList(), order.Select(i => pieces[i].ModelOffset).ToList());   // [kirilma-sonuclari] Sandbox/WorldPhysics.Pieces.cs
            foreach (var x in list) Scene.Wake(x.Body);
            foreach (var l in _breakLoads)
                if (l.By is { IsStatic: false } other) Scene.Wake(other);
            var broke = new PartBreak
            {
                ObjectId = it.Object.Id, Time = Scene.Time, Point = where, Normal = normal, Area = at.Area, Stress = load.Tension, Used = load.Used, Energy = work, Knock = knock, Pieces = list.Count
            };
            _breaks.Add(broke);
            // the part's first break is its failure; the ones after it are its pieces'
            string Say(System.Globalization.CultureInfo culture, string form) => string.Format(culture, form, it.Object.Name, at.Area * 1e6, load.Tension / 1e6, list.Count);
            bool again = list.Count > pieces.Count;
            Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, again ? PhysicsEventKind.Information : PhysicsEventKind.BodyBroken, EventCodes.PartBroken,
                Say(Formats.TextCulture.Turkish, again ? "{0} {3} parça: {1:0.#} mm² kesitte {2:0.#} MPa" : "{0} kırıldı: {1:0.#} mm² kesitte {2:0.#} MPa"),
                Say(System.Globalization.CultureInfo.InvariantCulture, again ? "{0} in {3} pieces: {2:0.#} MPa across {1:0.#} mm²" : "{0} broke: {2:0.#} MPa across {1:0.#} mm²"), load.Tension, !again));
        }

        /// <summary>How far a point (a body's frame) is outside its convex hull; negative inside.</summary>
        private static double Apart(SceneBody b, Vec3 p)
        {
            if (b.Shape is not { } s) return p.Length;
            double most = double.NegativeInfinity;
            foreach (var plane in s.Planes) most = Math.Max(most, plane.Distance(p) / Math.Max(1e-12, plane.Normal.Length));
            return most;
        }
    }
}
