using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// [parca-tablosu] Placed parts moved, turned or put on the other side where they stand: the ends of the tracks on their pads go with them.
    /// A track on a part that changed sides would be on the wrong one, and goes.
    /// </summary>
    public static class PartsEdit
    {
        /// <summary>How near a track's end stands to a pad's middle to be on it (mm).</summary>
        private const double OnPad = 1e-4;

        /// <summary>Makes the change to the parts; the tracks taken off are the return value.</summary>
        public static int Apply(BoardDocument board, IReadOnlyCollection<BoardComponent> parts, Action change)
        {
            var moved = new HashSet<BoardComponent>(parts);
            var sides = parts.ToDictionary(c => c, c => c.Side);
            var ends = new List<(Track Track, bool Start, BoardComponent Part, Pad Pad)>();
            foreach (var pad in board.Pads())
            {
                if (!moved.Contains(pad.Component)) continue;
                foreach (var t in board.Tracks)
                {
                    if (!string.Equals(t.Net, pad.Net, StringComparison.OrdinalIgnoreCase) || !pad.OnLayer(t.Layer)) continue;
                    if (Math.Abs(t.X1 - pad.X) < OnPad && Math.Abs(t.Y1 - pad.Y) < OnPad) ends.Add((t, true, pad.Component, pad.Pad));
                    if (Math.Abs(t.X2 - pad.X) < OnPad && Math.Abs(t.Y2 - pad.Y) < OnPad) ends.Add((t, false, pad.Component, pad.Pad));
                }
            }

            change();
            var off = new HashSet<Track>(ends.Where(e => e.Part.Side != sides[e.Part]).Select(e => e.Track));
            foreach (var (t, start, part, pad) in ends)
            {
                if (off.Contains(t)) continue;
                var at = part.ToBoard(pad.X, pad.Y);
                if (start) (t.X1, t.Y1) = at;
                else (t.X2, t.Y2) = at;
            }

            if (off.Count > 0) board.Tracks.RemoveAll(off.Contains);
            return off.Count;
        }
    }
}
