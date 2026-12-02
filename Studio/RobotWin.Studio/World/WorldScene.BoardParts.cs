using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [l8-l9] A part picked on the circuit or PCB page lit on every board in the world that carries it (a test world's
    /// copies of the project's board): its own 3D model on the board glows in the selection's blue. While the world runs
    /// the part's heat takes the glow over; a rebuild lights it again.
    /// </summary>
    public sealed partial class WorldScene
    {
        private static readonly Color BoardPartLight = Color.FromRgb(0x2F, 0x6F, 0xE0);
        private readonly HashSet<(string ObjectId, string RefDes)> _litBoardParts = new HashSet<(string, string)>();

        /// <summary>The board parts lit now (object, designator).</summary>
        public IReadOnlyCollection<(string ObjectId, string RefDes)> LitBoardParts => _litBoardParts;

        /// <summary>Lights these parts on their boards (and no others).</summary>
        public void HighlightBoardParts(IEnumerable<(string ObjectId, string RefDes)> parts)
        {
            Paint(Colors.Black);
            _litBoardParts.Clear();
            foreach (var p in parts) _litBoardParts.Add(p);
            Paint(BoardPartLight);
        }

        /// <summary>After a rebuild: the new models lit as the old ones were.</summary>
        private void RelightBoardParts() => Paint(BoardPartLight);

        private void Paint(Color c)
        {
            foreach (var (id, refDes) in _litBoardParts)
            {
                if (!_items.TryGetValue(id, out var it)) continue;
                foreach (var (r, part) in it.Model.Parts)
                    if (string.Equals(r, refDes, StringComparison.OrdinalIgnoreCase)) part.SetHeat(c);
            }
        }
    }
}
