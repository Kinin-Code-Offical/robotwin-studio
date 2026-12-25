using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>[plc-vars] One declared variable as the variable table shows it.</summary>
    public sealed class StVariable
    {
        /// <summary>The block it sits in: VAR, VAR_GLOBAL, VAR_INPUT, VAR_OUTPUT, VAR_IN_OUT, VAR_TEMP.</summary>
        public string Section { get; set; } = "VAR";

        /// <summary>[tablo-blok] What its block is besides (CONSTANT, RETAIN); empty when nothing.</summary>
        public string Qualifier { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>Its address ("%IX0.0", "%QX0.2", "%MW3"); empty when it has none.</summary>
        public string Location { get; set; } = string.Empty;

        /// <summary>Its type as written ("BOOL", "INT", "TON", "ARRAY[1..8] OF INT").</summary>
        public string Type { get; set; } = "BOOL";

        /// <summary>Its initial value as written (":= 5"), without the ":="; empty when none.</summary>
        public string Initial { get; set; } = string.Empty;

        /// <summary>The comment on its line, without (* *); empty when none.</summary>
        public string Comment { get; set; } = string.Empty;

        /// <summary>The line as a VAR block holds it: <c>Name AT %IX0.0 : BOOL := TRUE; (* … *)</c>.</summary>
        public string ToLine()
        {
            var sb = new StringBuilder(Name);
            if (Location.Length > 0) sb.Append(" AT ").Append(Location);
            sb.Append(" : ").Append(Type.Length > 0 ? Type : "BOOL");
            if (Initial.Length > 0) sb.Append(" := ").Append(Initial);
            sb.Append(';');
            if (Comment.Length > 0) sb.Append(" (* ").Append(Comment.Replace("*)", "* )").Replace('\n', ' ').Replace("\r", string.Empty)).Append(" *)");
            return sb.ToString();
        }
    }

    /// <summary>
    /// [plc-vars] A program's VAR … END_VAR blocks as a table and back: each one-variable line becomes a row (section, name,
    /// address, type, initial value, comment); what the table cannot hold (several names on a line, a TYPE block, the code)
    /// is kept as it was, and so is the inside of the program's own function blocks, whose variables are theirs. A row keeps
    /// its variable's line, and a line whose row says the same is not written again: switching between the table and the text
    /// loses nothing.
    /// </summary>
    public static class StDeclarations
    {
        private static readonly Regex Line = new Regex(
            @"^\s*(?<name>[A-Za-z_À-ɏ][A-Za-z0-9_À-ɏ]*)\s*(?:AT\s+(?<at>%[A-Za-z]+[0-9.]*))?\s*:\s*(?<type>[^:;]+?)\s*(?::=\s*(?<init>[^;]+?))?\s*;\s*(?:\(\*(?<comment>.*?)\*\)|//(?<comment>.*))?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>One line of a block that the table holds: where it stands and what it says.</summary>
        private sealed class Slot
        {
            public int Start, End;
            public StVariable Row = new StVariable();
            public Place Place = null!;
        }

        /// <summary>One of the program's own blocks: from its VAR to behind its END_VAR.</summary>
        private sealed class Place
        {
            public string Section = "VAR", Qualifier = string.Empty;
            public int Start, Body, BodyEnd, End;
            public readonly List<Slot> Slots = new List<Slot>();
        }

        /// <summary>The variables of the program's own VAR blocks in <paramref name="text"/>, in order (lines the table cannot hold are left out).</summary>
        public static List<StVariable> Read(string text) => Places((text ?? string.Empty).Replace("\r", string.Empty)).SelectMany(p => p.Slots).Select(s => s.Row).ToList();

        /// <summary>What a match covers as blanks, the lines kept: every place stays where it was.</summary>
        private static string Blank(Match m) => string.Concat(m.Value.Select(c => c == '\n' ? '\n' : ' '));

        /// <summary>[tablo-blok] The program's own blocks: what stands in a comment, a text, a FUNCTION_BLOCK, a FUNCTION or a TYPE is not one of them.</summary>
        private static List<Place> Places(string text)
        {
            string bare = Aside.Replace(text, Blank), own = Units.Replace(bare, Blank);
            var places = new List<Place>();
            foreach (Match b in Block.Matches(own))
            {
                var body = b.Groups["body"];
                string words = Qualifiers.Match(body.Value).Value;
                var place = new Place
                {
                    Section = own.Substring(b.Index, body.Index - b.Index).ToUpperInvariant(), Qualifier = Regex.Replace(words.Trim(), "\\s+", " ").ToUpperInvariant(),
                    Start = b.Index, Body = body.Index + words.TrimEnd().Length, BodyEnd = body.Index + body.Length, End = b.Index + b.Length
                };
                places.Add(place);
                bool whole = true;   // no declaration goes on from the line before
                for (int at = place.Body; at <= place.BodyEnd;)
                {
                    int end = text.IndexOf('\n', at, place.BodyEnd - at);
                    if (end < 0) end = place.BodyEnd;
                    string raw = text.Substring(at, end - at), code = own.Substring(at, end - at);
                    var m = Line.Match(raw);
                    if (whole && m.Success && code[m.Groups["name"].Index] != ' ' && code.IndexOf(';') >= 0)
                        place.Slots.Add(new Slot
                        {
                            Start = at, End = end, Place = place,
                            Row = new StVariable
                            {
                                Section = place.Section, Qualifier = place.Qualifier, Name = m.Groups["name"].Value, Location = m.Groups["at"].Value.ToUpperInvariant(),
                                Type = m.Groups["type"].Value.Trim(), Initial = m.Groups["init"].Value.Trim(), Comment = m.Groups["comment"].Value.Trim()
                            }
                        });
                    if (code.Trim().Length > 0) whole = code.TrimEnd().EndsWith(";", StringComparison.Ordinal);
                    at = end + 1;
                }
            }

            return places;
        }

        private static readonly Regex Qualifiers = new Regex(@"^(?:\s*\b(?:NON_RETAIN|RETAIN|CONSTANT|PERSISTENT)\b)*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Aside = new Regex(@"\(\*.*?\*\)|//[^\n]*|'(?:\$.|[^'$\n])*'", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static readonly Regex Units = new Regex(@"\b(?<unit>FUNCTION_BLOCK|FUNCTION|TYPE)\b.*?\bEND_\k<unit>\b", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Block = new Regex(@"\bVAR(?:_\w+)?\b(?<body>.*?)\bEND_VAR\b", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Named = new Regex(@"^\s*(?:(?:RETAIN|CONSTANT)\s+)*(?<names>[^:]+?)\s*(?:\bAT\b[^:]*)?:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>[fbd-tur] Every variable the program itself declares, however the lines are broken (several names before one type too).</summary>
        public static List<string> Names(string text)
        {
            string plain = Units.Replace(Aside.Replace(text ?? string.Empty, " "), " ");
            return Block.Matches(plain).Cast<Match>().SelectMany(b => b.Groups["body"].Value.Split(';')).Select(d => Named.Match(d)).Where(m => m.Success)
                .SelectMany(m => m.Groups["names"].Value.Split(',')).Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
        }

        /// <summary>
        /// <paramref name="text"/> with its VAR blocks' table-held lines saying what <paramref name="rows"/> say. A row stands on
        /// the line of the variable of its name, one renamed on the line it had; a new one, or one given another section, goes
        /// into that section's first block behind the row before it, and a section the program does not have yet gets a block of
        /// its own before the code. A line without a row goes, and a block with nothing left in it.
        /// </summary>
        public static string Write(string text, IReadOnlyList<StVariable> rows)
        {
            text = (text ?? string.Empty).Replace("\r", string.Empty);
            var places = Places(text);
            var slots = places.SelectMany(p => p.Slots).ToList();
            var on = Match(slots, rows);
            var edits = new List<(int Start, int End, string Text)>();
            var missing = new List<StVariable>();
            var wanted = places.ToDictionary(p => p, _ => new List<StVariable>());
            foreach (var row in rows)
            {
                bool stays = on.TryGetValue(row, out var held) && Belongs(row, held.Place);
                var place = stays ? held!.Place : places.FirstOrDefault(p => Belongs(row, p));
                if (!stays) on.Remove(row);
                if (place == null) missing.Add(row);
                else wanted[place].Add(row);
            }

            foreach (var place in places)
            {
                var here = wanted[place];
                var staying = here.Where(on.ContainsKey).ToList();
                var lines = staying.Select(r => on[r]).OrderBy(s => s.Start).ToList();
                for (int i = 0; i < staying.Count; i++) on[staying[i]] = lines[i];   // the rows put in another order: the lines too
                var gone = place.Slots.Except(lines).ToList();
                if (place.Slots.Count > 0 && here.Count == 0 && Rest(text, place).Length == 0)
                {
                    int from = LineStart(text, place.Start), to = place.End;
                    if (text.Substring(from, place.Start - from).Trim().Length > 0) from = place.Start;
                    if (to < text.Length && text[to] == '\n') to++;
                    edits.Add((from, to, string.Empty));
                    continue;
                }

                string indent = place.Slots.Select(s => text.Substring(s.Start, s.End - s.Start)).Where(l => Indented(l)).Select(l => l.Substring(0, l.Length - l.TrimStart().Length)).FirstOrDefault() ?? "    ";
                foreach (var s in gone)
                    edits.Add(s.Start > place.Body && s.End < place.BodyEnd ? (s.Start, s.End + 1, string.Empty) : (s.Start, s.End, " "));
                foreach (var r in staying)
                {
                    var s = on[r];
                    string raw = text.Substring(s.Start, s.End - s.Start);
                    if (!Says(r, s.Row))
                        edits.Add((s.Start, s.End, raw.Substring(0, raw.Length - raw.TrimStart().Length) + r.ToLine() + raw.Substring(raw.TrimEnd().Length)));
                }

                // the new ones behind the row before them, or before the first one there is
                for (int i = 0; i < here.Count;)
                {
                    if (on.ContainsKey(here[i]))
                    {
                        i++;
                        continue;
                    }

                    int n = here.Skip(i).TakeWhile(r => !on.ContainsKey(r)).Count();
                    string added = string.Join("\n", here.Skip(i).Take(n).Select(r => indent + r.ToLine()));
                    int at = i > 0 ? on[here[i - 1]].End : i + n < here.Count ? on[here[i + n]].Start : -1;
                    if (at < 0) at = text.IndexOf('\n', place.Body, place.BodyEnd - place.Body) is var first && first >= 0 ? first : place.Body;
                    bool before = i == 0 && n < here.Count && at > place.Body;   // whole lines before a line of their own
                    edits.Add((at, at, before ? added + "\n" : "\n" + added + (at == place.BodyEnd || at == place.Body ? "\n" : string.Empty)));
                    i += n;
                }
            }

            if (missing.Count > 0)
            {
                string made = string.Join("\n", missing.GroupBy(r => Heading(r)).Select(g => g.Key + "\n" + string.Join("\n", g.Select(r => "    " + r.ToLine())) + "\nEND_VAR"));
                int at = places.Count > 0 ? places[places.Count - 1].End : BeforeCode(text);
                bool top = text.Substring(0, at).Trim().Length == 0;
                edits.Add(top ? (0, 0, made + (text.Length > 0 && text[0] != '\n' ? "\n" : string.Empty)) : (at, at, "\n" + made));
            }

            // from the last to the first: what comes before stays where it was read
            var sb = new StringBuilder(text);
            foreach (var e in edits.Select((e, i) => (e, i)).OrderByDescending(x => x.e.Start).ThenByDescending(x => x.e.End).ThenByDescending(x => x.i).Select(x => x.e))
                sb.Remove(e.Start, e.End - e.Start).Insert(e.Start, e.Text);
            return sb.ToString();
        }

        private static bool Indented(string line) => line.Length > 0 && line[0] is ' ' or '\t' && line.Trim().Length > 0;

        /// <summary>Which line each row stands on: its name's, or, renamed (all but its name the same), the one between its neighbours' that no row names any more.</summary>
        private static Dictionary<StVariable, Slot> Match(List<Slot> slots, IReadOnlyList<StVariable> rows)
        {
            var on = new Dictionary<StVariable, Slot>();
            var free = slots.ToList();
            foreach (var row in rows)
                if (free.FirstOrDefault(s => string.Equals(s.Row.Name, row.Name, StringComparison.OrdinalIgnoreCase)) is { } named)
                {
                    on[row] = named;
                    free.Remove(named);
                }

            for (int i = 0; i < rows.Count && free.Count > 0; i++)
            {
                if (on.ContainsKey(rows[i])) continue;
                int after = i > 0 && on.TryGetValue(rows[i - 1], out var before) ? slots.IndexOf(before) : i > 0 ? slots.Count : -1;
                var next = rows.Skip(i + 1).FirstOrDefault(on.ContainsKey);
                int until = next != null ? slots.IndexOf(on[next]) : slots.Count;
                if (free.FirstOrDefault(s => slots.IndexOf(s) is var k && k > after && k < until && Belongs(rows[i], s.Place) && Renamed(rows[i], s.Row)) is not { } had) continue;
                on[rows[i]] = had;
                free.Remove(had);
            }

            return on;
        }

        private static bool Renamed(StVariable now, StVariable was) =>
            (now.Type, now.Location, now.Initial, now.Comment) == (was.Type, was.Location, was.Initial, was.Comment);

        private static string Heading(StVariable r) => ((r.Section.Length > 0 ? r.Section : "VAR") + (r.Qualifier.Length > 0 ? " " + r.Qualifier : string.Empty)).ToUpperInvariant();

        private static bool Belongs(StVariable r, Place p) => Heading(r) == p.Section + (p.Qualifier.Length > 0 ? " " + p.Qualifier : string.Empty);

        private static bool Says(StVariable a, StVariable b) => a.ToLine() == b.ToLine();

        /// <summary>What a block holds besides its table lines.</summary>
        private static string Rest(string text, Place place)
        {
            var sb = new StringBuilder();
            int at = place.Body;
            foreach (var s in place.Slots)
            {
                sb.Append(text, at, s.Start - at);
                at = s.End;
            }

            return sb.Append(text, at, place.BodyEnd - at).ToString().Trim();
        }

        private static int LineStart(string text, int at) => at <= 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;

        /// <summary>Where a program's first block goes: behind its heading comment and its own function blocks, before the code.</summary>
        private static int BeforeCode(string text)
        {
            string bare = Aside.Replace(text, Blank), own = Units.Replace(bare, Blank);
            int code = 0;
            while (code < own.Length && char.IsWhiteSpace(own[code])) code++;
            var program = Regex.Match(own.Substring(code), @"^PROGRAM\s+\w+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (program.Success) return code + program.Length;
            var unit = Units.Matches(bare).Cast<Match>().LastOrDefault(u => u.Index < code);
            if (unit != null) return unit.Index + unit.Length;
            var words = Aside.Match(text);
            return words.Success && words.Index == 0 && text[0] != '\'' ? words.Length : 0;
        }

        /// <summary>Whether <paramref name="name"/> is a valid identifier for a new variable.</summary>
        public static bool IsName(string name) => Regex.IsMatch(name ?? string.Empty, @"^[A-Za-z_À-ɏ][A-Za-z0-9_À-ɏ]*$");
    }
}
