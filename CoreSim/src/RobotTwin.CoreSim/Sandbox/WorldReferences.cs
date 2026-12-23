using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kopya-baglar] The settings of a world's object that name another object by its id: the box a lid is screwed to, the servo
    /// a rudder follows, the wing whose wake a tail flies in, the match that lights a motor, the board a controller, a camera or a
    /// USB cable belongs to, the source of a constraint; and a cylinder's power unit, which it names by its name. Whatever gives objects new ids (a paste, a pattern, a robot placed from its project) renews them
    /// here, so what is copied together stays together. WorldReferencesTests finds a setting that is missing from the list in
    /// every ready world.
    /// </summary>
    public static class WorldReferences
    {
        /// <summary>The settings whose value is an object's id, or "id/part" for a part on a board.</summary>
        public static IReadOnlyList<string> Keys { get; } = Join(
            new[] { "lid.of", "control.servo", "downwash", "igniter", "pairedWith", "host", "target" }, WorldConstraints.Keys);

        /// <summary>A hydraulic cylinder's power unit, by its name (a Modbus device keeps its unit number under the same key).</summary>
        private const string PowerUnit = "unit";

        private static string[] Join(string[] a, string[] b)
        {
            var all = new string[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        /// <summary>
        /// Points an object's settings at the new ids. What <paramref name="ids"/> does not know is left as it is (a part copied
        /// without its servo goes on following it), or taken off when <paramref name="gone"/> says so of it: in another world, or
        /// after the part went, that id is another object's. <paramref name="names"/>: the copied objects' old and new names.
        /// </summary>
        public static void Renew(WorldObject o, IReadOnlyDictionary<string, string> ids, IReadOnlyDictionary<string, string>? names = null, Func<string, bool>? gone = null)
        {
            if (o.Parameters.TryGetValue(PowerUnit, out var unit) && !double.TryParse(unit, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                string? renamed = null;
                if (names != null && names.TryGetValue(unit.Trim(), out renamed) || ids.TryGetValue(unit.Trim(), out renamed)) o.Parameters[PowerUnit] = renamed!;
            }

            foreach (var key in Keys)
            {
                Renew(o, key, ids, gone);
                Renew(o, key + WorldComponents.OffSuffix, ids, gone);   // [components] switched off, kept for later
            }
        }

        private static void Renew(WorldObject o, string key, IReadOnlyDictionary<string, string> ids, Func<string, bool>? gone)
        {
            if (!o.Parameters.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value)) return;
            if (Renewed(value, ids) is { } now) o.Parameters[key] = now;
            else if (gone != null && gone(IdOf(value))) o.Parameters.Remove(key);
        }

        /// <summary>An object's id, or "id/part", with its new id; null when <paramref name="ids"/> does not know it.</summary>
        public static string? Renewed(string value, IReadOnlyDictionary<string, string> ids)
        {
            string id = IdOf(value);
            return ids.TryGetValue(id, out var now) ? now + value.Trim().Substring(id.Length) : null;
        }

        /// <summary>The object a setting's value names, without the part on it.</summary>
        public static string IdOf(string value)
        {
            string id = value.Trim();
            int slash = id.IndexOf('/');
            return slash < 0 ? id : id.Substring(0, slash);
        }

        /// <summary>Whether a setting's value names an object ("lid.of", or one switched off, "aim.off").</summary>
        public static bool IsReference(string key)
        {
            if (key.EndsWith(WorldComponents.OffSuffix, StringComparison.OrdinalIgnoreCase)) key = key.Substring(0, key.Length - WorldComponents.OffSuffix.Length);
            foreach (var k in Keys)
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// Gives new objects groups of their own: a group chosen or made fast as one would otherwise reach across to the one it was
        /// copied from. One part of a group, copied without the others, stands free.
        /// </summary>
        public static void RenewGroups(WorldDocument world, IReadOnlyList<WorldObject> made)
        {
            var groups = made.Where(o => WorldBuilding.GroupOf(o) != null).GroupBy(o => WorldBuilding.GroupOf(o)!, StringComparer.OrdinalIgnoreCase).ToList();
            if (groups.Count == 0) return;
            var own = new HashSet<WorldObject>(made);
            var taken = new HashSet<string>(world.Objects.Where(o => !own.Contains(o)).Select(WorldBuilding.GroupOf).OfType<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var g in groups)
            {
                if (taken.Add(g.Key)) continue;
                var members = g.ToList();
                string? name = null;
                if (members.Count > 1)
                {
                    // "Grup 1" → "Grup 2", "Tekerlekler" → "Tekerlekler 2"
                    string word = g.Key.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                    if (word.Length == g.Key.Length || !word.EndsWith(' ') || word.Trim().Length == 0) word = g.Key + " ";
                    int i = 2;
                    while (!taken.Add(name = word + i.ToString(CultureInfo.InvariantCulture))) i++;
                }

                foreach (var o in members) WorldBuilding.SetGroup(o, name);
            }
        }

        /// <summary>
        /// Carries what an object's settings place in the world with it: the end of a pump's hose, and the way it points (one of
        /// the world's axes: the nearest).
        /// </summary>
        public static void Move(WorldObject o, Func<Vec3, Vec3> move)
        {
            if (Number(o, "hose.x") is not { } x || Number(o, "hose.y") is not { } y || Number(o, "hose.z") is not { } z) return;
            Vec3 end = new Vec3(x, y, z), to = move(end);
            void Set(string key, double from, double value)
            {
                if (from != value) o.Parameters[key] = value.ToString("R", CultureInfo.InvariantCulture);
            }

            Set("hose.x", end.X, to.X);
            Set("hose.y", end.Y, to.Y);
            Set("hose.z", end.Z, to.Z);
            if (!o.Parameters.TryGetValue("hose.dir", out var dir)) return;
            dir = dir.Trim().ToLowerInvariant();
            var axis = dir.EndsWith("x", StringComparison.Ordinal) ? Vec3.UnitX : dir.EndsWith("y", StringComparison.Ordinal) ? Vec3.UnitY : Vec3.UnitZ;
            var d = move(end + (dir.StartsWith("-", StringComparison.Ordinal) ? -axis : axis)) - to;
            double ax = Math.Abs(d.X), ay = Math.Abs(d.Y), az = Math.Abs(d.Z);
            var (name, along) = ax >= ay && ax >= az ? ("x", d.X) : ay >= az ? ("y", d.Y) : ("z", d.Z);
            string now = (along < 0 ? "-" : "+") + name;
            if (now != dir && now != "+" + dir) o.Parameters["hose.dir"] = now;
        }

        private static double? Number(WorldObject o, string key) =>
            o.Parameters.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : (double?)null;

        /// <summary>
        /// A rope's copy among the parts it is tied to and laid round, a point of it fixed in the world moved by
        /// <paramref name="move"/>; null when one of its parts is not among them, or none is.
        /// </summary>
        public static WorldRope? Renew(WorldRope rope, IReadOnlyDictionary<string, string> ids, Func<Vec3, Vec3> move)
        {
            if (!Among(rope, ids.ContainsKey)) return null;
            var r = rope.Clone();
            foreach (var end in new[] { r.A, r.B })
            {
                if (!string.IsNullOrEmpty(end.ObjectId))
                {
                    end.ObjectId = ids[end.ObjectId];   // (its point is in the part's own frame)
                    continue;
                }

                var p = move(new Vec3(end.X, end.Y, end.Z));
                (end.X, end.Y, end.Z) = (p.X, p.Y, p.Z);
            }

            foreach (var w in r.Wraps) w.ObjectId = ids[w.ObjectId];
            return r;
        }

        /// <summary>Whether every part of a rope is one of these, and at least one is.</summary>
        public static bool Among(WorldRope rope, Func<string, bool> known)
        {
            int parts = 0;
            foreach (var id in PartsOf(rope))
            {
                if (!known(id)) return false;
                parts++;
            }

            return parts > 0;
        }

        /// <summary>The parts a rope is tied to and goes round.</summary>
        public static IEnumerable<string> PartsOf(WorldRope rope)
        {
            if (!string.IsNullOrEmpty(rope.A.ObjectId)) yield return rope.A.ObjectId;
            foreach (var w in rope.Wraps) yield return w.ObjectId;
            if (!string.IsNullOrEmpty(rope.B.ObjectId)) yield return rope.B.ObjectId;
        }
    }
}
