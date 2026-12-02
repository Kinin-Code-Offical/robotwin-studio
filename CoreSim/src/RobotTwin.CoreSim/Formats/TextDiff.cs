using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>[d16-9] How a row of a side-by-side comparison differs.</summary>
    public enum DiffKind
    {
        Same,
        Removed,
        Added,
        Changed,

        /// <summary>Unchanged lines left out between two changes (the row says how many).</summary>
        Skipped
    }

    /// <summary>[d16-9] One row of a side-by-side comparison: the old line, the new one, their line numbers (0: none).</summary>
    public sealed class DiffRow
    {
        public DiffRow(DiffKind kind, string? left, string? right, int leftLine, int rightLine)
        {
            Kind = kind;
            Left = left;
            Right = right;
            LeftLine = leftLine;
            RightLine = rightLine;
        }

        public DiffKind Kind { get; }
        public string? Left { get; }
        public string? Right { get; }
        public int LeftLine { get; }
        public int RightLine { get; }
    }

    /// <summary>
    /// [d16-9] Two texts compared line by line, as git's diff does (Myers' shortest edit script, O((n + m)·d)): the rows side
    /// by side, a removed line beside the line added in its place, and the unchanged stretches folded to a few lines of
    /// context round each change.
    /// </summary>
    public static class TextDiff
    {
        public static List<DiffRow> SideBySide(string oldText, string newText, int context = 3)
        {
            var a = Lines(oldText);
            var b = Lines(newText);
            var ops = Script(a, b);
            // pair a run of removals with the run of additions that follows: they are the same lines, changed
            var rows = new List<DiffRow>();
            int i = 0, j = 0, k = 0;
            while (k < ops.Count)
            {
                if (ops[k] == '=')
                {
                    rows.Add(new DiffRow(DiffKind.Same, a[i], b[j], i + 1, j + 1));
                    i++;
                    j++;
                    k++;
                    continue;
                }

                int dels = 0, adds = 0;
                while (k + dels < ops.Count && ops[k + dels] == '-') dels++;
                while (k + dels + adds < ops.Count && ops[k + dels + adds] == '+') adds++;
                int pairs = Math.Min(dels, adds);
                for (int p = 0; p < pairs; p++) rows.Add(new DiffRow(DiffKind.Changed, a[i + p], b[j + p], i + p + 1, j + p + 1));
                for (int p = pairs; p < dels; p++) rows.Add(new DiffRow(DiffKind.Removed, a[i + p], null, i + p + 1, 0));
                for (int p = pairs; p < adds; p++) rows.Add(new DiffRow(DiffKind.Added, null, b[j + p], 0, j + p + 1));
                i += dels;
                j += adds;
                k += dels + adds;
            }

            return context < 0 ? rows : Fold(rows, context);
        }

        /// <summary>How many lines were removed and added (a changed line counts as one of each).</summary>
        public static (int Removed, int Added) Count(IEnumerable<DiffRow> rows)
        {
            int r = 0, a = 0;
            foreach (var x in rows)
            {
                if (x.Kind == DiffKind.Removed || x.Kind == DiffKind.Changed) r++;
                if (x.Kind == DiffKind.Added || x.Kind == DiffKind.Changed) a++;
            }

            return (r, a);
        }

        private static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

        /// <summary>The unchanged rows more than <paramref name="context"/> away from a change, folded into one row each stretch.</summary>
        private static List<DiffRow> Fold(List<DiffRow> rows, int context)
        {
            var keep = new bool[rows.Count];
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].Kind == DiffKind.Same) continue;
                for (int c = Math.Max(0, r - context); c <= Math.Min(rows.Count - 1, r + context); c++) keep[c] = true;
            }

            var folded = new List<DiffRow>();
            int skipped = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                if (keep[r] || rows[r].Kind != DiffKind.Same)
                {
                    if (skipped > 0) folded.Add(new DiffRow(DiffKind.Skipped, null, null, skipped, 0));
                    skipped = 0;
                    folded.Add(rows[r]);
                }
                else skipped++;
            }

            if (skipped > 0) folded.Add(new DiffRow(DiffKind.Skipped, null, null, skipped, 0));
            return folded;
        }

        /// <summary>Myers' greedy shortest edit script: '=' keep, '-' remove from a, '+' add from b.</summary>
        internal static List<char> Script(string[] a, string[] b)
        {
            // the common head and tail first: most of two versions of a file is the same
            int head = 0;
            while (head < a.Length && head < b.Length && a[head] == b[head]) head++;
            int tail = 0;
            while (tail < a.Length - head && tail < b.Length - head && a[a.Length - 1 - tail] == b[b.Length - 1 - tail]) tail++;
            int n = a.Length - head - tail, m = b.Length - head - tail;
            var result = new List<char>(a.Length + b.Length);
            result.AddRange(Enumerable.Repeat('=', head));
            if (n == 0 || m == 0)
            {
                result.AddRange(Enumerable.Repeat('-', n));
                result.AddRange(Enumerable.Repeat('+', m));
            }
            else
            {
                result.AddRange(Middle(a, head, n, b, head, m));
            }

            result.AddRange(Enumerable.Repeat('=', tail));
            return result;
        }

        private static List<char> Middle(string[] a, int a0, int n, string[] b, int b0, int m)
        {
            int max = n + m, offset = max;
            var v = new int[2 * max + 2];
            var trace = new List<int[]>();
            int found = -1;
            const int Limit = 3000;   // edits beyond this: the middle is shown as replaced whole (memory stays a few MB)
            for (int d = 0; d <= Math.Min(max, Limit) && found < 0; d++)
            {
                trace.Add((int[])v.Clone());
                for (int k = -d; k <= d; k += 2)
                {
                    int x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1]) ? v[offset + k + 1] : v[offset + k - 1] + 1;
                    int y = x - k;
                    while (x < n && y < m && a[a0 + x] == b[b0 + y])
                    {
                        x++;
                        y++;
                    }

                    v[offset + k] = x;
                    if (x >= n && y >= m)
                    {
                        found = d;
                        break;
                    }
                }
            }

            var ops = new List<char>();
            if (found < 0)
            {
                ops.AddRange(Enumerable.Repeat('-', n));
                ops.AddRange(Enumerable.Repeat('+', m));
                return ops;
            }

            // walk back through the trace from the end to the start
            int cx = n, cy = m;
            for (int d = found; d > 0; d--)
            {
                var pv = trace[d];
                int k = cx - cy;
                int prevK = k == -d || (k != d && pv[offset + k - 1] < pv[offset + k + 1]) ? k + 1 : k - 1;
                int prevX = pv[offset + prevK], prevY = prevX - prevK;
                while (cx > prevX && cy > prevY)
                {
                    ops.Add('=');
                    cx--;
                    cy--;
                }

                ops.Add(cx == prevX ? '+' : '-');
                cx = prevX;
                cy = prevY;
            }

            while (cx > 0 && cy > 0)
            {
                ops.Add('=');
                cx--;
                cy--;
            }

            ops.Reverse();
            return ops;
        }
    }
}
