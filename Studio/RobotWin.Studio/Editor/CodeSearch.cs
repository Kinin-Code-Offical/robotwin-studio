using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace RobotWin.Studio.Editor
{
    /// <summary>What a search in the code looks for: the text, and whether case, whole words or a regular expression count.</summary>
    public readonly record struct CodeQuery(string Text, bool MatchCase = false, bool WholeWord = false, bool Regex = false);

    /// <summary>
    /// [kod-bul-degistir] Finding and replacing in a sketch, apart from the editor so it is tested on its own: the matches of a
    /// query (at most <see cref="Limit"/>), one replaced, all replaced; a regular expression's groups ($1) work in the
    /// replacement. An invalid expression finds nothing and says why.
    /// </summary>
    public static class CodeSearch
    {
        /// <summary>The most matches counted (the counter reads "10 000+" past it).</summary>
        public const int Limit = 10000;

        /// <summary>The query as a .NET expression; null with the reason when it is not a valid one.</summary>
        public static Regex? Compile(CodeQuery q, out string? error)
        {
            error = null;
            if (string.IsNullOrEmpty(q.Text)) return null;
            string pattern = q.Regex ? q.Text : System.Text.RegularExpressions.Regex.Escape(q.Text);
            if (q.WholeWord) pattern = @"(?<![\p{L}\p{N}_])(?:" + pattern + @")(?![\p{L}\p{N}_])";
            var options = RegexOptions.Multiline | (q.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            try
            {
                // (an expression can take for ever over a text; plain words cannot, and a busy computer cut their search short)
                return new Regex(pattern, options, q.Regex ? TimeSpan.FromMilliseconds(250) : Regex.InfiniteMatchTimeout);
            }
            catch (ArgumentException ex)
            {
                error = Shell.Lang.Of(ex);
                return null;
            }
        }

        /// <summary>The matches in the text, in order (empty matches of an expression are skipped); <paramref name="more"/> when the limit cut them.</summary>
        public static List<(int Start, int Length)> Find(string text, CodeQuery q, out bool more, out string? error)
        {
            var found = new List<(int, int)>();
            more = false;
            var re = Compile(q, out error);
            if (re == null) return found;
            try
            {
                for (var m = re.Match(text); m.Success; m = m.NextMatch())
                {
                    if (m.Length == 0) continue;
                    if (found.Count == Limit)
                    {
                        more = true;
                        break;
                    }

                    found.Add((m.Index, m.Length));
                }
            }
            catch (RegexMatchTimeoutException)
            {
                more = true;   // what was found before the time ran out stays
            }

            return found;
        }

        /// <summary>What one match turns into: the replacement as written, or with the expression's groups put in.</summary>
        public static string Replacement(string text, (int Start, int Length) match, CodeQuery q, string replacement)
        {
            if (!q.Regex) return replacement;
            var re = Compile(q, out _);
            if (re == null) return replacement;
            var m = re.Match(text, match.Start);
            return m.Success && m.Index == match.Start ? m.Result(replacement) : replacement;
        }

        /// <summary>Every match replaced at once: the new text and how many were replaced.</summary>
        public static (string Text, int Count) ReplaceAll(string text, CodeQuery q, string replacement)
        {
            var matches = Find(text, q, out _, out _);
            if (matches.Count == 0) return (text, 0);
            var sb = new StringBuilder(text.Length);
            int at = 0;
            foreach (var m in matches)
            {
                sb.Append(text, at, m.Start - at);
                sb.Append(Replacement(text, m, q, replacement));
                at = m.Start + m.Length;
            }

            sb.Append(text, at, text.Length - at);
            return (sb.ToString(), matches.Count);
        }

        /// <summary>The match at or after <paramref name="from"/> (wrapping to the first), or before it going back; -1 when there is none.</summary>
        public static int Next(IReadOnlyList<(int Start, int Length)> matches, int from, bool back)
        {
            if (matches.Count == 0) return -1;
            if (!back)
            {
                for (int i = 0; i < matches.Count; i++)
                    if (matches[i].Start >= from) return i;
                return 0;
            }

            for (int i = matches.Count - 1; i >= 0; i--)
                if (matches[i].Start < from) return i;
            return matches.Count - 1;
        }
    }
}
