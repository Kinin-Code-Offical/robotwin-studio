using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [h-esp32-hesap-zamani] What the sketch's own computing costs on the chip, estimated at build time: the fast mode ran
    /// the sketch natively and charged simulated time only for the Arduino calls, so a sketch's own clock saw a CRC over 16 KB
    /// take 0 µs where the chip takes 3.9 ms (--esp32-compare's compute-heavy sketches). Each line of code already calls the
    /// runtime as it starts (RW_LINE, for breakpoints); it now says how many CPU cycles its statement costs, and every loop
    /// with a braced body charges its header and what of its body sits on its own line each time round (RW_COST). The cost
    /// is a count of the line's operations times a cycles-per-operation figure calibrated against the hardware-compatible
    /// mode's real-chip build, plus the known cost of the library calls the sketches lean on. Deterministic: the same sketch
    /// is charged the same, whatever the host's load.
    /// </summary>
    internal static class SketchCost
    {
        /// <summary>Cycles one operation (an identifier, a number, an operator) costs on the Xtensa LX6, calibrated (see docs).</summary>
        public const double CyclesPerOperation = 0.45;

        /// <summary>A call's own overhead, and what the common library calls cost (cycles, LX6 with its FPU).</summary>
        private const int CallCycles = 12;

        private static readonly Dictionary<string, int> Library = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["sinf"] = 210, ["cosf"] = 210, ["tanf"] = 160, ["atan2f"] = 200, ["expf"] = 140, ["logf"] = 140, ["powf"] = 260,
            ["sqrtf"] = 30, ["lroundf"] = 20, ["fabsf"] = 2,
            ["sin"] = 900, ["cos"] = 900, ["tan"] = 1100, ["atan2"] = 1300, ["exp"] = 1000, ["log"] = 1000, ["pow"] = 1900, ["sqrt"] = 400,
            ["snprintf"] = 4200, ["sprintf"] = 4200, ["printf"] = 2200, ["strlen"] = 40, ["strcmp"] = 40, ["memcpy"] = 60, ["memset"] = 50,
            ["qsort"] = 720000, ["malloc"] = 300, ["free"] = 200,
        };

        /// <summary>What the estimate is made of: a sketch built with another calibration is built afresh.</summary>
        public static string Stamp => CyclesPerOperation.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ";" + CallCycles + ";"
            + string.Join(",", Library.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));

        /// <summary>The cycles a stretch of code costs: its operations, its calls.</summary>
        public static int Of(char[] m, int from, int to)
        {
            double ops = 0;
            int extra = 0;
            int i = Math.Max(0, from);
            to = Math.Min(m.Length, to);
            while (i < to)
            {
                char c = m[i];
                if (char.IsWhiteSpace(c) || c == ';' || c == ',' || c == '{' || c == '}' || c == ')' || c == '(')
                {
                    i++;
                    continue;
                }

                if (char.IsLetter(c) || c == '_')
                {
                    int s = i;
                    while (i < to && (char.IsLetterOrDigit(m[i]) || m[i] == '_')) i++;
                    string word = new string(m, s, i - s);
                    int k = i;
                    while (k < to && char.IsWhiteSpace(m[k])) k++;
                    if (k < to && m[k] == '(' && !IsKeyword(word)) extra += CallCycles + (Library.TryGetValue(word, out int lib) ? lib : 0);
                    else if (!IsDeclaration(word)) ops++;
                    continue;
                }

                if (char.IsDigit(c))
                {
                    while (i < to && (char.IsLetterOrDigit(m[i]) || m[i] == '.' || m[i] == '_')) i++;
                    ops++;
                    continue;
                }

                // an operator, its second character with it (<<, +=, ->, ==)
                i++;
                if (i < to && "=<>&|+-".IndexOf(m[i]) >= 0) i++;
                ops++;
            }

            return (int)Math.Round(ops * CyclesPerOperation) + extra;
        }

        private static bool IsKeyword(string w) =>
            w is "if" or "for" or "while" or "switch" or "return" or "sizeof" or "do" or "catch";

        private static bool IsDeclaration(string w) =>
            w is "int" or "uint8_t" or "uint16_t" or "uint32_t" or "uint64_t" or "int8_t" or "int16_t" or "int32_t" or "int64_t" or "float" or "double"
                or "long" or "short" or "unsigned" or "signed" or "char" or "bool" or "const" or "static" or "volatile" or "auto" or "size_t" or "byte"
                or "else" or "case" or "default" or "break" or "continue" or "void" or "String";

        /// <summary>
        /// What each loop charges each time round, as text to insert at a place: just inside a braced body's '{' (its
        /// header's test and step and what of its body sits on the header's line; the rest of its body is charged by its own
        /// lines' hooks), or around a body of one statement on the header's line ("{ RW_COST(n); stmt; }").
        /// </summary>
        public static List<(int Position, string Text)> Loops(char[] m)
        {
            var list = new List<(int, string)>();
            for (int i = 0; i < m.Length; i++)
            {
                if (!IsWordAt(m, i, "for") && !IsWordAt(m, i, "while") && !IsWordAt(m, i, "do")) continue;
                bool isDo = IsWordAt(m, i, "do");
                int open, headerFrom = i + (isDo ? 2 : 0), headerTo;
                if (isDo)
                {
                    open = NextSignificant(m, i + 2);
                    if (open < 0 || m[open] != '{') continue;
                    headerTo = open;
                }
                else
                {
                    if (IsDoTail(m, i)) continue;   // the while of a do … while: the do's charge holds its test
                    int p = NextSignificant(m, i + (m[i] == 'f' ? 3 : 5));
                    if (p < 0 || m[p] != '(') continue;
                    int close = Match(m, p, '(', ')');
                    if (close < 0) continue;
                    headerTo = close + 1;
                    open = NextSignificant(m, close + 1);
                    if (open < 0) continue;
                    if (m[open] != '{')
                    {
                        // one statement: wrapped, when it ends on the header's line and holds no block or control of its own
                        int semi = open, depth = 0;
                        while (semi < m.Length && m[semi] != '\n' && !(m[semi] == ';' && depth == 0))
                        {
                            if (m[semi] == '(') depth++;
                            else if (m[semi] == ')') depth--;
                            semi++;
                        }

                        if (semi >= m.Length || m[semi] != ';' || m[open] == ';') continue;
                        string stmt = new string(m, open, semi - open);
                        if (stmt.IndexOf('{') >= 0 || HasControl(m, open, semi)) continue;
                        int n = Math.Max(1, Of(m, headerFrom, headerTo) + Of(m, open, semi) + 2);
                        list.Add((open, "{ RW_COST(" + n + "); "));
                        list.Add((semi + 1, " }"));
                        continue;
                    }
                }

                int end = Match(m, open, '{', '}');
                if (end < 0) continue;
                int lineEnd = Array.IndexOf(m, '\n', open);
                if (lineEnd < 0 || lineEnd > end) lineEnd = end;
                int cycles = Of(m, headerFrom, headerTo) + Line(m, open + 1, lineEnd) + 2;   // the branch back
                if (isDo)
                {
                    int w = NextSignificant(m, end + 1);
                    if (w >= 0 && IsWordAt(m, w, "while"))
                    {
                        int p = NextSignificant(m, w + 5);
                        int close = p >= 0 && m[p] == '(' ? Match(m, p, '(', ')') : -1;
                        if (close > 0) cycles += Of(m, p, close + 1);
                    }
                }

                list.Add((open + 1, " RW_COST(" + Math.Max(1, cycles) + ");"));
            }

            return list;
        }

        private static bool HasControl(char[] m, int from, int to)
        {
            for (int i = from; i < to; i++)
                if (IsWordAt(m, i, "if") || IsWordAt(m, i, "for") || IsWordAt(m, i, "while") || IsWordAt(m, i, "do") || IsWordAt(m, i, "switch") || IsWordAt(m, i, "return"))
                    return true;
            return false;
        }

        /// <summary>
        /// The cycles of the code a line's hook stands in front of: from the hook to the line's end, less what a loop on it
        /// charges each time round (from its header on) and a braced body on it (an if's: charged where it is entered … here
        /// left out, small).
        /// </summary>
        public static int Line(char[] m, int from, int lineEnd)
        {
            int to = lineEnd;
            for (int i = from; i < lineEnd; i++)
            {
                if ((IsWordAt(m, i, "for") || IsWordAt(m, i, "while") || IsWordAt(m, i, "do")) && !IsDoTail(m, i))
                {
                    to = i;   // the loop charges its header and body each time round
                    break;
                }

                if (m[i] == '{' && Before(m, i) == ')')
                {
                    to = i;
                    break;
                }
            }

            return Of(m, from, to);
        }

        private static char Before(char[] m, int i)
        {
            int k = i - 1;
            while (k >= 0 && char.IsWhiteSpace(m[k])) k--;
            return k >= 0 ? m[k] : '\0';
        }

        private static bool IsWordBefore(char[] m, int i, string word)
        {
            int k = i - 1;
            while (k >= 0 && char.IsWhiteSpace(m[k])) k--;
            int e = k;
            while (k >= 0 && (char.IsLetterOrDigit(m[k]) || m[k] == '_')) k--;
            return e - k == word.Length && new string(m, k + 1, word.Length) == word;
        }

        private static bool IsDoTail(char[] m, int whileAt)
        {
            int k = whileAt - 1;
            while (k >= 0 && char.IsWhiteSpace(m[k])) k--;
            if (k < 0 || m[k] != '}') return false;
            int depth = 0;
            for (int j = k; j >= 0; j--)
            {
                if (m[j] == '}') depth++;
                else if (m[j] == '{' && --depth == 0) return IsWordBefore(m, j, "do");
            }

            return false;
        }

        private static bool IsWordAt(char[] m, int i, string w)
        {
            if (i + w.Length > m.Length) return false;
            for (int k = 0; k < w.Length; k++)
                if (m[i + k] != w[k]) return false;
            bool startOk = i == 0 || !(char.IsLetterOrDigit(m[i - 1]) || m[i - 1] == '_');
            bool endOk = i + w.Length == m.Length || !(char.IsLetterOrDigit(m[i + w.Length]) || m[i + w.Length] == '_');
            return startOk && endOk;
        }

        private static int NextSignificant(char[] m, int i)
        {
            while (i < m.Length && char.IsWhiteSpace(m[i])) i++;
            return i < m.Length ? i : -1;
        }

        private static int Match(char[] m, int open, char o, char c)
        {
            int depth = 0;
            for (int i = open; i < m.Length; i++)
            {
                if (m[i] == o) depth++;
                else if (m[i] == c && --depth == 0) return i;
            }

            return -1;
        }
    }
}
