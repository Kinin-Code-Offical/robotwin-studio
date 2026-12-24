using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[hata-dili] The engine refuses a file or a value in Turkish, as the app is written; a program reads the English of it.</summary>
    public class ErrorLanguageTests
    {
        private readonly ITestOutputHelper _out;

        public ErrorLanguageTests(ITestOutputHelper output) => _out = output;

        private static readonly Regex Turkish = new Regex("[çğışöüÇĞİŞÖÜ]");

        private static string Root()
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "CoreSim", "src"))) dir = Path.GetDirectoryName(dir);
            return dir ?? throw new DirectoryNotFoundException("no source tree above " + AppContext.BaseDirectory);
        }

        /// <summary>Every "throw new X(…)" of the engine whose text is Turkish and which does not bring its own English along.</summary>
        [Fact]
        public void EveryRefusalOfTheEngineHasItsEnglish()
        {
            var lacking = new List<string>();
            int read = 0;
            string src = Path.Combine(Root(), "CoreSim", "src");
            foreach (string file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                string code = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(code, @"throw new (\w+)\("))
                {
                    var (text, more) = FirstArgument(code, m.Index + m.Length);
                    if (text == null || !Turkish.IsMatch(text)) continue;
                    // an exception with a second text says it in English itself
                    if (more.TrimStart().StartsWith("$\"", StringComparison.Ordinal) || more.TrimStart().StartsWith("\"", StringComparison.Ordinal)) continue;
                    read++;
                    string english = Told.Of(new InvalidDataException(text)).English;
                    if (Turkish.IsMatch(english) || english == text)
                        lacking.Add($"{Path.GetFileName(file)}:{code.Take(m.Index).Count(c => c == '\n') + 1}: {text} -> {english}");
                }
            }

            _out.WriteLine(read + " messages read");
            foreach (string l in lacking) _out.WriteLine(l);
            Assert.True(read > 150, "only " + read + " messages were found");
            Assert.Empty(lacking);
        }

        /// <summary>[not-dili] Every note and warning the engine puts with a result: the API reads its English out of the pack.</summary>
        [Fact]
        public void EveryNoteOfTheEngineHasItsEnglish()
        {
            var lacking = new List<string>();
            int read = 0;
            string src = Path.Combine(Root(), "CoreSim", "src");
            foreach (string file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                string code = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(code, @"\b(?:Notes|notes|LoadNotes|Warnings)\.Add\(\(?|\bNote\((?=[$""s])"))
                {
                    int at = m.Index + m.Length;
                    var format = Regex.Match(code.Substring(at, Math.Min(80, code.Length - at)), @"^string\.Format\([A-Za-z.]+,\s*(?="")");
                    string? text = FirstArgument(code, at + format.Length).Text;
                    if (text == null || !Turkish.IsMatch(text)) continue;
                    text = Regex.Replace(text, @"\{[0-9]+(?::[^}]*)?\}", "7");
                    read++;
                    string english = CatalogueEnglish.Say(text);
                    if (Turkish.IsMatch(english) || english == text)
                        lacking.Add($"{Path.GetFileName(file)}:{code.Take(m.Index).Count(c => c == '\n') + 1}: {text} -> {english}");
                }
            }

            _out.WriteLine(read + " notes read");
            foreach (string l in lacking) _out.WriteLine("LACKS " + l);
            Assert.True(read > 120, "only " + read + " notes were found");
            Assert.Empty(lacking);
        }

        /// <summary>The first argument as it would read, "7" for what is put into it, and what follows it; null when it is not a text.</summary>
        private static (string? Text, string More) FirstArgument(string code, int at)
        {
            var sb = new StringBuilder();
            bool any = false;
            int depth = 0;
            for (int i = at; i < code.Length; i++)
            {
                char c = code[i];
                if (depth == 0 && (c == ')' || c == ',')) return (any ? sb.ToString() : null, c == ',' ? code.Substring(i + 1, Math.Min(200, code.Length - i - 1)) : string.Empty);
                if (c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') depth--;
                else if (c == '"' && depth == 0)
                {
                    bool filled = i > 0 && code[i - 1] == '$';
                    for (i++; i < code.Length && code[i] != '"'; i++)
                    {
                        if (code[i] == '\\') sb.Append(code[++i] == 'n' ? '\n' : code[i]);
                        else if (filled && code[i] == '{' && code[i + 1] != '{') i = PastHole(code, i, sb);
                        else
                        {
                            sb.Append(code[i]);
                            if (filled && (code[i] == '{' || code[i] == '}')) i++;
                        }
                    }

                    any = true;
                }
                else if (depth == 0 && char.IsLetter(c))
                {
                    // a name or a call joined to the text: one place
                    int k = i, inner = 0;
                    while (k < code.Length && (inner > 0 || !(code[k] == ')' || code[k] == ',' || code[k] == '+')))
                    {
                        if (code[k] == '(' || code[k] == '[') inner++;
                        if (code[k] == ')' || code[k] == ']') inner--;
                        k++;
                    }

                    sb.Append('7');
                    i = k - 1;
                }
            }

            return (null, string.Empty);
        }

        private static int PastHole(string code, int i, StringBuilder sb)
        {
            int depth = 0;
            for (; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                if (code[i] == '}' && --depth == 0) break;
            }

            sb.Append('7');
            return i;
        }

        private static JsonNode Refused(ApiSession s, string method, JsonObject p)
        {
            var asked = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p };
            var r = JsonNode.Parse(s.Handle(asked.ToJsonString())!)!;
            Assert.NotNull(r["error"]);
            return r["error"]!;
        }

        [Fact]
        public void AFileThatDoesNotReadIsAnsweredInEnglish()
        {
            using var s = new ApiSession();
            string dir = Path.Combine(Path.GetTempPath(), "rw-hata-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string obj = Path.Combine(dir, "a.obj"), stl = Path.Combine(dir, "b.stl"), dae = Path.Combine(dir, "c.dae");
                File.WriteAllText(obj, "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 9\n");
                File.WriteAllBytes(stl, new byte[] { 1, 2, 3 });
                File.WriteAllText(dae, "<COLLADA></COLLADA>");
                foreach (var (path, says) in new[] { (obj, "OBJ line 4: vertex index 9 is out of range"), (stl, "b.stl could not be read: The STL file is too short"), (dae, "COLLADA") })
                {
                    string message = Refused(s, "model.import", new JsonObject { ["path"] = path })["message"]!.GetValue<string>();
                    _out.WriteLine(message);
                    Assert.Contains(says, message);
                    Assert.DoesNotMatch(Turkish, message);
                }

                using var bytes = new MemoryStream();
                using (var zip = new System.IO.Compression.ZipArchive(bytes, System.IO.Compression.ZipArchiveMode.Create, true)) zip.CreateEntry("x.txt");
                string world = Refused(s, "world.load", new JsonObject { ["world_data"] = Convert.ToBase64String(bytes.ToArray()) })["message"]!.GetValue<string>();
                _out.WriteLine(world);
                Assert.Contains("manifest.json", world);
                Assert.DoesNotMatch(new Regex("[çğışöüÇĞİŞÖÜ]|yok|dosya"), world);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void WhatIsPutIntoASentenceStays()
        {
            // a name is data even where it is a word of the interface; what went wrong inside is a sentence, read too
            string joint = Told.Of(new InvalidDataException("'Taban' ekleminin üst bağlantısı 'Gövde' yok.")).English;
            string inner = Told.Of(new FormatException("modelDescription.xml okunamadı: HEX dosyasında 3 yanlış satır var")).English;
            string named = Told.Of(new ArgumentException("Bilinmeyen parça: kol-7", "id")).English;
            _out.WriteLine(joint + "\n" + inner + "\n" + named);
            Assert.Contains("'Taban'", joint);
            Assert.Contains("'Gövde'", joint);
            Assert.DoesNotContain("ekleminin", joint);
            Assert.StartsWith("modelDescription.xml could not be read: ", inner);
            Assert.EndsWith("kol-7", named);
            Assert.DoesNotContain("Bilinmeyen", named);
            Assert.DoesNotMatch(Turkish, Told.Of(new InvalidDataException("Beklenen 'robotwin.world', dosya '' içeriyor.")).English);
            Assert.Equal("No such port", Told.Of(new IOException("No such port")).English);
        }
    }
}
