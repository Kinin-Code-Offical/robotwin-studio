using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [k30-k31] The world's PLC programs and its operator panel checked as they stand, before anything runs: a program
    /// that does not build (the PLC would start in STOP), and a panel element bound to a variable its PLC's program does not
    /// have (a typo such as "Sicaklk" used to leave the element dead without a word), with the nearest name the program has.
    /// The app's HMI designer, its Problems list and a headless check read the same answers.
    /// </summary>
    public static class HmiCheck
    {
        private static readonly Regex Bit = new Regex(@"^%(?<a>[IQ])X(?<byte>\d+)\.(?<bit>[0-7])$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex Word = new Regex(@"^%MW(?<n>\d+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>A PLC object's program compiled as the run compiles it (its ladder, its Structured Text or the example).</summary>
        public static StProgram? Compile(WorldObject plc, out List<StError> errors)
        {
            var p = plc.Parameters;
            if (p.TryGetValue("language", out var language) && language.Trim() == CellParts.PlcLadder)
                return LdProgram.Load(p.TryGetValue("ladder", out var ladder) ? ladder : string.Empty).Compile(out errors);
            if (language?.Trim() == CellParts.PlcFbd)
                return FbdProgram.Load(p.TryGetValue("fbd", out var fbd) ? fbd : string.Empty).Compile(out errors);   // [plc-fbd]
            string source = p.TryGetValue("program", out var text) && !string.IsNullOrWhiteSpace(text) ? text : CellParts.PlcExample;
            return StProgram.Compile(source, out errors);
        }

        /// <summary>A process-image address the PLC has: %IX0.0–%IX7.7, %QX0.0–%QX7.7, %MW0–%MW255.</summary>
        public static bool IsAddress(string variable)
        {
            string v = variable.Trim();
            var m = Bit.Match(v);
            if (m.Success) return int.Parse(m.Groups["byte"].Value, System.Globalization.CultureInfo.InvariantCulture) * 8 + int.Parse(m.Groups["bit"].Value, System.Globalization.CultureInfo.InvariantCulture) < 64;
            m = Word.Match(v);
            return m.Success && int.TryParse(m.Groups["n"].Value, out int n) && n < 256;
        }

        /// <summary>Whether the program has the variable (a name, an element, a block's member) or it is an address.</summary>
        public static bool Knows(StProgram program, string variable)
        {
            string v = variable.Trim();
            if (v.Length == 0) return false;
            if (IsAddress(v)) return true;
            if (!double.IsNaN(program.Read(v)) || program.ReadText(v) != null) return true;
            // a variable that holds NaN now still exists: its name is among the watched ones
            return program.Watch.Any(x => string.Equals(x.Name, v, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The program's name nearest to a typed one (at most two letters off), for "did you mean".</summary>
        public static string? Nearest(StProgram program, string typed)
        {
            string t = typed.Trim().ToUpperInvariant();
            if (t.Length < 2) return null;
            string? best = null;
            int bestD = 3;
            foreach (var (name, _, _) in program.Watch)
            {
                if (name.StartsWith("_", StringComparison.Ordinal)) continue;
                int d = Distance(t, name.ToUpperInvariant(), bestD);
                if (d < bestD)
                {
                    bestD = d;
                    best = name;
                }
            }

            return best;
        }

        /// <summary>One problem of the panel: the element (or alarm), the role it is in, the variable, and why.</summary>
        public sealed class Finding
        {
            public Finding(string element, string variable, string plcId, string message, string? english = null)
            {
                Element = element;
                Variable = variable;
                PlcId = plcId;
                Message = message;
                English = english ?? message;
            }

            /// <summary>The element's label or kind ("Kazan sıcaklığı", "lamba", "alarm").</summary>
            public string Element { get; }

            public string Variable { get; }
            public string PlcId { get; }
            public string Message { get; }

            /// <summary>[panel-api] The same in English, for the API.</summary>
            public string English { get; }
        }

        /// <summary>Every bound element and alarm of the world's panel whose PLC or variable does not answer.</summary>
        public static List<Finding> Panel(WorldDocument world)
        {
            var found = new List<Finding>();
            var plcs = world.Objects.Where(o => o.PartId == CellParts.PlcId).ToList();
            var programs = new Dictionary<string, StProgram?>(StringComparer.Ordinal);
            StProgram? ProgramOf(WorldObject plc)
            {
                if (!programs.TryGetValue(plc.Id, out var program)) programs[plc.Id] = program = Compile(plc, out _);
                return program;
            }

            void Check(string element, string plcId, string variable)
            {
                variable = variable.Trim();
                if (variable.Length == 0) return;
                var plc = plcs.FirstOrDefault(o => o.Id == plcId) ?? (plcId.Length == 0 ? plcs.FirstOrDefault() : null);
                if (plc == null)
                {
                    found.Add(new Finding(element, variable, plcId, plcs.Count == 0 ? "Dünyada PLC yok" : $"Bağlı olduğu PLC dünyada yok ({plcId})",
                        plcs.Count == 0 ? "there is no PLC in the world" : $"the PLC it is bound to is not in the world ({plcId})"));
                    return;
                }

                var program = ProgramOf(plc);
                if (program == null || Knows(program, variable)) return;   // a program that does not build is its own finding
                string? near = Nearest(program, variable);
                found.Add(new Finding(element, variable, plc.Id, $"'{variable}' {plc.Name} programında yok" + (near != null ? $" ({near} mı?)" : string.Empty),
                    $"'{variable}' is not in {plc.Name}'s program" + (near != null ? $" (did you mean {near}?)" : string.Empty)));
            }

            foreach (var w in world.Hmi ?? new List<HmiWidget>())
            {
                if (!HmiWidget.Bound(w.Kind)) continue;
                string element = w.Label.Length > 0 ? w.Label : w.Kind;
                Check(element, w.Plc, w.Variable);
                if (w.Roles != null)
                {
                    foreach (var role in w.Roles) Check(element, w.Plc, role.Value);
                }
            }

            foreach (var a in world.HmiAlarms ?? new List<HmiAlarm>()) Check("alarm", a.Plc, a.Variable);
            return found;
        }

        /// <summary>Every PLC of the world whose program does not build, with its first errors.</summary>
        public static List<(WorldObject Plc, List<StError> Errors)> Programs(WorldDocument world)
        {
            var list = new List<(WorldObject, List<StError>)>();
            foreach (var plc in world.Objects.Where(o => o.PartId == CellParts.PlcId))
            {
                if (Compile(plc, out var errors) == null) list.Add((plc, errors));
            }

            return list;
        }

        private static int Distance(string a, string b, int cap)
        {
            if (Math.Abs(a.Length - b.Length) >= cap) return cap;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                int rowMin = cur[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                    rowMin = Math.Min(rowMin, cur[j]);
                }

                if (rowMin >= cap) return cap;
                (prev, cur) = (cur, prev);
            }

            return prev[b.Length];
        }
    }
}
