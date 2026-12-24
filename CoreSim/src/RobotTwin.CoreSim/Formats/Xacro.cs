using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using RobotTwin.CoreSim.Automation;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [urdf] Expands a ROS xacro file into plain URDF, as the <c>xacro</c> tool does: properties (evaluated when first used,
    /// <c>scope</c>, <c>default</c>, <c>remove</c>) and <c>${…}</c> expressions (<see cref="PythonExpression"/>), macros with
    /// defaults (<c>p:=1</c>, <c>p:='1 2 3'</c>, <c>p:=^|1</c>) and blocks (<c>*origin</c>, <c>**content</c>), <c>xacro:include</c>
    /// (also into a namespace), <c>xacro:if</c> / <c>xacro:unless</c>, <c>xacro:call</c>, <c>xacro:element</c>,
    /// <c>xacro:attribute</c>, <c>xacro:arg</c> with <c>$(arg …)</c>, <c>$(find pkg)</c>, <c>$(dirname)</c>, <c>$(eval …)</c>
    /// and <c>xacro.load_yaml</c>. A missing file, macro, block or argument is left out and said in <see cref="Notes"/>.
    /// </summary>
    public sealed class Xacro
    {
        private readonly Dictionary<string, string> _args;
        private readonly Stack<(string File, string? Macro)> _files = new Stack<(string, string?)>();
        private readonly PythonExpression.Names _own;
        private readonly HashSet<string> _spaces = new HashSet<string>(StringComparer.Ordinal), _asked = new HashSet<string>(StringComparer.Ordinal);
        private int _depth;

        /// <summary>What was left out, for the import's report.</summary>
        public List<string> Notes { get; } = new List<string>();

        /// <summary>Folders searched for <c>$(find pkg)</c> and <c>package://pkg</c> besides the file's own and its parents'.</summary>
        public List<string> PackagePaths { get; } = new List<string>();

        private sealed class Macro
        {
            public List<(string Name, string? Default, bool Forward)> Params = new List<(string, string?, bool)>();
            public XElement Body = null!;
            public string File = string.Empty;
        }

        /// <summary>The macros of a file, of a macro's body (its own) or of a namespace.</summary>
        private sealed class Macros
        {
            private readonly Macros? _up;

            public Macros(Macros? up) => _up = up;

            public readonly Dictionary<string, Macro> Own = new Dictionary<string, Macro>(StringComparer.Ordinal);
            public readonly Dictionary<string, (Macros Macros, Table Names)> Spaces = new Dictionary<string, (Macros, Table)>(StringComparer.Ordinal);

            public Macro? Find(string name)
            {
                for (var m = this; m != null; m = m._up)
                    if (m.Own.TryGetValue(name, out var found)) return found;
                return null;
            }

            public (Macros Macros, Table Names)? Space(string name)
            {
                for (var m = this; m != null; m = m._up)
                    if (m.Spaces.TryGetValue(name, out var found)) return found;
                return null;
            }
        }

        /// <summary>
        /// The properties of one scope over those around it. A text is evaluated when it is first asked for, in the scope it was
        /// written in; blocks stand under "*name" (the element itself) and "**name" (what is in it).
        /// </summary>
        private sealed class Table : PythonExpression.INames
        {
            private sealed class Entry
            {
                public object? Value;
                public bool Lazy, Busy;
            }

            private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            private readonly Xacro _xacro;

            public Table(Xacro xacro, Table? up, bool space = false)
            {
                _xacro = xacro;
                Up = up;
                Space = space;
            }

            public Table? Up { get; }

            public bool Space { get; }

            public bool Has(string name) => _entries.ContainsKey(name) || Up != null && Up.Has(name);

            public void Set(string name, object? value, bool lazy)
            {
                value = Literal(value);
                _entries[name] = new Entry { Value = value, Lazy = lazy && value is string };
            }

            public void Remove(string name)
            {
                for (var t = this; t != null; t = t.Up) t._entries.Remove(name);
            }

            public bool TryGet(string name, out object? value)
            {
                if (!_entries.TryGetValue(name, out var e))
                {
                    value = null;
                    return Up != null && Up.TryGet(name, out value);
                }

                if (e.Lazy)
                {
                    if (e.Busy) throw new InvalidDataException($"xacro: '{name}' özelliği kendine başvuruyor.");
                    e.Busy = true;
                    e.Value = Literal(_xacro.Evaluated((string)e.Value!, this));
                    e.Lazy = e.Busy = false;
                }

                value = e.Value;
                return true;
            }

            /// <summary>A property's text as the value it spells: 'quoted' text, a whole number, a real one, true or false.</summary>
            private static object? Literal(object? value)
            {
                if (!(value is string s)) return value;
                if (s.Length >= 2 && s[0] == '\'' && s[s.Length - 1] == '\'') return s.Substring(1, s.Length - 2);
                if (s.IndexOf('_') >= 0) return s;
                return PythonExpression.Whole(s) ?? PythonExpression.Real(s) ?? (s switch
                {
                    "true" or "True" => true,
                    "false" or "False" => false,
                    _ => (object)s
                });
            }
        }

        private sealed class Block
        {
            public Block(IEnumerable<XNode> nodes) => Nodes = nodes.ToList();

            public List<XNode> Nodes { get; }
        }

        /// <summary>The folder the files it names must lie in; null: anywhere on the description's own computer.</summary>
        private string? _within;

        private Xacro(IReadOnlyDictionary<string, string>? args)
        {
            _args = args != null ? new Dictionary<string, string>(args.ToDictionary(k => k.Key, k => k.Value), StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal);
            _own = OwnNames();
        }

        /// <summary>Whether a document uses xacro (a .urdf may too).</summary>
        public static bool Uses(XDocument doc)
        {
            if (doc.Root == null) return false;
            var x = new Xacro(null);
            x.Know(doc.Root);
            return doc.Root.DescendantsAndSelf().Any(e => x.IsXacro(e.Name));
        }

        private bool IsXacro(XName n) => n.NamespaceName.Length > 0 && (_spaces.Contains(n.NamespaceName) || n.NamespaceName.IndexOf("xacro", StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>What a file calls "xacro:" is xacro, whatever address it writes after it.</summary>
        private void Know(XElement root)
        {
            foreach (var a in root.DescendantsAndSelf().Attributes())
                if (a.IsNamespaceDeclaration && a.Name.LocalName == "xacro") _spaces.Add(a.Value);
        }

        /// <summary>Expands a xacro file into a URDF document.</summary>
        public static XDocument Expand(string path, IReadOnlyDictionary<string, string>? args = null) => Expand(path, args, out _);

        public static XDocument Expand(string path, IReadOnlyDictionary<string, string>? args, out List<string> notes, IEnumerable<string>? packages = null, string? within = null)
        {
            var x = new Xacro(args) { _within = within };
            if (packages != null) x.PackagePaths.AddRange(packages);
            var doc = x.ExpandFile(Path.GetFullPath(path));
            notes = x.Notes;
            if (args != null) notes.AddRange(args.Keys.Where(a => !x._asked.Contains(a)).Select(a => $"xacro dosyasının '{a}' diye bir bağımsız değişkeni yok."));
            return doc;
        }

        /// <summary>
        /// The arguments a file takes (<c>xacro:arg</c>) with their defaults as written, null for one that must be given: what to
        /// ask before opening it. Those of the files it includes are not among them.
        /// </summary>
        public static List<(string Name, string? Default)> Arguments(string path)
        {
            var root = XDocument.Load(path, LoadOptions.None).Root;
            var x = new Xacro(null);
            if (root == null) return new List<(string, string?)>();
            x.Know(root);
            return root.Descendants().Where(e => x.IsXacro(e.Name) && e.Name.LocalName == "arg").Select(e => (Attr(e, "name"), (string?)e.Attribute("default"))).Distinct().ToList();
        }

        private XDocument ExpandFile(string path)
        {
            var root = XDocument.Load(path, LoadOptions.None).Root ?? throw new InvalidDataException("Boş xacro dosyası.");
            Know(root);
            _files.Push((path, null));
            var names = new Table(this, null);
            var output = new XElement(Plain(root.Name), Attributes(root, names));
            try
            {
                Fill(output, root.Nodes(), new Macros(null), names);
            }
            catch (InsufficientExecutionStackException)
            {
                throw TooDeep();
            }

            _files.Pop();
            return new XDocument(output);
        }

        private static InvalidDataException TooDeep() => new InvalidDataException("xacro çok derin iç içe (sonsuz makro?).");

        private string Dir => Path.GetDirectoryName(_files.Peek().File) ?? ".";

        private XName Plain(XName n) => IsXacro(n) ? n.LocalName : XName.Get(n.LocalName, n.NamespaceName.Length > 0 && !IsXacro(n) ? n.NamespaceName : string.Empty);

        private IEnumerable<XAttribute> Attributes(XElement e, Table names) =>
            e.Attributes().Where(a => !a.IsNamespaceDeclaration && !IsXacro(a.Name)).Select(a => new XAttribute(a.Name.LocalName, Substitute(a.Value, names))).ToList();

        // ---------------------------------------------------------------- elements

        /// <summary>Expands the nodes into <paramref name="into"/>.</summary>
        private void Fill(XElement into, IEnumerable<XNode> nodes, Macros macros, Table names)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            if (++_depth > 2000) throw TooDeep();
            foreach (var node in nodes.ToList())
            {
                switch (node)
                {
                    case XElement e when IsXacro(e.Name):
                        Directive(into, e, macros, names);
                        break;
                    case XElement e:
                        Copy(into, Plain(e.Name), e, macros, names);
                        break;
                    case XText t:
                        if (!string.IsNullOrWhiteSpace(t.Value)) into.Add(new XText(Substitute(t.Value, names)));
                        break;
                }
            }

            _depth--;
        }

        private void Copy(XElement into, XName name, XElement e, Macros macros, Table names)
        {
            var copy = new XElement(name, Attributes(e, names));
            into.Add(copy);
            Fill(copy, e.Nodes(), macros, names);
        }

        private void Directive(XElement into, XElement e, Macros macros, Table names)
        {
            string name = e.Name.LocalName;
            switch (name)
            {
                case "property":
                    Property(e, names);
                    return;

                case "arg":
                {
                    string an = Substitute(Attr(e, "name"), names);
                    _asked.Add(an);
                    if (!_args.ContainsKey(an) && e.Attribute("default") != null) _args[an] = Substitute(e.Attribute("default")!.Value, names);
                    return;
                }

                case "macro":
                {
                    var m = new Macro { Body = e, File = _files.Peek().File, Params = Parameters(Attr(e, "params")) };
                    string mn = Attr(e, "name");
                    macros.Own[mn.StartsWith("xacro:", StringComparison.Ordinal) ? mn.Substring(6) : mn] = m;
                    return;
                }

                case "include":
                    Include(into, e, macros, names);
                    return;

                case "if":
                case "unless":
                    if (Truth(Evaluated(Attr(e, "value"), names), names) == (name == "if")) Fill(into, e.Nodes(), macros, names);
                    return;

                case "insert_block":
                {
                    string bn = Substitute(Attr(e, "name"), names);
                    if ((names.TryGet("**" + bn, out var found) || names.TryGet("*" + bn, out found)) && found is Block b) Fill(into, b.Nodes, macros, names);
                    else Notes.Add($"xacro:insert_block: '{bn}' bloğu yok.");
                    return;
                }

                case "attribute":
                    into.SetAttributeValue(Named(Substitute(Attr(e, "name"), names)), Substitute(Attr(e, "value"), names));
                    return;

                case "element":
                    Copy(into, Named(Substitute(e.Attributes().FirstOrDefault(a => IsXacro(a.Name) && a.Name.LocalName == "name")?.Value ?? string.Empty, names)), e, macros, names);
                    return;

                case "call":
                    Call(into, Substitute(Attr(e, "macro"), names), e, macros, names);
                    return;

                default:
                    Call(into, name, e, macros, names);
                    return;
            }
        }

        private static string Named(string name)
        {
            string local = name.Substring(name.IndexOf(':') + 1);
            try
            {
                return XmlConvert.VerifyNCName(local);
            }
            catch (Exception ex) when (ex is XmlException || ex is ArgumentException)
            {
                throw new InvalidDataException($"xacro: '{name}' bir ad olamaz.");
            }
        }

        private void Property(XElement e, Table names)
        {
            string name = Substitute(Attr(e, "name"), names);
            string? value = (string?)e.Attribute("value"), given = (string?)e.Attribute("default");
            if (Truth(Evaluated((string?)e.Attribute("remove") ?? "false", names), names))
            {
                names.Remove(name);
                return;
            }

            if (value == null && given != null)
            {
                if (names.Has(name)) return;
                value = given;
            }

            bool lazy = Truth(Evaluated((string?)e.Attribute("lazy_eval") ?? "true", names), names);
            var to = names;
            string scope = Attr(e, "scope");
            if (scope == "global")
            {
                while (to.Up != null) to = to.Up;
                lazy = false;
            }
            else if (scope == "parent" && names.Up != null)
            {
                to = names.Up;
                while (!names.Space && to.Space && to.Up != null) to = to.Up;   // (a macro of a namespace: its caller's scope)
                lazy = false;
            }

            if (value == null) to.Set("**" + name, new Block(e.Nodes()), false);
            else to.Set(name, lazy ? value : Evaluated(value, names), lazy);
        }

        private void Include(XElement into, XElement e, Macros macros, Table names)
        {
            string file = Substitute(Attr(e, "filename"), names);
            var found = Found(file);
            if (found.Count == 0)
            {
                if (!(e.Attribute("optional") is { } may && Truth(Evaluated(may.Value, names), names))) Notes.Add($"xacro:include bulunamadı: {file}");
                return;
            }

            if (e.Attribute("ns") is { } space)
            {
                string at = Substitute(space.Value, names);
                var own = (Macros: new Macros(null), Names: new Table(this, names, space: true));
                macros.Spaces[at] = own;
                names.Set(at, own.Names, false);
                (macros, names) = own;
            }

            foreach (string full in found)
            {
                var root = XDocument.Load(full).Root;
                if (root == null) continue;
                Know(root);
                _files.Push((full, null));
                Fill(into, root.Nodes(), macros, names);
                _files.Pop();
            }
        }

        /// <summary>The files a name stands for: beside the file being read or, in a macro, beside the macro's own; "*" and "?" may stand in its last part.</summary>
        private List<string> Found(string file)
        {
            foreach (string? dir in new[] { Dir, _files.Peek().Macro is { } macro ? Path.GetDirectoryName(macro) : null })
            {
                if (dir == null) continue;
                string full = Path.IsPathRooted(file) ? file : Path.GetFullPath(Path.Combine(dir, file));
                if (!NamedFile.May(full, dir, _within)) continue;   // [calisma-klasoru] [ag-yolu]
                if (File.Exists(full)) return new List<string> { full };
                string last = Path.GetFileName(full);
                string? folder = Path.GetDirectoryName(full);
                if (last.IndexOfAny(new[] { '*', '?' }) < 0 || !Directory.Exists(folder)) continue;
                var many = Directory.GetFiles(folder!, last).OrderBy(f => f, StringComparer.Ordinal).ToList();
                if (many.Count > 0) return many;
            }

            return new List<string>();
        }

        // ---------------------------------------------------------------- macros

        /// <summary>
        /// A macro's parameters: names, <c>*block</c> and <c>**blocks</c>, with <c>:=default</c> (or <c>=</c>). A default is one
        /// word, but quotes and ${…} keep their spaces; <c>^</c> takes the caller's property of that name, <c>^|x</c> x without one.
        /// </summary>
        private static List<(string, string?, bool)> Parameters(string text)
        {
            var all = new List<(string, string?, bool)>();
            int i = 0;
            void Spaces()
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            }

            while (true)
            {
                Spaces();
                if (i >= text.Length) return all;
                int from = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '=' && text[i] != ':') i++;
                string name = text.Substring(from, i - from);
                int after = i;
                Spaces();
                if (i < text.Length && text[i] == ':' && i + 1 < text.Length && text[i + 1] == '=') i++;
                if (i >= text.Length || text[i] != '=')
                {
                    i = after == from ? after + 1 : after;   // (a lone ':' is stepped over)
                    if (after > from) all.Add((name, null, false));
                    continue;
                }

                i++;
                Spaces();
                bool forward = i < text.Length && text[i] == '^';
                if (forward) i++;
                if (forward && i < text.Length && text[i] == '|') i++;
                from = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]))
                {
                    char c = text[i];
                    int end = c == '\'' || c == '"' ? text.IndexOf(c, i + 1) : c == '$' && i + 1 < text.Length && (text[i + 1] == '{' || text[i + 1] == '(') ? Closing(text, i + 1) : i;
                    i = end < 0 ? i + 1 : end + 1;
                }

                string given = text.Substring(from, i - from);
                all.Add((name, given.Length > 0 || !forward ? given : null, forward));
            }
        }

        private void Call(XElement into, string name, XElement call, Macros macros, Table names)
        {
            var m = macros.Find(name);
            var (inMacros, inNames) = (macros, names);
            if (m == null && name.IndexOf('.') > 0)
            {
                // [ns] "arm.link": the macro "link" of the file included as "arm"
                var way = name.Split('.');
                (Macros Macros, Table Names)? at = (macros, names);
                for (int i = 0; i < way.Length - 1 && at != null; i++) at = at.Value.Macros.Space(way[i]);
                if (at != null && (m = at.Value.Macros.Find(way[way.Length - 1])) != null) (inMacros, inNames) = at.Value;
            }

            if (m == null)
            {
                Notes.Add($"xacro:{name} bilinmiyor; atlandı.");
                return;
            }

            // The call's values and blocks are the caller's: worked out in its scope, before the macro's own begins.
            var own = new Table(this, inNames);
            var given = new HashSet<string>(StringComparer.Ordinal);
            foreach (var a in call.Attributes().Where(a => !a.IsNamespaceDeclaration && !IsXacro(a.Name)))
            {
                string pn = a.Name.LocalName;
                if (call.Name.LocalName == "call" && pn == "macro") continue;
                if (!m.Params.Any(p => p.Item1 == pn))
                {
                    Notes.Add($"xacro makrosu '{name}': '{pn}' diye bir parametresi yok.");
                    continue;
                }

                own.Set(pn, Evaluated(a.Value, names), false);
                given.Add(pn);
            }

            var held = new XElement("blocks");
            Fill(held, call.Nodes(), macros, names);
            var blocks = held.Elements().ToList();
            int next = 0;
            foreach (var (pn, def, forward) in m.Params)
            {
                if (pn.StartsWith("*", StringComparison.Ordinal))
                {
                    if (next >= blocks.Count) continue;
                    var block = blocks[next++];
                    own.Set(pn, pn.StartsWith("**", StringComparison.Ordinal) ? new Block(block.Nodes()) : new Block(new XNode[] { block }), false);
                }
                else if (!given.Contains(pn))
                {
                    if (forward && names.TryGet(pn, out var around)) own.Set(pn, around, false);
                    else if (def != null) own.Set(pn, Evaluated(def, names), false);
                    else Notes.Add($"xacro makrosu çağrısında '{pn}' verilmemiş.");
                }
            }

            _files.Push((_files.Peek().File, m.File));
            Fill(into, m.Body.Nodes(), new Macros(inMacros), own);
            _files.Pop();
        }

        private static string Attr(XElement e, string name) => (string?)e.Attribute(name) ?? string.Empty;

        // ---------------------------------------------------------------- text substitution

        /// <summary>A text with its <c>$(…)</c> and <c>${…}</c> replaced.</summary>
        private string Substitute(string text, Table names) => text.IndexOf('$') < 0 ? text : PythonExpression.Text(Evaluated(text, names));

        /// <summary>The same as a value: a text that is just one expression keeps its number, list or mapping.</summary>
        private object? Evaluated(string text, Table names)
        {
            if (text.IndexOf('$') < 0) return text;
            var parts = new List<object?>();
            var plain = new StringBuilder();
            int i = 0;
            while (i < text.Length)
            {
                int run = i;
                while (run < text.Length && text[run] == '$') run++;
                bool opens = run > i && run < text.Length && (text[run] == '{' || text[run] == '(');
                if (!opens || run - i > 1)
                {
                    // "$${x}" is the text "${x}"; other dollar signs stand for themselves
                    int to = opens ? run + 1 : Math.Max(run, i + 1);
                    plain.Append(text, opens ? i + 1 : i, to - (opens ? i + 1 : i));
                    i = to;
                    continue;
                }

                int end = Closing(text, run);
                if (end < 0) throw new InvalidDataException($"xacro: kapanmayan ifade: {text}");
                string inner = text.Substring(run + 1, end - run - 1);
                if (plain.Length > 0) parts.Add(plain.ToString());
                plain.Clear();
                parts.Add(text[run] == '{' ? PythonExpression.Evaluate(Substitute(inner, names), new Around(names, _own)) : Function(inner, names));
                i = end + 1;
            }

            if (plain.Length > 0) parts.Add(plain.ToString());
            return parts.Count == 1 ? parts[0] : string.Concat(parts.Select(PythonExpression.Text));
        }

        /// <summary>Where the bracket at <paramref name="open"/> closes, past those within it and in quotes; -1 when it does not.</summary>
        private static int Closing(string text, int open)
        {
            char a = text[open], b = a == '{' ? '}' : ')', quote = '\0';
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                char c = text[i];
                if (quote != '\0')
                {
                    if (c == '\\') i++;
                    else if (c == quote) quote = '\0';
                }
                else if ((c == '\'' || c == '"') && text.IndexOf(c, i + 1) > 0) quote = c;
                else if (c == a) depth++;
                else if (c == b && --depth == 0) return i;
            }

            return -1;
        }

        /// <summary>The properties in sight, then what xacro itself offers to an expression.</summary>
        private sealed class Around : PythonExpression.INames
        {
            private readonly PythonExpression.INames _first, _then;

            public Around(PythonExpression.INames first, PythonExpression.INames then)
            {
                _first = first;
                _then = then;
            }

            public bool TryGet(string name, out object? value) => _first.TryGet(name, out value) || _then.TryGet(name, out value);
        }

        private PythonExpression.Names OwnNames()
        {
            var xacro = new PythonExpression.Names();
            var all = new PythonExpression.Names();
            void Add(string name, Func<IReadOnlyList<object?>, object?> f, bool bare = false)
            {
                xacro.Own[name] = (PythonExpression.Function)((a, _) => f(a));
                if (bare) all.Own[name] = xacro.Own[name];
            }

            string Words(IReadOnlyList<object?> a) => string.Join(" ", a.Select(PythonExpression.Text));
            Add("load_yaml", a => LoadYaml(PythonExpression.Text(a[0])), true);
            Add("abs_filename", a => Slashed(Path.GetFullPath(Path.Combine(Dir, PythonExpression.Text(a[0])))), true);
            Add("dotify", a => a[0], true);
            Add("arg", a => _args.TryGetValue(PythonExpression.Text(a[0]), out var v) ? v : throw new InvalidDataException($"xacro: '{PythonExpression.Text(a[0])}' tanımlı değil."));
            Add("message", a => string.Empty);
            Add("print_location", a => string.Empty);
            Add("warning", a =>
            {
                Notes.Add($"xacro dosyasının uyarısı: {Words(a)}");
                return string.Empty;
            });
            xacro.Own["error"] = xacro.Own["warning"];
            Add("fatal", a => throw new InvalidDataException($"xacro dosyası açılmayı durdurdu: {Words(a)}"));
            xacro.Own["tokenize"] = (PythonExpression.Function)((a, n) =>
            {
                string marks = a.Count > 1 ? PythonExpression.Text(a[1]) : n.TryGetValue("sep", out var sep) ? PythonExpression.Text(sep) : ",; ";
                bool skip = a.Count > 2 ? PythonExpression.Truthy(a[2]) : !n.TryGetValue("skip_empty", out var empty) || PythonExpression.Truthy(empty);
                return PythonExpression.Text(a[0]).Split(marks.ToCharArray(), skip ? StringSplitOptions.RemoveEmptyEntries : StringSplitOptions.None).Cast<object?>().ToList();
            });
            all.Own["xacro"] = xacro;
            return all;
        }

        private string Function(string inner, Table names)
        {
            var parts = inner.Trim().Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            string fn = parts.Length > 0 ? parts[0] : string.Empty, arg = parts.Length > 1 ? Substitute(parts[1].Trim(), names) : string.Empty;
            switch (fn)
            {
                case "arg":
                    _asked.Add(arg);
                    if (_args.TryGetValue(arg, out var v)) return v;
                    Notes.Add($"$(arg {arg}) verilmemiş; boş alındı.");
                    return string.Empty;
                case "find":
                    return FindPackage(arg) is { } package ? Slashed(package) : throw new InvalidDataException($"$(find {arg}): '{arg}' paketi bulunamadı (URDF'nin yanında ya da üst klasörlerinde).");
                case "dirname":
                    return Slashed(Dir);
                case "cwd":
                    return Slashed(Path.GetDirectoryName(_files.Last().File) ?? ".");
                case "env":
                case "optenv":
                {
                    var p = arg.Split(new[] { ' ' }, 2);
                    return Environment.GetEnvironmentVariable(p[0]) ?? (p.Length > 1 ? p[1] : string.Empty);
                }

                case "eval":
                {
                    // An argument is known by its name or through arg('name'), as the number or the word it spells.
                    var known = new PythonExpression.Names();
                    var typed = new Table(this, null);
                    foreach (var kv in _args) typed.Set(kv.Key, kv.Value, false);
                    known.Own["arg"] = (PythonExpression.Function)((a, _) => typed.TryGet(PythonExpression.Text(a[0]), out var value) ? value : throw new InvalidDataException($"xacro: '{PythonExpression.Text(a[0])}' tanımlı değil."));
                    known.Own["dirname"] = (PythonExpression.Function)((a, _) => Slashed(Dir));
                    known.Own["find"] = (PythonExpression.Function)((a, _) => Function("find " + PythonExpression.Text(a[0]), names));
                    known.Own["env"] = known.Own["optenv"] = (PythonExpression.Function)((a, _) => Environment.GetEnvironmentVariable(PythonExpression.Text(a[0])) ?? (a.Count > 1 ? PythonExpression.Text(a[1]) : string.Empty));
                    return PythonExpression.Text(PythonExpression.Evaluate(arg, new Around(known, typed)));
                }

                default:
                    Notes.Add($"$({fn} …) desteklenmiyor.");
                    return string.Empty;
            }
        }

        /// <summary>A path as it can stand in an expression's quotes: in "C:\temp" Python reads "\t" as a tab.</summary>
        private static string Slashed(string path) => Path.DirectorySeparatorChar == '\\' ? path.Replace('\\', '/') : path;

        /// <summary>A ROS package's folder: one named so (or whose package.xml names it) next to the file, above it or in <see cref="PackagePaths"/>.</summary>
        private string? FindPackage(string name) => UrdfImport.FindPackage(name, Dir, PackagePaths) is { } found && (_within == null || WorkFolder.Holds(_within, found, true)) ? found : null;

        /// <summary>A condition: true, false or a number, a value of an expression, or (without ${…}) an expression itself.</summary>
        private bool Truth(object? v, Table names)
        {
            if (!(v is string s)) return PythonExpression.Truthy(v);
            string t = s.Trim();
            if (t.Length == 0 || t.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            if (t.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            return PythonExpression.Truthy(PythonExpression.Real(t) is { } d ? d : PythonExpression.Evaluate(t, new Around(names, _own)));
        }

        /// <summary>[yaml] xacro.load_yaml: the file (relative to the one being read) as mappings and lists.</summary>
        private object LoadYaml(string file)
        {
            var found = Found(file);
            if (found.Count == 0) throw new InvalidDataException($"xacro: load_yaml: '{file}' bulunamadı.");
            return MiniYaml.Parse(File.ReadAllText(found[0])) ?? new Dictionary<string, object>(StringComparer.Ordinal);
        }
    }
}
