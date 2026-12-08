using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-derleyici] The world's step compiled from its operators: which reads which in the same step and which reads the
    /// last step's value (a lagged coupling), the loops of operators that feed each other and how each is solved, and what
    /// is missing or written twice. The first slice of the physics compiler (docs/gelistirici/tasarim/hibrit-fizik.md, step 6):
    /// it reads the catalogue and checks the step's own order; the step still runs as it is written.
    /// </summary>
    public sealed class PhysicsPlan
    {
        /// <summary>The circuit as a node of the plan: stepped by the caller before the world's step, it reads what the world gives it and writes its currents and voltages.</summary>
        public const string Circuit = "circuit";

        /// <summary>The mechanical hub's fields: every force comes from the positions and velocities the bodies' step wrote, and that step integrates them all (the one loop every step closes, left out of <see cref="Loops"/>).</summary>
        public const StateField Mechanical = StateField.Pose | StateField.Velocity | StateField.Force;

        private PhysicsPlan(IReadOnlyList<PhysicsOperator> order, IReadOnlyList<PlanLink> links, IReadOnlyList<string[]> loops, IReadOnlyList<(string A, string B)> twoWay, IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
        {
            Order = order;
            Links = links;
            Loops = loops;
            TwoWay = twoWay;
            Errors = errors;
            Warnings = warnings;
        }

        /// <summary>The operators in the order the step runs them.</summary>
        public IReadOnlyList<PhysicsOperator> Order { get; }

        /// <summary>Every coupling: who gives a field to whom, in the same step or lagged to the next.</summary>
        public IReadOnlyList<PlanLink> Links { get; }

        /// <summary>
        /// The loops beyond the mechanical hub: operators (and the circuit) that feed each other round through other fields
        /// (a current's loss heating a part whose temperature sets the current), each solved in turn, one step's lag closing it.
        /// </summary>
        public IReadOnlyList<string[]> Loops { get; }

        /// <summary>The pairs that give to each other directly (beyond the mechanical hub): the tightest couplings.</summary>
        public IReadOnlyList<(string A, string B)> TwoWay { get; }

        /// <summary>A field read that nothing gives, or written by two that are not named as sharing it.</summary>
        public IReadOnlyList<string> Errors { get; }

        /// <summary>A port its exchange does not carry (heat added without a thermal port, a force without motion's).</summary>
        public IReadOnlyList<string> Warnings { get; }

        /// <summary>The catalogue compiled in the step's order.</summary>
        public static PhysicsPlan Compile() => Compile(PhysicsOperator.All);

        /// <summary>Operators compiled in the order given (the order the step runs them).</summary>
        public static PhysicsPlan Compile(IReadOnlyList<PhysicsOperator> order)
        {
            var links = new List<PlanLink>();
            var errors = new List<string>();
            var warnings = new List<string>();
            var shared = PhysicsOperator.SharedWrites.ToDictionary(s => s.Field);
            int pos(PhysicsOperator o)
            {
                for (int i = 0; i < order.Count; i++)
                    if (ReferenceEquals(order[i], o)) return i;
                return -1;
            }

            foreach (StateField f in Enum.GetValues(typeof(StateField)))
            {
                if (f == StateField.None) continue;
                var writers = order.Where(o => (o.Writes & f) != 0).ToList();
                var adders = order.Where(o => (o.Adds & f) != 0).ToList();
                var readers = order.Where(o => (o.Reads & f) != 0).ToList();
                bool external = (PhysicsOperator.External & f) != 0;
                if (writers.Count > 1 && !(shared.TryGetValue(f, out var s) && writers.Select(w => w.Id).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(s.Writers.OrderBy(x => x, StringComparer.Ordinal))))
                    errors.Add($"{f}: written by {string.Join(", ", writers.Select(w => w.Id))}, not named as sharing it");
                if (readers.Count > 0 && writers.Count == 0 && adders.Count == 0 && !external)
                    errors.Add($"{f}: read by {string.Join(", ", readers.Select(r => r.Id))}, given by nothing");
                foreach (var r in readers)
                {
                    foreach (var g in writers.Concat(adders))
                    {
                        if (ReferenceEquals(g, r)) continue;
                        links.Add(new PlanLink(g.Id, r.Id, f, pos(g) > pos(r)));
                    }

                    if (external) links.Add(new PlanLink(Circuit, r.Id, f, false));
                }

                // what the world gives the circuit, read by it before the next world step
                if (f == StateField.CircuitInput)
                    foreach (var g in writers.Concat(adders)) links.Add(new PlanLink(g.Id, Circuit, f, true));
            }

            foreach (var o in order)
            {
                if ((o.Adds & StateField.Heat) != 0 && (o.Ports & EnergyPort.Thermal) == 0) warnings.Add($"{o.Id} adds heat without a thermal port");
                if ((o.Adds & StateField.Force) != 0 && (o.Ports & (EnergyPort.Translation | EnergyPort.Rotation)) == 0) warnings.Add($"{o.Id} adds force without a motion port");
            }

            var beyond = links.Where(l => (l.Field & Mechanical) == 0).ToList();
            var pairs = new List<(string, string)>();
            foreach (var l in beyond)
                if (string.CompareOrdinal(l.From, l.To) < 0 && beyond.Any(m => m.From == l.To && m.To == l.From) && !pairs.Contains((l.From, l.To))) pairs.Add((l.From, l.To));
            return new PhysicsPlan(order, links, FindLoops(beyond), pairs, errors, warnings);
        }

        /// <summary>The links' strongly connected groups of two or more (Tarjan): the loops, each in the step's order.</summary>
        private static IReadOnlyList<string[]> FindLoops(IReadOnlyList<PlanLink> links)
        {
            var next = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var l in links)
            {
                if (!next.TryGetValue(l.From, out var list)) next[l.From] = list = new List<string>();
                if (!list.Contains(l.To)) list.Add(l.To);
                if (!next.ContainsKey(l.To)) next[l.To] = new List<string>();
            }

            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            var low = new Dictionary<string, int>(StringComparer.Ordinal);
            var stack = new Stack<string>();
            var onStack = new HashSet<string>(StringComparer.Ordinal);
            var loops = new List<string[]>();
            int counter = 0;

            void Visit(string v)
            {
                index[v] = low[v] = counter++;
                stack.Push(v);
                onStack.Add(v);
                foreach (var w in next[v])
                {
                    if (!index.ContainsKey(w))
                    {
                        Visit(w);
                        low[v] = Math.Min(low[v], low[w]);
                    }
                    else if (onStack.Contains(w)) low[v] = Math.Min(low[v], index[w]);
                }

                if (low[v] != index[v]) return;
                var group = new List<string>();
                string x;
                do
                {
                    x = stack.Pop();
                    onStack.Remove(x);
                    group.Add(x);
                }
                while (x != v);
                if (group.Count > 1) loops.Add(group.ToArray());
            }

            foreach (var v in next.Keys.ToList())
                if (!index.ContainsKey(v)) Visit(v);

            int Rank(string id) => id == Circuit ? -1 : PhysicsOperator.All.FirstOrDefault(o => o.Id == id)?.Index ?? int.MaxValue;
            return loops.Select(g => g.OrderBy(Rank).ToArray()).OrderBy(g => Rank(g[0])).ToList();
        }
    }

    /// <summary>[hf-derleyici] One coupling of the plan: who gives a field to whom, and whether the reader sees it in the same step or the next.</summary>
    public readonly struct PlanLink
    {
        public PlanLink(string from, string to, StateField field, bool lagged)
        {
            From = from;
            To = to;
            Field = field;
            Lagged = lagged;
        }

        public string From { get; }

        public string To { get; }

        public StateField Field { get; }

        /// <summary>True when the reader runs before the giver in the step: it reads the last step's value.</summary>
        public bool Lagged { get; }

        public override string ToString() => $"{From} -{Field}{(Lagged ? ", next step" : "")}-> {To}";
    }
}
