using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// [b47-yeniden-numara] What a board keeps by a net's name, taken along when the circuit renames its nets. A net is
    /// followed by its pads: where all of them went, its copper goes, though its old name may belong to another net by then
    /// (an unnamed net is called after its first pin, so numbering the parts afresh passes the names on from net to net).
    /// All names change at once: two nets may have swapped theirs.
    /// </summary>
    internal sealed class NetRenames
    {
        private readonly Dictionary<BoardComponent, (string RefDes, Dictionary<string, string> Pads)> _before;

        private NetRenames(BoardDocument board) =>
            _before = board.Components.ToDictionary(c => c, c => (c.RefDes, new Dictionary<string, string>(c.PadNets, StringComparer.OrdinalIgnoreCase)));

        /// <summary>The board's pads as they are, before it is brought up to its circuit.</summary>
        public static NetRenames Before(BoardDocument board) => new NetRenames(board);

        /// <summary>
        /// Gives the board's copper, classes, colours, pairs, groups, holes and accepted markers the names their nets have now.
        /// Copper whose net is gone, or went to several nets, while another net took its name is removed, as it is when nothing
        /// took the name; it would short the two otherwise.
        /// </summary>
        public void Follow(BoardDocument board)
        {
            var kept = new HashSet<BoardComponent>(board.Components);
            var into = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // names that belong to a net called something else before
            var refs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (comp, (refDes, pads)) in _before)
            {
                bool stays = kept.Contains(comp);   // a part that left says nothing of where its nets went
                if (stays && !string.Equals(refDes, comp.RefDes, StringComparison.Ordinal)) refs[refDes] = comp.RefDes;
                foreach (var (pad, old) in pads)
                {
                    if (string.IsNullOrEmpty(old)) continue;
                    if (!into.TryGetValue(old, out var set)) into[old] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!stays || !comp.PadNets.TryGetValue(pad, out var fresh) || string.IsNullOrEmpty(fresh)) continue;
                    set.Add(fresh);
                    if (!string.Equals(old, fresh, StringComparison.OrdinalIgnoreCase)) taken.Add(fresh);
                }
            }

            var live = new HashSet<string>(board.NetNames(), StringComparer.OrdinalIgnoreCase);
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var lost = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (old, now) in into)
            {
                if (now.Count == 1)
                {
                    string fresh = now.First();
                    if (!string.Equals(old, fresh, StringComparison.Ordinal)) renamed[old] = fresh;
                }
                else if (!now.Contains(old) && live.Contains(old) && (now.Count > 1 || taken.Contains(old)))
                {
                    lost.Add(old);
                }
            }

            if (renamed.Count > 0 || lost.Count > 0)
            {
                string Now(string net) => net != null && renamed.TryGetValue(net, out var n) ? n : net!;
                bool Lost(string net) => net != null && lost.Contains(net);

                board.Tracks.RemoveAll(t => Lost(t.Net));
                board.Vias.RemoveAll(v => Lost(v.Net));
                foreach (var t in board.Tracks) t.Net = Now(t.Net);
                foreach (var v in board.Vias) v.Net = Now(v.Net);
                foreach (var z in board.Zones) z.Net = Now(z.Net);
                foreach (var h in board.MountingHoles) h.Net = Now(h.Net);
                Rekey(board.NetClassAssignments);
                if (board.NetColors != null) Rekey(board.NetColors);
                board.DiffPairs.RemoveAll(p => Lost(p.Positive) || Lost(p.Negative));
                foreach (var p in board.DiffPairs) (p.Positive, p.Negative) = (Now(p.Positive), Now(p.Negative));
                foreach (var g in board.LengthGroups)
                    g.Nets = g.Nets.Where(n => !Lost(n)).Select(Now).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }

            Reword(board, renamed, refs);

            // a net that kept its name keeps its own setting when another net joined it
            void Rekey(Dictionary<string, string> by)
            {
                var moved = by.Where(kv => renamed.ContainsKey(kv.Key)).ToList();
                foreach (var name in by.Keys.Where(k => renamed.ContainsKey(k) || lost.Contains(k)).ToList()) by.Remove(name);
                foreach (var (old, value) in moved) by.TryAdd(renamed[old], value);
            }
        }

        /// <summary>An accepted marker is known by its text, which names nets ("SCL") and pads ("R3.1"): both by their new names.</summary>
        private static void Reword(BoardDocument board, Dictionary<string, string> nets, Dictionary<string, string> refs)
        {
            if (board.DrcExclusions.Count == 0 || nets.Count + refs.Count == 0) return;
            var words = new Dictionary<string, string>(refs, StringComparer.OrdinalIgnoreCase);
            foreach (var (old, fresh) in nets) words[old] = fresh;   // "R3.1" the net before "R3" the part
            var any = new Regex(@"(?<![\w])(?:" + string.Join("|", words.Keys.OrderByDescending(w => w.Length).Select(Regex.Escape)) + @")(?![\w])",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            foreach (var e in board.DrcExclusions) e.Message = any.Replace(e.Message, m => words.TryGetValue(m.Value, out var w) ? w : m.Value);
        }
    }
}
