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
        private readonly Dictionary<(SceneBody A, SceneBody? B), double> _resting = new Dictionary<(SceneBody, SceneBody?), double>();

        private readonly HashSet<SceneBody> _asleep = new HashSet<SceneBody>();
        private readonly List<ContactSample> _contactScratch = new List<ContactSample>();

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
                    _resting[(c.A, c.B)] = (_resting.TryGetValue((c.A, c.B), out double n) ? n : 0) + (double.IsFinite(c.NormalForce) ? c.NormalForce : 0);
        }

        /// <summary>The pulls and pushes the magnet operators applied in the last step, as they applied them.</summary>
        private readonly List<Interaction> _acts = new List<Interaction>();

        /// <summary>An operator says where it applied in this step (the step's start clears them).</summary>
        private void Act(string a, string b, InteractionKind kind, PhysicsOperator op, double measure) => _acts.Add(new Interaction(a, b, kind, op, measure));

        /// <summary>[hf-cizge] Who acts on whom now: an edge per pair, kind and operator, measures of the same summed.</summary>
        public InteractionGraph Graph()
        {
            var nodes = new List<string>(_objects.Count + 1);
            foreach (var o in _objects.Values) nodes.Add(o.Id);
            nodes.Add(InteractionGraph.World);
            var sums = new Dictionary<(string, string, InteractionKind, PhysicsOperator, string?), double>();
            var order = new List<(string, string, InteractionKind, PhysicsOperator, string?)>();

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
            foreach (var kv in _resting)   // asleep: their contacts as last solved
                Add(IdOfBody(kv.Key.A), IdOfBody(kv.Key.B), InteractionKind.Contact, PhysicsOperator.Bodies, kv.Value);

            // the joints between two objects, or an object and the world: their reaction force
            foreach (var j in Scene.Joints)
                if (j.Enabled) Add(IdOfBody(j.A), IdOfBody(j.B), InteractionKind.Joint, PhysicsOperator.Bodies, j.ReactionForce.Length, j.Id);

            foreach (var (id, tether) in _ropes) Add(IdOfBody(tether.A), IdOfBody(tether.B), InteractionKind.Rope, PhysicsOperator.Bodies, tether.Tension, id);

            // the cables: their current, the wire's in the circuit (its rope, simulated, can break)
            foreach (var (id, a, b) in _cableEnds)
            {
                if (_cables.Find(c => string.Equals(c.Cable.Id, id, StringComparison.OrdinalIgnoreCase)) is { } link && link.Rope.Broken) continue;
                double amps = _circuit != null && _circuit.CableDevices.TryGetValue(id, out var wire) ? Math.Abs(wire.Current) : 0;
                Add(a, b, InteractionKind.Cable, PhysicsOperator.Cables, amps, id);
            }

            // the heat network's conduction paths between objects and to the room's air (radiation and paths inside a part left out)
            foreach (var link in _thermalLinks)
                if (!link.Radiation) Add(link.A.Item.Object.Id, link.B.Item.Object.Id, InteractionKind.Heat, PhysicsOperator.Thermal, link.G);
            foreach (var n in _thermalNodes)
                if (!n.Inner && n.GAmbient > 0) Add(n.Item.Object.Id, InteractionGraph.World, InteractionKind.Heat, PhysicsOperator.Thermal, n.GAmbient);

            foreach (var e in _acts) Add(e.A, e.B, e.Kind, e.Operator, e.Measure, e.Id);

            var edges = new List<Interaction>(order.Count);
            foreach (var k in order) edges.Add(new Interaction(k.Item1, k.Item2, k.Item3, k.Item4, sums[k], k.Item5));
            return new InteractionGraph(nodes, edges);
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
