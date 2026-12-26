using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-cizge] The world's interaction graph: the shared records and the world as nodes, an edge wherever an operator
    /// applies now, read from each operator's own state (the scene's contacts and joints, the ropes, the cables, the heat
    /// network's paths, the magnets' pulls of the last step).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>Each cable's ends (from the world), and the cell or wire that carries its current in the circuit.</summary>
        private readonly List<(string Id, string A, string B)> _cableEnds = new List<(string, string, string)>();

        private void KeepCableEnds(WorldDocument world)
        {
            _cableEnds.Clear();
            foreach (var c in world.Cables) _cableEnds.Add((c.Id, c.A.ObjectId, c.B.ObjectId));
        }

        /// <summary>The contacts of the bodies asleep, as the solver last solved them when they fell asleep (asleep, the scene solves them no more).</summary>
        private readonly Dictionary<(SceneBody A, SceneBody? B), List<ContactSample>> _resting = new Dictionary<(SceneBody, SceneBody?), List<ContactSample>>();

        /// <summary>[cizge-eksik] The contacts of the bodies asleep, as last solved: what they rest on still holds them.</summary>
        public IEnumerable<ContactSample> RestingContacts()
        {
            foreach (var list in _resting.Values)
                foreach (var c in list) yield return c;
        }

        /// <summary>
        /// [ai-katman] The last step's contacts, each with its force averaged over the step as the joints' and the acceleration
        /// are (the last substep's alone were off by the whole of a knock), and, of the bodies asleep, their contacts as last
        /// solved. False when the scene did not keep them: the last substep's are given, and they are kept from now on.
        /// </summary>
        internal bool LastStepContacts(List<ContactSample> into)
        {
            bool kept = Scene.HasStepContacts;
            if (kept) Scene.CopyStepContacts(into);
            else
            {
                Scene.CopyContacts(into);
                Scene.KeepStepContacts = true;
            }

            int solved = into.Count;
            foreach (var r in RestingContacts())
            {
                // a body that fell asleep in this very step has its contacts among the step's already
                bool there = false;
                for (int i = 0; i < solved && !there; i++) there = ReferenceEquals(into[i].A, r.A) && ReferenceEquals(into[i].B, r.B);
                if (!there) into.Add(r);
            }

            return kept;
        }

        /// <summary>[ai-katman] A rope's id in the world; null for one the world does not have.</summary>
        internal string? RopeIdOf(SceneTether rope)
        {
            foreach (var (id, t) in _ropes)
                if (ReferenceEquals(t, rope)) return id;
            return null;
        }

        /// <summary>
        /// [cizge-eksik] A body put somewhere else from outside (the API's object.set_pose, an editor's drag): the contacts it had
        /// are gone with the place it was in, not at the next step.
        /// </summary>
        internal void ForgetContacts(IReadOnlyCollection<SceneBody> moved)
        {
            Scene.ForgetContacts(moved);
            List<(SceneBody, SceneBody?)>? gone = null;
            foreach (var k in _resting.Keys)
                foreach (var b in moved)
                    if (ReferenceEquals(k.A, b) || ReferenceEquals(k.B, b))
                    {
                        (gone ??= new List<(SceneBody, SceneBody?)>()).Add(k);
                        break;
                    }

            if (gone != null) foreach (var k in gone) _resting.Remove(k);
        }

        private readonly HashSet<SceneBody> _asleep = new HashSet<SceneBody>();
        private readonly List<ContactSample> _contactScratch = new List<ContactSample>();

        /// <summary>[seri-kisim] What the last step's gathering heard, one after the other (<see cref="_live"/> is made of it).</summary>
        private readonly List<(string? A, string? B, InteractionKind Kind, PhysicsOperator Operator)> _said =
            new List<(string?, string?, InteractionKind, PhysicsOperator)>();

        /// <summary>After the bodies' step: a body that fell asleep in it keeps its contacts; one that woke lets them go.</summary>
        private void KeepRestingContacts()
        {
            List<SceneBody>? fell = null;
            foreach (var b in Scene.Bodies)
            {
                if (b.IsStatic) continue;
                if (Scene.IsSleeping(b))
                {
                    if (_asleep.Add(b)) (fell ??= new List<SceneBody>()).Add(b);
                }
                else if (_asleep.Remove(b))
                {
                    List<(SceneBody, SceneBody?)>? gone = null;
                    foreach (var k in _resting.Keys)
                        if (ReferenceEquals(k.A, b) || ReferenceEquals(k.B, b)) (gone ??= new List<(SceneBody, SceneBody?)>()).Add(k);
                    if (gone != null) foreach (var k in gone) _resting.Remove(k);
                }
            }

            if (fell == null) return;
            _contactScratch.Clear();
            Scene.CopyContacts(_contactScratch);
            foreach (var c in _contactScratch)
                if (fell.Contains(c.A) || c.B != null && fell.Contains(c.B))
                {
                    if (!_resting.TryGetValue((c.A, c.B), out var list)) _resting[(c.A, c.B)] = list = new List<ContactSample>();
                    list.Add(c);
                }
        }

        private readonly List<Func<IEnumerable<Interaction>>> _outsideSources = new List<Func<IEnumerable<Interaction>>>();

        /// <summary>
        /// [hf-cizge] A layer beside the world's step (the sensors) gives the graph the interactions it finds: read with the
        /// rest whenever the graph is, and set against the last step's at its end.
        /// </summary>
        internal void AddInteractions(Func<IEnumerable<Interaction>> source) => _outsideSources.Add(source);

        /// <summary>The pulls and pushes the magnet operators applied in the last step, as they applied them.</summary>
        private readonly List<Interaction> _acts = new List<Interaction>();

        /// <summary>An operator says where it applied in this step (the step's start clears them).</summary>
        private void Act(string a, string b, InteractionKind kind, PhysicsOperator op, double measure) => _acts.Add(new Interaction(a, b, kind, op, measure));

        /// <summary>
        /// The live edges after the last step (their ends, kind and operator), and the ones being gathered for this step.
        /// [cizge-sayi] An end is its number (<see cref="EndNumber"/>): the edges were kept by their ends' texts, hashed three times
        /// over at every step for every joint, cable and contact (a car of 364 joints: a tenth of its step). The operator is
        /// itself (a layer beside the step may give one that is not in the catalogue).
        /// </summary>
        private HashSet<(int, int, InteractionKind, PhysicsOperator)> _live = new HashSet<(int, int, InteractionKind, PhysicsOperator)>(),
            _gathering = new HashSet<(int, int, InteractionKind, PhysicsOperator)>();

        // [cizge-sayi] the ends' numbers, in the order they were first met: by the text's own instance (an object's id comes as the
        // same instance at every step), and by what it says for one that comes as another instance
        private readonly Dictionary<string, int> _endNumber = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _endSeen = new Dictionary<string, int>(SameText.Instance);
        private readonly List<string> _endText = new List<string>();

        /// <summary>Two texts are the same when they are one instance.</summary>
        private sealed class SameText : IEqualityComparer<string>
        {
            public static readonly SameText Instance = new SameText();

            public bool Equals(string? a, string? b) => ReferenceEquals(a, b);

            public int GetHashCode(string s) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s);
        }

        private int EndNumber(string id)
        {
            if (_endSeen.TryGetValue(id, out int n)) return n;
            if (!_endNumber.TryGetValue(id, out n))
            {
                n = _endText.Count;
                _endText.Add(id);
                _endNumber[id] = n;
            }

            if (_endSeen.Count > 4 * _endText.Count + 64) _endSeen.Clear();   // (ids made anew at every step: their instances are not kept)
            _endSeen[id] = n;
            return n;
        }

        private InteractionChange Change(double time, bool made, (int A, int B, InteractionKind Kind, PhysicsOperator Operator) k)
        {
            string a = _endText[k.A], b = _endText[k.B];
            if (string.CompareOrdinal(a, b) > 0) (a, b) = (b, a);
            return new InteractionChange(time, made, a, b, k.Kind, k.Operator);
        }

        private readonly List<InteractionChange> _changes = new List<InteractionChange>();

        /// <summary>[hf-cizge] How many changes the graph keeps (the oldest let go past it).</summary>
        public const int MaxInteractionChanges = 10000;

        /// <summary>[hf-cizge] The edges made and gone since the world was built, the oldest first (the last <see cref="MaxInteractionChanges"/>).</summary>
        public IReadOnlyList<InteractionChange> InteractionChanges => _changes;

        /// <summary>[hf-cizge] How many edges were made or gone since the world was built (all of them, the list keeps the last ones).</summary>
        public long InteractionChangeCount { get; private set; }

        /// <summary>[hf-cizge] The changes after a time (s).</summary>
        public IEnumerable<InteractionChange> InteractionChangesSince(double time)
        {
            foreach (var c in _changes)
                if (c.Time > time) yield return c;
        }

        /// <summary>
        /// After the step: the edges that change from step to step (contacts, joints, ropes, cables, the magnets' pulls)
        /// gathered and set against the last step's; an edge new now is made, one no more is gone. The heat paths change with
        /// the world's build and are read when the graph is.
        /// </summary>
        private void UpdateInteractions(bool record = true)
        {
            var now = _gathering;
            now.Clear();
            int said = 0;
            if (!record) _said.Clear();
            bool same = record;   // [seri-kisim] so far word for word what was said after the last step: then so are the edges

            void Enter(string? a, string? b, InteractionKind kind, PhysicsOperator op)
            {
                if (a == null || b == null || string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return;
                int na = EndNumber(a), nb = EndNumber(b);
                now.Add(na < nb ? (na, nb, kind, op) : (nb, na, kind, op));
            }

            void Differ()
            {
                same = false;
                _said.RemoveRange(said, _said.Count - said);
                foreach (var (a, b, kind, op) in _said) Enter(a, b, kind, op);
            }

            void Live(string? a, string? b, InteractionKind kind, PhysicsOperator op)
            {
                if (same)
                {
                    if (said < _said.Count && _said[said] is var was && ReferenceEquals(was.A, a) && ReferenceEquals(was.B, b) && was.Kind == kind && ReferenceEquals(was.Operator, op))
                    {
                        said++;
                        return;
                    }

                    Differ();
                }

                _said.Add((a, b, kind, op));
                Enter(a, b, kind, op);
            }

            _contactScratch.Clear();
            Scene.CopyContacts(_contactScratch);
            SceneBody? lastA = null, lastB = null;
            foreach (var c in _contactScratch)
            {
                if (ReferenceEquals(c.A, lastA) && ReferenceEquals(c.B, lastB) && lastA != null) continue;   // another point of the same pair
                (lastA, lastB) = (c.A, c.B);
                Live(IdOfBody(c.A), IdOfBody(c.B), InteractionKind.Contact, PhysicsOperator.Bodies);
            }

            foreach (var k in _resting.Keys) Live(IdOfBody(k.A), IdOfBody(k.B), InteractionKind.Contact, PhysicsOperator.Bodies);
            foreach (var b in Scene.Bodies)   // a blow begun and done inside the step's substeps
                if (b.PeakImpactForce > 0) Live(IdOfBody(b), IdOfBody(b.PeakImpactWith), InteractionKind.Contact, PhysicsOperator.Bodies);
            foreach (var j in Scene.Joints)
                if (j.Enabled) Live(IdOfBody(j.A), IdOfBody(j.B), InteractionKind.Joint, PhysicsOperator.Bodies);
            foreach (var t in _ropes.Values)
            {
                Live(IdOfBody(t.A), IdOfBody(t.B), InteractionKind.Rope, PhysicsOperator.Bodies);
                for (int i = 0; i <= t.On.Count && t.On.Count > 0; i++)
                    if (Run(t, i) is var (from, to, _)) Live(IdOfBody(from), IdOfBody(to), InteractionKind.Rope, PhysicsOperator.Bodies);
            }

            foreach (var (_, a, b, _, _, op) in Linked()) Live(IdOfBody(a), IdOfBody(b), InteractionKind.Coupling, op);
            foreach (var (from, over, _) in _blown) Live(from, over, InteractionKind.Air, PhysicsOperator.Thermal);
            foreach (var (id, a, b) in _cableEnds)
                if (!CableBroken(id)) Live(a, b, InteractionKind.Cable, PhysicsOperator.Cables);
            foreach (var e in _acts) Live(e.A, e.B, e.Kind, e.Operator);
            if (_liquids.Count > 0)
                foreach (var (a, b, _, _) in LiquidPushes()) Live(a, b, InteractionKind.Liquid, PhysicsOperator.Liquids);
            if (_coils is { Count: > 1 })
                foreach (var (a, b, _) in Couplings()) Live(a, b, InteractionKind.Induction, PhysicsOperator.Induction);
            foreach (var source in _outsideSources)
                foreach (var e in source()) Live(e.A, e.B, e.Kind, e.Operator);

            if (same)
            {
                if (said == _said.Count) return;
                Differ();
            }

            if (record)
            {
                double t = Scene.Time;
                int was = _changes.Count;
                foreach (var k in now)
                    if (!_live.Contains(k)) _changes.Add(Change(t, true, k));
                foreach (var k in _live)
                    if (!now.Contains(k)) _changes.Add(Change(t, false, k));
                InteractionChangeCount += _changes.Count - was;
                if (_changes.Count > MaxInteractionChanges) _changes.RemoveRange(0, _changes.Count - MaxInteractionChanges);
            }

            _gathering = _live;
            _live = now;
        }

        /// <summary>[hf-cizge] Who acts on whom now: an edge per pair, kind and operator, measures of the same summed.</summary>
        public InteractionGraph Graph()
        {
            var nodes = new List<string>(_objects.Count + 1);
            foreach (var o in _objects.Values) nodes.Add(o.Id);
            nodes.Add(InteractionGraph.World);
            var sums = new Dictionary<(string, string, InteractionKind, PhysicsOperator, string?), double>();
            var order = new List<(string, string, InteractionKind, PhysicsOperator, string?)>();
            var units = new Dictionary<string, string>();   // a coupling's own

            void Add(string? a, string? b, InteractionKind kind, PhysicsOperator op, double measure, string? id = null)
            {
                if (a == null || b == null || string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return;
                if (string.CompareOrdinal(a, b) > 0) (a, b) = (b, a);
                var key = (a, b, kind, op, id);
                if (sums.TryGetValue(key, out double s)) sums[key] = s + measure;
                else
                {
                    sums[key] = measure;
                    order.Add(key);
                }
            }

            // the scene's contacts: their normal forces, a pair's summed
            var samples = new List<ContactSample>();
            Scene.CopyContacts(samples);
            foreach (var c in samples)
                Add(IdOfBody(c.A), IdOfBody(c.B), InteractionKind.Contact, PhysicsOperator.Bodies, double.IsFinite(c.NormalForce) ? c.NormalForce : 0);
            foreach (var c in RestingContacts())   // asleep: their contacts as last solved
                Add(IdOfBody(c.A), IdOfBody(c.B), InteractionKind.Contact, PhysicsOperator.Bodies, double.IsFinite(c.NormalForce) ? c.NormalForce : 0);

            // the joints between two objects, or an object and the world: their reaction force
            foreach (var j in Scene.Joints)
                if (j.Enabled) Add(IdOfBody(j.A), IdOfBody(j.B), InteractionKind.Joint, PhysicsOperator.Bodies, j.ReactionForce.Length, j.Id);

            foreach (var (id, tether) in _ropes)
            {
                Add(IdOfBody(tether.A), IdOfBody(tether.B), InteractionKind.Rope, PhysicsOperator.Bodies, tether.Tension, id);
                for (int i = 0; i <= tether.On.Count && tether.On.Count > 0; i++)
                    if (Run(tether, i) is var (from, to, pull)) Add(IdOfBody(from), IdOfBody(to), InteractionKind.Rope, PhysicsOperator.Bodies, pull, id);
            }

            foreach (var (id, a, b, push, unit, op) in Linked())
            {
                Add(IdOfBody(a), IdOfBody(b), InteractionKind.Coupling, op, push, id);
                units[id] = unit;
            }

            foreach (var (from, over, speed) in _blown) Add(from, over, InteractionKind.Air, PhysicsOperator.Thermal, speed);

            // the cables: their current, the wire's in the circuit (its rope, simulated, can break)
            foreach (var (id, a, b) in _cableEnds)
            {
                if (CableBroken(id)) continue;
                double amps = _circuit != null && _circuit.CableDevices.TryGetValue(id, out var wire) ? Math.Abs(wire.Current) : 0;
                Add(a, b, InteractionKind.Cable, PhysicsOperator.Cables, amps, id);
            }

            // the heat network's paths between objects, by touch and by sight, to the liquids that wet them and to the room's air (paths inside a part left out)
            foreach (var link in _thermalLinks) Add(link.A.Item.Object.Id, link.B.Item.Object.Id, InteractionKind.Heat, PhysicsOperator.Thermal, link.G);
            foreach (var link in _radiationLinks)
                if (link.G > 0) Add(link.A.Item.Object.Id, link.B.Item.Object.Id, InteractionKind.Radiation, PhysicsOperator.Thermal, link.G);
            foreach (var n in _thermalNodes)
            {
                foreach (var (l, g) in n.Wet) Add(n.Item.Object.Id, l.Object.Id, InteractionKind.Heat, PhysicsOperator.Thermal, g);
                if (!n.Inner && n.GAmbient > 0) Add(n.Item.Object.Id, InteractionGraph.World, InteractionKind.Heat, PhysicsOperator.Thermal, n.GAmbient);
            }

            foreach (var e in _acts) Add(e.A, e.B, e.Kind, e.Operator, e.Measure, e.Id);
            foreach (var (a, b, force, _) in LiquidPushes()) Add(a, b, InteractionKind.Liquid, PhysicsOperator.Liquids, force);
            foreach (var (a, b, m) in Couplings()) Add(a, b, InteractionKind.Induction, PhysicsOperator.Induction, m);
            foreach (var source in _outsideSources)
                foreach (var e in source()) Add(e.A, e.B, e.Kind, e.Operator, e.Measure, e.Id);

            var edges = new List<Interaction>(order.Count);
            foreach (var k in order) edges.Add(new Interaction(k.Item1, k.Item2, k.Item3, k.Item4, sums[k], k.Item5, k.Item3 == InteractionKind.Coupling && k.Item5 != null ? units[k.Item5] : null));
            return new InteractionGraph(nodes, edges);
        }

        /// <summary>A wrapped rope's i-th straight run: what it leaves (its end A or a pulley it lies on), what it goes to, and its pull (N).</summary>
        private static (SceneBody? From, SceneBody? To, double Pull) Run(SceneTether t, int i)
        {
            int n = t.On.Count;
            double pull = i < n && t.Wraps[t.On[i]].TensionA is var before && before > 0 ? before : i > 0 && t.Wraps[t.On[i - 1]].TensionB is var after && after > 0 ? after : t.Tension;
            return (i > 0 ? t.Wraps[t.On[i - 1]].Body : t.A, i < n ? t.Wraps[t.On[i]].Body : t.B, pull);
        }

        /// <summary>
        /// [cizge-neden] The joints' parts that gears, belts, screws and cams join, and those of joints that follow others: what each is pushed with (N·m at a hinge, N at a
        /// slide). Two shafts in bearings of their own, their gears meshing, had no edge between them.
        /// </summary>
        private IEnumerable<(string Id, SceneBody? A, SceneBody? B, double Push, string Unit, PhysicsOperator Operator)> Linked()
        {
            static SceneBody? Moved(SceneJoint j) => j.ChildBody.IsStatic ? j.ParentBody : j.ChildBody;
            static string Unit(SceneJoint j) => j.Kind == JointKind.Slider ? "N" : "N·m";
            foreach (var c in Scene.Couplings)
                if (c.A.Enabled && !c.A.Broken && c.B.Enabled && !c.B.Broken) yield return (c.Id, Moved(c.A), Moved(c.B), Math.Abs(c.PushOnA), Unit(c.A), PhysicsOperator.Bodies);
            foreach (var m in _motors.Values)
                if (m.Master is { Enabled: true, Broken: false } master && m.Joint.Enabled && !m.Joint.Broken)
                    yield return (m.Joint.Id, Moved(m.Joint), Moved(master), m.Joint.MotorPush.Length, Unit(m.Joint), PhysicsOperator.JointDrives);
        }

        /// <summary>[cizge-neden] Whose slipstream blows over which part, and how fast there (m/s), as the last thermal step found it.</summary>
        private readonly List<(string From, string Over, double Speed)> _blown = new List<(string, string, double)>();

        private void NoteBlown()
        {
            _blown.Clear();
            foreach (var pr in Scene.Propellers)
            {
                if (pr.Body == null || IdOfBody(pr.Body as SceneBody) is not { } from) continue;
                foreach (var n in _thermalNodes)
                    if (!n.Inner && SlipOver(pr, n.Item.Body.Position, Scene.AirDensity) is var speed && speed > 0) _blown.Add((from, n.Item.Object.Id, speed));
            }
        }

        /// <summary>Each liquid's last push on each part it touched: the liquid's object, the part's, the force (N) and the part's body.</summary>
        private IEnumerable<(string Liquid, string Part, double Force, SceneBody Body)> LiquidPushes()
        {
            foreach (var l in _liquids)
                foreach (var kv in l.Body.LastForces)
                    if (IdOfBody(kv.Key) is { } part) yield return (l.Object.Id, part, kv.Value.Length, kv.Key);
        }

        /// <summary>Each pair of coupled windings once: their objects and their mutual inductance's size (H).</summary>
        private IEnumerable<(string A, string B, double M)> Couplings()
        {
            if (_coils == null || _coils.Count < 2) yield break;
            for (int i = 0; i < _coils.Count; i++)
                foreach (var (other, m) in _coils[i].Device.Couplings)
                {
                    int j = _coils.FindIndex(c => ReferenceEquals(c.Device, other));
                    if (j > i && m != 0) yield return (_coils[i].Item.Object.Id, _coils[j].Item.Object.Id, Math.Abs(m));
                }
        }

        /// <summary>The object a body is part of; <see cref="InteractionGraph.World"/> for none (the floor, the world); null for a body of no object.</summary>
        private string? IdOfBody(SceneBody? b)
        {
            if (b == null) return InteractionGraph.World;
            if (b.Tag is WorldObject o) return o.Id;
            string id = b.Id ?? string.Empty;
            int colon = id.IndexOf(':');
            if (colon > 0) id = id.Substring(0, colon);
            return _items.ContainsKey(id) ? _items[id].Object.Id : null;
        }
    }
}
