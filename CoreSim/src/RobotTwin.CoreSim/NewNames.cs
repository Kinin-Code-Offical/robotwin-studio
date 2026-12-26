using System;
using System.Globalization;

namespace RobotTwin.CoreSim
{
    /// <summary>
    /// [adsiz-adlar] What a thing made without a name is called. The engine writes such names in Turkish ("Kutu", "Delik: M3 …"),
    /// and the app says them in its own language. Through the API there was nobody to say them: a box added by an agent working
    /// in English was "Kutu". While a request of the API runs, whatever it makes is named in its session's language. A name
    /// somebody gave is never touched: only the places that make a name up ask here.
    /// </summary>
    internal static class NewNames
    {
        [ThreadStatic] private static Func<string, string>? _asked;

        /// <summary>The language asked for on this thread; null when nobody asked (the app, a test: the names as they are written).</summary>
        public static Func<string, string>? Asked => _asked;

        /// <summary>A made-up name in the language asked for.</summary>
        public static string Of(string turkish) => _asked != null ? _asked(turkish) : turkish;

        /// <summary>Until it is disposed what this thread makes is named in English, or as it is written; null: nobody asks.</summary>
        public static Scope In(bool? english)
        {
            var scope = new Scope(_asked);
            _asked = english == null ? null : english.Value ? English : (Func<string, string>)AsWritten;
            return scope;
        }

        /// <summary>
        /// A made-up name tells measures ("Pah 1 mm · 4 kenar") and goes with them: asked for before the change, the answer gives the
        /// name after it, in the language it was in. A name somebody gave stays.
        /// </summary>
        public static Func<string> Following(string name, Func<string> madeUp)
        {
            foreach (bool english in new[] { false, true })
            {
                using var before = In(english);
                if (madeUp() != name) continue;
                return () =>
                {
                    using var after = In(english);
                    return madeUp();
                };
            }

            return () => name;
        }

        /// <summary>How a name's numbers are written: as the computer does, in English with a point.</summary>
        public static CultureInfo Numbers => _asked == English ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;

        private static string English(string turkish) => CatalogueEnglish.Say(turkish);
        private static string AsWritten(string turkish) => turkish;

        internal readonly struct Scope : IDisposable
        {
            private readonly Func<string, string>? _was;
            public Scope(Func<string, string>? was) => _was = was;
            public void Dispose() => _asked = _was;
        }
    }
}
