using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>[plc-fbd] What a pin carries: a BOOL, a number (INT, REAL), a TIME, or whatever its variable is (Any).</summary>
    public enum FbdType
    {
        Bool,
        Num,
        Time,
        Any
    }

    /// <summary>[plc-fbd] A block on a network: its kind, the variable or instance it names, its value (a constant, a PT, a PV), where it sits.</summary>
    public sealed class FbdBlock
    {
        public string Id { get; set; } = "";

        public string Kind { get; set; } = "";

        /// <summary>A variable's name or address (in, out), or a function block's instance (T1); empty: one is made.</summary>
        public string Name { get; set; } = "";

        /// <summary>A constant (TRUE, 5, T#2s), or the value of an unlinked PT or PV.</summary>
        public string Value { get; set; } = "";

        public double X { get; set; }

        public double Y { get; set; }
    }

    /// <summary>[plc-fbd] A link from a block's output pin (Q, ET, OUT) to another's input pin.</summary>
    public sealed class FbdLink
    {
        public string From { get; set; } = "";

        public string Output { get; set; } = "OUT";

        public string To { get; set; } = "";

        public string Input { get; set; } = "IN";
    }

    /// <summary>[plc-fbd] One network: blocks and the links between them, run in the order the links give.</summary>
    public sealed class FbdNetwork
    {
        public string Comment { get; set; } = "";

        public List<FbdBlock> Blocks { get; set; } = new List<FbdBlock>();

        public List<FbdLink> Links { get; set; } = new List<FbdLink>();

        public FbdBlock? Block(string id) => Blocks.FirstOrDefault(b => b.Id == id);
    }

    /// <summary>[plc-fbd] A kind of block: its pins (key, type; an input that may stay unlinked has its default) and whether it is a function block (an instance with memory).</summary>
    public sealed class FbdKind
    {
        internal FbdKind(string key, string label, (string, FbdType, string?)[] inputs, (string, FbdType)[] outputs, bool instance, string group)
        {
            Key = key;
            Label = label;
            Inputs = inputs;
            Outputs = outputs;
            Instance = instance;
            Group = group;
        }

        public string Key { get; }
        public string Label { get; }

        /// <summary>Each input: its key, type, and what it is when unlinked (null: it must be linked; "VALUE": the block's Value; "OPTIONAL": it is left out).</summary>
        public IReadOnlyList<(string Key, FbdType Type, string? Default)> Inputs { get; }

        public IReadOnlyList<(string Key, FbdType Type)> Outputs { get; }

        public bool Instance { get; }
        public string Group { get; }
    }

    /// <summary>
    /// [plc-fbd] A function block diagram (IEC 61131-3 FBD), the PLC's graphical language beside Structured Text and ladder:
    /// declarations as in Structured Text, then networks of blocks (variables read and written, constants, AND/OR/XOR/NOT,
    /// comparisons, arithmetic, MAX/MIN/LIMIT/SEL/MUX, the functions and shifts of a number ([fbd-islev]), and the standard function blocks TON, TOF, TP, CTU, CTD, CTUD, R_TRIG, F_TRIG,
    /// SR, RS). It runs by turning into Structured Text (<see cref="ToStructuredText"/>) that the same compiler and
    /// interpreter run: each network in the order its links give, every linked output into a hidden variable (so a link
    /// shows its value while it runs, as the ladder's rungs show their power). Links are typed: a TIME does not go into a
    /// BOOL; a variable's pin takes its declared type.
    /// </summary>
    public sealed partial class FbdProgram
    {
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
        };

        /// <summary>The VAR … END_VAR blocks (Structured Text): the program's variables and their addresses.</summary>
        public string Declarations { get; set; } = "";

        public List<FbdNetwork> Networks { get; set; } = new List<FbdNetwork>();

        public string Save() => JsonSerializer.Serialize(this, Json);

        public static FbdProgram Load(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new FbdProgram();
            FbdProgram read;
            try
            {
                read = JsonSerializer.Deserialize<FbdProgram>(text, Json) ?? new FbdProgram();
            }
            catch (JsonException ex)
            {
                return new FbdProgram { _unreadable = DrawnPlaces.Unreadable("blok diyagramı", "block diagram", ex) };
            }

            read.Declarations ??= "";   // what a file from elsewhere may leave out
            (read.Networks ??= new List<FbdNetwork>()).RemoveAll(n => n == null);
            foreach (var net in read.Networks)
            {
                net.Comment ??= "";
                (net.Blocks ??= new List<FbdBlock>()).RemoveAll(b => b == null);
                (net.Links ??= new List<FbdLink>()).RemoveAll(l => l == null);
                foreach (var b in net.Blocks) (b.Id, b.Kind, b.Name, b.Value) = (b.Id ?? "", b.Kind ?? "", b.Name ?? "", b.Value ?? "");
                foreach (var l in net.Links) (l.From, l.Output, l.To, l.Input) = (l.From ?? "", l.Output ?? "", l.To ?? "", l.Input ?? "");
            }

            return read;
        }

        private Told? _unreadable;

        /// <summary>[cizim-okunmadi] Why the file it came from could not be read; null when it was read, or once something is drawn in its place.</summary>
        [JsonIgnore]
        public Told? Unreadable => Networks.Count == 0 && Declarations.Length == 0 ? _unreadable : null;

        private static readonly (string, FbdType, string?)[] Two = { ("IN1", FbdType.Bool, null), ("IN2", FbdType.Bool, null) };
        private static readonly (string, FbdType, string?)[] TwoNum = { ("IN1", FbdType.Num, null), ("IN2", FbdType.Num, null) };
        private static readonly (string, FbdType)[] BoolOut = { ("OUT", FbdType.Bool) };
        private static readonly (string, FbdType)[] NumOut = { ("OUT", FbdType.Num) };

        /// <summary>Every kind of block, in the add menu's order.</summary>
        public static readonly IReadOnlyList<FbdKind> Kinds = new[]
        {
            new FbdKind("in", "Değişken (oku)", Array.Empty<(string, FbdType, string?)>(), new[] { ("OUT", FbdType.Any) }, false, "Değişken"),
            new FbdKind("const", "Sabit", Array.Empty<(string, FbdType, string?)>(), new[] { ("OUT", FbdType.Any) }, false, "Değişken"),
            new FbdKind("out", "Değişken (yaz)", new (string, FbdType, string?)[] { ("IN", FbdType.Any, null) }, Array.Empty<(string, FbdType)>(), false, "Değişken"),
            new FbdKind("AND", "AND", Two, BoolOut, false, "Mantık"),
            new FbdKind("OR", "OR", Two, BoolOut, false, "Mantık"),
            new FbdKind("XOR", "XOR", Two, BoolOut, false, "Mantık"),
            new FbdKind("NOT", "NOT", new (string, FbdType, string?)[] { ("IN", FbdType.Bool, null) }, BoolOut, false, "Mantık"),
            new FbdKind("TON", "TON (çekmede gecikme)", new (string, FbdType, string?)[] { ("IN", FbdType.Bool, null), ("PT", FbdType.Time, "VALUE") }, new[] { ("Q", FbdType.Bool), ("ET", FbdType.Time) }, true, "Zamanlayıcı"),
            new FbdKind("TOF", "TOF (bırakmada gecikme)", new (string, FbdType, string?)[] { ("IN", FbdType.Bool, null), ("PT", FbdType.Time, "VALUE") }, new[] { ("Q", FbdType.Bool), ("ET", FbdType.Time) }, true, "Zamanlayıcı"),
            new FbdKind("TP", "TP (darbe)", new (string, FbdType, string?)[] { ("IN", FbdType.Bool, null), ("PT", FbdType.Time, "VALUE") }, new[] { ("Q", FbdType.Bool), ("ET", FbdType.Time) }, true, "Zamanlayıcı"),
            new FbdKind("CTU", "CTU (yukarı sayıcı)", new (string, FbdType, string?)[] { ("CU", FbdType.Bool, null), ("R", FbdType.Bool, "FALSE"), ("PV", FbdType.Num, "VALUE") }, new[] { ("Q", FbdType.Bool), ("CV", FbdType.Num) }, true, "Sayıcı"),
            new FbdKind("CTD", "CTD (aşağı sayıcı)", new (string, FbdType, string?)[] { ("CD", FbdType.Bool, null), ("LD", FbdType.Bool, "FALSE"), ("PV", FbdType.Num, "VALUE") }, new[] { ("Q", FbdType.Bool), ("CV", FbdType.Num) }, true, "Sayıcı"),
            new FbdKind("CTUD", "CTUD (iki yönlü sayıcı)", new (string, FbdType, string?)[] { ("CU", FbdType.Bool, null), ("CD", FbdType.Bool, null), ("R", FbdType.Bool, "FALSE"), ("LD", FbdType.Bool, "FALSE"), ("PV", FbdType.Num, "VALUE") }, new[] { ("QU", FbdType.Bool), ("QD", FbdType.Bool), ("CV", FbdType.Num) }, true, "Sayıcı"),
            new FbdKind("R_TRIG", "R_TRIG (yükselen kenar)", new (string, FbdType, string?)[] { ("CLK", FbdType.Bool, null) }, new[] { ("Q", FbdType.Bool) }, true, "Kenar ve tutma"),
            new FbdKind("F_TRIG", "F_TRIG (düşen kenar)", new (string, FbdType, string?)[] { ("CLK", FbdType.Bool, null) }, new[] { ("Q", FbdType.Bool) }, true, "Kenar ve tutma"),
            new FbdKind("SR", "SR (kurma öncelikli)", new (string, FbdType, string?)[] { ("S1", FbdType.Bool, null), ("R", FbdType.Bool, "FALSE") }, new[] { ("Q1", FbdType.Bool) }, true, "Kenar ve tutma"),
            new FbdKind("RS", "RS (silme öncelikli)", new (string, FbdType, string?)[] { ("S", FbdType.Bool, "FALSE"), ("R1", FbdType.Bool, null) }, new[] { ("Q1", FbdType.Bool) }, true, "Kenar ve tutma"),
            new FbdKind("GT", ">", TwoNum, BoolOut, false, "Karşılaştırma"),
            new FbdKind("GE", "≥", TwoNum, BoolOut, false, "Karşılaştırma"),
            new FbdKind("LT", "<", TwoNum, BoolOut, false, "Karşılaştırma"),
            new FbdKind("LE", "≤", TwoNum, BoolOut, false, "Karşılaştırma"),
            new FbdKind("EQ", "=", new (string, FbdType, string?)[] { ("IN1", FbdType.Any, null), ("IN2", FbdType.Any, null) }, BoolOut, false, "Karşılaştırma"),
            new FbdKind("NE", "≠", new (string, FbdType, string?)[] { ("IN1", FbdType.Any, null), ("IN2", FbdType.Any, null) }, BoolOut, false, "Karşılaştırma"),
            new FbdKind("ADD", "ADD (+)", TwoNum, NumOut, false, "Aritmetik"),
            new FbdKind("SUB", "SUB (−)", TwoNum, NumOut, false, "Aritmetik"),
            new FbdKind("MUL", "MUL (×)", TwoNum, NumOut, false, "Aritmetik"),
            new FbdKind("DIV", "DIV (÷)", TwoNum, NumOut, false, "Aritmetik"),
            new FbdKind("MAX", "MAX", TwoNum, NumOut, false, "Aritmetik"),
            new FbdKind("MIN", "MIN", TwoNum, NumOut, false, "Aritmetik"),
            new FbdKind("LIMIT", "LIMIT", new (string, FbdType, string?)[] { ("MN", FbdType.Num, null), ("IN", FbdType.Num, null), ("MX", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("SEL", "SEL", new (string, FbdType, string?)[] { ("G", FbdType.Bool, null), ("IN0", FbdType.Any, null), ("IN1", FbdType.Any, null) }, new[] { ("OUT", FbdType.Any) }, false, "Aritmetik"),
            new FbdKind("MUX", "MUX (seçici)", new (string, FbdType, string?)[] { ("K", FbdType.Num, null), ("IN0", FbdType.Any, null), ("IN1", FbdType.Any, null), ("IN2", FbdType.Any, "OPTIONAL"), ("IN3", FbdType.Any, "OPTIONAL") }, new[] { ("OUT", FbdType.Any) }, false, "Aritmetik"),
            new FbdKind("MOD", "MOD (kalan)", new (string, FbdType, string?)[] { ("IN1", FbdType.Num, null), ("IN2", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("ABS", "ABS (mutlak değer)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("SQRT", "SQRT (karekök)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("EXPT", "EXPT (üs alma)", new (string, FbdType, string?)[] { ("IN1", FbdType.Num, null), ("IN2", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("LN", "LN (doğal logaritma)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("LOG", "LOG (onluk logaritma)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("EXP", "EXP (e üzeri)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("SIN", "SIN", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("COS", "COS", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("TAN", "TAN", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("ASIN", "ASIN", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("ACOS", "ACOS", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("ATAN", "ATAN", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("ATAN2", "ATAN2", new (string, FbdType, string?)[] { ("Y", FbdType.Num, null), ("X", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("TRUNC", "TRUNC (tam kısım)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null) }, NumOut, false, "Aritmetik"),
            new FbdKind("SHL", "SHL (sola kaydır)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null), ("N", FbdType.Num, "VALUE") }, NumOut, false, "Kaydırma"),
            new FbdKind("SHR", "SHR (sağa kaydır)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null), ("N", FbdType.Num, "VALUE") }, NumOut, false, "Kaydırma"),
            new FbdKind("ROL", "ROL (sola döndür)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null), ("N", FbdType.Num, "VALUE") }, NumOut, false, "Kaydırma"),
            new FbdKind("ROR", "ROR (sağa döndür)", new (string, FbdType, string?)[] { ("IN", FbdType.Num, null), ("N", FbdType.Num, "VALUE") }, NumOut, false, "Kaydırma"),
        };

        public static FbdKind? KindOf(string key) => Kinds.FirstOrDefault(k => string.Equals(k.Key, key, StringComparison.OrdinalIgnoreCase));

        public static bool Fits(FbdType from, FbdType to) => from == to || from == FbdType.Any || to == FbdType.Any;

        public static string TypeName(FbdType t) => t switch
        {
            FbdType.Bool => "BOOL",
            FbdType.Num => "sayı",
            FbdType.Time => "TIME",
            _ => "herhangi"
        };

        private static string TypeNameEnglish(FbdType t) => t switch
        {
            FbdType.Num => "a number",
            FbdType.Any => "any",
            _ => TypeName(t)
        };

        /// <summary>A variable's or address's type as the declarations give it (Any when it is not declared).</summary>
        public FbdType TypeOfVariable(string name)
        {
            string n = name.Trim();
            if (n.Length == 0) return FbdType.Any;
            // [fbd-tur] what the language itself makes of it, an array's element, a structure's field or T1.Q too
            if (_typesOf != Declarations)
            {
                _types.Clear();
                _typesOf = Declarations;
            }

            if (!_types.TryGetValue(n, out var type))
            {
                // (declarations still being written do not build: then their lines as they stand)
                _types[n] = type = OfStType(StProgram.TypeOf(Declarations, n)
                    ?? StDeclarations.Read(Declarations).FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase))?.Type ?? string.Empty);
            }

            return type;
        }

        private readonly Dictionary<string, FbdType> _types = new Dictionary<string, FbdType>(StringComparer.OrdinalIgnoreCase);
        private string? _typesOf;   // the declarations they were found in

        private static FbdType OfStType(string type)
        {
            string t = type.Trim().ToUpperInvariant();
            if (t == "BOOL") return FbdType.Bool;
            if (t == "TIME") return FbdType.Time;
            if (t is "INT" or "DINT" or "SINT" or "LINT" or "UINT" or "UDINT" or "USINT" or "ULINT" or "WORD" or "DWORD" or "BYTE" or "REAL" or "LREAL") return FbdType.Num;
            return FbdType.Any;
        }

        /// <summary>A constant's type: TRUE/FALSE, T#…, a number.</summary>
        public static FbdType TypeOfConstant(string value)
        {
            string v = value.Trim().ToUpperInvariant();
            if (v is "TRUE" or "FALSE") return FbdType.Bool;
            if (v.StartsWith("T#", StringComparison.Ordinal) || v.StartsWith("TIME#", StringComparison.Ordinal)) return FbdType.Time;
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? FbdType.Num : FbdType.Any;
        }

        /// <summary>The type an output carries: a variable's and a constant's their own, SEL's what goes into it.</summary>
        public FbdType OutputType(FbdNetwork net, FbdBlock b, string output)
        {
            var k = KindOf(b.Kind);
            if (k == null) return FbdType.Any;
            switch (k.Key)
            {
                case "in": return TypeOfVariable(b.Name);
                case "const": return TypeOfConstant(b.Value);
                case "SEL":
                case "MUX":
                    var l = net.Links.FirstOrDefault(x => x.To == b.Id && x.Input.StartsWith("IN", StringComparison.Ordinal));
                    return l != null && net.Block(l.From) is { } src ? OutputType(net, src, l.Output) : FbdType.Any;
            }

            var o = k.Outputs.FirstOrDefault(x => x.Key == output);
            return o.Key == null ? FbdType.Any : o.Type;
        }

        /// <summary>The type an input takes: a written variable's its own, the rest their pin's.</summary>
        public FbdType InputType(FbdBlock b, string input)
        {
            var k = KindOf(b.Kind);
            if (k == null) return FbdType.Any;
            if (k.Key == "out") return TypeOfVariable(b.Name);
            var i = k.Inputs.FirstOrDefault(x => x.Key == input);
            return i.Key == null ? FbdType.Any : i.Type;
        }

        public static string NewId(FbdNetwork net, string kind)
        {
            string stem = kind.ToLowerInvariant().Replace("_", "");
            for (int i = 1; ; i++)
            {
                string id = stem + i.ToString(CultureInfo.InvariantCulture);
                if (net.Block(id) == null) return id;
            }
        }

        public FbdBlock Add(FbdNetwork net, string kind, double x = 0, double y = 0, string name = "", string value = "")
        {
            var k = KindOf(kind) ?? throw new ToldException($"'{kind}' bir blok türü değil.", $"'{kind}' is not a kind of block.");
            if (value.Length == 0 && k.Inputs.Any(i => i.Default == "VALUE")) value = k.Key is "CTU" or "CTD" or "CTUD" ? "5" : k.Key is "SHL" or "SHR" or "ROL" or "ROR" ? "1" : "T#1s";
            var b = new FbdBlock { Id = NewId(net, k.Key), Kind = k.Key, X = x, Y = y, Name = name, Value = value };
            net.Blocks.Add(b);
            return b;
        }

        /// <summary>Links an output to an input (replacing what that input had); refused when the types do not fit or it closes a loop.</summary>
        public FbdLink Connect(FbdNetwork net, string from, string output, string to, string input)
        {
            var a = net.Block(from) ?? throw new ToldException($"'{from}' adlı blok yok.", $"There is no block '{from}'.");
            var b = net.Block(to) ?? throw new ToldException($"'{to}' adlı blok yok.", $"There is no block '{to}'.");
            var ka = KindOf(a.Kind)!;
            var kb = KindOf(b.Kind)!;
            if (!ka.Outputs.Any(o => o.Key == output)) throw new ToldException($"'{a.Id}' bloğunun '{output}' çıkışı yok.", $"The block '{a.Id}' has no output '{output}'.");
            if (!kb.Inputs.Any(i => i.Key == input)) throw new ToldException($"'{b.Id}' bloğunun '{input}' girişi yok ({string.Join(", ", kb.Inputs.Select(i => i.Key))}).", $"The block '{b.Id}' has no input '{input}' ({string.Join(", ", kb.Inputs.Select(i => i.Key))}).");
            var ot = OutputType(net, a, output);
            var it = InputType(b, input);
            if (!Fits(ot, it)) throw new ToldException($"{TypeName(ot)} {TypeName(it)} girişine bağlanmaz ('{a.Id}.{output}' → '{b.Id}.{input}').", $"{TypeNameEnglish(ot)} cannot go into {TypeNameEnglish(it)} ('{a.Id}.{output}' → '{b.Id}.{input}').");
            if (from == to || Reaches(net, to, from)) throw new ToldException($"'{a.Id}' → '{b.Id}' bir geri besleme kurar: değeri bir değişkene yazıp yeniden okuyun.", $"'{a.Id}' → '{b.Id}' would feed back: write the value to a variable and read it again.");
            net.Links.RemoveAll(l => l.To == to && l.Input == input);
            var link = new FbdLink { From = from, Output = output, To = to, Input = input };
            net.Links.Add(link);
            return link;
        }

        private static bool Reaches(FbdNetwork net, string from, string to)
        {
            var after = net.Links.ToLookup(l => l.From);
            var seen = new HashSet<string>();
            var stack = new Stack<string>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                string at = stack.Pop();
                if (at == to) return true;
                if (!seen.Add(at)) continue;
                foreach (var l in after[at]) stack.Push(l.To);
            }

            return false;
        }

        public static void Remove(FbdNetwork net, string id)
        {
            net.Blocks.RemoveAll(b => b.Id == id);
            net.Links.RemoveAll(l => l.From == id || l.To == id);
        }

        /// <summary>The hidden variable that holds a block output's value while it runs: _F‹network›_‹block›_‹pin›.</summary>
        public static string Hidden(int network, string block, string output) =>
            "_F" + (network + 1).ToString(CultureInfo.InvariantCulture) + "_" + block + "_" + output;

        private static List<FbdBlock>? Order(FbdNetwork net)
        {
            var blocks = net.Blocks.ToDictionary(b => b.Id);
            var after = net.Links.ToLookup(l => l.From);
            var indegree = net.Blocks.ToDictionary(b => b.Id, _ => 0);
            foreach (var l in net.Links)
                if (blocks.ContainsKey(l.From) && indegree.ContainsKey(l.To)) indegree[l.To]++;
            var ready = new Queue<FbdBlock>(net.Blocks.Where(b => indegree[b.Id] == 0).OrderBy(b => b.Y).ThenBy(b => b.X));
            var order = new List<FbdBlock>();
            while (ready.Count > 0)
            {
                var b = ready.Dequeue();
                order.Add(b);
                foreach (var l in after[b.Id])
                    if (indegree.ContainsKey(l.To) && --indegree[l.To] == 0) ready.Enqueue(blocks[l.To]);
            }

            return order.Count == net.Blocks.Count ? order : null;
        }

        /// <summary>
        /// The program as Structured Text: the declarations, the block instances it makes, the hidden variables of the links,
        /// and each network's blocks in the order the links give.
        /// </summary>
        public string ToStructuredText(out List<StError> problems)
        {
            string text = Text(out var links, out _, out problems);
            if (links.Count == 0) return text;
            // [fbd-tur] each link is of the type its block gives, as the compiler finds it
            var types = problems.Count == 0 ? StProgram.Compile(text, links, out _) : null;
            var names = new HashSet<string>(links, StringComparer.Ordinal);
            return LinkLine.Replace(text, m => names.Contains(m.Groups[1].Value) ? $"    {m.Groups[1].Value} : {types?.TypeNameOf(m.Groups[1].Value) ?? "LREAL"};" : m.Value);
        }

        private static readonly System.Text.RegularExpressions.Regex LinkLine = new System.Text.RegularExpressions.Regex(@"    \(\* (_F\w+) \*\)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        private static string Undeclared(string link) => $"    (* {link} *)";

        /// <summary>The program as Structured Text with its links' variables left undeclared: a comment stands in each one's line.</summary>
        private string Text(out List<string> links, out DrawnPlaces places, out List<StError> problems)
        {
            var found = new List<StError>();
            problems = found;
            var body = new StringBuilder();
            var instances = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var hidden = links = new List<string>();
            places = new DrawnPlaces();
            var declared = new HashSet<string>(StDeclarations.Names(Declarations), StringComparer.OrdinalIgnoreCase);
            for (int n = 0; n < Networks.Count; n++)
            {
                var net = Networks[n];
                int line = n + 1;
                body.Append("(* ağ ").Append(line.ToString(CultureInfo.InvariantCulture));
                if (net.Comment.Length > 0) body.Append(": ").Append(net.Comment.Replace("*)", "* )"));
                body.AppendLine(" *)");
                if (net.Blocks.GroupBy(b => b.Id).FirstOrDefault(g => g.Count() > 1) is { } twice)
                {
                    found.Add(StError.Drawn(line, $"{line}. ağda '{twice.Key}' kimlikli {twice.Count()} blok var.", $"Network {line} has {twice.Count()} blocks of the id '{twice.Key}'."));
                    continue;
                }

                var order = Order(net);
                if (order == null)
                {
                    found.Add(StError.Drawn(line, $"{line}. ağda geri besleme var: bir bloğun çıkışı kendi girişine dönüyor; değeri bir değişkene yazıp yeniden okuyun.",
                        $"Network {line} feeds back: a block's output returns to its own input; write the value to a variable and read it again."));
                    continue;
                }

                // each output's expression, read through its hidden variable once computed
                var expr = new Dictionary<(string, string), string>();
                var into = net.Links.ToLookup(l => (l.To, l.Input));
                var linked = new HashSet<(string, string)>(net.Links.Select(l => (l.From, l.Output)));
                foreach (var b in order)
                {
                    places.Start(body.Length, line, $"{line}. ağ, '{b.Id}'", $"Network {line}, '{b.Id}'");
                    var k = KindOf(b.Kind);
                    if (k == null)
                    {
                        found.Add(StError.Drawn(line, $"{line}. ağ, '{b.Id}': '{b.Kind}' bir blok türü değil.",
                            $"Network {line}, '{b.Id}': '{b.Kind}' is no block type."));
                        continue;
                    }

                    string? In(string key)
                    {
                        var l = into[(b.Id, key)].FirstOrDefault();
                        if (l != null && expr.TryGetValue((l.From, l.Output), out var e)) return e;
                        if (l != null)
                        {
                            // [cizim-okunmadi] a link from nowhere left the block out, and nothing said so
                            if (net.Block(l.From) is not { } from || (KindOf(from.Kind) is { } of && !of.Outputs.Any(o => o.Key == l.Output)))
                                found.Add(StError.Drawn(line, $"{line}. ağ, '{b.Id}' ({k.Key}): {key} girişinin geldiği '{l.From}.{l.Output}' çıkışı yok.",
                                    $"Network {line}, '{b.Id}' ({k.Key}): there is no output '{l.From}.{l.Output}' for the input {key}."));
                            return null;
                        }

                        var spec = k.Inputs.First(i => i.Key == key);
                        if (spec.Default == "VALUE")
                        {
                            if (b.Value.Trim().Length > 0) return b.Value.Trim();
                            found.Add(StError.Drawn(line, $"{line}. ağ, '{b.Id}' ({k.Key}): {key} bağlı değil ve değeri yazılmamış.",
                                $"Network {line}, '{b.Id}' ({k.Key}): {key} is not connected and has no value."));
                            return null;
                        }

                        if (spec.Default is not (null or "OPTIONAL")) return spec.Default;
                        found.Add(StError.Drawn(line, $"{line}. ağ, '{b.Id}' ({k.Key}): {key} girişi bağlı değil.",
                            $"Network {line}, '{b.Id}' ({k.Key}): the input {key} is not connected."));
                        return null;
                    }

                    void Result(string output, string e)
                    {
                        // a linked output lands in its hidden variable, so the link can show it and later blocks read it once
                        if (linked.Contains((b.Id, output)))
                        {
                            string h = Hidden(n, b.Id, output);
                            hidden.Add(h);
                            body.AppendLine($"{h} := {e};");
                            expr[(b.Id, output)] = h;
                        }
                        else
                        {
                            expr[(b.Id, output)] = "(" + e + ")";
                        }
                    }

                    switch (k.Key)
                    {
                        case "in":
                        {
                            string v = b.Name.Trim();
                            if (v.Length == 0)
                            {
                                found.Add(StError.Drawn(line, $"{line}. ağ, '{b.Id}': okunacak değişkenin adını yazın.",
                                    $"Network {line}, '{b.Id}': write the name of the variable to read."));
                                continue;
                            }

                            Result("OUT", v);
                            break;
                        }

                        case "const":
                        {
                            string v = b.Value.Trim();
                            if (v.Length == 0)
                            {
                                found.Add(StError.Drawn(line, $"{line}. ağ, '{b.Id}': sabitin değerini yazın (TRUE, 5, 2.5, T#2s).",
                                    $"Network {line}, '{b.Id}': write the constant's value (TRUE, 5, 2.5, T#2s)."));
                                continue;
                            }

                            Result("OUT", v);
                            expr[(b.Id, "OUT")] = v.StartsWith("-", StringComparison.Ordinal) ? "(" + v + ")" : v;   // a literal takes the type of what it goes into
                            break;
                        }

                        case "out":
                        {
                            string v = b.Name.Trim();
                            if (v.Length == 0)
                            {
                                found.Add(StError.Drawn(line, $"{line}. ağ, '{b.Id}': yazılacak değişkenin adını yazın.",
                                    $"Network {line}, '{b.Id}': write the name of the variable to write."));
                                continue;
                            }

                            if (In("IN") is { } e) body.AppendLine($"{v} := {e};");
                            break;
                        }

                        case "AND":
                        case "OR":
                        case "XOR":
                            if (In("IN1") is { } a1 && In("IN2") is { } a2) Result("OUT", $"{a1} {k.Key} {a2}");
                            break;
                        case "NOT":
                            if (In("IN") is { } a) Result("OUT", "NOT " + a);
                            break;
                        case "GT":
                        case "GE":
                        case "LT":
                        case "LE":
                        case "EQ":
                        case "NE":
                        {
                            string op = k.Key switch { "GT" => ">", "GE" => ">=", "LT" => "<", "LE" => "<=", "EQ" => "=", _ => "<>" };
                            if (In("IN1") is { } c1 && In("IN2") is { } c2) Result("OUT", $"{c1} {op} {c2}");
                            break;
                        }

                        case "ADD":
                        case "SUB":
                        case "MUL":
                        case "DIV":
                        case "MOD":
                        {
                            string op = k.Key switch { "ADD" => "+", "SUB" => "-", "MUL" => "*", "MOD" => "MOD", _ => "/" };
                            if (In("IN1") is { } n1 && In("IN2") is { } n2) Result("OUT", $"{n1} {op} {n2}");
                            break;
                        }

                        case "MAX":
                        case "MIN":
                            if (In("IN1") is { } m1 && In("IN2") is { } m2) Result("OUT", $"{k.Key}({m1}, {m2})");
                            break;
                        case "ABS":
                            if (In("IN") is { } abs) Result("OUT", $"ABS({abs})");
                            break;
                        case "TRUNC":
                            if (In("IN") is { } whole) Result("OUT", $"TRUNC({whole})");
                            break;
                        case "SQRT" or "LN" or "LOG" or "EXP" or "SIN" or "COS" or "TAN" or "ASIN" or "ACOS" or "ATAN":
                            if (In("IN") is { } x1) Result("OUT", $"{k.Key}({x1})");
                            break;
                        case "EXPT" or "ATAN2":
                        {
                            string first = k.Inputs[0].Key, second = k.Inputs[1].Key;
                            if (In(first) is { } f1 && In(second) is { } f2) Result("OUT", $"{k.Key}({f1}, {f2})");
                            break;
                        }

                        case "SHL" or "SHR" or "ROL" or "ROR":
                            if (In("IN") is { } moved && In("N") is { } by) Result("OUT", $"{k.Key}({moved}, {by})");
                            break;
                        case "MUX":
                        {
                            // the inputs up to the last linked one; a gap among them is said by In
                            int count = Math.Max(2, k.Inputs.Count - 1 - k.Inputs.Reverse().TakeWhile(i => i.Default == "OPTIONAL" && !into[(b.Id, i.Key)].Any()).Count());
                            var pins = Enumerable.Range(0, count).Select(i => "IN" + i.ToString(CultureInfo.InvariantCulture)).ToList();
                            var values = pins.Prepend("K").Select(In).ToList();
                            if (!values.Contains(null))
                                Result("OUT", $"MUX({string.Join(", ", values)})");
                            break;
                        }

                        case "LIMIT":
                            if (In("MN") is { } mn && In("IN") is { } mi && In("MX") is { } mx) Result("OUT", $"LIMIT({mn}, {mi}, {mx})");
                            break;
                        case "SEL":
                            if (In("G") is { } g && In("IN0") is { } s0 && In("IN1") is { } s1) Result("OUT", $"SEL({g}, {s0}, {s1})");
                            break;
                        default:
                        {
                            // a function block: its instance (the user's own, or one made for it) called with its inputs
                            string inst = b.Name.Trim().Length > 0 ? b.Name.Trim() : "_FB" + line.ToString(CultureInfo.InvariantCulture) + "_" + b.Id;
                            if (!declared.Contains(inst))
                            {
                                if (instances.TryGetValue(inst, out var other) && other != k.Key)
                                    found.Add(StError.Drawn(line, $"{line}. ağ, '{b.Id}': '{inst}' adı başka bir blok türünde ({other}) kullanılmış.",
                                        $"Network {line}, '{b.Id}': the name '{inst}' is used for another block type ({other})."));
                                instances[inst] = k.Key;
                            }

                            var args = new List<string>();
                            bool ok = true;
                            foreach (var (key, _, _) in k.Inputs)
                            {
                                if (In(key) is { } v) args.Add($"{key} := {v}");
                                else ok = false;
                            }

                            if (!ok) break;
                            body.AppendLine($"{inst}({string.Join(", ", args)});");
                            foreach (var (key, _) in k.Outputs) Result(key, inst + "." + key);
                            break;
                        }
                    }
                }
            }

            var st = new StringBuilder();
            st.AppendLine(Declarations.TrimEnd());   // (its lines keep their numbers)
            if (instances.Count > 0 || hidden.Count > 0)
            {
                st.AppendLine("VAR");
                foreach (var i in instances) st.AppendLine($"    {i.Key} : {i.Value};");
                foreach (string name in hidden) st.AppendLine(Undeclared(name));
                st.AppendLine("END_VAR");
            }

            int head = st.Length;
            string text = st.Append(body).ToString();
            places.Settle(text, head);
            return text;
        }

        /// <summary>Compiles the diagram: the program, or null with the errors (by network, or the Structured Text's).</summary>
        public StProgram? Compile(out List<StError> errors)
        {
            if (Unreadable is { } why)
            {
                errors = new List<StError> { StError.Drawn(0, why.Turkish, why.English) };
                return null;
            }

            string st = Text(out var links, out var places, out var problems);
            if (problems.Count > 0)
            {
                errors = problems;
                return null;
            }

            var program = StProgram.Compile(st, links, out errors);
            errors = places.Named(errors);
            if (program != null) program.Places = places;
            return program;
        }
    }
}
