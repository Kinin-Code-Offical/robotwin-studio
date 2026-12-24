using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Formats;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yaml] The settings files beside robot descriptions: every shape they come in is read as it is meant, and what cannot be read
    /// is refused with its line. (The reader used to stop at a list that went on in the next line, at an anchor or at a list set in
    /// by four spaces, and the rest of the file was missing without a word.) The expected values are PyYAML's.
    /// </summary>
    public sealed class YamlFileTests
    {
        private static string Shown(object? v) => v switch
        {
            null => "nothing",
            bool b => b ? "true" : "false",
            long n => n.ToString(CultureInfo.InvariantCulture),
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            string s => "'" + s.Replace("\n", "\\n").Replace("\t", "\\t") + "'",
            List<object> l => "[" + string.Join(", ", l.Select(Shown)) + "]",
            Dictionary<string, object> m => "{" + string.Join(", ", m.Select(kv => kv.Key + ": " + Shown(kv.Value))) + "}",
            _ => v.GetType().Name
        };

        [Theory]
        [InlineData("joints: [pan, lift,\n         elbow]\nlimits: {min: -3.14,\n  max: 3.14}\nlast: 1\n", "{joints: ['pan', 'lift', 'elbow'], limits: {min: -3.14, max: 3.14}, last: 1}")]
        [InlineData("base: &base\n  effort: 10\n  velocity: 2.5\nj1: *base\nj2:\n  <<: *base\n  effort: 20\n", "{base: {effort: 10, velocity: 2.5}, j1: {effort: 10, velocity: 2.5}, j2: {effort: 20, velocity: 2.5}}")]
        [InlineData("a: &x {p: 1}\nb: &y {p: 2, q: 3}\nc: {<<: [*x, *y]}\nd:\n  <<: [*x, *y]\n", "{a: {p: 1}, b: {p: 2, q: 3}, c: {p: 1, q: 3}, d: {p: 1, q: 3}}")]
        [InlineData("robot:\n    joints:\n        -   name: j1\n            max: 1\n        -   name: j2\n            max: 2\n", "{robot: {joints: [{name: 'j1', max: 1}, {name: 'j2', max: 2}]}}")]
        [InlineData("a:\n- x: 1\n  y: 2\n- x: 3\nb: 2\n", "{a: [{x: 1, y: 2}, {x: 3}], b: 2}")]
        [InlineData("m:\n- - 1\n  - 2\n- - 3\n", "{m: [[1, 2], [3]]}")]
        [InlineData("desc: |\n  one\n    in # no comment\n  three\nfold: >\n  a b\n  c d\n\n  e\nstrip: |-\n  x\nkeep: |+\n  y\n\nend: 1\n", "{desc: 'one\\n  in # no comment\\nthree\\n', fold: 'a b c d\\ne\\n', strip: 'x', keep: 'y\\n\\n', end: 1}")]
        [InlineData("a: \"tab\\tline\\n\\\"q\\\" \\u00e7\"\nb: 'it''s'\nc: \"a # b\"\n'k: 2': x\n", "{a: 'tab\\tline\\n\"q\" ç', b: 'it's', c: 'a # b', k: 2: 'x'}")]
        [InlineData("a: 1_000\nb: 0x1F\nc: .5\nd: 012\ne: 1.0e+3\nf: 1e-3\ng: 1:30\nh: +5\n", "{a: 1000, b: 31, c: 0.5, d: 10, e: 1000, f: 0.001, g: 90, h: 5}")]
        [InlineData("a: yes\nb: Off\nc: 'yes'\nd: null\ne:\nf: ~\n", "{a: true, b: false, c: 'yes', d: '', e: '', f: ''}")]
        [InlineData("url: http://x.y:80/z\ntime: a:b\nkey with space: v # note\nx: a#b\n", "{url: 'http://x.y:80/z', time: 'a:b', key with space: 'v', x: 'a#b'}")]
        [InlineData("/**:\n  ros__parameters:\n    gains: [1.0, 2, 3]\n    names: [\"a, b\", 'c', {d: [e]}]\n", "{/**: {ros__parameters: {gains: [1, 2, 3], names: ['a, b', 'c', {d: ['e']}]}}}")]
        [InlineData("a: one two\n  three\nb: 'x\n  y'\nc: 1\n", "{a: 'one two three', b: 'x y', c: 1}")]
        [InlineData("- 1\n-\n  c: 5\n- [6, 7]\n-\n- !!str 8\n", "[1, {c: 5}, [6, 7], '', '8']")]
        [InlineData("{\n  \"a\": 1,\n  \"b\": [1, 2,\n    3],\n  \"c\": {\"d\": \"e\"}\n}\n", "{a: 1, b: [1, 2, 3], c: {d: 'e'}}")]
        [InlineData("%YAML 1.1\n---\n# head\na: 1\n...\n", "{a: 1}")]
        [InlineData("a: !degrees 180\nb: !radians 0.5\nc: ${pi/2}\nd: $(find pkg)/x.yaml\n", "{a: 3.141592653589793, b: 0.5, c: '${pi/2}', d: '$(find pkg)/x.yaml'}")]
        [InlineData("? long key\n: - 1\n  - 2\nb: 3\n", "{long key: [1, 2], b: 3}")]
        [InlineData("\uFEFFa: 1\r\nb:\r\n  - 2\r\n", "{a: 1, b: [2]}")]
        [InlineData("# nothing\n", "nothing")]
        public void AFileIsReadAsItIsMeant(string text, string value) => Assert.Equal(value, Shown(MiniYaml.Parse(text)));

        [Theory]
        [InlineData("a: 1\nb: [1, 2\nc: 3\n", 2)]
        [InlineData("a: 1\n  b: 2\n", 2)]
        [InlineData("a:\n    b: 1\n  c: 2\n", 3)]
        [InlineData("a: b: c\n", 1)]
        [InlineData("a: \"x\nb: 1\n", 1)]
        [InlineData("a: 1\nb: *none\n", 2)]
        [InlineData("a: 1\njust text\n", 2)]
        [InlineData("a: [x,, y]\n", 1)]
        [InlineData("a: \"\\q\"\n", 1)]
        [InlineData("a: @x\n", 1)]
        [InlineData("a:\n  b: 1\n  - c: 2\n", 3)]
        [InlineData("a: 1\n---\nb: 2\n", 3)]
        public void WhatCannotBeReadIsRefusedWithItsLine(string text, int line)
        {
            var told = Told.Of(Assert.Throws<InvalidDataException>(() => MiniYaml.Parse(text)));
            Assert.StartsWith("YAML line " + line + ": ", told.English);
            Assert.DoesNotContain("satır", told.English);
        }

        [Fact]
        public void AVeryDeepFileIsRefused()
        {
            Assert.Throws<InvalidDataException>(() => MiniYaml.Parse(new string('[', 100000)));
            Assert.Throws<InvalidDataException>(() => MiniYaml.Parse(string.Concat(Enumerable.Repeat("- ", 100000)) + "1"));
        }

        /// <summary>Random contents written in every style at once (blocks, flows over several lines, quotes, any indentation) come back whole.</summary>
        [Fact]
        public void RandomFilesComeBackWhole()
        {
            for (int seed = 0; seed < 3000; seed++)
            {
                var r = new Random(seed);
                object made = Make(r, 0);
                string text = (made is List<object> or Dictionary<string, object> ? "" : "--- ") + Written(made, r, 0, r.Next(5) > 0) + "\n";
                object? read;
                try
                {
                    read = MiniYaml.Parse(text);
                }
                catch (InvalidDataException e)
                {
                    throw new Xunit.Sdk.XunitException(seed + ": " + e.Message + "\n" + text);
                }

                Assert.True(Shown(made) == Shown(read), $"{seed}:\n{text}\nmade {Shown(made)}\nread {Shown(read)}");
            }
        }

        private static readonly string[] Words = { "elbow", "a b", "ç ş", "x: y", "a #b", "- z", "it's", "\"q\"", "", "yes", "1.5", "[1]", "{a}", "tab\tx", "two\nlines", " lead", "trail ", "&x", "*y", "!t", "%p", "|", ">", "#", "?", "-", ":", "a, b", "/**", "x:y", "\\n" };

        private static object Make(Random r, int depth)
        {
            int kind = r.Next(depth > 4 ? 6 : 10);
            if (kind < 2) return Math.Round(r.NextDouble() * 200 - 100, r.Next(5)) + 0.0;   // -0 is a whole number in YAML, and that has no sign
            if (kind == 2) return r.Next(2) == 0;
            if (kind < 6) return Words[r.Next(Words.Length)];
            if (kind < 8) return Enumerable.Range(0, r.Next(5)).Select(_ => Make(r, depth + 1)).ToList();
            var map = new Dictionary<string, object>();
            for (int i = r.Next(5); i > 0; i--) map[Words[r.Next(Words.Length)]] = Make(r, depth + 1);
            return map;
        }

        private static string Text(string s, Random r, bool flow)
        {
            bool plain = s.Length > 0 && s.All(c => char.IsLetter(c) || c == ' ') && s.Trim() == s && s != "yes";
            if (plain && r.Next(3) > 0) return s;
            if (!s.Contains('\n') && !s.Contains('\t') && r.Next(2) == 0) return "'" + s.Replace("'", "''") + "'";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
        }

        /// <summary>The value as text; a block one begins where the writer stands and its further lines are set in by <paramref name="indent"/>.</summary>
        private static string Written(object v, Random r, int indent, bool block)
        {
            string note = r.Next(6) == 0 ? "   # a note: 'x'" : "";
            string In(int n) => "\n" + (r.Next(10) == 0 ? "\n" : "") + new string(' ', n);
            string Child(object value, bool sequence)
            {
                bool nested = value is List<object> { Count: > 0 } or Dictionary<string, object> { Count: > 0 };
                if (!nested || r.Next(4) == 0) return " " + Written(value, r, indent + 1, false) + note;
                int deeper = indent + r.Next(1, 5);
                if (sequence && r.Next(2) == 0) return new string(' ', Math.Max(1, deeper - indent - 1)) + Written(value, r, indent + 1 + Math.Max(1, deeper - indent - 1), true);
                if (!sequence && value is List<object> && r.Next(2) == 0) deeper = indent;
                return note + In(deeper) + Written(value, r, deeper, true);
            }

            switch (v)
            {
                case bool b: return b ? "true" : "false";
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case string s: return Text(s, r, !block);
                case List<object> list when !block || list.Count == 0:
                    return "[" + string.Join(r.Next(3) == 0 ? "," + In(indent + 1) : ", ", list.Select(x => Written(x, r, indent + 1, false))) + (r.Next(4) == 0 && list.Count > 0 ? ", ]" : "]");
                case Dictionary<string, object> map when !block || map.Count == 0:
                    return "{" + string.Join(r.Next(3) == 0 ? "," + In(indent + 1) : ", ", map.Select(kv => Text(kv.Key, r, true) + ": " + Written(kv.Value, r, indent + 1, false))) + "}";
                case List<object> list: return string.Join("", list.Select((x, i) => (i > 0 ? In(indent) : "") + "-" + Child(x, true)));
                default: return string.Join("", ((Dictionary<string, object>)v).Select((kv, i) => (i > 0 ? In(indent) : "") + Text(kv.Key, r, false) + ":" + Child(kv.Value, false)));
            }
        }
    }
}
