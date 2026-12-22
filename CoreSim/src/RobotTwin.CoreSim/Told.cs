using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim
{
    /// <summary>[api-dil] A message in both languages: the app shows it in the one chosen, the API and the files give the English.</summary>
    public readonly struct Told
    {
        public Told(string turkish, string english)
        {
            Turkish = turkish;
            English = english;
        }

        public string Turkish { get; }
        public string English { get; }

        public static implicit operator Told((string Turkish, string English) said) => new Told(said.Turkish, said.English);

        /// <summary>The message of what it is about: "Metric 'x': " and the message.</summary>
        public Told Under(string turkish, string english) => new Told(turkish + Turkish, english + English);

        /// <summary>What an exception says; one with a single language says it in both.</summary>
        public static Told Of(Exception ex) => ex is ToldException told ? new Told(ex.Message, told.English) : new Told(ex.Message, ex.Message);

        public override string ToString() => Turkish;
    }

    /// <summary>[api-dil] A refusal in both languages; its message is the Turkish one, as the engine's others.</summary>
    public class ToldException : ArgumentException
    {
        public ToldException(string turkish, string english) : base(turkish) => English = english;

        public ToldException(IReadOnlyList<Told> all) : this(string.Join("\n", all.Select(x => x.Turkish)), string.Join("\n", all.Select(x => x.English)))
        {
        }

        public string English { get; }
    }
}
