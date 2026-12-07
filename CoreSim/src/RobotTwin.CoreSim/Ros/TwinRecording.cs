using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Ros
{
    /// <summary>
    /// [ikiz-golge] A real robot's messages recorded as JSON lines, played into a live shadow: each line is what twin.feed takes,
    /// {"topic"?: …, "message": {…}}, with an optional "t" (s) for when it came; a line that is a bare message is the joints
    /// topic's. Lines without times follow each other at 20 Hz. Played once; the last pose stays.
    /// </summary>
    public sealed class TwinRecording
    {
        private readonly List<(double T, string? Topic, JsonNode Message)> _lines;
        private int _next;

        private TwinRecording(List<(double, string?, JsonNode)> lines)
        {
            _lines = lines;
        }

        public int Count => _lines.Count;

        /// <summary>Whether every message has been played.</summary>
        public bool Done => _next >= _lines.Count;

        /// <summary>Reads a recording; a line that is not JSON is skipped and counted in <paramref name="skipped"/>.</summary>
        public static TwinRecording Load(string path, out int skipped) => Parse(File.ReadAllLines(path), out skipped);

        public static TwinRecording Parse(IEnumerable<string> lines, out int skipped)
        {
            skipped = 0;
            var list = new List<(double, string?, JsonNode)>();
            double? first = null;
            int n = 0;
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                JsonObject? o;
                try
                {
                    o = JsonNode.Parse(line) as JsonObject;
                }
                catch (JsonException)
                {
                    o = null;
                }

                if (o == null)
                {
                    skipped++;
                    continue;
                }

                var message = o["message"] as JsonObject ?? o;
                string? topic = o["message"] != null ? (string?)o["topic"] : null;
                double t = n / 20.0;
                if (o["t"] is JsonValue tv && tv.TryGetValue(out double stamp))
                {
                    first ??= stamp;
                    t = stamp - first.Value;
                }

                list.Add((t, topic, message.DeepClone()));
                n++;
            }

            list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return new TwinRecording(list);
        }

        /// <summary>The messages due by <paramref name="seconds"/> since the playing began, fed to the shadow.</summary>
        public int Play(TwinShadow shadow, double seconds)
        {
            int fed = 0;
            while (_next < _lines.Count && _lines[_next].T <= seconds + 1e-9)
            {
                var (_, topic, message) = _lines[_next++];
                shadow.Feed(topic ?? shadow.JointsTopic, message.DeepClone());
                fed++;
            }

            return fed;
        }

        public void Rewind() => _next = 0;

        public override string ToString() => _lines.Count.ToString(CultureInfo.InvariantCulture) + " messages";
    }
}
