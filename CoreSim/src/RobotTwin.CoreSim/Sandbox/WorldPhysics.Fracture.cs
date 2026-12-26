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
    /// (Mechanics/SectionStrength.cs), and the material says whether the section holds. Under a blow the part bends as fast as it can and no
    /// faster (Sandbox/WorldPhysics.Struck.cs), and the blow also has to bring the energy the break takes.
    /// The mesh is cut there and closed; each piece has its mass, inertia and shape from its own mesh and the speed the part had at
    /// its middle, so momentum and angular momentum stay as they were; what hung on the part hangs on the piece it is on. A piece can
    /// break again.
    /// <para>
    /// [canli-hasar] It also parts where a load that comes and goes has worn it out (Sandbox/WorldPhysics.Fatigue.cs), bears less
    /// the warmer it is, and flies apart when it spins faster than it can hold itself.
    /// </para>
    /// <para>
    /// Limits: no bend stays, the swings of two blows in turn are not added up, the sections stand across the part's three principal
    /// axes, and a sharp corner's rise of stress is not in a section's nominal stress.
    /// </para>
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>One piece of a broken part: its body, and its mesh in that body's frame (the origin its centre of mass).</summary>
        public sealed class BrokenPiece
        {
            public SceneBody Body { get; internal set; } = null!;
            public MeshModel Mesh { get; internal set; } = null!;

            /// <summary>[parca-kopma] The electronic part it is, by its designator, that came off its board; null for a piece of the thing itself.</summary>
            public string? Part { get; internal set; }

            /// <summary>[parca-gerilme] Its number among the run's pieces: it keeps it while it stays one.</summary>
            public int Number { get; internal set; }

            /// <summary>[canli-hasar] As it is drawn: curved where a bend parted, and without the lengths its bends curve now.</summary>
            public MeshModel Shown
            {
                get => _shown ?? Base;
                internal set => _shown = value;
            }

            internal MeshModel Base
            {
                get
                {
                    lock (_drawn)
                    {
                        if (_drawing != null)
                        {
                            if (_drawing.Value[_place] is { } made) (_base = made).InWhole = Mesh.InWhole;
                            _drawing = null;
                        }

                        return _base ?? Mesh;
                    }
                }
                set
                {
                    lock (_drawn) (_base, _drawing) = (value, null);
                }
            }

            private MeshModel? _shown, _base;
            private readonly object _drawn = new object();
            private Lazy<MeshModel?[]>? _drawing;
            private int _place;

            /// <summary>[kirik-yuzey] Its broken surface is made when it is first asked for: one of those a break left.</summary>
            internal void Draw(Lazy<MeshModel?[]> all, int place) => (_drawing, _place) = (all, place);

            /// <summary>[kirik-yuzey] As it can be drawn now: while a view that does not wait (<see cref="WorldPhysics.DrawsBreaksAhead"/>) has its surface made, as the plain cut.</summary>
            internal MeshModel Now(bool ahead) => _shown ?? (ahead && _drawing is { IsValueCreated: false } ? Mesh : Base);

            /// <summary>Where its middle stood in the whole part, for what it is and, once made, for how it is drawn.</summary>
            internal void Stood(Vec3 at)
            {
                Mesh.InWhole = at;
                lock (_drawn)
                    if (_base != null) _base.InWhole = at;
            }
        }

        /// <summary>A break: when, where (world), across what, and what it took.</summary>
        public sealed class PartBreak
        {
            public string ObjectId { get; internal set; } = string.Empty;

            /// <summary>[parca-kopma] The electronic part that came off this board, by its designator; null where the thing itself broke.</summary>
            public string? Part { get; internal set; }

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

            /// <summary>[canli-hasar] It was worn out: the load cycles it took; 0 when one load parted it.</summary>
            public double Cycles { get; internal set; }

            /// <summary>[katman-dayanimi] It came apart between two layers, or along its fibres; none where the material itself broke.</summary>
            public Analysis.Fem.MaterialGrain Along { get; internal set; }

            public int Pieces { get; internal set; }
        }

        private sealed class Breakable
        {
            public Item Item = null!;
            public MeshModel Mesh = null!;
            public SolidSections Sections = null!;
            public PartingStrength Material;
            public Analysis.Fem.StructuralMaterial Solid = null!;
            public double Mass;
            public IReadOnlyList<MassProperties>? Riders;   // [kart-agirlik] a board's parts, in its body's frame
            public double Over;   // how long in a row a load that stays has been past its strength (s)
            public double Warm = 1, Soft = 1, Since;   // [canli-hasar] its strength now over its cold one, its yield's, and when it was first loaded (s)
            public PartFatigue? Wear;
            public double OverWas, FlowsWas;   // [kirik-zaman] both as the step began, for one that is lived again
            private double _looked;

            /// <summary>[ayri-vurus] What stays, stays in every step: a part nothing touched since is not still under the load it had then (three taps in flight were one that stayed).</summary>
            public void InARow(PhysicsScene scene)
            {
                if (scene.Time - _looked > 1.01 * scene.StepTime) Over = Flows = 0;
                _looked = scene.Time;
            }

            public double Flows;   // how long in a row a load that stays has made a section flow (s)
            public bool Bends => !Material.Brittle && Solid.Yield < Solid.Ultimate && Solid.Yield < 0.1 * Solid.E;   // (a rubber stretches and comes back)
            public double Floor;   // the stress that wears it at all (Pa)
            public bool Wears => !double.IsInfinity(Floor);

            /// <summary>[katman-dayanimi] The least stress that makes it give any way (Pa): it flows, parts, or comes apart along its layers or its grain.</summary>
            public double Gives => Math.Min(Bends ? Solid.Yield * Soft : Material.Ultimate, Material.Least) * _left;

            /// <summary>[katman-dayanimi] The section it parts across: the one that gave, or the weak plane through its middle.</summary>
            public SolidSection Across(SolidSection at, in SolidSection.Load load) =>
                load.Split && Math.Abs(load.Splits.Dot(at.Normal)) < 0.9999 && SolidSections.At(Mesh, load.Splits, load.Splits.Dot(at.Centre), Density) is { } split ? Cracked(split) : at;

            /// <summary>[yarim-catlak] A plane cut anew, with the cracks that run in it.</summary>
            private SolidSection Cracked(SolidSection plane)
            {
                var there = _aslant.Where(c => Math.Abs(c.Normal.Dot(plane.Normal)) > 0.998 && Math.Abs((c.At.Centre - plane.Centre).Dot(c.Normal)) < c.Near).Select(c => c.Crack).ToArray();
                if (there.Length > 0) plane.Cracks = there;
                return plane;
            }

            private readonly List<StoppedCrack> _aslant = new List<StoppedCrack>();

            /// <summary>The part in slices along an axis ([kirilma-salinim]); null where it has no such length.</summary>
            public SectionChain? Along(Vec3 axis, int count, IReadOnlyList<Vec3>? at)
            {
                if (at != null) return Marked(SectionChain.Of(Mesh, axis, Mass, Density, count, at, Riders));
                foreach (var (known, chain) in _rough)
                    if ((known - axis).LengthSquared < 1e-18) return chain;
                var made = Marked(SectionChain.Of(Mesh, axis, Mass, Density, count, null, Riders));
                _rough.Add((axis, made));
                return made;
            }

            /// <summary>
            /// [canli-hasar] Its sections, and those where something presses on it between them: a bar over two stands pushed at its middle
            /// bends most there, and the nearest of its own sections may carry a twelfth less.
            /// </summary>
            public IEnumerable<SolidSection> SectionsUnder(IReadOnlyList<(Vec3 Point, Vec3 Force, Vec3 Torque)> loads)
            {
                foreach (var s in _cracked) yield return s;
                foreach (var s in Sections.Sections) yield return s;
                _spans ??= Sections.Sections.GroupBy(s => s.Normal).Select(g => (g.Key, g.Min(s => s.Centre.Dot(g.Key)), g.Max(s => s.Centre.Dot(g.Key)))).ToList();
                for (int a = 0; a < _spans.Count; a++)
                {
                    var (axis, first, last) = _spans[a];
                    double step = (last - first) / 360;
                    if (!(step > 0)) continue;
                    foreach (var (point, _, _) in loads)
                    {
                        int at = (int)Math.Round((point.Dot(axis) - first) / step);
                        if (at <= 0 || at >= 360 || at % 24 == 0) continue;   // (its own sections stand every twenty-fourth)
                        if (!_under.TryGetValue((a, at), out var s)) _under[(a, at)] = s = SolidSections.At(Mesh, axis, first + at * step, Density)?.With(Riders);
                        if (s != null) yield return s;
                    }
                }
            }

            /// <summary>[yarim-catlak] The cracks that stopped in it, each in its own section and in the slice of a chain nearest to it.</summary>
            public void Crack(IReadOnlyList<StoppedCrack> own)
            {
                _rough.Clear();
                _cracked.Clear();
                _aslant.Clear();
                _left = 1;
                foreach (var c in own)
                {
                    if (c.Aslant)
                    {
                        _aslant.Add(c);
                        continue;
                    }

                    c.At = (SolidSections.At(Mesh, c.At.Normal, c.At.Normal.Dot(c.At.Centre), Density) ?? c.At).With(Riders);
                    c.At.Cracks = own.Where(x => Same(x.At, c.At)).Select(x => x.Crack).ToArray();
                    _cracked.Add(c.At);
                }

                if (Material.Weak is { } weak) Material = Material.With(weak.With(_aslant.Count > 0 ? _aslant.Select(c => (c.Normal, c.Holds)).ToArray() : null));
                foreach (var c in own)
                    if (!c.Aslant) _left = Math.Min(_left, 1 / (Material.Least * c.Crack.Most));
            }

            private static bool Same(SolidSection a, SolidSection b) => Math.Abs(a.Normal.Dot(b.Normal)) > 0.9999 && Math.Abs((a.Centre - b.Centre).Dot(a.Normal)) < 1e-6;

            private SectionChain? Marked(SectionChain? chain)
            {
                if (chain == null) return null;
                foreach (var at in _cracked)
                {
                    if (Math.Abs(at.Normal.Dot(chain.Axis)) < 0.999) continue;
                    var near = chain.Sections.OrderBy(s => Math.Abs((s.Centre - at.Centre).Dot(chain.Axis))).First();
                    near.Cracks = near.Cracks == null ? at.Cracks : near.Cracks.Concat(at.Cracks!).Distinct().ToArray();
                }

                return chain;
            }

            private readonly List<SolidSection> _cracked = new List<SolidSection>();
            private double _left = 1;

            /// <summary>[yarim-catlak] What parting a section takes: less where a crack is part of the way through.</summary>
            public double Work(SolidSection at, bool split) => at.Work(Material, split) * Math.Max(0.02, 1 - (at.Cracks?.Where(c => !c.Split || split).Sum(c => c.Share) ?? 0));

            /// <summary>How far it reaches along a way (m).</summary>
            public double Span(Vec3 axis)
            {
                double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                foreach (var v in Mesh.Vertices) (lo, hi) = (Math.Min(lo, v.Dot(axis)), Math.Max(hi, v.Dot(axis)));
                return hi - lo;
            }

            private List<(Vec3 Axis, double First, double Last)>? _spans;
            private readonly Dictionary<(int, int), SolidSection?> _under = new Dictionary<(int, int), SolidSection?>();
            private readonly List<(Vec3 Axis, SectionChain? Chain)> _rough = new List<(Vec3, SectionChain?)>();
            private double _density;

            private double Density => _density > 0 ? _density : _density = (Mass - (Riders?.Sum(r => r.Mass) ?? 0)) / MassProperties.FromMesh(Mesh, 1).Mass;
        }

        /// <summary>[kirilma-salinim] A part a blow has doomed: it goes on bending until then.</summary>
        private sealed class Doomed
        {
            public SceneBody Body = null!;
            public Breakable Part = null!;
            public double Time, Work;
            public SolidSection At = null!;
            public SolidSection.Load Load;
        }

        private readonly List<Doomed> _doomed = new List<Doomed>();

        /// <summary>How long in a row a load that stays has to be past a section's strength (s): one step's push may be the solver's, and a few of a fine step a blow's still ringing in the part.</summary>
        private const double Stays = 2.5e-3;

        /// <summary>Whether a load has been there so long, and for three steps at least.</summary>
        private bool HasStayed(double time) => time >= Math.Max(Stays, 2.5 * Scene.StepTime);

        /// <summary>How many pieces a part falls into at most, and the least of it one still divides at: a heavy blow on thin glass doubled them every two thousandths of a second, 433 in a twentieth.</summary>
        private const int MostFragments = 48;

        private const double LeastFragment = 1 / 200.0;

        private bool _fracture;
        private int _pieces;
        private readonly Dictionary<SceneBody, Breakable?> _breakables = new Dictionary<SceneBody, Breakable?>();   // null: cannot break
        private readonly Dictionary<string, List<BrokenPiece>> _broken = new Dictionary<string, List<BrokenPiece>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<PartBreak> _breaks = new List<PartBreak>();
        private readonly Dictionary<string, (CollisionShape Shape, double Mass, Vec3 Centre)> _wholes = new Dictionary<string, (CollisionShape, double, Vec3)>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ContactSample> _breakContacts = new List<ContactSample>();
        private readonly Dictionary<SceneBody, (double Force, double Torque)> _breakLoad = new Dictionary<SceneBody, (double, double)>();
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

        /// <summary>[kirilma-render] What a broken object was before its first break: its body's shape, its mass and its middle in the object's frame; null for a whole one.</summary>
        internal (CollisionShape Shape, double Mass, Vec3 Centre)? WholeOf(string objectId) => _wholes.TryGetValue(objectId, out var was) ? was : ((CollisionShape, double, Vec3)?)null;

        /// <summary>A broken object's pieces in the frame it is drawn in: each one's mesh, where its middle is and how it is turned; null for a whole one.</summary>
        public List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? PiecesLocal(string objectId)
        {
            if (!_broken.TryGetValue(objectId, out var list) || PoseOf(objectId) is not { } pose) return null;
            var back = pose.Orientation.Conjugate;
            return PiecesShown(objectId)!.Select(p => (p.Item1, back.Rotate(p.Item2 - pose.Position), (back * p.Item3).Normalized())).ToList();
        }

        /// <summary>[kirilma-sonuclari] How warm a solid of a part is (°C): a broken part's pieces each their own, its heat over its capacity.</summary>
        public double PieceTemperature(SceneBody body) => _thermalByBody.TryGetValue(body, out var n) ? n.Field?.Mean() ?? n.T : _ambient;

        /// <summary>[kirik-zaman] How many times over one step is lived again at most: a blow parts at least one part each time, and a part has so many pieces.</summary>
        private const int MostAgain = 64;

        private HashSet<SceneBody>? _lives;   // who goes through the step again, while the parts among them are parted

        /// <summary>After the bodies' step: the parts whose loads may be past their strength looked at, and what a blow parts struck again on its pieces, until the step has gone by for all.</summary>
        private void StepFracture()
        {
            bool springs = AnySlender();   // [esneme-sekme] Sandbox/WorldPhysics.SpringBack.cs
            if (!_fracture && !springs) return;
            if (_fracture && _bends.Count > 0) StepBends();   // [canli-hasar] Sandbox/WorldPhysics.Bending.cs
            var again = LookForBreaks(springs, null);
            for (int k = 0; again != null; k++)
            {
                HoldAgain(again);   // [kirik-firlatma] Sandbox/WorldPhysics.TimedLoads.cs
                Scene.StepAgain(again);   // [kirik-zaman] Mechanics/PhysicsScene.Again.cs
                again = k < MostAgain ? LookForBreaks(springs, again) : null;
            }

            HoldBack();   // [parca-kopma] (once no part of the step is taken back any more) Sandbox/WorldPhysics.Mounts.cs
        }

        /// <summary>
        /// The parts whose loads may be past their strength looked at, at most one break a part; of a step that was lived again those that lived it (<paramref name="only"/>).
        /// What a blow parted, and all it reached, is taken back to where the step began: they go through it again.
        /// </summary>
        private HashSet<SceneBody>? LookForBreaks(bool springs, HashSet<SceneBody>? only)
        {
            bool Looked(SceneBody? b) => only == null || b != null && only.Contains(b);
            _breakContacts.Clear();
            if (!LastStepContacts(_breakContacts)) return null;
            if (only != null) _breakContacts.RemoveAll(c => !Looked(c.A) && !Looked(c.B));

            // what pushes each part, all pushes added up whichever way they go (a vice's two jaws cancel in the sum)
            _breakLoad.Clear();
            _presses.Clear();
            void Note(SceneBody? b, double f, double t)
            {
                if (b == null || b.IsStatic || !(f > 0) && !(t > 0) || !Looked(b)) return;
                _breakLoad[b] = _breakLoad.TryGetValue(b, out var was) ? (was.Force + f, was.Torque + t) : (f, t);
            }

            foreach (var c in _breakContacts)
            {
                double f = c.ForceOnA.Length;
                Note(c.A, f, 0);
                Note(c.B, f, 0);
                _presses[Between(c)] = (_presses.TryGetValue(Between(c), out double was) ? was : 0) + c.NormalForce;
            }

            foreach (var j in Scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                double f = j.ReactionForce.Length, t = j.ReactionTorque.Length + (j.Kind == JointKind.Hinge ? Math.Abs(j.MotorTorque) : 0);
                Note(j.ChildBody, f, t);
                Note(j.ParentBody, f, t);
            }

            // [canli-hasar] what spins fast pulls at itself with nothing pushing it: no material here parts under 100 m/s
            foreach (var b in Scene.Bodies)
                if (!b.IsStatic && b.AngularVelocity.LengthSquared is > 100 and var fast && b.EffectiveShape?.BoundingRadius is { } r && fast * r * r > 900 && !_breakLoad.ContainsKey(b) && Looked(b)) _breakLoad[b] = (0, 0);

            bool struck = FindStruck();   // [kirilma-salinim]
            if (!_fracture) _breakLoad.Clear();   // (nothing parts; what strikes a slender part is thrown back all the same)
            List<(SceneBody Body, Breakable Part, SolidSection At, SolidSection.Load Load, double Work, bool Knock, bool Again)>? parting = null;
            List<(SceneBody Body, Breakable Part, BendPlan Plan, bool Again)>? bending = null;
            var torn = _fracture ? PartsTorn(struck, only) : null;   // [parca-kopma] Sandbox/WorldPhysics.Mounts.cs
            bool Loses(SceneBody b) => torn != null && torn.Exists(t => ReferenceEquals(t.Body, b));   // (a board that loses parts is looked at without them)
            bool Pressed(SceneBody b) => _breakContacts.Where((c, i) => _meetings[i].Force > 0 && (ReferenceEquals(c.A, b) || ReferenceEquals(c.B, b))).Any();
            for (int i = _doomed.Count - 1; i >= 0; i--)
            {
                var d = _doomed[i];
                if (d.Time > Scene.Time + 1e-12 || Loses(d.Body)) continue;
                _doomed.RemoveAt(i);
                if (_breakables.TryGetValue(d.Body, out var still) && ReferenceEquals(still, d.Part) && ItemOfBody(d.Body) != null)
                    (parting ??= new List<(SceneBody, Breakable, SolidSection, SolidSection.Load, double, bool, bool)>()).Add((d.Body, d.Part, d.At, d.Load, d.Work, true, false));
            }

            Breakable? Known(SceneBody body)
            {
                if (_breakables.TryGetValue(body, out var part)) return part;
                _breakables[body] = part = BreakableOf(body);
                if (part != null) part.Since = Scene.Time;
                return part;
            }

            // [darbe-hizi] a blow that reached several parts is followed on all of them at once: what each is asked below is known by then
            _blows.Clear();
            bool Flows(SceneBody b, Breakable part) => part.Bends && Pressed(b) && !JustBent(part.Item.Object.Id);
            if (struck && _breakLoad.Count > 1)
            {
                var asked = new List<(SceneBody Body, Breakable Part, int Group, bool Flows)>();
                foreach (var (body, (pushed, torque)) in _breakLoad)
                {
                    if (!_groups.TryGetValue(body, out int group) || Known(body) is not { } part || Loses(body) || parting?.Exists(p => ReferenceEquals(p.Body, body)) == true) continue;
                    double times = Math.Max(1, _struckGroups[group].Share) * MostAhead, force = pushed + body.Mass * body.AngularVelocity.LengthSquared * part.Sections.Reach;
                    if (part.Sections.Could(force * times, torque * times, part.Gives)) asked.Add((body, part, group, Flows(body, part)));
                }

                void Ask(SceneBody body, Breakable part, int group, bool flows)
                {
                    LoadsOn(body);
                    _blows[(body, flows, false)] = BlowOn(body, part, group, flows);
                }

                if (asked.Count > 1)
                {
                    foreach (var (body, part, group, flows) in asked) Ask(body, part, group, flows);
                    Follow(_blows.Values);
                    var bent = new HashSet<int>();   // (one blow opens one bend: the others of its group are asked whether they part)
                    foreach (var (body, part, group, flows) in asked)
                        if (flows && (bent.Contains(group) || _blows[(body, true, false)]?.First() is not { Pressed: true, Load: { Split: false } } || !bent.Add(group))) Ask(body, part, group, false);
                    Follow(_blows.Values);
                }
            }

            foreach (var (body, (pushed, torque)) in _breakLoad)
            {
                var part = Known(body);
                if (part == null || Loses(body) || parting != null && parting.Any(p => ReferenceEquals(p.Body, body))) continue;
                part.InARow(Scene);
                if (only == null) (part.OverWas, part.FlowsWas) = (part.Over, part.Flows);
                else (part.Over, part.Flows) = (part.OverWas, part.FlowsWas);
                int group = struck && _groups.TryGetValue(body, out int g) ? g : -1;
                double times = group >= 0 ? Math.Max(1, _struckGroups[group].Share) * MostAhead : 1;
                double warm = Warmed(body, part), force = pushed + body.Mass * body.AngularVelocity.LengthSquared * part.Sections.Reach;
                _breakLoads.Clear();

                // [canli-hasar] a load that comes and goes wears it, however far under its strength (a blow's own swings aside)
                if (only == null && group < 0 && part.Wears && (part.Wear != null || part.Sections.Could(force, torque, part.Floor * warm * (part.Material.Weak?.Least ?? 1))))
                {
                    LoadsOn(body);
                    if (Wears(body, part, LocalLoads(body)) is { } worn)
                    {
                        (parting ??= new List<(SceneBody, Breakable, SolidSection, SolidSection.Load, double, bool, bool)>()).Add((body, part, part.Across(worn.At, worn.Load), worn.Load, 0, false, false));
                        continue;
                    }
                }

                if (!part.Sections.Could(force * times, torque * times, part.Gives))
                {
                    part.Over = part.Flows = 0;
                    continue;
                }

                if (_breakLoads.Count == 0) LoadsOn(body);

                // (one blow opens one bend: what it makes flow takes it, and the rest of the part is under no more than that passes on)
                var first = part.Bends && group >= 0 && Flows(body, part) && bending?.Exists(b => b.Again && _groups[b.Body] == group) != true ? Struck(body, part, group, true) : null;

                // [katman-dayanimi] what comes apart between two layers does not bend first
                bool splits = first is { Load: { Split: true } } || part.Bends && group < 0 && part.Material.Weak != null && WorstSection(body, part) is { Load: { Split: true, Used: >= 1 } };

                // [canli-hasar] a ductile one flows before it parts: it bends and stays so
                if (part.Bends && !splits)
                {
                    var gives = first is { Pressed: true } at ? at.At : null;
                    bool hit = gives != null;
                    bool moment = false;
                    var plan = hit || group < 0 ? BendOf(body, part, LocalLoads(body), gives, out moment) : null;
                    part.Flows = plan != null && !hit ? part.Flows + Scene.StepTime : 0;
                    if (plan != null && (hit || HasStayed(part.Flows)))
                    {
                        (bending ??= new List<(SceneBody, Breakable, BendPlan, bool)>()).Add((body, part, plan, hit));
                        continue;
                    }

                    if (plan != null || moment) continue;   // a moment parts it only where it has bent as far as it can
                }

                // a load that stays has to be past a section's strength for some steps; a blow breaks it as it comes, if it brings the energy
                var stays = WorstSection(body, part);
                part.Over = stays is { } s && s.Load.Used >= 1 ? part.Over + Scene.StepTime : 0;
                if (HasStayed(part.Over) && stays is { } pressing && HeldShut(body, part, pressing.At, pressing.Load))   // [basinc-kapar]
                {
                    Drive(body, new Short(part, pressing.At, pressing.Load, Endless));
                    part.Over = 0;
                }
                else if (HasStayed(part.Over))
                    (parting ??= new List<(SceneBody, Breakable, SolidSection, SolidSection.Load, double, bool, bool)>()).Add((body, part, part.Across(stays!.Value.At, stays.Value.Load), stays.Value.Load, part.Work(part.Across(stays.Value.At, stays.Value.Load), stays.Value.Load.Split), false, false));
                else if (group >= 0 && Struck(body, part, group, false) is { } blow)
                {
                    if (part.Material.Brittle && !blow.Load.Split && Parted(body, part, group, blow, _blows.TryGetValue((body, false, false), out var followed) ? followed : null) is { } parted) blow = parted;
                    var gave = blow.At;
                    blow.At = part.Across(blow.At, blow.Load);
                    double work = part.Work(blow.At, blow.Load.Split), when = Scene.Time - Scene.StepTime + blow.When;
                    if (!(_struckGroups[group].Energy >= work))
                    {
                        if (part.Material.Brittle) TooWeak(body, part, group, gave, blow.Load, _blows.TryGetValue((body, false, false), out var hit) ? hit : null);   // [yarim-catlak]
                        continue;
                    }

                    _short.Remove(body);
                    bool own = Pressed(body);
                    if (when <= Scene.Time || blow.Pressed && own)
                        (parting ??= new List<(SceneBody, Breakable, SolidSection, SolidSection.Load, double, bool, bool)>()).Add((body, part, blow.At, blow.Load, work, true, blow.Pressed && own));
                    else if (_doomed.Find(d => ReferenceEquals(d.Body, body)) is not { } known) _doomed.Add(new Doomed { Body = body, Part = part, Time = when, Work = work, At = blow.At, Load = blow.Load });
                    else if (when < known.Time) (known.Time, known.Work, known.At, known.Load) = (when, work, blow.At, blow.Load);
                }
            }

            _blows.Clear();
            var thrown = struck && springs && parting == null && bending == null && torn == null ? ThrownBack(b => _doomed.Exists(d => ReferenceEquals(d.Body, b)) || _bends.Exists(x => ReferenceEquals(x.Near, b) || ReferenceEquals(x.Far, b))) : null;
            KeepCalm(struck, only);
            if (parting == null && bending == null && torn == null)
            {
                foreach (var t in thrown ?? new List<Throw>()) Scene.Fling(t.Body, t.Part, t.Moves, t.Turns, t.Held);
                DriveCracks(null);   // [yarim-catlak] Sandbox/WorldPhysics.HalfCracks.cs
                return null;
            }

            var again = (parting?.Where(p => p.Again).Select(p => p.Body) ?? Array.Empty<SceneBody>()).Concat(bending?.Where(p => p.Again).Select(p => p.Body) ?? Array.Empty<SceneBody>())
                .Concat(torn?.Where(t => t.Again).Select(t => t.Body) ?? Array.Empty<SceneBody>()).ToList();
            if (again.Count > 0)
            {
                // the blow was worked out on a part that held: it comes again, less what the break takes, on the pieces
                _lives = Scene.TakeBack(again, _breakContacts);
                var takes = (parting ??= new List<(SceneBody, Breakable, SolidSection, SolidSection.Load, double, bool, bool)>()).Where(p => p.Again).Select(p => (p.Body, p.Work)).ToList();
                foreach (var t in torn ?? new List<Torn>())   // [parca-kopma] (the parts struck; those that came off by their own inertia slow down after it)
                    if (t.Again && t.Off.Where(x => x.Struck).Sum(x => x.Part.On.Work) * Solder(t.Body) is > 0 and var work) takes.Add((t.Body, work));
                foreach (var p in takes)
                {
                    ContactSample? hardest = null;
                    for (int i = 0; i < _breakContacts.Count; i++)
                    {
                        var c = _breakContacts[i];
                        if (_meetings[i].Force > 0 && (ReferenceEquals(c.A, p.Body) || ReferenceEquals(c.B, p.Body)) && !(hardest is { } h && h.NormalForce >= c.NormalForce)) hardest = c;
                    }

                    if (hardest is { } at) Scene.Spend(p.Body, at, p.Work);
                }
            }

            foreach (var p in parting ?? new List<(SceneBody Body, Breakable, SolidSection, SolidSection.Load, double, bool, bool)>()) _short.Remove(p.Body);
            foreach (var p in bending ?? new List<(SceneBody Body, Breakable, BendPlan, bool)>()) _short.Remove(p.Body);
            DriveCracks(_lives);   // [yarim-catlak]
            foreach (var t in torn ?? new List<Torn>()) ComeOff(t);
            foreach (var (body, part, plan, blow) in bending ?? new List<(SceneBody, Breakable, BendPlan, bool)>())
            {
                LoadsOn(body);
                Bend(body, part, plan, blow);
            }

            foreach (var (body, part, at, load, work, hit, _) in parting ?? new List<(SceneBody, Breakable, SolidSection, SolidSection.Load, double, bool, bool)>())
            {
                LoadsOn(body);
                Part(body, part, at, load, work, hit);
            }

            var lives = _lives;
            _lives = null;
            return lives;
        }

        /// <summary>The section nearest to parting under this step's loads, as a rigid body's balance has them.</summary>
        private (SolidSection At, SolidSection.Load Load)? WorstSection(SceneBody body, Breakable part) =>
            Balance(body, part, LocalLoads(body), body.Orientation.InverseRotate(Scene.Gravity), part.Material);

        /// <summary>The loads found on a body in its own frame, a fixed joint's where the two parts are held together.</summary>
        private List<(Vec3 Point, Vec3 Force, Vec3 Torque)> LocalLoads(SceneBody body)
        {
            var local = new List<(Vec3 Point, Vec3 Force, Vec3 Torque)>(_breakLoads.Count);
            foreach (var l in _breakLoads)
            {
                var p = body.Orientation.InverseRotate(l.Point - body.Position);
                var f = body.Orientation.InverseRotate(l.Force);
                var t = body.Orientation.InverseRotate(l.Torque);
                if (l.Joint is { Kind: JointKind.Fixed } fixing)
                {
                    // the same force and moment, where the two parts are held together
                    var held = HeldAt(fixing, body);
                    t += (p - held).Cross(f);
                    p = held;
                }

                local.Add((p, f, t));
            }

            return local;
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
            bool board = o.Kind == WorldObjectKind.Board;
            if (!board && o.Kind is not (WorldObjectKind.Body or WorldObjectKind.Model) || WorldBuilding.IsProp(o) || _props.Any(p => p.It == it) || IsLiquid(o) || IsWing(o) || o.Shape == DriveParts.Shape || it.Body.Sheet != null) return null;
            string material = board ? "FR4" : o.Material;
            if (!Analysis.Fem.StructuralMaterial.IsKnown(material)) return null;
            var m = SolidOf(o, material);   // [katman-dayanimi] Sandbox/WorldPhysics.Grain.cs
            if (!(m.Ultimate > 0)) return null;
            MeshModel? mesh = null;
            if (_broken.TryGetValue(o.Id, out var pieces))
            {
                var own = pieces.Find(p => ReferenceEquals(p.Body, body));
                if (own?.Part != null || Fragments(pieces) >= MostFragments || body.OwnMass < LeastFragment * _wholes[o.Id].Mass) return null;
                mesh = own?.Mesh;
                m = m.OfPiece(body.OwnMass / _wholes[o.Id].Mass);   // [kucuk-parca] what broke, broke at its worst flaw
            }

            mesh ??= board ? LaminateOf(it) : SolidMeshOf(it, body);   // [kirilma-kart] a board is its laminate, not the box its parts fill
            // [kart-agirlik] (a board parts across its laminate, whichever way a heavy part on it turns its axes)
            var riders = board ? RidersOn(it, body) : null;
            if (mesh == null) return null;
            var weak = board ? null : WeakOf(it, m);
            if (SolidSections.Of(mesh, board ? MassProperties.FromMesh(mesh, 1).PrincipalAxes : body.PrincipalAxes, body.OwnMass, riders) is not { } sections) return null;
            var made = new Breakable { Item = it, Mesh = mesh, Riders = riders, Sections = sections, Material = new PartingStrength(m.Ultimate, m.Elongation, m.E, m.FractureToughness, weak, m.Crushes), Solid = m, Mass = body.Mass, Floor = PartFatigue.Least(m) };
            Attach(body, made);   // [yarim-catlak]
            return made;
        }

        /// <summary>[parca-kopma] How many pieces a thing itself is in: the parts that came off a board are none of it.</summary>
        private static int Fragments(List<BrokenPiece> pieces) => pieces.Count(p => p.Part == null);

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
            if (s.Faces is { Count: > 0 } faces)
            {
                // [zarf-yuzey] (its own: put together from the corners on each plane, faces nearly in one plane were counted over one another)
                m.Vertices.AddRange(s.AllCorners);
                m.Indices.AddRange(faces);
                return m;
            }

            double near = 1e-4 * s.BoundingRadius + 1e-7;
            var done = new List<Vec3>();
            foreach (var plane in s.Planes)
            {
                var n = plane.Normal.Normalized();
                if (done.Any(d => d.Dot(n) > 1 - 1e-9)) continue;   // the same face again, as another of its triangles
                var ring = s.AllCorners.Where(v => Math.Abs(plane.Distance(v)) < near).ToList();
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
                if (!half.IsClosed)
                {
                    // (a cut through a corner that was there leaves it twice, or on an edge of the next face: the piece stood open there)
                    half.Weld(1e-4);
                    half.RemoveDegenerateFaces(1e-10);
                    half.FixTJunctions(1e-4);
                }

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
        private (SceneBody Near, SceneBody Far)? Part(SceneBody body, Breakable part, SolidSection at, SolidSection.Load load, double work, bool knock, bool bend = false)
        {
            if (_broken.TryGetValue(part.Item.Object.Id, out var many) && Fragments(many) >= MostFragments) return null;
            var it = part.Item;
            var crack = bend || load.Split ? null : CrackOf(part, at, load);   // [kirik-yuzey] Sandbox/WorldPhysics.Cracks.cs
            var star = bend || load.Split ? null : StarOf(body, part, at, load, knock);
            var meshes = star != null && Wedges(part.Mesh, star) is { } wedges ? wedges : CutApart(part.Mesh, crack?.Point ?? at.Centre, crack?.Normal ?? at.Normal);
            if (star != null && meshes.Count < star.Cracks.Count) star = null;
            var made = new List<(MeshModel Mesh, MassProperties Mass)>();
            double volume = 0;
            foreach (var m in meshes)
            {
                var mp = MassProperties.FromMesh(m, 1);   // of unit density: its volume
                if (!(mp.Mass > 1e-12)) continue;
                volume += mp.Mass;
                made.Add((m, mp));
            }

            if (made.Count < 2 || bend && made.Count > 2) return null;   // nothing came off (a cut along a face)

            // each piece as its own body, at the speed the part had at its middle
            var riders = it.Object.Kind == WorldObjectKind.Board ? CarriedOn(it, body) : new List<Mounted>();   // [kart-agirlik] Sandbox/WorldPhysics.Mounts.cs
            var plugs = _cables.Where(c => c.Rope.LiftPlugs(body)).ToList();   // [tel-ucu]
            double density = (body.Mass - riders.Sum(r => r.On.Mass)) / volume;
            var pieces = new List<SceneBody>();
            foreach (var (mesh, mass) in made) pieces.Add(SceneBody.FromMesh(body.Id, mesh, null, mass.Mass * density, body.Material, default, 64, concave: true));
            var rides = riders.Count > 0 ? Share(it, body, riders, at.Centre, at.Normal, pieces, made.Select(m => m.Mesh).ToList()) : Array.Empty<int>();
            for (int i = 0; i < made.Count; i++)
            {
                var centre = pieces[i].ModelOffset;
                MoveWith(pieces[i], body);
                for (int v = 0; v < made[i].Mesh.Vertices.Count; v++) made[i].Mesh.Vertices[v] -= centre;   // in its own frame
            }

            var drawn = Drawing(part, body, star, crack, Enumerable.Range(0, pieces.Count).Select(i => (made[i].Mesh, pieces[i].ModelOffset)).ToList());

            // (the bends that hang on it by its fixed end: their place in it)
            var hanging = _bends.Where(b => !b.Parted && ReferenceEquals(b.Joint.Through, body)).Select(b => (b.Joint, body.Orientation.InverseRotate(b.Point - body.Position))).ToList();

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
            int[] holds = new int[pieces.Count], wires = new int[pieces.Count];
            foreach (var j in Scene.Joints)
            {
                if (ReferenceEquals(j.ParentBody, body)) holds[PieceOf(j, true)]++;
                if (ReferenceEquals(j.ChildBody, body)) holds[PieceOf(j, false)]++;
            }

            foreach (var cable in _cables)   // (a wired piece is held by its wires, less than by a joint)
                foreach (var end in new[] { cable.Rope.A, cable.Rope.B })
                    if (ReferenceEquals(end.Body, body)) wires[PieceAt(end.Local)]++;
            int main = Enumerable.Range(0, pieces.Count).OrderByDescending(i => holds[i]).ThenByDescending(i => wires[i]).ThenByDescending(i => pieces[i].Mass).First();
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

            (SceneBody On, Vec3 At) Piece(Vec3 at) => PieceAt(at) is var p && p == main ? (body, at - keep.ModelOffset) : (pieces[p], at - pieces[p].ModelOffset);
            foreach (var t in Scene.Tethers)
                foreach (var w in t.Wraps)
                    if (ReferenceEquals(w.Body, body)) (w.Body, w.LocalCentre) = Piece(w.LocalCentre);   // [tel-halka]
            foreach (var cable in _cables) cable.Rope.PartBroke(body, Piece);
            foreach (var cable in _cables)
                foreach (var end in new[] { cable.Rope.A, cable.Rope.B })
                    if (ReferenceEquals(end.Body, body)) (end.Body, end.Local) = PieceAt(end.Local) is var p && p == main ? (body, end.Local - keep.ModelOffset) : (pieces[p], end.Local - pieces[p].ModelOffset);

            LoadsOnPieces(it, body, PieceAt, Enumerable.Range(0, pieces.Count).Select(i => i == main ? body : pieces[i]).ToList(), i => pieces[i].ModelOffset);   // [yuk-cizelgesi]

            // the part's own body becomes the piece it goes on as, where that stands: everything that knows it by its body still does
            if (!_broken.ContainsKey(it.Object.Id) && body.EffectiveShape is { } whole) _wholes[it.Object.Id] = (whole, body.Mass, OwnerOf(it, body).Centre);
            body.Become(keep);
            foreach (var c in plugs) c.Rope.PlugBack();
            _breakables.Remove(body);
            CracksInPieces(body, at, Enumerable.Range(0, pieces.Count).Select(i => (i == main ? body : pieces[i], pieces[i].ModelOffset, made[i].Mesh)).ToList());   // [yarim-catlak]
            if (!_broken.TryGetValue(it.Object.Id, out var list)) _broken[it.Object.Id] = list = new List<BrokenPiece>();
            list.RemoveAll(x => ReferenceEquals(x.Body, body));
            for (int i = 0; i < pieces.Count; i++)
            {
                var b = i == main ? body : pieces[i];
                var piece = new BrokenPiece { Body = b, Mesh = made[i].Mesh, Number = ++_pieces };
                if (drawn != null) piece.Draw(drawn, i);
                list.Add(piece);
                if (i == main) continue;
                b.Tag = body.Tag;
                b.CollisionLayer = body.CollisionLayer;
                b.LinearDrag = body.LinearDrag;
                b.AngularDrag = body.AngularDrag;
                Scene.AddBody(b);
                if (_lives != null && _lives.Contains(body)) _lives.Add(b);   // [kirik-zaman]
                (it.Broken ??= new List<SceneBody>()).Add(b);
            }

            // (in as many as it may be, none of them parts again: each was still solved to its end at every blow, for a break that could not come)
            if (Fragments(list) >= MostFragments && !part.Bends)
                foreach (var x in list) _breakables[x.Body] = null;

            foreach (var (joint, at1) in hanging) Hang(joint, PieceAt(at1) is var on && on == main ? body : pieces[on]);   // [canli-hasar]
            if (it.Object.Kind == WorldObjectKind.Board)   // [kirilma-kart] Sandbox/WorldPhysics.Boards.cs
            {
                CutBoard(it, body, at.Centre, at.Normal, Enumerable.Range(0, pieces.Count).Select(i => (i == main ? body : pieces[i], pieces[i].ModelOffset)).ToList());
                if (_brokenBoards.TryGetValue(it.Object.Id, out var parts))
                    for (int r = 0; r < riders.Count; r++) parts.Carries[riders[r].On.RefDes] = rides[r] == main ? body : pieces[rides[r]];
            }

            var order = new[] { main }.Concat(Enumerable.Range(0, pieces.Count).Where(i => i != main)).ToList();
            Settle(it, body, order.Select(i => i == main ? body : pieces[i]).ToList(), order.Select(i => pieces[i].ModelOffset).ToList());   // [kirilma-sonuclari] Sandbox/WorldPhysics.Pieces.cs
            foreach (var x in list)
            {
                x.Stood(OwnerOf(it, x.Body).Centre);
                LookOf(it, x);
                Scene.Wake(x.Body);
            }

            if (_bends.Count > 0) ShowBends(it.Object.Id);   // [canli-hasar]
            foreach (var l in _breakLoads)
                if (l.By is { IsStatic: false } other) Scene.Wake(other);
            if (bend)
            {
                int far = pieces[0].ModelOffset.Dot(at.Normal) > at.Centre.Dot(at.Normal) ? 0 : 1;
                return (1 - far == main ? body : pieces[1 - far], far == main ? body : pieces[far]);
            }

            bool worn = part.Wear is { Gone: true } wear && ReferenceEquals(wear.Section, at);   // [canli-hasar]
            Broke(it.Object.Id, at, where, normal, load, work, knock, worn ? Math.Max(1, part.Wear!.Cycles) : 0, part.Wear?.PeakStress ?? 0);
            return null;
        }

        /// <summary>A break written down and told.</summary>
        private void Broke(string id, SolidSection at, Vec3 where, Vec3 normal, SolidSection.Load load, double work, bool knock, double cycles, double peak = 0)
        {
            // the part's first break is its failure; the ones after it are its pieces'
            bool again = _breaks.Any(b => b.Part == null && string.Equals(b.ObjectId, id, StringComparison.OrdinalIgnoreCase));
            int count = _broken.TryGetValue(id, out var list) ? Fragments(list) : 1;
            var grain = load.Split && _items.TryGetValue(id, out var whole) ? Analysis.Fem.StructuralMaterial.For(whole.Object.Material).Grain : Analysis.Fem.MaterialGrain.None;   // [katman-dayanimi]
            bool layers = grain == Analysis.Fem.MaterialGrain.Layers;
            _breaks.Add(new PartBreak { ObjectId = id, Time = Scene.Time, Point = where, Normal = normal, Area = at.Area, Stress = load.Tension, Used = load.Used, Energy = work, Knock = knock, Pieces = count, Cycles = cycles, Along = grain });
            double area = at.Area * 1e6, tension = (cycles > 0 && peak > 0 ? peak : load.Tension) / 1e6;
            Scene.Report(new PhysicsEvent(Scene.Time, id, again ? PhysicsEventKind.Information : PhysicsEventKind.BodyBroken, EventCodes.PartBroken,
                cycles > 0 ? $"yorulup koptu: {area:0.#} mm² kesitte en çok {tension:0.#} MPa, {cycles:0} çevrim"
                : grain != Analysis.Fem.MaterialGrain.None ? layers ? $"katmanından ayrıldı: {area:0.#} mm²" : $"lifi boyunca yarıldı: {area:0.#} mm²"
                : again ? $"{count} parça oldu: {area:0.#} mm² kesitte {tension:0.#} MPa" : $"kırıldı: {area:0.#} mm² kesitte {tension:0.#} MPa",
                FormattableString.Invariant(cycles > 0 ? (FormattableString)$"worn out and broke: {tension:0.#} MPa at most across {area:0.#} mm², {cycles:0} cycles"
                : grain != Analysis.Fem.MaterialGrain.None ? layers ? $"came apart between its layers: {area:0.#} mm²" : (FormattableString)$"split along its grain: {area:0.#} mm²"
                : again ? (FormattableString)$"in {count} pieces: {tension:0.#} MPa across {area:0.#} mm²" : $"broke: {tension:0.#} MPa across {area:0.#} mm²"), load.Tension, !again)
            {
                Data = new Dictionary<string, double> { ["x_m"] = where.X, ["y_m"] = where.Y, ["z_m"] = where.Z, ["area_m2"] = at.Area, ["energy_j"] = work },
            });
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
