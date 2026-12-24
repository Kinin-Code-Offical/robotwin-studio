using System;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Ros
{
    /// <summary>
    /// [ros-dayanikli] Reading another program's ROS messages: a field that is missing or of another kind is no value, never an
    /// exception in the world's step. rosbridge writes NaN and the infinities as null; none of them is a number here.
    /// </summary>
    internal static class RosJson
    {
        /// <summary>The object a text holds; null when it is no JSON object, or one that says a field twice (which of them holds is anybody's guess).</summary>
        public static JsonObject? Parse(string text)
        {
            try
            {
                if (!(JsonNode.Parse(text) is JsonObject o)) return null;
                Walk(o);
                return o;
            }
            catch (Exception ex) when (ex is JsonException || ex is ArgumentException)
            {
                return null;
            }
        }

        /// <summary>An object's fields are laid out when they are first asked for, and a field said twice throws then: here, not in the world's step.</summary>
        private static void Walk(JsonNode? node)
        {
            if (node is JsonObject o)
                foreach (var field in o) Walk(field.Value);
            else if (node is JsonArray a)
                foreach (var item in a) Walk(item);
        }

        public static JsonNode? Field(JsonNode? node, string name) => (node as JsonObject)?[name];

        public static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

        /// <summary>A finite number, or NaN.</summary>
        public static double Number(JsonNode? node)
        {
            if (!(node is JsonValue v)) return double.NaN;
            double d = v.TryGetValue(out double x) ? x : v.TryGetValue(out long l) ? l : v.TryGetValue(out int i) ? i : double.NaN;
            return double.IsInfinity(d) ? double.NaN : d;
        }

        /// <summary>A field's number: 0 when the message leaves the field out (as ROS fills one), NaN when it is there and no number.</summary>
        public static double Number(JsonNode? node, string name)
        {
            if (node == null) return 0;
            if (!(node is JsonObject o)) return double.NaN;
            return o.TryGetPropertyValue(name, out var value) ? Number(value) : 0;
        }
    }
}
