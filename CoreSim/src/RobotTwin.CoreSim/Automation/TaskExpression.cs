using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-gorev-kalan] A task's reward, success or failure: the small expression language of python/robotwin/task.py, read and
    /// checked when it is made. Numbers, True and False, the task's value names (and time, step, failed), + − × / ** %,
    /// comparisons (chained as in Python), and / or / not, "a if c else b", lists, and the functions abs, min, max, sqrt, exp,
    /// log, hypot, clip, sum and mean; nothing else runs. Precedence and results are Python's: ** binds tighter than a minus on
    /// its left and to the right, % takes the divisor's sign, and / or give true or false, NaN is true. Arithmetic is IEEE's
    /// (1/0 is infinity) where Python would stop.
    /// </summary>
    public sealed class TaskExpression
    {
        private static readonly HashSet<string> Functions = new HashSet<string>(StringComparer.Ordinal)
            { "abs", "min", "max", "sqrt", "exp", "log", "hypot", "clip", "sum", "mean" };

        public static readonly IReadOnlyCollection<string> Builtins = new[] { "time", "step", "failed" };

        private readonly Node _root;

        public TaskExpression(string text, IEnumerable<string> names)
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
            var known = new HashSet<string>(names, StringComparer.Ordinal);
            foreach (var b in Builtins) known.Add(b);
            var parser = new Parser(text.Trim(), text, known);
            _root = parser.Parse();
        }

        public string Text { get; }

        /// <summary>The expression's value for these values (a missing name is NaN).</summary>
        public TaskValue Evaluate(IReadOnlyDictionary<string, TaskValue> values) => _root.Eval(values);

        /// <summary>The value as a number (a list: NaN; true: 1, false: 0).</summary>
        public double Number(IReadOnlyDictionary<string, TaskValue> values) => Evaluate(values).AsNumber;

        /// <summary>The value's truth as Python's bool() gives it.</summary>
        public bool Truth(IReadOnlyDictionary<string, TaskValue> values) => Evaluate(values).Truth;

        // ================================================================ tree

        private abstract class Node
        {
            public abstract TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v);
        }

        private sealed class Const : Node
        {
            public TaskValue Value;
            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v) => Value;
        }

        private sealed class Name : Node
        {
            public string Id = string.Empty;
            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v) => v.TryGetValue(Id, out var x) ? x : TaskValue.Of(double.NaN);
        }

        private sealed class Binary : Node
        {
            public string Op = string.Empty;
            public Node Left = null!, Right = null!;

            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v)
            {
                double a = Left.Eval(v).AsNumber, b = Right.Eval(v).AsNumber;
                switch (Op)
                {
                    case "+": return TaskValue.Of(a + b);
                    case "-": return TaskValue.Of(a - b);
                    case "*": return TaskValue.Of(a * b);
                    case "/": return TaskValue.Of(a / b);
                    case "**": return TaskValue.Of(Math.Pow(a, b));
                    default:
                        // Python's %: the result takes the divisor's sign
                        double m = a - b * Math.Floor(a / b);
                        return TaskValue.Of(m);
                }
            }
        }

        private sealed class Unary : Node
        {
            public string Op = string.Empty;
            public Node Operand = null!;

            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v)
            {
                var x = Operand.Eval(v);
                return Op switch
                {
                    "not" => TaskValue.Of(!x.Truth),
                    "-" => TaskValue.Of(-x.AsNumber),
                    _ => TaskValue.Of(x.AsNumber),
                };
            }
        }

        private sealed class BoolOp : Node
        {
            public bool And;
            public List<Node> Values = new List<Node>();

            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v)
            {
                foreach (var n in Values)
                {
                    bool t = n.Eval(v).Truth;
                    if (And && !t) return TaskValue.Of(false);
                    if (!And && t) return TaskValue.Of(true);
                }

                return TaskValue.Of(And);
            }
        }

        private sealed class Compare : Node
        {
            public Node Left = null!;
            public List<(string Op, Node Right)> Rest = new List<(string, Node)>();

            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v)
            {
                double left = Left.Eval(v).AsNumber;
                foreach (var (op, node) in Rest)
                {
                    double right = node.Eval(v).AsNumber;
                    bool ok = op switch
                    {
                        "<" => left < right,
                        "<=" => left <= right,
                        ">" => left > right,
                        ">=" => left >= right,
                        "==" => left == right,
                        _ => left != right,
                    };
                    if (!ok) return TaskValue.Of(false);
                    left = right;
                }

                return TaskValue.Of(true);
            }
        }

        private sealed class IfExp : Node
        {
            public Node Test = null!, Body = null!, Else = null!;
            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v) => Test.Eval(v).Truth ? Body.Eval(v) : Else.Eval(v);
        }

        private sealed class ListExp : Node
        {
            public List<Node> Items = new List<Node>();

            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v)
            {
                var all = new List<double>();
                foreach (var n in Items)
                {
                    var x = n.Eval(v);
                    if (x.List != null) all.AddRange(x.List);
                    else all.Add(x.Number);
                }

                return TaskValue.Of(all.ToArray());
            }
        }

        private sealed class CallExp : Node
        {
            public string Function = string.Empty;
            public List<Node> Args = new List<Node>();

            public override TaskValue Eval(IReadOnlyDictionary<string, TaskValue> v)
            {
                var args = Args.Select(a => a.Eval(v)).ToList();
                double At(int i) => i < args.Count ? args[i].AsNumber : double.NaN;
                // min, max, sum, mean: one list, or the arguments themselves
                double[] Many() => args.Count == 1 && args[0].List != null ? args[0].List! : args.Select(a => a.AsNumber).ToArray();
                switch (Function)
                {
                    case "abs": return TaskValue.Of(Math.Abs(At(0)));
                    case "sqrt": return TaskValue.Of(Math.Sqrt(At(0)));
                    case "exp": return TaskValue.Of(Math.Exp(At(0)));
                    case "log": return TaskValue.Of(args.Count > 1 ? Math.Log(At(0)) / Math.Log(At(1)) : Math.Log(At(0)));
                    case "hypot": return TaskValue.Of(Math.Sqrt(args.Sum(a => a.AsNumber * a.AsNumber)));
                    case "clip": return TaskValue.Of(Math.Min(At(2), Math.Max(At(1), At(0))));
                    case "min":
                    {
                        var xs = Many();
                        return TaskValue.Of(xs.Length == 0 ? double.NaN : xs.Aggregate((a, b) => b < a ? b : a));
                    }
                    case "max":
                    {
                        var xs = Many();
                        return TaskValue.Of(xs.Length == 0 ? double.NaN : xs.Aggregate((a, b) => b > a ? b : a));
                    }
                    case "sum": return TaskValue.Of(Many().Sum());
                    default:
                    {
                        var xs = Many();
                        return TaskValue.Of(xs.Length == 0 ? double.NaN : xs.Sum() / xs.Length);
                    }
                }
            }
        }

        // ================================================================ parser

        private sealed class Parser
        {
            private readonly string _s;
            private readonly string _text;
            private readonly HashSet<string> _names;
            private readonly List<(string Kind, string Text)> _tokens = new List<(string, string)>();
            private int _at;

            public Parser(string s, string text, HashSet<string> names)
            {
                _s = s;
                _text = text;
                _names = names;
                Tokenize();
            }

            private TaskException Error(string what) => new TaskException("'" + _text + "': " + what);

            private TaskException NotAllowed(string what) => Error(what + " is not allowed in a task's expression");

            private void Tokenize()
            {
                int i = 0;
                while (i < _s.Length)
                {
                    char c = _s[i];
                    if (char.IsWhiteSpace(c))
                    {
                        i++;
                        continue;
                    }

                    if (char.IsDigit(c) || (c == '.' && i + 1 < _s.Length && char.IsDigit(_s[i + 1])))
                    {
                        int start = i;
                        while (i < _s.Length && (char.IsDigit(_s[i]) || _s[i] == '_')) i++;
                        if (i < _s.Length && _s[i] == '.')
                        {
                            i++;
                            while (i < _s.Length && (char.IsDigit(_s[i]) || _s[i] == '_')) i++;
                        }

                        if (i < _s.Length && (_s[i] == 'e' || _s[i] == 'E'))
                        {
                            int e = i + 1;
                            if (e < _s.Length && (_s[e] == '+' || _s[e] == '-')) e++;
                            if (e < _s.Length && char.IsDigit(_s[e]))
                            {
                                i = e;
                                while (i < _s.Length && char.IsDigit(_s[i])) i++;
                            }
                        }

                        if (i < _s.Length && (char.IsLetter(_s[i]) || _s[i] == '_')) throw Error("invalid syntax");
                        _tokens.Add(("num", _s.Substring(start, i - start).Replace("_", string.Empty)));
                        continue;
                    }

                    if (char.IsLetter(c) || c == '_')
                    {
                        int start = i;
                        while (i < _s.Length && (char.IsLetterOrDigit(_s[i]) || _s[i] == '_')) i++;
                        _tokens.Add(("name", _s.Substring(start, i - start)));
                        continue;
                    }

                    if (c == '"' || c == '\'') throw Error("only numbers may be written in it");
                    string two = i + 1 < _s.Length ? _s.Substring(i, 2) : string.Empty;
                    if (two == "**" || two == "<=" || two == ">=" || two == "==" || two == "!=" || two == "//")
                    {
                        _tokens.Add(("op", two));
                        i += 2;
                        continue;
                    }

                    if ("+-*/%<>()[],.".IndexOf(c) >= 0)
                    {
                        _tokens.Add(("op", c.ToString()));
                        i++;
                        continue;
                    }

                    throw Error("invalid syntax");
                }

                _tokens.Add(("end", string.Empty));
            }

            private (string Kind, string Text) Peek => _tokens[_at];

            private bool IsOp(string op) => Peek.Kind == "op" && Peek.Text == op;

            private bool IsWord(string w) => Peek.Kind == "name" && Peek.Text == w;

            private void Expect(string op)
            {
                if (!IsOp(op)) throw Error("invalid syntax");
                _at++;
            }

            public Node Parse()
            {
                if (Peek.Kind == "end") throw Error("invalid syntax");
                var n = Expr();
                if (Peek.Kind != "end")
                {
                    if (IsOp("//")) throw NotAllowed("BinOp");
                    if (IsOp(".")) throw NotAllowed("Attribute");
                    if (IsOp("[")) throw NotAllowed("Subscript");
                    throw Error("invalid syntax");
                }

                return n;
            }

            private Node Expr()
            {
                var body = OrTest();
                if (!IsWord("if")) return body;
                _at++;
                var test = OrTest();
                if (!IsWord("else")) throw Error("expected 'else' after 'if' expression");
                _at++;
                return new IfExp { Test = test, Body = body, Else = Expr() };
            }

            private Node OrTest()
            {
                var first = AndTest();
                if (!IsWord("or")) return first;
                var b = new BoolOp { And = false };
                b.Values.Add(first);
                while (IsWord("or"))
                {
                    _at++;
                    b.Values.Add(AndTest());
                }

                return b;
            }

            private Node AndTest()
            {
                var first = NotTest();
                if (!IsWord("and")) return first;
                var b = new BoolOp { And = true };
                b.Values.Add(first);
                while (IsWord("and"))
                {
                    _at++;
                    b.Values.Add(NotTest());
                }

                return b;
            }

            private Node NotTest()
            {
                if (IsWord("not"))
                {
                    _at++;
                    return new Unary { Op = "not", Operand = NotTest() };
                }

                return Comparison();
            }

            private static readonly string[] CompareOps = { "<", "<=", ">", ">=", "==", "!=" };

            private Node Comparison()
            {
                var left = Arith();
                if (!(Peek.Kind == "op" && CompareOps.Contains(Peek.Text)))
                {
                    if (IsWord("in") || IsWord("is")) throw NotAllowed("Compare");
                    return left;
                }

                var c = new Compare { Left = left };
                while (Peek.Kind == "op" && CompareOps.Contains(Peek.Text))
                {
                    string op = Peek.Text;
                    _at++;
                    c.Rest.Add((op, Arith()));
                }

                return c;
            }

            private Node Arith()
            {
                var n = Term();
                while (IsOp("+") || IsOp("-"))
                {
                    string op = Peek.Text;
                    _at++;
                    n = new Binary { Op = op, Left = n, Right = Term() };
                }

                return n;
            }

            private Node Term()
            {
                var n = Factor();
                while (IsOp("*") || IsOp("/") || IsOp("%") || IsOp("//"))
                {
                    if (IsOp("//")) throw NotAllowed("BinOp");
                    string op = Peek.Text;
                    _at++;
                    n = new Binary { Op = op, Left = n, Right = Factor() };
                }

                return n;
            }

            private Node Factor()
            {
                if (IsOp("-") || IsOp("+"))
                {
                    string op = Peek.Text;
                    _at++;
                    return new Unary { Op = op, Operand = Factor() };
                }

                return Power();
            }

            private Node Power()
            {
                var n = Atom();
                if (IsOp(".")) throw NotAllowed("Attribute");
                if (IsOp("[")) throw NotAllowed("Subscript");
                if (!IsOp("**")) return n;
                _at++;
                return new Binary { Op = "**", Left = n, Right = Factor() };
            }

            private Node Atom()
            {
                var t = Peek;
                if (t.Kind == "num")
                {
                    _at++;
                    return new Const { Value = TaskValue.Of(double.Parse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture)) };
                }

                if (t.Kind == "name")
                {
                    if (t.Text == "True" || t.Text == "False")
                    {
                        _at++;
                        return new Const { Value = TaskValue.Of(t.Text == "True") };
                    }

                    if (t.Text == "lambda") throw NotAllowed("Lambda");
                    if (t.Text == "None") throw Error("only numbers may be written in it");
                    if (t.Text is "and" or "or" or "not" or "if" or "else" or "in" or "is" or "for" or "import") throw Error("invalid syntax");
                    _at++;
                    if (IsOp("("))
                    {
                        if (!Functions.Contains(t.Text)) throw NotAllowed("Call");
                        _at++;
                        var call = new CallExp { Function = t.Text };
                        while (!IsOp(")"))
                        {
                            call.Args.Add(Expr());
                            if (IsOp("=")) throw NotAllowed("Call");
                            if (!IsOp(",")) break;
                            _at++;
                        }

                        Expect(")");
                        return call;
                    }

                    if (!_names.Contains(t.Text))
                        throw Error("'" + t.Text + "' is not a value of the task (" + string.Join(", ", _names.OrderBy(x => x, StringComparer.Ordinal)) + ")");
                    return new Name { Id = t.Text };
                }

                if (IsOp("("))
                {
                    _at++;
                    if (IsOp(")"))
                    {
                        _at++;
                        return new ListExp();
                    }

                    var first = Expr();
                    if (IsOp(")"))
                    {
                        _at++;
                        return first;
                    }

                    var tuple = new ListExp();
                    tuple.Items.Add(first);
                    while (IsOp(","))
                    {
                        _at++;
                        if (IsOp(")")) break;
                        tuple.Items.Add(Expr());
                    }

                    Expect(")");
                    return tuple;
                }

                if (IsOp("["))
                {
                    _at++;
                    var list = new ListExp();
                    while (!IsOp("]"))
                    {
                        list.Items.Add(Expr());
                        if (!IsOp(",")) break;
                        _at++;
                    }

                    Expect("]");
                    return list;
                }

                throw Error("invalid syntax");
            }
        }
    }

    /// <summary>[ai-gorev-kalan] A task expression's value: a number (true 1, false 0) or a list of numbers.</summary>
    public readonly struct TaskValue
    {
        private TaskValue(double number, double[]? list)
        {
            Number = number;
            List = list;
        }

        public double Number { get; }
        public double[]? List { get; }

        public static TaskValue Of(double x) => new TaskValue(x, null);
        public static TaskValue Of(bool b) => new TaskValue(b ? 1 : 0, null);
        public static TaskValue Of(double[] xs) => new TaskValue(double.NaN, xs);

        public double AsNumber => List == null ? Number : double.NaN;

        /// <summary>Python's bool(): 0 is false, NaN true; a list is true unless empty.</summary>
        public bool Truth => List != null ? List.Length > 0 : Number != 0 || double.IsNaN(Number);
    }

    /// <summary>[ai-gorev-kalan] A task file that cannot be used, with every problem at once.</summary>
    public sealed class TaskException : Exception
    {
        public TaskException(string message) : base(message)
        {
        }
    }
}
