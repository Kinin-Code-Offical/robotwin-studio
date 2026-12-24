using System;
using System.Collections.Generic;
using System.IO;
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

        /// <summary>What an exception says: the English it carries, or its Turkish text's in the language pack; one the pack does not have says the same in both.</summary>
        public static Told Of(Exception ex) => ex switch
        {
            ToldException told => new Told(ex.Message, told.English),
            Automation.ApiException _ => new Told(ex.Message, ex.Message),
            Firmware.Esp32.Esp32IsolationException isolated => new Told(ex.Message, isolated.English),
            Sandbox.LoadSeriesException series => new Told(series.Turkish, series.Message),
            Fmi.FmuSandboxCrashedException crashed => new Told(crashed.Turkish, crashed.Message),
            _ => SystemFault.Say(ex) is { } said   // [b64-hata-iletileri]
                ? new Told(said, CatalogueEnglish.Say(said))
                : new Told(ex.Message, ex.Data["english"] as string ?? CatalogueEnglish.Say(Said(ex)))
        };

        /// <summary>The message as it was written: the framework adds the parameter's name to an argument's ("… (Parameter 'id')").</summary>
        private static string Said(Exception ex)
        {
            int added = ex is ArgumentException { ParamName: { } } ? ex.Message.LastIndexOf(" (Parameter '", StringComparison.Ordinal) : -1;
            return added > 0 ? ex.Message.Substring(0, added) : ex.Message;
        }

        /// <summary>A file that does not read, said in both languages (the framework's exception takes no heir: it carries its English along).</summary>
        public static InvalidDataException BadData(string turkish, string english)
        {
            var ex = new InvalidDataException(turkish);
            ex.Data["english"] = english;
            return ex;
        }

        /// <summary>What cannot go on, said in both languages the same way.</summary>
        public static InvalidOperationException Invalid(string turkish, string english)
        {
            var ex = new InvalidOperationException(turkish);
            ex.Data["english"] = english;
            return ex;
        }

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
