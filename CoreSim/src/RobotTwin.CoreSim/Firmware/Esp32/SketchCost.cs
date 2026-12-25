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

        /// <summary>
        /// [d8-2-2] What arithmetic on a float costs besides: the FPU gives its result four cycles later, a constant is loaded
        /// and moved over to it, and a quotient is a routine's. The chip has no double: each of its operations is libgcc's.
        /// </summary>
        private const int FloatOperation = 3, FloatConstant = 4, FloatDivision = 45, DoubleOperation = 75, DoubleDivision = 590;

        /// <summary>
        /// A call's own overhead, and what the common library calls cost besides (cycles, LX6 with its FPU): the toolchain's own
        /// newlib measured on the hardware-compatible mode's core, arguments 0.137 … 5.5, strings of 40 characters.
        /// </summary>
        private const int CallCycles = 12;

        private static readonly Dictionary<string, int> Library = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["sinf"] = 185, ["cosf"] = 185, ["tanf"] = 270, ["atan2f"] = 315, ["expf"] = 245, ["logf"] = 210, ["powf"] = 665,
            ["sqrtf"] = 75, ["lroundf"] = 28, ["fabsf"] = 2,
            ["sin"] = 2050, ["cos"] = 2050, ["tan"] = 3790, ["atan2"] = 3400, ["exp"] = 2360, ["log"] = 2470, ["pow"] = 8060, ["sqrt"] = 1030,
            ["snprintf"] = 4900, ["sprintf"] = 4900, ["printf"] = 2600, ["strlen"] = 85, ["strcmp"] = 105, ["memcpy"] = 40, ["memset"] = 35,
            ["malloc"] = 300, ["free"] = 200,
        };

        /// <summary>What the estimate is made of: a sketch built with another calibration is built afresh.</summary>
        public static string Stamp => CyclesPerOperation.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ";" + CallCycles + ";"
            + FloatOperation + ";" + FloatConstant + ";" + FloatDivision + ";" + DoubleOperation + ";" + DoubleDivision + ";sort;"
            + string.Join(",", Library.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));

        /// <summary>
        /// The names the sketch declares as float or double (variables, arrays, parameters, functions): an operation beside one
        /// is the FPU's, or libgcc's. A name declared as both anywhere counts as float; a class's members go by their name too.
        /// </summary>
        public static Dictionary<string, bool> Floats(char[] m)
        {
            var doubles = new Dictionary<string, bool>(StringComparer.Ordinal);
            for (int i = 0; i < m.Length; i++)
            {
                bool isDouble = IsWordAt(m, i, "double");
                if (!isDouble && !IsWordAt(m, i, "float")) continue;
                i += isDouble ? 6 : 5;
                // the declarators up to the ';', the ')' or the body, one after each comma outside brackets
                bool given = false;   // past the declarator's '='
                for (int depth = 0, next = 1; i < m.Length; i++)
                {
                    char c = m[i];
                    if (c == ';' || (c == ')' && depth == 0) || (c == '{' && depth == 0 && next == 0 && Before(m, i) == ')')) break;
                    if (c == '(' || c == '[' || c == '{')
                    {
                        if (next == 1) break;   // a cast, a template's argument
                        if (c == '(' && depth == 0 && !given) break;   // a function: its parameters say their own types
                        depth++;
                    }
                    else if (c == ')' || c == ']' || c == '}') depth--;
                    else if (c == '=' && depth == 0) given = true;
                    else if (c == ',' && depth == 0) (next, given) = (1, false);
                    else if (c == '>' && next == 1) break;
                    else if (char.IsLetter(c) || c == '_')
                    {
                        int s = i;
                        while (i < m.Length && (char.IsLetterOrDigit(m[i]) || m[i] == '_')) i++;
                        string word = new string(m, s, i - s);
                        i--;
                        if (next == 0 || word is "const" or "volatile") continue;
                        if (IsDeclaration(word))
                        {
                            i = s - 1;   // the next parameter's own type
                            break;
                        }

                        doubles[word] = isDouble && (!doubles.TryGetValue(word, out bool was) || was);
                        next = 0;
                    }
                }
            }

            return doubles;
        }

        /// <summary>The kind of value at a place, read forwards or backwards over brackets: 0 an integer or unknown, 1 float, 2 double.</summary>
        private static int Kind(char[] m, int i, int step, Dictionary<string, bool> floats)
        {
            while (i >= 0 && i < m.Length && (m[i] == ' ' || m[i] == '\t' || (step > 0 && (m[i] == '(' || m[i] == '-')) || (step < 0 && m[i] == ')'))) i += step;
            if (step < 0 && i >= 0 && m[i] == ']')
            {
                for (int depth = 0; i >= 0; i--)
                {
                    if (m[i] == ']') depth++;
                    else if (m[i] == '[' && --depth == 0) break;
                }

                i--;
            }

            int a = i;
            while (i >= 0 && i < m.Length && (char.IsLetterOrDigit(m[i]) || m[i] == '_' || m[i] == '.')) i += step;
            if (i == a) return 0;
            string word = step > 0 ? new string(m, a, i - a) : new string(m, i + 1, a - i);
            if (char.IsDigit(word[0]) || word[0] == '.') return IsFloatNumber(word) ? word.EndsWith("f", StringComparison.OrdinalIgnoreCase) ? 1 : 2 : 0;
            word = word.Substring(word.LastIndexOf('.') + 1);
            return floats.TryGetValue(word, out bool isDouble) ? isDouble ? 2 : 1 : 0;
        }

        private static bool IsFloatNumber(string word) => word.IndexOf('.') >= 0 && !word.StartsWith("0x", StringComparison.OrdinalIgnoreCase);

        /// <summary>qsort of n things: about 42 n log₂ n cycles with a short comparison; 100 of them when the sketch does not say a number.</summary>
        private static int Sort(char[] m, int open, int to)
        {
            int depth = 0, argument = 0;
            for (int i = open; i < to; i++)
            {
                if (m[i] == '(' || m[i] == '[') depth++;
                else if (m[i] == ')' || m[i] == ']') depth--;
                else if (m[i] == ',' && depth == 1 && ++argument == 1)
                {
                    int s = NextSignificant(m, i + 1), e = s;
                    while (e >= 0 && e < to && char.IsDigit(m[e])) e++;
                    if (s >= 0 && e > s && e - s < 7 && NextSignificant(m, e) is int after && after >= 0 && m[after] == ',')
                    {
                        double n = Math.Max(2, int.Parse(new string(m, s, e - s), System.Globalization.CultureInfo.InvariantCulture));
                        return (int)(42 * n * Math.Log(n, 2));
                    }

                    break;
                }
            }

            return 28000;
        }

        /// <summary>The cycles a stretch of code costs: its operations, its calls.</summary>
        public static int Of(char[] m, int from, int to, Dictionary<string, bool> floats)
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
                    if (k < to && m[k] == '(' && !IsKeyword(word)) extra += CallCycles + (word == "qsort" ? Sort(m, k, to) : Library.TryGetValue(word, out int lib) ? lib : 0);
                    else if (!IsDeclaration(word)) ops++;
                    continue;
                }

                if (char.IsDigit(c))
                {
                    int s = i;
                    while (i < to && (char.IsLetterOrDigit(m[i]) || m[i] == '.' || m[i] == '_')) i++;
                    ops++;
                    if (IsFloatNumber(new string(m, s, i - s))) extra += FloatConstant;
                    continue;
                }

                // an operator, its second character with it (<<, +=, ->, ==)
                int at = i++;
                if (i < to && "=<>&|+-".IndexOf(m[i]) >= 0) i++;
                ops++;
                if ((c == '+' || c == '-' || c == '*' || c == '/') && m[i - 1] != '>' && !(i - at == 2 && m[at + 1] == c))
                {
                    int kind = Math.Max(Kind(m, at - 1, -1, floats), Kind(m, i, 1, floats));
                    if (kind == 1) extra += c == '/' ? FloatDivision : FloatOperation;
                    else if (kind == 2) extra += c == '/' ? DoubleDivision : DoubleOperation;
                }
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
        public static List<(int Position, string Text)> Loops(char[] m, Dictionary<string, bool> floats)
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
                        int n = Math.Max(1, Of(m, headerFrom, headerTo, floats) + Of(m, open, semi, floats) + 2);
                        list.Add((open, "{ RW_COST(" + n + "); "));
                        list.Add((semi + 1, " }"));
                        continue;
                    }
                }

                int end = Match(m, open, '{', '}');
                if (end < 0) continue;
                int lineEnd = Array.IndexOf(m, '\n', open);
                if (lineEnd < 0 || lineEnd > end) lineEnd = end;
                int cycles = Of(m, headerFrom, headerTo, floats) + Line(m, open + 1, lineEnd, floats) + 2;   // the branch back
                if (isDo)
                {
                    int w = NextSignificant(m, end + 1);
                    if (w >= 0 && IsWordAt(m, w, "while"))
                    {
                        int p = NextSignificant(m, w + 5);
                        int close = p >= 0 && m[p] == '(' ? Match(m, p, '(', ')') : -1;
                        if (close > 0) cycles += Of(m, p, close + 1, floats);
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
        public static int Line(char[] m, int from, int lineEnd, Dictionary<string, bool> floats)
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

            return Of(m, from, to, floats);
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

        internal static bool IsDoTail(char[] m, int whileAt)
        {
            int k = whileAt - 1;
            while (k >= 0 && char.IsWhiteSpace(m[k])) k--;
            if (k < 0) return false;
            if (m[k] == ';')
            {
                // a do without braces: the one statement before begins with it
                int s = k - 1;
                for (int open = 0; s >= 0; s--)
                {
                    if (m[s] == ')') open++;
                    else if (m[s] == '(') open--;
                    else if (open == 0 && (m[s] == ';' || m[s] == '{' || m[s] == '}')) break;
                }

                for (s++; s < k && char.IsWhiteSpace(m[s]);) s++;
                return IsWordAt(m, s, "do");
            }

            if (m[k] != '}') return false;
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
