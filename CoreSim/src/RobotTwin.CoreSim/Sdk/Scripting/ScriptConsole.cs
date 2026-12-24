using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace RobotTwin.CoreSim.Sdk.Scripting
{
    /// <summary>
    /// [betik-saglam] What a script or plugin prints (Console.WriteLine) while one of its calls runs is its log, and what it prints as an
    /// error (Console.Error) a warning. The rest of the process prints as before. In the app the lines went nowhere; in the scripts' own
    /// process they stood between its answers. A call also has the invariant culture: a script that reads "0.5" or writes 1.5 does the same
    /// on every computer, in its own process and here (a Turkish Windows read 5).
    /// </summary>
    internal sealed class ScriptConsole : TextWriter
    {
        /// <summary>A line longer than this is told in pieces.</summary>
        private const int Longest = 2000;

        private static readonly object Gate = new object();
        private static bool _listening;

        [ThreadStatic]
        private static Speech? _now;

        private readonly TextWriter _before;
        private readonly bool _error;

        private ScriptConsole(TextWriter before, bool error)
        {
            _before = before;
            _error = error;
        }

        /// <summary>Until the scope ends, what this thread prints goes to <paramref name="told"/>, line by line (true: printed as an error).</summary>
        public static Scope Enter(Action<string, bool> told)
        {
            if (!_listening) Listen();
            var scope = new Scope(_now, CultureInfo.CurrentCulture);
            _now = new Speech(told);
            if (!ReferenceEquals(scope.Culture, CultureInfo.InvariantCulture)) CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return scope;
        }

        /// <summary>Takes the process's console over, once. <paramref name="others"/>: where the rest of the process prints from now on (null: where it did).</summary>
        public static void Listen(TextWriter? others = null)
        {
            lock (Gate)
            {
                if (_listening) return;
                Console.SetOut(new ScriptConsole(others ?? Console.Out, false));
                Console.SetError(new ScriptConsole(Console.Error, true));
                _listening = true;
            }
        }

        public override Encoding Encoding => _before.Encoding;

        public override IFormatProvider FormatProvider => _before.FormatProvider;

        public override void Write(char value)
        {
            if (_now is { } now) now.Say(value, _error);
            else _before.Write(value);
        }

        public override void Write(string? value)
        {
            if (value == null) return;
            if (_now is not { } now) _before.Write(value);
            else
                foreach (char c in value) now.Say(c, _error);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            if (_now is not { } now) _before.Write(buffer, index, count);
            else
                for (int i = 0; i < count; i++) now.Say(buffer[index + i], _error);
        }

        public override void Flush()
        {
            if (_now == null) _before.Flush();
        }

        internal readonly struct Scope : IDisposable
        {
            private readonly Speech? _before;

            public Scope(Speech? before, CultureInfo culture) => (_before, Culture) = (before, culture);

            public CultureInfo Culture { get; }

            public void Dispose()
            {
                var ended = _now;
                _now = _before;
                if (!ReferenceEquals(Culture, CultureInfo.InvariantCulture)) CultureInfo.CurrentCulture = Culture;
                ended?.End();
            }
        }

        internal sealed class Speech
        {
            private readonly Action<string, bool> _told;
            private readonly StringBuilder[] _lines = new StringBuilder[2];

            public Speech(Action<string, bool> told) => _told = told;

            public void Say(char c, bool error)
            {
                var line = _lines[error ? 1 : 0] ??= new StringBuilder();
                if (c != '\n') line.Append(c);
                if (c == '\n' || line.Length >= Longest) Tell(line, error);
            }

            public void End()
            {
                for (int i = 0; i < 2; i++)
                    if (_lines[i] is { Length: > 0 } line) Tell(line, i == 1);
            }

            private void Tell(StringBuilder line, bool error)
            {
                string text = line.ToString().TrimEnd('\r');
                line.Clear();
                if (text.Trim().Length > 0) _told(text, error);
            }
        }
    }
}
