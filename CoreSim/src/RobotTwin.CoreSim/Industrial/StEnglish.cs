using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>[ornek-dil] The ready PLC programs (Structured Text) in English: the same program with its variables' names and its comments changed.</summary>
    public static class StEnglish
    {
        /// <summary>The variable a station's steps are timed by (<c>step_var</c>), in a program put into English.</summary>
        public const string StepVariable = "StepNo";

        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Adim"] = StepVariable, ["Ayiklanan"] = "Rejected", ["Bant"] = "Belt", ["Basinc"] = "Pressure", ["Bekle"] = "Dwell", ["Dugme"] = "Button",
            ["Flas"] = "Flasher", ["Foto"] = "Photo", ["Gecikme"] = "Delay", ["Gelen"] = "Arrival", ["Geri"] = "Retract", ["Geride"] = "Retracted",
            ["Guvenli"] = "SafeOk", ["Ileri"] = "Extend", ["Ileride"] = "Extended", ["Istek"] = "Request", ["Itici"] = "Pusher", ["Lamba"] = "Lamp",
            ["Parca"] = "PartIn", ["Sayac"] = "Counter", ["Sayi"] = "PartCount", ["Strok"] = "Strokes", ["Vur"] = "Kick"
        };

        /// <summary>A comment, a text in quotes, an address or literal with its mark, a word.</summary>
        private static readonly Regex Piece = new Regex(@"\(\*.*?\*\)|//[^\n]*|'[^'\n]*'|[%\w#]+", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        /// <summary>The program with the examples' names in English and each line of its comments through <paramref name="comment"/>; it runs exactly as before.</summary>
        public static string Of(string source, Func<string, string> comment) => Piece.Replace(source, m =>
        {
            string piece = m.Value;
            if (piece.StartsWith("(*", StringComparison.Ordinal)) return "(*" + Lines(piece.Substring(2, piece.Length - 4), comment) + "*)";
            if (piece.StartsWith("//", StringComparison.Ordinal)) return "//" + Lines(piece.Substring(2), comment);
            return Names.TryGetValue(piece, out var name) ? name : piece;
        });

        private static string Lines(string text, Func<string, string> comment) => string.Join("\n", text.Split('\n').Select(line =>
        {
            string said = line.Trim();
            return said.Length == 0 ? line : line.Substring(0, line.IndexOf(said, StringComparison.Ordinal)) + comment(said) + line.Substring(line.IndexOf(said, StringComparison.Ordinal) + said.Length);
        }));
    }
}
