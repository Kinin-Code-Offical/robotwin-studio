using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kayit-eksik] For the files' round trips: an object with every property it has set to something of its own, and what
    /// differs between two of them, property by property. A property added later is in both without a line written here.
    /// </summary>
    internal sealed class SavedWhole
    {
        private const BindingFlags Seen = BindingFlags.Public | BindingFlags.Instance;
        private const int Deepest = 12;

        private readonly Random _random;
        private int _number;

        public SavedWhole(int seed) => _random = new Random(seed);

        /// <summary>How many properties were set.</summary>
        public int Filled { get; private set; }

        public T New<T>() where T : class => (T)Make(typeof(T), null, 0)!;

        private object? Make(Type t, object? old, int depth)
        {
            if (Nullable.GetUnderlyingType(t) is { } held) return Make(held, null, depth);
            if (t == typeof(string)) return "s" + ++_number;
            if (t == typeof(bool)) return !(old is true);
            if (t == typeof(double)) return Math.Round((old is double d && double.IsFinite(d) ? d : 0) + 0.1 + _random.NextDouble(), 4);
            if (t == typeof(float)) return (float)Math.Round((old is float f && float.IsFinite(f) ? f : 0) + 0.1 + _random.NextDouble(), 3);
            if (t == typeof(DateTime)) return new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(_random.Next(1, 90000));
            if (t.IsPrimitive) return Convert.ChangeType((old == null ? 0 : Convert.ToInt64(old)) % 100 + _random.Next(1, 5), t);
            if (t.IsEnum)
            {
                var others = Enum.GetValues(t).Cast<object>().Where(v => !v.Equals(old ?? Activator.CreateInstance(t))).ToArray();
                return others.Length == 0 ? old : others[_random.Next(others.Length)];
            }

            if (depth > Deepest) return old;
            if (t.IsArray)
            {
                if (t.GetArrayRank() != 1) return old;
                var was = old as Array;
                var a = Array.CreateInstance(t.GetElementType()!, was is { Length: > 0 } ? was.Length : 3);
                for (int i = 0; i < a.Length; i++) a.SetValue(Make(t.GetElementType()!, was?.Length > i ? was.GetValue(i) : null, depth + 1), i);
                return a;
            }

            if (typeof(IEnumerable).IsAssignableFrom(t) && t.IsGenericType) return Several(t, old, depth);
            if (t.IsInterface || t.IsAbstract || t == typeof(object) || typeof(Delegate).IsAssignableFrom(t)) return old;
            if (t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !t.IsValueType) return old;
            var constructors = t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (t.IsValueType)
            {
                if (constructors.OrderByDescending(c => c.GetParameters().Length).FirstOrDefault() is { } whole && whole.GetParameters().Length > 0) return With(whole, depth);
                object v = Activator.CreateInstance(t)!;
                Fill(v, depth);
                return v;
            }

            object? made = old;
            if (made == null)
            {
                if (constructors.FirstOrDefault(c => c.GetParameters().Length == 0) is { } none) made = none.Invoke(null);
                else
                {
                    try
                    {
                        made = With(constructors.Where(c => c.IsPublic).OrderBy(c => c.GetParameters().Length).First(), depth);
                    }
                    catch (Exception e) when (e is TargetInvocationException || e is InvalidOperationException)
                    {
                        return null;   // it does not take any values
                    }
                }
            }

            Fill(made, depth);
            return made;
        }

        private object With(ConstructorInfo c, int depth) => c.Invoke(c.GetParameters().Select(p => Make(p.ParameterType, null, depth + 1)).ToArray());

        private object? Several(Type t, object? old, int depth)
        {
            var of = t.GetGenericArguments();
            if (typeof(IDictionary).IsAssignableFrom(t) || t.IsInterface && of.Length == 2)
            {
                var map = (IDictionary)(old ?? Activator.CreateInstance(t.IsInterface ? typeof(Dictionary<,>).MakeGenericType(of) : t)!);
                map.Clear();
                for (int i = 0; i < 2; i++) map[Make(of[0], null, depth + 1)!] = Make(of[1], null, depth + 1);
                return map;
            }

            if (of.Length != 1) return old;
            var kind = t.IsInterface ? (t.GetGenericTypeDefinition() == typeof(ISet<>) ? typeof(HashSet<>) : typeof(List<>)).MakeGenericType(of) : t;
            if (kind.GetConstructor(Type.EmptyTypes) == null || kind.GetMethod("Add", of) is not { } add) return old;
            var list = Activator.CreateInstance(kind)!;
            for (int i = 0; i < (depth > 4 ? 1 : 2); i++)
                if (Make(of[0], null, depth + 1) is { } item) add.Invoke(list, new[] { item });
            return list;
        }

        private void Fill(object o, int depth)
        {
            if (depth > Deepest) return;
            foreach (var p in o.GetType().GetProperties(Seen))
            {
                if (p.GetIndexParameters().Length > 0 || p.GetMethod?.IsPublic != true) continue;
                object? old;
                try
                {
                    old = p.GetValue(o);
                }
                catch (TargetInvocationException)
                {
                    continue;   // a value worked out of others that are not there yet
                }

                if (p.SetMethod?.IsPublic == true)
                {
                    if (!(Make(p.PropertyType, old, depth + 1) is { } v)) continue;
                    p.SetValue(o, v);
                    Filled++;
                }
                else if (old is IDictionary { IsReadOnly: false }) Several(p.PropertyType, old, depth);
                else if (old is IList { IsReadOnly: false, IsFixedSize: false } list && old.GetType().IsGenericType)
                {
                    list.Clear();
                    if (Make(old.GetType().GetGenericArguments()[0], null, depth + 1) is { } item) list.Add(item);
                }
            }

            foreach (var f in o.GetType().GetFields(Seen))
                if (!f.IsInitOnly && !f.IsLiteral && Make(f.FieldType, f.GetValue(o), depth + 1) is { } v) f.SetValue(o, v);
        }

        /// <summary>What the second lacks or has otherwise, by the property's path. <paramref name="left"/>: paths not looked at.</summary>
        public static List<string> Lost(object? a, object? b, string name, params string[] left)
        {
            var lost = new SortedDictionary<string, string>(StringComparer.Ordinal);
            Compare(a, b, name, 0);
            return lost.Select(kv => kv.Key + ": " + kv.Value).ToList();

            void Compare(object? x, object? y, string at, int depth)
            {
                if (depth > 14 || left.Contains(at) || x == null && y == null) return;
                if (x == null || y == null)
                {
                    lost.TryAdd(at, (x ?? "null") + " → " + (y ?? "null"));
                    return;
                }

                var t = x.GetType();
                if (t.IsPrimitive || t.IsEnum || x is string || x is DateTime)
                {
                    bool same = x is double d && y is double e ? d.Equals(e) || Math.Abs(d - e) <= 1e-9 * Math.Max(1, Math.Abs(d))
                        : x is float f && y is float g ? f.Equals(g) || Math.Abs(f - g) < 1e-5
                        : x is DateTime from && y is DateTime to ? from.ToUniversalTime() == to.ToUniversalTime() : x.Equals(y);
                    if (!same) lost.TryAdd(at, x + " → " + y);
                    return;
                }

                if (x is Delegate || x is Type || x is System.Text.Json.Nodes.JsonNode) return;
                if (x is IDictionary m && y is IDictionary n)
                {
                    if (m.Count != n.Count) lost.TryAdd(at, m.Count + " → " + n.Count);
                    else
                        foreach (var key in m.Keys)
                            Compare(m[key], n.Contains(key) ? n[key] : null, at + "{}", depth + 1);
                    return;
                }

                if (x is IEnumerable xs && y is IEnumerable ys)
                {
                    var p = xs.Cast<object?>().ToList();
                    var q = ys.Cast<object?>().ToList();
                    if (p.Count != q.Count) lost.TryAdd(at, p.Count + " → " + q.Count);
                    else
                        for (int i = 0; i < p.Count; i++) Compare(p[i], q[i], at + "[]", depth + 1);
                    if (t.IsArray || t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true) return;
                }

                foreach (var p in t.GetProperties(Seen))
                {
                    bool several = typeof(IList).IsAssignableFrom(p.PropertyType) || typeof(IDictionary).IsAssignableFrom(p.PropertyType);
                    if (p.GetIndexParameters().Length > 0 || p.GetMethod?.IsPublic != true || p.SetMethod?.IsPublic != true && !several || Never(p)) continue;
                    Compare(p.GetValue(x), p.GetValue(y), at + "." + p.Name, depth + 1);
                }

                foreach (var f in t.GetFields(Seen))
                    if (!f.IsLiteral && !Never(f)) Compare(f.GetValue(x), f.GetValue(y), at + "." + f.Name, depth + 1);
            }
        }

        /// <summary>Said not to be in the JSON (its own part of the file, or worked out again).</summary>
        private static bool Never(MemberInfo p) => p.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always };
    }
}
