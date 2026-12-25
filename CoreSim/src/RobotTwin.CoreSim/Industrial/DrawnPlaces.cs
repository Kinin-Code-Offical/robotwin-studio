using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>
    /// [plc-ariza] A drawn program (a ladder, a block diagram) is compiled through Structured Text that nobody has written:
    /// what is wrong in one of its lines, at compile time or while it runs, is told by the rung or the block the line came from.
    /// </summary>
    internal sealed class DrawnPlaces
    {
        private readonly List<(int At, int Number, string Turkish, string English)> _starts = new List<(int, int, string, string)>();
        private readonly List<int> _lines = new List<int>();

        /// <summary>What is written from this place of the body on belongs to rung or network <paramref name="number"/>.</summary>
        public void Start(int at, int number, string turkish, string english) => _starts.Add((at, number, turkish, english));

        /// <summary>The body stands in the text from <paramref name="head"/> on: the places' lines.</summary>
        public void Settle(string text, int head)
        {
            int line = 1, read = 0;
            foreach (var s in _starts)
            {
                for (; read < head + s.At; read++)
                    if (text[read] == '\n') line++;
                _lines.Add(line);
            }
        }

        /// <summary>Where a line of the text came from; null for one of the declarations, which are the user's own lines.</summary>
        public (int Number, string Turkish, string English)? Of(int line)
        {
            int k = _lines.FindLastIndex(l => l <= line);
            return k < 0 ? ((int, string, string)?)null : (_starts[k].Number, _starts[k].Turkish, _starts[k].English);
        }

        /// <summary>[cizim-okunmadi] A drawn program's file that is not one: it ran as an empty program, and nothing said so.</summary>
        internal static Told Unreadable(string turkish, string english, System.Text.Json.JsonException ex)
        {
            string at = (ex.Path is { Length: > 1 } path ? path : "$") + (ex.LineNumber is { } line ? ", " + (line + 1) + ":" + ((ex.BytePositionInLine ?? 0) + 1) : string.Empty);
            return new Told($"{turkish} okunamadı ({at})", $"the {english} could not be read ({at})");
        }

        /// <summary>The compiler's errors, each where it is drawn.</summary>
        public List<StError> Named(IEnumerable<StError> errors) => errors.Select(e => Of(e.Line) is { } at
            ? StError.Drawn(at.Number, $"{at.Turkish}: {e.Message}", $"{at.English}: {e.English}")
            : e).ToList();
    }
}
